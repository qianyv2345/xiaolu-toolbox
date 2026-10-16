$ErrorActionPreference = 'Stop'
$files = @('小鹿的妙妙工具箱.lua','BatchMediaCopy.ps1','toolbox-icon.ico')
$targetDir = Join-Path $env:APPDATA 'Blackmagic Design\DaVinci Resolve\Support\Fusion\Scripts\Utility'
foreach ($name in $files) {
    if (-not (Test-Path -LiteralPath (Join-Path $PSScriptRoot $name))) { throw "Missing $name. Extract the whole ZIP first." }
}
New-Item -ItemType Directory -Path $targetDir -Force | Out-Null
foreach ($name in $files) {
    $source = Join-Path $PSScriptRoot $name
    $target = Join-Path $targetDir $name
    if (Test-Path -LiteralPath $target) {
        Copy-Item -LiteralPath $target -Destination ($target + '.' + [DateTime]::Now.ToString('yyyyMMdd-HHmmss-ffff') + '.bak')
    }
    Copy-Item -LiteralPath $source -Destination $target -Force
    if ((Get-FileHash -LiteralPath $source).Hash -ne (Get-FileHash -LiteralPath $target).Hash) { throw 'Installation verification failed.' }
    Write-Host "Installed and verified: $target"
}
foreach ($oldName in @('BatchTimelineExport.lua','BatchSubtitleExport.lua')) {
    $oldEntry = Join-Path $targetDir $oldName
    if (Test-Path -LiteralPath $oldEntry) {
        $backupName = $oldName + '.disabled.' + [DateTime]::Now.ToString('yyyyMMdd-HHmmss-ffff') + '.bak'
        Rename-Item -LiteralPath $oldEntry -NewName $backupName
    }
    if (Test-Path -LiteralPath $oldEntry) { throw 'Old menu entry could not be backed up.' }
}
Write-Host '已安装并验证：小鹿的妙妙工具箱 v5.7。'
Write-Host '重新打开工具，菜单名称：工作区 > 脚本 > Utility > 小鹿的妙妙工具箱。'
