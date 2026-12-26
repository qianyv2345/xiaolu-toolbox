param([Parameter(Mandatory=$true)][string]$Manifest, [switch]$NoNotify)
$ErrorActionPreference = 'Stop'
$utf8 = New-Object System.Text.UTF8Encoding($true)
$jobDir = Split-Path -LiteralPath $Manifest
$statusPath = Join-Path $jobDir '进度.txt'
$resultPath = Join-Path $jobDir '结果.json'
$reportPath = Join-Path $jobDir '导出报告.txt'
$reports = New-Object System.Collections.Generic.List[object]
$lines = New-Object System.Collections.Generic.List[string]
$fatal = $null
$progressWarning = $null
$progressSequence = 0
$progressWatch = [Diagnostics.Stopwatch]::StartNew()
$lastProgressMs = -1000
$runToken = [Guid]::NewGuid().ToString('N')
$script:nativeLoaded = $false
function Resolve-LongPath([string]$Path) {
    if (-not $Path) { return $Path }
    if ($Path.Length -lt 240 -or $Path.StartsWith('\\?\')) { return $Path }
    if ($Path.StartsWith('\\')) { return '\\?\UNC\' + $Path.Substring(2) }
    return '\\?\' + $Path
}
# Every published file is new and immutable. Never replace an occupied report.
function Save-Text([string]$Path,[string]$Text) {
    $temporary = $Path + '.' + [Guid]::NewGuid().ToString('N') + '.tmp'
    try {
        [IO.File]::WriteAllText((Resolve-LongPath $temporary),$Text,$utf8)
        for ($attempt = 0; $attempt -lt 20; $attempt++) {
            try { [IO.File]::Move((Resolve-LongPath $temporary),(Resolve-LongPath $Path)); return }
            catch {
                $exception = $_.Exception
                while ($exception.InnerException) { $exception = $exception.InnerException }
                $code = $exception.HResult -band 0xffff
                if ($code -notin @(32,33) -or $attempt -eq 19) { throw }
                Start-Sleep -Milliseconds 100
            }
        }
    } finally {
        $tmpLong = Resolve-LongPath $temporary
        if ([IO.File]::Exists($tmpLong)) { [IO.File]::Delete($tmpLong) }
    }
}
function Save-Progress([string]$Text, [switch]$Throttled) {
    if ($Throttled) {
        $nowMs = $script:progressWatch.ElapsedMilliseconds
        if ($nowMs - $script:lastProgressMs -lt 400) { return }
        $script:lastProgressMs = $nowMs
    } else {
        $script:lastProgressMs = $script:progressWatch.ElapsedMilliseconds
    }
    try {
        do {
            $next = $script:progressSequence + 1
            $candidate = Join-Path $jobDir ('progress_{0:D8}.txt' -f $next)
            if ([IO.File]::Exists($candidate)) { $script:progressSequence = $next }
        } while ([IO.File]::Exists($candidate))
        Save-Text $candidate $Text
        $script:progressSequence = $next
    } catch { $script:progressWarning = $_.Exception.Message }
}
function Safe-Name([string]$Name) {
    $nameValue = [regex]::Replace($Name,'[\x00-\x1f<>:"/\\|?*]','_').TrimEnd(' ','.')
    if (-not $nameValue) { $nameValue = '未命名时间线' }
    if ($nameValue -match '^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(?:\.|$)') { $nameValue = '_' + $nameValue }
    return $nameValue
}
function Ensure-NativeCreateDirectory {
    if ($script:nativeLoaded) { return }
    Add-Type -TypeDefinition @'
using System;
using System.Runtime.InteropServices;
namespace BatchMedia {
    public static class Native {
        [DllImport("kernel32.dll", EntryPoint="CreateDirectoryW", CharSet=CharSet.Unicode, SetLastError=true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CreateDirectory(string path, IntPtr attributes);
    }
}
'@
    $script:nativeLoaded = $true
}
function New-UniqueFolder([string]$Root,[string]$Name) {
    Ensure-NativeCreateDirectory
    $safeName = Safe-Name $Name
    for ($number = 1; $number -le 10000; $number++) {
        $suffix = if ($number -eq 1) { '' } else { '__' + $number }
        $candidate = Join-Path $Root ($safeName + $suffix)
        if ([BatchMedia.Native]::CreateDirectory((Resolve-LongPath $candidate),[IntPtr]::Zero)) { return $candidate }
        $code = [Runtime.InteropServices.Marshal]::GetLastWin32Error()
        if ($code -ne 183) { throw "创建文件夹失败：$candidate（Windows $code）" }
    }
    throw '同名文件夹数量过多'
}
function Copy-Source([string]$Source,[string]$Folder) {
    if (-not [IO.Path]::IsPathRooted($Source)) { throw "源路径不是绝对路径：$Source" }
    $sourceStream = $null
    $targetStream = $null
    $createdPath = $null
    try {
        # Allow concurrent readers while copying without blocking viewers/NLE.
        $sourceStream = [IO.File]::Open((Resolve-LongPath $Source),[IO.FileMode]::Open,[IO.FileAccess]::Read,[IO.FileShare]::ReadWrite)
        $filename = Safe-Name ([IO.Path]::GetFileName($Source))
        $stem = [IO.Path]::GetFileNameWithoutExtension($filename)
        $ext = [IO.Path]::GetExtension($filename)
        for ($number = 1; $number -le 10000; $number++) {
            $suffix = if ($number -eq 1) { '' } else { '__' + $number }
            if ($plan.delivery -and $number -gt 1) {
                # Distinct source paths may have the same basename. Keep both
                # original names so an editor can relink either file.
                $sub = Join-Path $Folder ('同名素材_' + $number)
                [void][IO.Directory]::CreateDirectory((Resolve-LongPath $sub))
                $destination = Join-Path $sub $filename
            } else { $destination = Join-Path $Folder ($stem + $suffix + $ext) }
            $destLong = Resolve-LongPath $destination
            try {
                $targetStream = [IO.File]::Open($destLong,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
                $createdPath = $destination
                break
            } catch [IO.IOException] {
                if ([IO.File]::Exists($destLong) -or [IO.Directory]::Exists($destLong)) { continue }
                throw
            }
        }
        if (-not $targetStream) { throw '同名素材数量过多' }
        $sourceStream.CopyTo($targetStream,1048576)
        $targetStream.Flush($true)
        if ($sourceStream.Length -ne $targetStream.Length) { throw '复制后的文件大小校验失败' }
        $size = $sourceStream.Length
        $targetStream.Dispose(); $targetStream = $null
        return @{destination=$destination; bytes=$size}
    } catch {
        if ($targetStream) { $targetStream.Dispose(); $targetStream = $null }
        if ($createdPath) { try { $delPath = Resolve-LongPath $createdPath; if ([IO.File]::Exists($delPath)) { [IO.File]::Delete($delPath) } } catch { } }
        throw
    } finally {
        if ($targetStream) { $targetStream.Dispose() }
        if ($sourceStream) { $sourceStream.Dispose() }
    }
}
function Get-NestedSources($timeline) {
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $zip = [IO.Compression.ZipFile]::OpenRead((Resolve-LongPath $timeline.nestedDrt))
    try {
        $references = @{}
        $known = @{}
        foreach ($file in $timeline.files) { if ($file.source) { $known[$file.source]=$true } }
        $sequences = @($zip.Entries | Where-Object FullName -like 'SeqContainer/*.xml')
        if (!$sequences.Count) { throw 'DRT 缺少序列，无法核查复合片段' }
        $folders = @($zip.Entries | Where-Object FullName -like 'MediaPool/*MpFolder.xml')
        $total = 0L
        foreach ($part in ($folders + $sequences)) {
            $total += $part.Length
            if ($total -gt 268435456) { throw 'DRT 超出嵌套核查上限，请人工检查' }
            $stream = $part.Open()
            try {
                $reader = New-Object System.Xml.XmlTextReader($stream)
                $reader.Namespaces=$false
                $reader.DtdProcessing=[Xml.DtdProcessing]::Prohibit
                $reader.XmlResolver=$null
                $doc = New-Object Xml.XmlDocument
                $doc.XmlResolver=$null
                $doc.Load($reader)
            } finally { $stream.Dispose() }
            if ($part.FullName -like 'MediaPool/*') {
                foreach ($node in $doc.SelectNodes('//*[@DbId and UniqueMediaPoolItemId]')) {
                    $references[$node.GetAttribute('DbId')]=$node.SelectSingleNode('UniqueMediaPoolItemId').InnerText
                }
                continue
            }
            foreach ($node in $doc.SelectNodes('//*[MediaFilePath]')) {
                $original=$node.SelectSingleNode('MediaFilePath').InnerText
                if (!$original) { continue }
                $ref=$node.SelectSingleNode('MediaRef')
                $id=if ($ref) { $references[$ref.InnerText] }
                $source=if ($id -and $poolById[$id]) { $poolById[$id] } elseif ($poolPaths[$original] -or $known[$original]) { $original }
                if (!$source) {
                    $entry.issues += [pscustomobject]@{clip=$original;track='复合片段';severity='error';reason='当前媒体池无法确认此依赖，请重新链接后再交付'}
                    $entry.issueFailures++
                    continue
                }
                if (!$known[$source]) {
                    $known[$source]=$true
                    [pscustomobject]@{source=$source;clip=[IO.Path]::GetFileName($source);track='复合片段 / 嵌套时间线'}
                }
            }
        }
    } finally { $zip.Dispose() }
}
try {
    Save-Progress '正在读取素材清单…'
    $plan = [IO.File]::ReadAllText((Resolve-LongPath $Manifest),[Text.Encoding]::UTF8) | ConvertFrom-Json
    $copyMedia = $plan.schema -ne 3 -or $plan.copyMedia
    if ($copyMedia -and -not [IO.Directory]::Exists((Resolve-LongPath $plan.output))) { throw '素材输出文件夹不存在' }
    $poolById=@{}; $poolPaths=@{}
    foreach ($media in $plan.pool) {
        if ($media.id -and $media.source) { $poolById[$media.id]=$media.source; $poolPaths[$media.source]=$true }
    }
    $localCopies=@{}
    $canReuse=$false
    if ($plan.delivery -and $copyMedia -and $plan.output -match '^[a-zA-Z]:') {
        $canReuse=([IO.DriveInfo]::new([IO.Path]::GetPathRoot($plan.output)).DriveType -eq [IO.DriveType]::Fixed)
    }
    $timelineNumber = 0
    foreach ($timeline in $plan.timelines) {
        $timelineNumber++
        $entry = [ordered]@{timeline=$timeline.name; sourceFolder=$timeline.sourceFolder; timelineIndex=$timeline.timelineIndex;
            timelineId=$timeline.timelineId; outputName=$timeline.outputName; folder=''; copied=0; duplicates=0; failed=0;
            needsCheck=@($timeline.issues | Where-Object { $_ -and $_.severity -ne 'error' }).Count;
            issueFailures=@($timeline.issues | Where-Object { $_.severity -eq 'error' }).Count;
            files=@(); issues=@($timeline.issues); exports=$timeline.exports;
            mediaSelected=$copyMedia; error=''; complete=$false; status='failed'}
        $fileResults = New-Object System.Collections.Generic.List[object]
        try {
            $folder = ''
            if ($copyMedia) {
                if ($plan.schema -eq 3) {
                    if (-not $timeline.folder) { throw '该时间线未能创建素材目标目录，请查看时间线/字幕结果' }
                    $folder = [IO.Path]::GetFullPath($timeline.folder)
                    $root = [IO.Path]::GetFullPath($plan.output).TrimEnd('\','/')
                    $parentDir = [IO.Path]::GetDirectoryName($folder)
                    $parent = if ($parentDir) { $parentDir.TrimEnd('\','/') } else { '' }
                    if (-not $parent -or -not [string]::Equals($root,$parent,[StringComparison]::OrdinalIgnoreCase)) { throw '素材目录不在所选输出目录内' }
                    if (-not [IO.Directory]::Exists((Resolve-LongPath $folder))) { throw '预先创建的素材目录已不存在' }
                } else { $folder = New-UniqueFolder $plan.output $timeline.name }
                $entry.folder = $folder
            }
            $seen = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
            $fileNumber = 0
            $copyFiles = if ($copyMedia) { @($timeline.files) } else { @() }
            if ($copyMedia -and $timeline.nestedDrt) {
                try { $copyFiles = @($timeline.files) + @(Get-NestedSources $timeline) }
                catch {
                    $entry.issues += [pscustomobject]@{clip=$timeline.name;track='复合片段';severity='error';reason=$_.Exception.Message}
                    $entry.issueFailures++
                } finally {
                    if ($timeline.temporaryDrt -and $timeline.nestedDrt -eq (Join-Path $jobDir "nested_$timelineNumber.drt")) {
                        [IO.File]::Delete((Resolve-LongPath $timeline.nestedDrt))
                    }
                }
            }
            if ($plan.delivery) {
                Save-Text (Join-Path $jobDir ('titles_{0:D6}.json' -f $timelineNumber)) (ConvertTo-Json -InputObject $entry -Depth 12 -Compress)
            }
            $totalTimelines = @($plan.timelines).Count
            $totalFiles = @($copyFiles).Count
            foreach ($file in $copyFiles) {
                $fileNumber++
                Save-Progress ("正在复制时间线 $timelineNumber / $totalTimelines：$($timeline.name)`r`n素材 $fileNumber / $totalFiles：$($file.source)") -Throttled
                $record = [ordered]@{source=$file.source; clip=$file.clip; track=$file.track; destination=''; status=''; bytes=0; error=''}
                try {
                    if (-not [IO.Path]::IsPathRooted($file.source)) { throw '源文件路径不是绝对路径' }
                    $fullSource = [IO.Path]::GetFullPath($file.source)
                    if (-not $seen.Add($fullSource)) {
                        $entry.duplicates++; $record.status='重复引用，仅复制一份'
                    } else {
                        $from=$fullSource
                        if ($canReuse -and $fullSource.StartsWith('\\')) {
                            $info=[IO.FileInfo]::new((Resolve-LongPath $fullSource))
                            $stamp="$($info.Length)/$($info.LastWriteTimeUtc.Ticks)"
                            $prior=$localCopies[$fullSource]
                            if ($prior -and $prior.stamp -eq $stamp) {
                                $local=[IO.FileInfo]::new((Resolve-LongPath $prior.path))
                                if ($local.Exists -and $local.Length -eq $info.Length -and $local.LastWriteTimeUtc.Ticks -eq $prior.ticks) {
                                    $from=$prior.path
                                }
                            }
                        }
                        try { $copied=Copy-Source $from $folder }
                        catch {
                            if ($from -eq $fullSource) { throw }
                            # The publisher may have moved a staged local file.
                            $copied=Copy-Source $fullSource $folder
                        }
                        if ($canReuse -and $fullSource.StartsWith('\\')) {
                            $localCopies[$fullSource]=@{path=$copied.destination;stamp=$stamp;ticks=[IO.File]::GetLastWriteTimeUtc((Resolve-LongPath $copied.destination)).Ticks}
                        }
                        $record.destination=$copied.destination; $record.bytes=$copied.bytes; $record.status='已复制（大小校验通过）'
                        $entry.copied++
                    }
                } catch { $record.status='失败'; $record.error=$_.Exception.Message; $entry.failed++ }
                $fileResults.Add([pscustomobject]$record)
            }
            $exportProps = if ($timeline.exports -and -not ($timeline.exports -is [array])) { @($timeline.exports.PSObject.Properties) } else { @() }
            $exportFailures = @($exportProps | Where-Object { $_.Value -and $_.Value.status -eq 'failed' }).Count
            if ($entry.failed -eq 0 -and $entry.issueFailures -eq 0 -and $exportFailures -eq 0) {
                $entry.status = if ($entry.needsCheck) { 'review' } else { 'complete' }
            }
            $entry.complete = $entry.status -eq 'complete'
        } catch { $entry.error=$_.Exception.Message; $entry.failed++ }
        $entry.files = @($fileResults.ToArray())
        $reports.Add([pscustomobject]$entry)
        if ($plan.delivery) {
            Save-Text (Join-Path $jobDir ('ready_{0:D6}.json' -f $timelineNumber)) (ConvertTo-Json -InputObject $entry -Depth 12 -Compress)
        }
    }
} catch { $fatal=$_.Exception.Message }
$lines.Add('批量导出时间线 DRT、字幕 SRT、已用素材。空白字幕按选择模式保留或去除，有效字幕时间保持。')
$lines.Add('素材复制完整源文件；未裁切、未转码、未重新链接。DRT 保留原工程素材引用，异地导入后可能需要手动重新链接。')
$lines.Add('复制范围为视频/音频轨直接引用的源文件，包含禁用轨/片段。一键交付还按 DRT 引用与当前媒体池核查复合素材。非完整项目归档，不含 Fusion 外部依赖、代理、缓存、字体或特效资源。')
$lines.Add('')
foreach ($entry in $reports) {
    $state = if ($entry.complete) { '所选项目处理完成，详见逐项结果' } elseif ($entry.status -eq 'review') { '文件处理无失败，依赖待核对' } else { '导出或复制失败，请检查' }
    $lines.Add("[$state] $($entry.timeline)")
    $lines.Add("来源：$($entry.sourceFolder)；时间线编号：$($entry.timelineIndex)；导出名称：$($entry.outputName)")
    $entryExportProps = if ($entry.exports -and -not ($entry.exports -is [array])) { @($entry.exports.PSObject.Properties) } else { @() }
    foreach ($property in $entryExportProps) {
        $value=$property.Value
        if ($value.mode) { $lines.Add('字幕模式：' + $value.mode) }
        if (-not $value.status) { continue }
        $lines.Add("$($property.Name.ToUpper()) [$($value.status)]：$($value.message)")
        if ($value.path) { $lines.Add('  文件：' + $value.path) }
    }
    if ($entry.mediaSelected) {
        $lines.Add("素材目录：$($entry.folder)")
        $lines.Add("复制 $($entry.copied) 个文件；重复引用 $($entry.duplicates)；失败 $($entry.failed)；待检查 $($entry.needsCheck)。")
    }
    if ($entry.error) { $lines.Add('错误：' + $entry.error) }
    foreach ($issue in $entry.issues) {
        $label = if ($issue.severity -eq 'error') { '读取失败' } else { '依赖待核对' }
        $lines.Add("${label}：$($issue.clip) [$($issue.track)] — $($issue.reason)")
    }
    foreach ($file in $entry.files) {
        $lines.Add("$($file.status)：$($file.source) → $($file.destination)")
        if ($file.error) { $lines.Add('  原因：' + $file.error) }
    }
    $lines.Add('')
}
if ($fatal) { $lines.Add('任务错误：' + $fatal) }
$incomplete = @($reports | Where-Object { -not $_.complete }).Count
$review = @($reports | Where-Object { $_.status -eq 'review' }).Count
$failedTimelines = @($reports | Where-Object { $_.status -eq 'failed' }).Count
$summary = if ($fatal) { '导出遇到错误' } elseif ($failedTimelines) { "处理结束，$failedTimelines 条时间线导出或复制失败，$review 条依赖待核对，请查看报告" } elseif ($review) { "文件处理无失败；$review 条时间线有无独立源文件或未展开内容，依赖待核对" } else { "已处理 $($reports.Count) 条时间线，导出/跳过结果见报告" }
try {
    $resultPath = Join-Path $jobDir ('结果_最终_' + $runToken + '.json')
    Save-Text $resultPath (ConvertTo-Json -InputObject @($reports.ToArray()) -Depth 12)
    $reportPath = Join-Path $jobDir ('导出报告_' + $runToken + '.txt')
    if ($progressWarning) { $lines.Add('进度显示警告（不影响已记录结果）：' + $progressWarning) }
    $lines.Add('最终结果清单：' + $resultPath)
    Save-Text $reportPath ($lines -join "`r`n")
    Save-Progress ($summary + "`r`n详细结果：" + $reportPath)
    $finished = Join-Path $jobDir 'finished.txt'
    if (-not [IO.File]::Exists($finished)) { Save-Text $finished $summary }
} catch { $summary += '；报告写入失败：' + $_.Exception.Message; $fatal=$_.Exception.Message }
if ($fatal) { $summary += "`r`n原因：" + $fatal }
$noticePath = Join-Path $jobDir ('导出结果窗口_' + $runToken + '.json')
try {
    $total = if ($plan -and $plan.timelines) { @($plan.timelines).Count } else { $reports.Count }
    $complete = @($reports | Where-Object { $_.complete }).Count
    Save-Text $noticePath (ConvertTo-Json -InputObject @{schema=2;total=$total;complete=$complete;review=$review;failed=($total-$complete-$review);incomplete=($total-$complete);reportPath=$reportPath;error=$fatal;summary=$summary} -Depth 4)
} catch { $noticePath = $null }
# Release the business lock before any fallback notification can wait for a click.
# This is an end marker, not proof of successful copies or report writes.
try { Save-Text (Join-Path $jobDir 'worker-ended.txt') $summary } catch { }
if (-not $NoNotify) {
    $shown = $false
    if ($noticePath -and $plan.notifyExecutable -and [IO.File]::Exists($plan.notifyExecutable) -and [IO.Path]::GetExtension($plan.notifyExecutable) -eq '.exe') {
        try {
            Start-Process -FilePath $plan.notifyExecutable -ArgumentList @('--export-result',('"' + $noticePath + '"')) -WindowStyle Hidden
            $shown = $true
        } catch { }
    }
    if (-not $shown) {
        Add-Type -AssemblyName System.Windows.Forms
        [void][Windows.Forms.MessageBox]::Show(($summary + "`r`n`r`n报告：" + $reportPath),'小鹿的妙妙工具箱')
    }
}
if ($fatal -or $failedTimelines) { exit 1 }
