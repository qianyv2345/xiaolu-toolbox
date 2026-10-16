-- Windows / DaVinci Resolve Studio. Run from Workspace > Scripts > Utility.
-- Reads existing subtitle tracks; never changes timelines or render settings.
local M = {}
local ffi = require('ffi')
pcall(ffi.cdef, [[
int MultiByteToWideChar(unsigned int, unsigned long, const char*, int, wchar_t*, int);
void* CreateFileW(const wchar_t*, unsigned long, unsigned long, void*, unsigned long, unsigned long, void*);
int WriteFile(void*, const void*, unsigned long, unsigned long*, void*);
int ReadFile(void*, void*, unsigned long, unsigned long*, void*);
int CloseHandle(void*);
int DeleteFileW(const wchar_t*);
unsigned long GetLastError(void);
]])
local win = ffi.load('kernel32')
local invalid = ffi.cast('void*', -1)
local function wide(s)
    local n = win.MultiByteToWideChar(65001, 8, s, #s, nil, 0)
    assert(n > 0, '路径不是有效 UTF-8')
    local out = ffi.new('wchar_t[?]', n + 1)
    assert(win.MultiByteToWideChar(65001, 8, s, #s, out, n) == n)
    return out
end
local function winpath(s)
    s = s:gsub('/', '\\')
    if s:sub(1,4) == '\\\\?\\' then return wide(s) end
    if s:sub(1,2) == '\\\\' then return wide('\\\\?\\UNC\\' .. s:sub(3)) end
    if s:match('^%a:\\') then return wide('\\\\?\\' .. s) end
    error('请选择绝对路径的输出文件夹')
end
function M.basename(name)
    local s = tostring(name):gsub('[%z\1-\31<>:"/\\|?*]', '_'):gsub('[ %.]+$', '')
    if s == '' then s = '未命名时间线' end
    local head = (s:match('^[^.]+') or s):upper()
    if head == 'CON' or head == 'PRN' or head == 'AUX' or head == 'NUL'
       or head:match('^COM[1-9]$') or head:match('^LPT[1-9]$') then s = '_' .. s end
    return s
end
function M.fps(value)
    local s = tostring(value or '')
    local a,b = s:match('(%d+)%s*/%s*(%d+)')
    local f = a and tonumber(a)/tonumber(b) or tonumber(s:match('%d+%.?%d*'))
    assert(f and f > 0 and f < 1000, '无法读取时间线帧率：' .. s)
    local rates = {{23.976,24000/1001},{29.97,30000/1001},{47.952,48000/1001},
                   {59.94,60000/1001},{95.904,96000/1001},{119.88,120000/1001}}
    for _,r in ipairs(rates) do if math.abs(f-r[1]) < 0.0005 then return r[2] end end
    return f
end
function M.timestamp(frame, fps)
    local ms = math.floor(frame * 1000 / fps + 0.5)
    assert(ms >= 0, '字幕时间不能为负数')
    local h = math.floor(ms/3600000)
    local m = math.floor(ms/60000)%60
    local s = math.floor(ms/1000)%60
    return string.format('%02d:%02d:%02d,%03d', h,m,s,ms%1000)
end
function M.is_blank(text)
    -- Detect placeholders only; never trim or rewrite a non-empty subtitle.
    local visible=text:gsub('%s','')
    for _,space in ipairs({'\194\160','\227\128\128','\226\128\139','\239\187\191'}) do
        visible=visible:gsub(space,'')
    end
    return visible==''
end
function M.srt(timeline, track, keepBlank)
    assert(track <= timeline:GetTrackCount('subtitle'), '该时间线没有指定字幕轨')
    local fps = M.fps(timeline:GetSetting('timelineFrameRate'))
    local origin = assert(tonumber(timeline:GetStartFrame()), '无法读取时间线起点')
    local cues, skipped, kept = {}, 0, 0
    for _, item in ipairs(timeline:GetItemListInTrack('subtitle', track) or {}) do
        local text = item:GetName()
        assert(type(text) == 'string', '无法读取字幕文字')
        local blank = M.is_blank(text)
        if blank and not keepBlank then
            skipped = skipped + 1
        else
        local start = assert(tonumber(item:GetStart()), '无法读取字幕起点') - origin
        local finish = assert(tonumber(item:GetEnd()), '无法读取字幕终点') - origin
        assert(start >= 0 and finish > start, '存在无效字幕起止时间')
        if blank then
            -- SRT readers often discard truly empty cue bodies. U+200B is an
            -- explicitly documented invisible placeholder, never a visible label.
            text = "\226\128\139"
            kept = kept + 1
        end
        -- Preserve non-empty text, punctuation and explicit line breaks.
        text = text:gsub('\r\n','\n'):gsub('\r','\n')
        assert(not text:match('\n[ \t]*\n'), '字幕含空白行，无法无损表示为标准 SRT')
        assert(text:sub(1,1) ~= '\n' and text:sub(-1) ~= '\n', '字幕首尾含空行，请先检查该字幕')
        cues[#cues+1] = {start=start, finish=finish, text=text, order=#cues+1}
        end
    end
    table.sort(cues, function(a,b)
        if a.start == b.start then return a.order < b.order end
        return a.start < b.start
    end)
    local out = {}
    for i,cue in ipairs(cues) do
        local a,b = M.timestamp(cue.start,fps), M.timestamp(cue.finish,fps)
        assert(a ~= b, '字幕时长小于 SRT 毫秒精度')
        out[#out+1] = i .. '\r\n' .. a .. ' --> ' .. b .. '\r\n'
            .. cue.text:gsub('\n','\r\n') .. '\r\n\r\n'
    end
    return table.concat(out), #cues, skipped, kept
end
-- CREATE_NEW makes overwriting impossible, including case-insensitive collisions.
function M.write_new(path, data)
    local p = winpath(path)
    local h = win.CreateFileW(p, 0xC0000000, 0, nil, 1, 0x80, nil)
    if h == invalid then
        local code = tonumber(win.GetLastError())
        if code == 80 or code == 183 then return false, 'exists' end
        error('无法创建文件（Windows ' .. code .. '）：' .. path)
    end
    local written = ffi.new('unsigned long[1]')
    local ok = win.WriteFile(h, data, #data, written, nil) ~= 0 and tonumber(written[0]) == #data
    local closed = win.CloseHandle(h) ~= 0
    if not ok or not closed then win.DeleteFileW(p); error('文件写入失败：' .. path) end
    -- Read back bytes before reporting success.
    local rh = win.CreateFileW(p, 0x80000000, 1, nil, 3, 0x80, nil)
    if rh == invalid then error('文件已写入，但回读失败：' .. path) end
    local buffer = ffi.new('char[?]', #data + 1)
    local count = ffi.new('unsigned long[1]')
    local read = win.ReadFile(rh, buffer, #data + 1, count, nil) ~= 0
    win.CloseHandle(rh)
    assert(read and tonumber(count[0]) == #data and ffi.string(buffer,#data) == data,
           '文件回读校验失败：' .. path)
    return true
end
pcall(ffi.cdef, [[
int CreateDirectoryW(const wchar_t*, void*);
void* ShellExecuteW(void*, const wchar_t*, const wchar_t*, const wchar_t*, const wchar_t*, int);
]])
local shell = ffi.load('shell32')
local scriptdir = debug.getinfo(1,'S').source:sub(2):match('^(.*)[/\\]')
function M.json(value)
    if type(value)=='string' then
        return '"' .. value:gsub('[%z\1-\31\\"]', function(c)
            if c=='"' then return '\\"' end
            if c=='\\' then return '\\\\' end
            return string.format('\\u%04x', c:byte())
        end) .. '"'
    end
    if type(value)=='number' or type(value)=='boolean' then return tostring(value) end
    if type(value)=='table' then
        local out={}
        if #value>0 or next(value)==nil then
            for _,v in ipairs(value) do out[#out+1]=M.json(v) end
            return '[' .. table.concat(out,',') .. ']'
        end
        for k,v in pairs(value) do out[#out+1]=M.json(k)..':'..M.json(v) end
        return '{' .. table.concat(out,',') .. '}'
    end
    error('不支持的清单类型')
end
function M.media(timeline)
    local files,issues={},{}
    for _,kind in ipairs({'video','audio'}) do
        for track=1,timeline:GetTrackCount(kind) do
            for _,item in ipairs(timeline:GetItemListInTrack(kind,track) or {}) do
                local name=item:GetName() or '未命名片段'
                local ok,path,reason=pcall(function()
                    local media=item:GetMediaPoolItem()
                    if not media then return nil,'无源文件入口：可能为标题、生成器或复合内容' end
                    local props=media:GetClipProperty() or {}
                    local source=props['File Path']
                    if type(source)~='string' or source=='' then
                        return nil,'没有可复制的源路径：复合/多机位/嵌套内容需用原生媒体管理检查'
                    end
                    local ext=source:lower():match('%.([^.]+)$') or ''
                    local still={exr=true,dpx=true,cin=true,png=true,jpg=true,jpeg=true,tif=true,tiff=true,bmp=true}
                    if source:match('%[%d+%-%d+%]') or source:match('%%0?%d*d') or source:find('##',1,true)
                       or (still[ext] and (tonumber(props['Frames']) or 0)>1) then
                        return nil,'检测到图像序列，未按单帧复制；请用原生媒体管理导出整段序列'
                    end
                    return source
                end)
                if ok and path then
                    files[#files+1]={source=path,clip=name,track=kind..' '..track}
                else
                    issues[#issues+1]={clip=name,track=kind..' '..track,reason=ok and reason or tostring(path)}
                end
            end
        end
    end
    return {name=timeline:GetName(),files=files,issues=issues}
end

pcall(ffi.cdef, [[
unsigned long GetFileAttributesW(const wchar_t*);
int MoveFileW(const wchar_t*, const wchar_t*);
int GetFileSizeEx(void*, int64_t*);
]])
local bit=require('bit')
function M.exists(path)
    local attr=tonumber(win.GetFileAttributesW(winpath(path)))
    if attr~=4294967295 then return true,bit.band(attr,16)~=0 end
    local code=tonumber(win.GetLastError())
    assert(code==2 or code==3, '无法检查路径，Windows '..code..'：'..path)
    return false,false
end
function M.read_text(path)
    local h=win.CreateFileW(winpath(path),0x80000000,7,nil,3,0x80,nil)
    assert(h~=invalid,'无法读取文件：'..path)
    local size=ffi.new('int64_t[1]')
    local ok=win.GetFileSizeEx(h,size)~=0
    if not ok or tonumber(size[0])>16777216 then win.CloseHandle(h); error('报告文件读取失败或过大') end
    local n=tonumber(size[0]); local buf=ffi.new('char[?]',n+1); local count=ffi.new('unsigned long[1]')
    ok=win.ReadFile(h,buf,n,count,nil)~=0
    win.CloseHandle(h)
    assert(ok and tonumber(count[0])==n,'报告暂时不可读，请稍后重试')
    return ffi.string(buf,n):gsub('^\239\187\191','')
end

local progressCursors={}
function M.read_progress(job)
    local cursor=progressCursors[job] or 0
    for index=cursor+1,cursor+10000 do
        local path=job..'\\progress_'..string.format('%08d',index)..'.txt'
        if not M.exists(path) then break end
        cursor=index
    end
    progressCursors[job]=cursor
    if cursor>0 then return M.read_text(job..'\\progress_'..string.format('%08d',cursor)..'.txt') end
    return M.read_text(job..'\\进度.txt')
end

function M.validate(options)
    local count=0
    for _,key in ipairs({'drt','srt','media'}) do
        if options[key] then
            local path=options[key..'Dir']
            assert(type(path)=='string' and path~='','请为 '..key..' 选择输出目录')
            local exists,isdir=M.exists(path)
            assert(exists and isdir,'输出目录不存在：'..path)
            count=count+1
        end
    end
    assert(count>0,'请至少勾选一项导出内容')
end
local function join(folder,name) return folder:gsub('[\\/]+$','')..'\\'..name end
function M.job(root)
    for i=1,999 do
        local path=join(root,'_导出报告_'..os.date('%Y%m%d_%H%M%S')..'_'..i)
        if win.CreateDirectoryW(winpath(path),nil)~=0 then return path end
        local code=tonumber(win.GetLastError()); assert(code==183,'无法创建报告目录，Windows '..code)
    end
    error('无法创建报告目录')
end
function M.reserve(name,options)
    local base=M.basename(name)
    for i=1,10000 do
        local stem=base..(i==1 and '' or '__'..i)
        local paths={}
        local occupied=false
        for _,key in ipairs({'drt','srt','media'}) do
            if options[key] then
                paths[key]=join(options[key..'Dir'],stem..(key=='media' and '' or '.'..key))
                if M.exists(paths[key]) then occupied=true end
            end
        end
        if not occupied then
            if options.media then
                if win.CreateDirectoryW(winpath(paths.media),nil)~=0 then return stem,paths end
                local code=tonumber(win.GetLastError()); assert(code==183,'创建素材文件夹失败，Windows '..code)
            else return stem,paths end
        end
    end
    error('同名导出数量过多')
end
function M.drt(timeline,resolve,stage,destination)
    assert(resolve.EXPORT_DRT~=nil,'当前版本不提供 DRT 导出接口')
    assert(timeline:Export(stage,resolve.EXPORT_DRT)==true,'达芬奇 DRT 导出接口返回失败')
    local h=win.CreateFileW(winpath(stage),0x80000000,1,nil,3,0x80,nil)
    assert(h~=invalid,'DRT 接口返回成功，但没有找到文件')
    local size=ffi.new('int64_t[1]')
    local ok=win.GetFileSizeEx(h,size)~=0 and size[0]>0
    win.CloseHandle(h)
    assert(ok,'DRT 导出文件为空')
    assert(win.MoveFileW(winpath(stage),winpath(destination))~=0,
        'DRT 已生成，但无法移入目标目录；暂存文件：'..stage)
    return '已导出'
end

-- Match timeline MediaPoolItems by identity, never by their display names.
local function identity(object)
    if not object then return nil end
    local ok,id=pcall(function() return object:GetUniqueId() end)
    if ok and type(id)=='string' and id~='' then return 'unique:'..id end
    ok,id=pcall(function() return object:GetMediaId() end)
    if ok and type(id)=='string' and id~='' then return 'media:'..id end
end
function M.catalog(project)
    local locations, warnings = {}, {}
    local function walk(folder,parts)
        local path=table.concat(parts,' / ')
        for _,clip in ipairs(folder:GetClipList() or {}) do
            local id=identity(clip)
            if id then
                if locations[id] then locations[id].ambiguous=true
                else locations[id]={path=path,folder=folder} end
            end
        end
        for _,child in ipairs(folder:GetSubFolderList() or {}) do
            local nextparts={}; for _,p in ipairs(parts) do nextparts[#nextparts+1]=p end
            nextparts[#nextparts+1]=child:GetName()
            walk(child,nextparts)
        end
    end
    local ok,err=pcall(function()
        local folder=assert(project:GetMediaPool():GetRootFolder(),'无法读取媒体池根目录')
        walk(folder,{folder:GetName()})
    end)
    if not ok then warnings[#warnings+1]='部分文件夹读取失败：'..tostring(err) end
    local entries={}
    for index=1,project:GetTimelineCount() do
        local timeline=project:GetTimelineByIndex(index)
        local name=timeline:GetName()
        local got,media=pcall(function() return timeline:GetMediaPoolItem() end)
        local location=got and locations[identity(media)] or nil
        local known=location and not location.ambiguous
        local entry={timeline=timeline,index=index,name=name,timelineId=identity(timeline) or '',
            sourceFolder=known and location.path or '未识别（按编号区分）',
            sourceFolderObject=known and location.folder or nil,
            outputName=M.basename(name)}
        entries[#entries+1]=entry
    end
    return entries,warnings
end

function M.prepare(timeline,options,resolve,job,index,entry)
    local stem,paths=M.reserve(entry and entry.outputName or timeline:GetName(),options)
    local plan={name=timeline:GetName(),outputName=stem,sourceFolder=entry and entry.sourceFolder or '',
        timelineIndex=entry and entry.index or index,timelineId=entry and entry.timelineId or '',folder=paths.media or '',
        files={},issues={},exports={}}
    if options.drt then
        local ok,message=pcall(M.drt,timeline,resolve,join(job,'timeline_'..index..'.drt'),paths.drt)
        plan.exports.drt={status=ok and 'ok' or 'failed',path=paths.drt,message=tostring(message)}
    end
    if options.srt then
        local mode=options.keepBlank and '保留空字幕' or '去除空字幕'
        local ok,data,count,skipped,kept=pcall(M.srt,timeline,options.track,options.keepBlank)
        if not ok then
            plan.exports.srt={status='failed',path=paths.srt,message=tostring(data),mode=mode}
        elseif count==0 then
            plan.exports.srt={status='skipped',path='',message='没有有效字幕，未生成 SRT；跳过 '..skipped..' 条空白占位',skipped=skipped,kept=kept,count=0,mode=mode}
        else
            local wrote,result=pcall(M.write_new,paths.srt,data)
            plan.exports.srt={status=(wrote and result) and 'ok' or 'failed',path=paths.srt,
                message=(wrote and result) and ('已导出 '..count..' 条；保留 '..kept..' 条空白占位；去除 '..skipped..' 条空白占位')
                    or (wrote and '同名文件已存在，未覆盖' or tostring(result)),count=count,skipped=skipped,kept=kept,mode=mode}
        end
    end
    if options.media then
        local ok,media=pcall(M.media,timeline)
        if ok then plan.files=media.files; plan.issues=media.issues
        else plan.issues={{clip=timeline:GetName(),track='',reason='素材清单读取失败：'..tostring(media)}} end
    end
    return plan
end
function M.start_worker(plans,options,job)
    assert(scriptdir,'无法定位复制组件，请重新安装完整工具包')
    local helper=join(scriptdir,'BatchMediaCopy.ps1')
    assert(M.exists(helper),'缺少 BatchMediaCopy.ps1，请完整安装新版')
    local manifest=join(job,'任务.json')
    local data={schema=3,output=options.media and options.mediaDir or '',copyMedia=options.media,timelines=plans}
    assert(M.write_new(manifest,M.json(data)))
    assert(M.write_new(join(job,'进度.txt'),'时间线和字幕处理完毕，正在启动素材复制及结果汇总…'))
    local args='-NoProfile -ExecutionPolicy Bypass -File "'..helper..'" -Manifest "'..manifest..'"'
    local exe=(os.getenv('WINDIR') or 'C:\\Windows')..'\\System32\\WindowsPowerShell\\v1.0\\powershell.exe'
    local result=shell.ShellExecuteW(nil,wide('open'),wide(exe),wide(args),nil,0)
    assert(tonumber(ffi.cast('intptr_t',result))>32,'无法启动复制组件；时间线与字幕结果已保存在任务清单')
end

function M.render_presets(project)
    local names,seen={},{}
    for key,value in pairs(project:GetRenderPresetList() or {}) do
        local name=type(value)=='string' and value or
            (type(value)=='table' and (value.Name or value.name or value.PresetName)) or
            (type(key)=='string' and key or nil)
        if type(name)=='string' and name~='' and name~='__flags' and not seen[name] then names[#names+1]=name; seen[name]=true end
    end
    table.sort(names); return names
end
function M.queue_render(project,entries,preset,target,onResult)
    assert(not project:IsRenderingInProgress(),'正在渲染，请等待渲染结束后再添加任务')
    assert(#entries>0,'请至少勾选一条时间线')
    local found=false
    for _,name in ipairs(M.render_presets(project)) do if name==preset then found=true end end
    assert(found,'请选择现有渲染预设；预设已变更时请刷新预设')
    if target and target~='' then
        local exists,isdir=M.exists(target); assert(exists and isdir,'渲染输出目录不存在：'..target)
    end
    local original=project:GetCurrentTimeline()
    local results={}
    local ok,err=pcall(function()
        for _,entry in ipairs(entries) do
            local result={name=entry.name,sourceFolder=entry.sourceFolder,timelineId=entry.timelineId,
                timelineIndex=entry.index,preset=preset,status='failed'}
            local added,message=pcall(function()
                assert(project:SetCurrentTimeline(entry.timeline)==true,'无法切换到该时间线')
                assert(project:LoadRenderPreset(preset)==true,'无法加载渲染预设')
                local settings={CustomName=entry.name,SelectAllFrames=true}
                if target and target~='' then settings.TargetDir=target end
                assert(project:SetRenderSettings(settings)==true,'无法设置渲染文件名/范围')
                local id=project:AddRenderJob()
                assert(type(id)=='string' and id~='','添加渲染任务失败，请检查预设和输出目录')
                result.jobId=id
                local verified,list=pcall(function() return project:GetRenderJobList() end)
                assert(verified and type(list)=='table','任务已添加，但无法读取队列确认；任务 ID：'..id)
                for _,job in pairs(list) do
                    if type(job)=='table' and (job.JobId==id or job.JobID==id or job.jobId==id) then return id end
                end
                error('任务已添加，但队列中未能确认；任务 ID：'..id)
            end)
            result.status=added and 'ok' or (result.jobId and 'unverified' or 'failed')
            result.message=added and ('已加入渲染列表：'..preset) or tostring(message)
            results[#results+1]=result
            if onResult then onResult(entry,result) end
        end
    end)
    local restored,restoreError=true,nil
    if original then
        local call,value=pcall(function() return project:SetCurrentTimeline(original) end)
        restored=call and value==true; if not restored then restoreError='无法恢复原来的当前时间线' end
    end
    if not ok then error(tostring(err)..(restoreError and '；'..restoreError or '')) end
    return results,restoreError
end


function M.render_validate(project,entries,configs)
    assert(#entries>0,'请至少勾选一条时间线')
    assert(#configs>0,'请至少勾选一组渲染配置')
    assert(not project:IsRenderingInProgress(),'正在渲染，请等待渲染结束')
    local available={}; for _,name in ipairs(M.render_presets(project)) do available[name]=true end
    -- Validate every selected configuration before adding any jobs.
    local seen={}
    for _,config in ipairs(configs) do
        assert(available[config.preset],'渲染预设不存在：'..tostring(config.preset))
        local target=config.target or ''
        if target~='' then
            local exists,isdir=M.exists(target); assert(exists and isdir,'渲染目录不存在：'..target)
        end
        local key=config.preset..'\0'..target:gsub('/','\\'):gsub('\\+$',''):lower()
        assert(not seen[key],'重复的渲染配置：'..config.preset..' / '..target)
        seen[key]=true
    end
end
function M.queue_configs(project,entries,configs,onResult)
    M.render_validate(project,entries,configs)
    local results,warnings={},{}
    for _,config in ipairs(configs) do
        local batch,warning=M.queue_render(project,entries,config.preset,config.target or '',function(entry,result)
            result.target=config.target or ''
            if onResult then onResult(entry,result) end
        end)
        for _,result in ipairs(batch) do results[#results+1]=result end
        if warning then warnings[#warnings+1]=warning end
    end
    return results,warnings
end


local function replace_literal(text,find,replacement)
    if find=='' then return text end
    local out,offset={},1
    while true do
        local a,b=text:find(find,offset,true)
        if not a then out[#out+1]=text:sub(offset); break end
        out[#out+1]=text:sub(offset,a-1); out[#out+1]=replacement; offset=b+1
    end
    return table.concat(out)
end

local function natural_compare(a,b)
    a=a:lower(); b=b:lower()
    local i,j=1,1
    while i<=#a and j<=#b do
        local ad=a:sub(i):match('^%d+'); local bd=b:sub(j):match('^%d+')
        local ac=ad or a:sub(i):match('^%D+'); local bc=bd or b:sub(j):match('^%D+')
        if ad and bd then
            local an=ad:gsub('^0+',''); local bn=bd:gsub('^0+','')
            if an=='' then an='0' end; if bn=='' then bn='0' end
            if #an~=#bn then return #an<#bn and -1 or 1 end
            if an~=bn then return an<bn and -1 or 1 end
        elseif ad or bd then return ad and -1 or 1
        elseif ac~=bc then return ac<bc and -1 or 1 end
        i=i+#ac; j=j+#bc
    end
    if i<=#a then return 1 end; if j<=#b then return -1 end
    return 0
end
function M.sort_rename_entries(entries,mode)
    local decorated={}
    for position,entry in ipairs(entries) do
        decorated[#decorated+1]={entry=entry,position=position,name=entry.timeline:GetName()}
    end
    if mode==0 or mode==1 then
        table.sort(decorated,function(a,b)
            local cmp=natural_compare(a.name,b.name)
            if cmp==0 then return a.position<b.position end
            return mode==1 and cmp>0 or mode==0 and cmp<0
        end)
    end
    local sorted={}; for _,value in ipairs(decorated) do sorted[#sorted+1]=value.entry end
    return sorted
end


function M.manual_entries(plan)
    local entries={}
    for _,entry in ipairs(plan) do entries[#entries+1]={timeline=entry.timeline,timelineId=entry.timelineId,
        index=entry.index,sourceFolder=entry.sourceFolder} end
    return entries
end
function M.manual_insert(entries,entry,after)
    for _,value in ipairs(entries) do assert(value.timelineId~=entry.timelineId,'这条时间线已在改名列表中') end
    assert(after>=0 and after<=#entries,'插入位置无效')
    table.insert(entries,after+1,entry)
    return after+1
end
function M.manual_move(entries,position,offset)
    local target=position+offset
    assert(position>=1 and position<=#entries,'请选择改名列表中的一行')
    if target<1 or target>#entries then return position end
    local entry=table.remove(entries,position); table.insert(entries,target,entry)
    return target
end


function M.sort_main_entries(entries,mode)
    local sorted={}; for _,entry in ipairs(entries) do sorted[#sorted+1]=entry end
    table.sort(sorted,function(a,b)
        if mode==0 or mode==1 then
            local cmp=natural_compare(a.timeline:GetName(),b.timeline:GetName())
            if cmp~=0 then return mode==0 and cmp<0 or mode==1 and cmp>0 end
        end
        if mode==3 then return a.index>b.index end
        return a.index<b.index
    end)
    return sorted
end

function M.rename_plan(entries,options)
    entries=M.sort_rename_entries(entries,options.sort)
    assert(#entries>0,'请选择时间线')
    if options.mode==0 then assert(#entries==1,'直接改名只能选择一条时间线') end
    local plan={}
    for i,entry in ipairs(entries) do
        local old=entry.timeline:GetName()
        local new
        if options.mode==0 then new=options.name or ''
        elseif options.mode==1 then new=(options.prefix or '')..old..(options.suffix or '')
        elseif options.mode==2 then
            assert(options.find and options.find~='','请输入查找文字')
            new=replace_literal(old,options.find,options.replacement or '')
        else
            local start=assert(tonumber(options.start),'请输入有效起始编号')
            local digits=assert(tonumber(options.digits),'请输入有效位数')
            assert(start>=0 and start==math.floor(start) and start<=1000000000,'起始编号须为非负整数')
            assert(digits>=0 and digits<=10 and digits==math.floor(digits),'位数须为 0 至 10 的整数')
            local number=string.format('%0'..math.max(digits,1)..'d',start+i-1)
            new=(options.prefix or '')..number..(options.suffix or '')
        end
        assert(type(new)=='string' and new:find('%S') and not new:find('[%z\1-\31]'),'新名称不能为空或包含换行')
        plan[#plan+1]={timeline=entry.timeline,timelineId=entry.timelineId,index=entry.index,
            sourceFolder=entry.sourceFolder,oldName=old,newName=new}
    end
    return plan
end
function M.rename_validate(project,plan)
    assert(#plan>0,'请先预览新名称')
    local existing,live={},{}
    for i=1,project:GetTimelineCount() do
        local timeline=project:GetTimelineByIndex(i)
        local id=identity(timeline)
        if id then live[id]=true end
        existing[timeline:GetName()]=true
    end
    local targets={}
    for _,entry in ipairs(plan) do
        assert(entry.timelineId and live[entry.timelineId],'时间线已变更，请重新预览')
        assert(entry.timeline:GetName()==entry.oldName,'时间线名称已变更，请重新预览')
        if entry.newName~=entry.oldName then
            assert(not existing[entry.newName],'新名称已存在：'..entry.newName)
            assert(not targets[entry.newName],'新名称重复：'..entry.newName)
            targets[entry.newName]=true
        end
    end
end
function M.rename_apply(project,plan)
    M.rename_validate(project,plan)
    local results={}
    for _,entry in ipairs(plan) do
        local ok,message=pcall(function()
            if entry.newName==entry.oldName then return '未改变' end
            assert(entry.timeline:SetName(entry.newName)==true,'达芬奇拒绝改名')
            assert(entry.timeline:GetName()==entry.newName,'名称回读不一致')
            return '已改名'
        end)
        results[#results+1]={entry=entry,ok=ok,message=tostring(message)}
    end
    return results
end


function M.track_indices(text)
    text=tostring(text or ''):gsub('，',','):gsub('%s','')
    assert(text~='' and not text:match('^,') and not text:match(',$') and not text:find(',,',1,true),'请输入有效轨道编号')
    local indices,seen={},{}
    for part in text:gmatch('[^,]+') do
        local first,last=part:match('^(%d+)%-(%d+)$')
        if not first then first=part:match('^(%d+)$'); last=first end
        first=tonumber(first); last=tonumber(last)
        assert(first and first>=1 and last>=first and last<=1000,'轨道编号格式无效：'..part)
        for i=first,last do if not seen[i] then indices[#indices+1]=i; seen[i]=true end end
    end
    table.sort(indices); return indices
end
local trackPrefix={video='V',audio='A',subtitle='S'}
function M.track_state(timeline,kind,indices)
    local count=assert(tonumber(timeline:GetTrackCount(kind)),'无法读取轨道数量')
    local states={}
    for _,index in ipairs(indices) do
        local label=trackPrefix[kind]..index
        if index>count then states[#states+1]=label..' 不存在'
        else
            local enabled=timeline:GetIsTrackEnabled(kind,index)
            assert(type(enabled)=='boolean','无法读取轨道开关：'..label)
            states[#states+1]=label..(enabled and ' 开启' or ' 关闭')
        end
    end
    return table.concat(states,'；')
end

local function track_error(message) return tostring(message):gsub('^.-:%d+:%s*','') end
function M.track_apply(project,entries,kind,indices,enabled)
    assert(#entries>0,'请先勾选时间线')
    assert(trackPrefix[kind] and #indices>0 and type(enabled)=='boolean','轨道参数无效')
    assert(not project:IsRenderingInProgress(),'正在渲染，请在渲染结束后修改轨道')
    local live={}
    for i=1,project:GetTimelineCount() do local id=identity(project:GetTimelineByIndex(i)); if id then live[id]=true end end
    for _,entry in ipairs(entries) do assert(entry.timelineId and live[entry.timelineId],'时间线已变更，请刷新列表') end
    local originalTimeline=project:GetCurrentTimeline()
    local results,totals={},{changed=0,unchanged=0,missing=0,failed=0}
    local completed,fatal=pcall(function()
        for _,entry in ipairs(entries) do
            local result={entry=entry,details={}}
            local switched,switchError=pcall(function()
                project:SetCurrentTimeline(entry.timeline)
                assert(identity(project:GetCurrentTimeline())==entry.timelineId,'无法切换到对应时间线')
            end)
            for _,index in ipairs(indices) do
                local label=trackPrefix[kind]..index
                local ok,status,message=pcall(function()
                    assert(switched,track_error(switchError))
                    local count=assert(tonumber(entry.timeline:GetTrackCount(kind)),'无法读取轨道数量')
                    if index>count then return 'missing','不存在，已跳过' end
                    local original=entry.timeline:GetIsTrackEnabled(kind,index)
                    assert(type(original)=='boolean','无法读取原状态')
                    if original==enabled then return 'unchanged',enabled and '已是开启' or '已是关闭' end
                    local accepted=entry.timeline:SetTrackEnable(kind,index,enabled)
                    local actual=entry.timeline:GetIsTrackEnabled(kind,index)
                    assert(actual==enabled,accepted==false and '轨道开关接口返回失败，状态未改变' or '修改后的轨道状态未确认')
                    return 'changed',enabled and '已开启' or '已关闭'
                end)
                if not ok then message=track_error(status); status='failed' end
                totals[status]=totals[status]+1
                result.details[#result.details+1]=label..'：'..message
            end
            result.message=table.concat(result.details,'；'); results[#results+1]=result
        end
    end)
    local restoreWarning=nil
    if originalTimeline then
        local restored=pcall(function()
            project:SetCurrentTimeline(originalTimeline)
            assert(identity(project:GetCurrentTimeline())==identity(originalTimeline))
        end)
        if not restored then restoreWarning='未能恢复原来的当前时间线' end
    end
    if not completed then error(track_error(fatal)..(restoreWarning and ('；'..restoreWarning) or '')) end
    return results,totals,restoreWarning
end


function M.track_add(project,entries,kind,count,audioType,placement,anchor)
    placement=placement or 0
    assert(placement==0 or placement==1 or placement==2,'插入位置无效')
    assert(placement==0 or (type(anchor)=='number' and anchor>=1 and anchor==math.floor(anchor)),'参考轨道编号无效')
    assert(#entries>0,'请先勾选时间线')
    assert(trackPrefix[kind] and type(count)=='number' and count>=1 and count<=99 and count==math.floor(count),'新增轨道数量无效')
    assert(kind~='audio' or audioType=='mono' or audioType=='stereo' or audioType=='5.1','音频格式无效')
    assert(not project:IsRenderingInProgress(),'正在渲染，请在渲染结束后添加轨道')
    local live={}
    for i=1,project:GetTimelineCount() do local id=identity(project:GetTimelineByIndex(i)); if id then live[id]=true end end
    for _,entry in ipairs(entries) do assert(entry.timelineId and live[entry.timelineId],'时间线已变更，请刷新列表') end
    local originalTimeline=project:GetCurrentTimeline()
    local results,totals={},{added=0,failed=0,skipped=0}
    local completed,fatal=pcall(function()
        for _,entry in ipairs(entries) do
            local result={entry=entry,details={}}
            local switched,switchError=pcall(function()
                project:SetCurrentTimeline(entry.timeline)
                assert(identity(project:GetCurrentTimeline())==entry.timelineId,'无法切换到对应时间线')
            end)
            local initialCount=entry.timeline:GetTrackCount(kind)
            if placement~=0 and type(initialCount)=='number' and anchor>initialCount then
                totals.skipped=totals.skipped+count
                result.details[#result.details+1]=trackPrefix[kind]..anchor..' 不存在，已跳过'
            else
            for number=1,count do
                local ok,index=pcall(function()
                    assert(switched,track_error(switchError))
                    local before=assert(tonumber(entry.timeline:GetTrackCount(kind)),'无法读取轨道数量')
                    -- Video/subtitle indices grow upward; audio indices grow downward.
                    local afterAnchor=(kind=='audio' and placement==2) or (kind~='audio' and placement==1)
                    local target=placement==0 and before+1 or anchor+(afterAnchor and 1 or 0)+number-1
                    local accepted
                    if target<=before then
                        local options={index=target}
                        if kind=='audio' then options.audioType=audioType end
                        accepted=entry.timeline:AddTrack(kind,options)
                    elseif kind=='audio' then accepted=entry.timeline:AddTrack(kind,audioType)
                    else accepted=entry.timeline:AddTrack(kind) end
                    local after=entry.timeline:GetTrackCount(kind)
                    assert(after==before+1,accepted==false and '添加轨道接口返回失败' or '新增轨道数量未确认')
                    return target
                end)
                if not ok then
                    totals.failed=totals.failed+(count-number+1)
                    result.details[#result.details+1]=track_error(index)..'（剩余 '..(count-number+1)..' 条未确认，已停止）'
                    break
                end
                totals.added=totals.added+1
                result.details[#result.details+1]=trackPrefix[kind]..index..'：已添加'
            end
            end
            result.message=table.concat(result.details,'；'); results[#results+1]=result
        end
    end)
    local restoreWarning=nil
    if originalTimeline then
        local restored=pcall(function()
            project:SetCurrentTimeline(originalTimeline)
            assert(identity(project:GetCurrentTimeline())==identity(originalTimeline))
        end)
        if not restored then restoreWarning='未能恢复原来的当前时间线' end
    end
    if not completed then error(track_error(fatal)..(restoreWarning and ('；'..restoreWarning) or '')) end
    return results,totals,restoreWarning
end


function M.directory_context(configs,step,total)
    local names={}; for _,config in ipairs(configs) do names[#names+1]=config.preset end
    local context
    if #names==1 then context='为【'..names[1]..'】选择渲染目录'
    else context='为以下 '..#names..' 个预设选择同一渲染目录：\n'..table.concat(names,'、') end
    if step and total then context=context..'（'..step..' / '..total..'）' end
    return context
end

function M.render_directory_initial(target,last)
    for _,candidate in ipairs({target or '',last or ''}) do
        if candidate~='' then
            local ok,exists,isdir=pcall(M.exists,candidate)
            if ok and exists and isdir then return candidate end
        end
    end
    local parent=last or ''
    for i=1,50 do
        local nextParent=parent:gsub('[\\/]+$',''):match('^(.*)[\\/][^\\/]+$')
        if not nextParent or nextParent==parent then break end
        if nextParent:match('^%a:$') then nextParent=nextParent..string.char(92) end
        parent=nextParent
        local ok,exists,isdir=pcall(M.exists,parent)
        if ok and exists and isdir then return parent end
    end
end
function M.load_render_directory(file)
    local ok,path=pcall(function() return M.read_text(file):gsub('[\r\n]+$','') end)
    if ok then return M.render_directory_initial(nil,path) end
end
function M.save_render_directory(file,path)
    local h=win.CreateFileW(winpath(file),0x40000000,7,nil,2,0x80,nil)
    assert(h~=invalid,'无法保存上次选择的目录')
    local written=ffi.new('unsigned long[1]')
    local ok=win.WriteFile(h,path,#path,written,nil)~=0 and tonumber(written[0])==#path
    local closed=win.CloseHandle(h)~=0
    assert(ok and closed,'目录记忆写入失败')
end

M.themes={
 {id='black',name='曜石黑',bg='#15171b',surface='#1e2127',alt='#242830',text='#eff2f7',muted='#9ba5b5',border='#363e4b',button='#292f39',hover='#354051',accent='#829ffb',onaccent='#111b36',selection='#384b75'},
 {id='white',name='简洁白',bg='#f2f4f7',surface='#ffffff',alt='#f7f8fb',text='#243047',muted='#627087',border='#d2d9e4',button='#ffffff',hover='#e6ecf7',accent='#355fbd',onaccent='#ffffff',selection='#dce7fd'},
 {id='graphite',name='石墨灰',bg='#292b2f',surface='#34373c',alt='#3a3d43',text='#f1f2f4',muted='#b1b8c2',border='#535a65',button='#3e434b',hover='#4a5360',accent='#bcc9dc',onaccent='#202b3b',selection='#505f76'},
 {id='blue',name='午夜蓝',bg='#142033',surface='#1b2b43',alt='#20324c',text='#eaf2ff',muted='#a0b5d2',border='#354e70',button='#263d5c',hover='#324f76',accent='#82baff',onaccent='#102542',selection='#34547f'},
 {id='pink',name='浅樱粉',bg='#fff2f5',surface='#fffafb',alt='#fcebf0',text='#543642',muted='#856372',border='#e6c7d2',button='#fff9fb',hover='#f9e0e9',accent='#fc6c85',onaccent='#ffffff',selection='#f3d5e1'},
 {id='green',name='浅薄荷',bg='#eff8f2',surface='#fbfefc',alt='#eaf5ee',text='#284e3b',muted='#5b7b69',border='#c1dccc',button='#fafffc',hover='#dcefe3',accent='#306e50',onaccent='#ffffff',selection='#cfe8da'},
 {id='resolve',name='达芬奇经典',bg='#25262b',surface='#202125',alt='#292a30',text='#dddddf',muted='#a6a7ac',border='#464850',button='#2d2f35',hover='#3b3e46',accent='#647083',onaccent='#ffffff',selection='#3c4350'}
}
local themeIconData={
 ['light-tick']='3c73766720786d6c6e733d22687474703a2f2f7777772e77332e6f72672f323030302f737667222077696474683d22313422206865696768743d223134222076696577426f783d22302030203134203134223e3c7061746820643d224d3320372e3235204c352e373520392e3735204c31312034222066696c6c3d226e6f6e6522207374726f6b653d222366666666666622207374726f6b652d77696474683d22312e3822207374726f6b652d6c696e656361703d22726f756e6422207374726f6b652d6c696e656a6f696e3d22726f756e64222f3e3c2f7376673e',
 ['light-dash']='3c73766720786d6c6e733d22687474703a2f2f7777772e77332e6f72672f323030302f737667222077696474683d22313422206865696768743d223134222076696577426f783d22302030203134203134223e3c7061746820643d224d332e352037204c31302e352037222066696c6c3d226e6f6e6522207374726f6b653d222366666666666622207374726f6b652d77696474683d22312e3822207374726f6b652d6c696e656361703d22726f756e6422207374726f6b652d6c696e656a6f696e3d22726f756e64222f3e3c2f7376673e',
 ['dark-tick']='3c73766720786d6c6e733d22687474703a2f2f7777772e77332e6f72672f323030302f737667222077696474683d22313422206865696768743d223134222076696577426f783d22302030203134203134223e3c7061746820643d224d3320372e3235204c352e373520392e3735204c31312034222066696c6c3d226e6f6e6522207374726f6b653d222331313162333622207374726f6b652d77696474683d22312e3822207374726f6b652d6c696e656361703d22726f756e6422207374726f6b652d6c696e656a6f696e3d22726f756e64222f3e3c2f7376673e',
 ['dark-dash']='3c73766720786d6c6e733d22687474703a2f2f7777772e77332e6f72672f323030302f737667222077696474683d22313422206865696768743d223134222076696577426f783d22302030203134203134223e3c7061746820643d224d332e352037204c31302e352037222066696c6c3d226e6f6e6522207374726f6b653d222331313162333622207374726f6b652d77696474683d22312e3822207374726f6b652d6c696e656361703d22726f756e6422207374726f6b652d6c696e656a6f696e3d22726f756e64222f3e3c2f7376673e',
}
local themeIconPaths
function M.theme_icons(directory)
    if not M.exists(directory) then assert(win.CreateDirectoryW(winpath(directory),nil)~=0,'无法创建界面资源目录') end
    local paths={}
    for name,hex in pairs(themeIconData) do
        local file=join(directory,'BatchTimelineExport.ui-'..name..'.svg')
        local bytes=hex:gsub('..',function(pair) return string.char(tonumber(pair,16)) end)
        local ok,existing=pcall(M.read_text,file)
        if not ok or existing~=bytes then M.save_render_directory(file,bytes) end
        paths[name]=file:gsub('\\','/')
    end
    return paths
end
function M.theme_style(p)
 local css=[[
 QWidget { background: $bg; color: $text; font-family: "Microsoft YaHei UI", "Microsoft YaHei"; font-size: 13px; }
 QLabel, QCheckBox { background: transparent; }
 QCheckBox { spacing: 6px; }
 QCheckBox::indicator, QTreeView::indicator, QTreeWidget::indicator { width:14px; height:14px; border:1px solid $muted; border-radius:3px; background:$surface; image:none; }
 QCheckBox::indicator:hover, QTreeView::indicator:hover, QTreeWidget::indicator:hover { border-color:$accent; background:$hover; }
 QCheckBox::indicator:checked, QTreeView::indicator:checked, QTreeWidget::indicator:checked { background:$accent; border-color:$accent; image:url("$tick"); }
 QCheckBox::indicator:indeterminate, QTreeView::indicator:indeterminate, QTreeWidget::indicator:indeterminate { background:$accent; border-color:$accent; image:url("$dash"); }
 QCheckBox::indicator:disabled, QTreeView::indicator:disabled, QTreeWidget::indicator:disabled { border-color:$border; background:$alt; }

 QPushButton { background: $button; border: 1px solid $border; border-radius: 6px; padding: 4px 12px; min-height: 18px; }
 QPushButton:hover { background: $hover; border-color: $accent; }
 QPushButton:pressed { background: $selection; }
 QPushButton:focus { border-color: $accent; }
 QPushButton:disabled { color: $muted; background: $bg; }
 QLineEdit, QComboBox, QSpinBox { background: $surface; border: 1px solid $border; border-radius: 4px; padding: 3px 6px; min-height: 20px; selection-background-color: $accent; selection-color: $onaccent; }
 QLineEdit:focus, QComboBox:focus, QSpinBox:focus { border-color: $accent; }
 QLineEdit:disabled, QComboBox:disabled, QSpinBox:disabled { color: $muted; background: $alt; }
 QComboBox QAbstractItemView { background: $surface; color: $text; selection-background-color: $selection; selection-color: $text; }
 QTreeWidget, QTreeView { background: $surface; alternate-background-color: $alt; border: 1px solid $border; border-radius: 5px; selection-background-color: $selection; selection-color: $text; outline: 0; }
 QTreeWidget::item, QTreeView::item { min-height: 24px; padding: 1px 0; }
 QTreeWidget::item:selected, QTreeView::item:selected { background: $selection; color: $text; }
 QHeaderView::section { background: $button; color: $text; border: 0; border-right: 1px solid $border; border-bottom: 1px solid $border; padding: 6px; }
 QTextEdit { background: $surface; color: $muted; border: 1px solid $border; border-radius: 5px; padding: 4px; }
 QScrollBar:vertical { background: $bg; width: 12px; margin: 0; }
 QScrollBar:horizontal { background: $bg; height: 12px; margin: 0; }
 QScrollBar::handle { background: $border; border-radius: 5px; min-height: 24px; min-width: 24px; }
 QScrollBar::handle:hover { background: $muted; }
 QScrollBar::add-line, QScrollBar::sub-line { width: 0; height: 0; }
 QScrollBar::add-page, QScrollBar::sub-page { background: transparent; }
 QToolTip { background: $surface; color: $text; border: 1px solid $border; padding: 5px; }
 ]]
 local icons=themeIconPaths or {}
 local ink=p.onaccent=='#ffffff' and 'light' or 'dark'
 return (css:gsub('%$(%w+)',function(key)
     if key=='tick' or key=='dash' then return icons[ink..'-'..key] or '' end
     return assert(p[key],key)
 end))
end
function M.load_theme(file)
 local ok,id=pcall(function() return M.read_text(file):gsub('[\r\n]+$','') end)
 if ok then for i,p in ipairs(M.themes) do if p.id==id then return i-1 end end end
 return 0
end

local function sameFolder(a,b)
    if not a or not b then return false end
    local first,second=identity(a),identity(b)
    return first and second and first==second or a==b
end
function M.media_folders(project)
    local result={}
    local function walk(folder,path)
        result[#result+1]={folder=folder,path=path,folderId=identity(folder)}
        local children={}
        for _,child in ipairs(folder:GetSubFolderList() or {}) do children[#children+1]=child end
        table.sort(children,function(a,b) return a:GetName()<b:GetName() end)
        for _,child in ipairs(children) do walk(child,path..' / '..child:GetName()) end
    end
    local root=assert(project:GetMediaPool():GetRootFolder(),'无法读取媒体池文件夹')
    walk(root,root:GetName())
    return result
end
function M.copy_target(project,folder)
    assert(folder,'请选择目标文件夹，未识别源文件夹时请手动选择')
    for _,entry in ipairs(M.media_folders(project)) do if sameFolder(entry.folder,folder) then return entry end end
    error('目标文件夹已变更，请重新打开时间线管理')
end
function M.copy_plan(source,options)
    assert(source and source.timeline and source.timelineId~='','请选择一条源时间线')
    local count=tonumber(options.count)
    assert(count and count==math.floor(count) and count>=1 and count<=999,'复制数量应为 1 至 999')
    local target=assert(options.target,'请选择目标文件夹')
    assert(target.folder and target.path,'请选择有效的目标文件夹')
    local entries={}
    for i=1,count do entries[i]=source end
    local plan=M.rename_plan(entries,{mode=3,sort=3,start=options.start,digits=options.digits,
        prefix=options.prefix,suffix=options.suffix})
    for _,entry in ipairs(plan) do entry.targetFolder=target.folder;entry.targetPath=target.path end
    return plan
end
function M.copy_validate(project,plan)
    assert(#plan>0,'请选择源时间线并设置复制数量')
    assert(not project:IsRenderingInProgress(),'正在渲染，请等待渲染结束')
    M.rename_validate(project,plan)
    local target=M.copy_target(project,plan[1].targetFolder)
    local source=plan[1].timelineId
    local names={}
    for i=1,project:GetTimelineCount() do names[project:GetTimelineByIndex(i):GetName()]=true end
    for _,entry in ipairs(plan) do
        assert(entry.timelineId==source,'只能选择一条源时间线')
        assert(sameFolder(entry.targetFolder,target.folder),'副本目标文件夹不一致，请重新预览')
        assert(entry.targetPath==target.path,'目标文件夹名称已变更，请重新预览')
        assert(not names[entry.newName],'名称已存在：'..entry.newName)
        names[entry.newName]=true
    end
end
local function folderContains(folder,mediaId)
    for _,item in ipairs(folder:GetClipList() or {}) do if identity(item)==mediaId then return true end end
    return false
end
function M.copy_one(project,entry)
    M.copy_validate(project,{entry})
    local pool=project:GetMediaPool()
    local target=M.copy_target(project,entry.targetFolder)
    local before={}
    for i=1,project:GetTimelineCount() do before[identity(project:GetTimelineByIndex(i)) or tostring(i)]=true end
    assert(project:SetCurrentTimeline(entry.timeline)==true,'无法切换到源时间线')
    assert(pool:SetCurrentFolder(target.folder)==true,'无法选择目标文件夹')
    assert(sameFolder(pool:GetCurrentFolder(),target.folder),'目标文件夹切换未生效，未执行复制')
    local copy=assert(entry.timeline:DuplicateTimeline(entry.newName),'达芬奇未能复制时间线')
    local id=identity(copy)
    assert(id and not before[id],'未能确认新副本，已停止后续复制')
    if copy:GetName()~=entry.newName then
        assert(copy:SetName(entry.newName)==true,'副本已创建，但命名失败：'..tostring(copy:GetName()))
    end
    assert(copy:GetName()==entry.newName,'副本已创建，但名称回读不一致')
    local found=false
    for i=1,project:GetTimelineCount() do if identity(project:GetTimelineByIndex(i))==id then found=true; break end end
    assert(found,'副本已返回，但未能在项目中确认，已停止后续复制')
    local media=assert(copy:GetMediaPoolItem(),'副本已创建，但无法读取其媒体池条目')
    local mediaId=assert(identity(media),'副本已创建，但无法确认其媒体池标识')
    local sourceMedia=assert(entry.timeline:GetMediaPoolItem(),'无法确认源时间线的媒体池标识')
    assert(identity(sourceMedia) and mediaId~=identity(sourceMedia),'副本标识与原时间线不区分，已停止放置')
    if not folderContains(target.folder,mediaId) then
        assert(pool:MoveClips({media},target.folder)==true,'副本已创建，但放入目标文件夹失败：'..entry.targetPath)
    end
    assert(folderContains(target.folder,mediaId),'副本已创建，但未能在目标文件夹确认：'..entry.targetPath)
    assert(entry.timeline:GetName()==entry.oldName,'源时间线名称发生变化，请检查项目')
    return copy
end

pcall(ffi.cdef, [[
void* __stdcall FindWindowW(const wchar_t*,const wchar_t*);
void* __stdcall LoadImageW(void*,const wchar_t*,unsigned int,int,int,unsigned int);
intptr_t __stdcall SendMessageW(void*,unsigned int,uintptr_t,intptr_t);
int __stdcall DestroyIcon(void*);
int __stdcall IsWindow(void*);
]])
local toolboxIcons,toolboxWindows={},{}
function M.set_toolbox_icon(title,file)
    local ok,result=pcall(function()
        local api=ffi.load('user32')
        local hwnd=api.FindWindowW(nil,wide(title))
        if hwnd==nil then return false end
        local icons=toolboxIcons[file]
        if not icons then
            local small=api.LoadImageW(nil,wide(file),1,16,16,0x10)
            local large=api.LoadImageW(nil,wide(file),1,32,32,0x10)
            if small==nil or large==nil then
                if small~=nil then api.DestroyIcon(small) end
                if large~=nil then api.DestroyIcon(large) end
                return false
            end
            icons={small=small,large=large};toolboxIcons[file]=icons
        end
        local key=tostring(hwnd)
        local previous=toolboxWindows[key]
        local oldSmall=api.SendMessageW(hwnd,0x80,0,ffi.cast('intptr_t',icons.small))
        local oldLarge=api.SendMessageW(hwnd,0x80,1,ffi.cast('intptr_t',icons.large))
        if not previous then toolboxWindows[key]={hwnd=hwnd,small=oldSmall,large=oldLarge} end
        return api.SendMessageW(hwnd,0x7f,0,0)==ffi.cast('intptr_t',icons.small)
            and api.SendMessageW(hwnd,0x7f,1,0)==ffi.cast('intptr_t',icons.large)
    end)
    return ok and result==true
end
function M.restore_toolbox_icons()
    pcall(function()
        local api=ffi.load('user32')
        for _,previous in pairs(toolboxWindows) do
            if api.IsWindow(previous.hwnd)~=0 then
                api.SendMessageW(previous.hwnd,0x80,0,previous.small)
                api.SendMessageW(previous.hwnd,0x80,1,previous.large)
            end
        end
        for _,icons in pairs(toolboxIcons) do api.DestroyIcon(icons.small);api.DestroyIcon(icons.large) end
    end)
    toolboxIcons={};toolboxWindows={}
end

pcall(ffi.cdef, [[
typedef struct {unsigned long low;unsigned long high;} BTE_SYNC_FILETIME;
typedef struct {unsigned long attributes;BTE_SYNC_FILETIME created;BTE_SYNC_FILETIME accessed;BTE_SYNC_FILETIME written;unsigned long sizeHigh;unsigned long sizeLow;unsigned long reserved0;unsigned long reserved1;wchar_t name[260];wchar_t alternate[14];} BTE_SYNC_FINDDATA;
void* FindFirstFileW(const wchar_t*,BTE_SYNC_FINDDATA*);
int FindNextFileW(void*,BTE_SYNC_FINDDATA*);
int FindClose(void*);
int WideCharToMultiByte(unsigned int,unsigned long,const wchar_t*,int,char*,int,const char*,int*);
void GetSystemTimeAsFileTime(BTE_SYNC_FILETIME*);
]])
local syncBit=require('bit')
local syncExtensions={}
for ext in ('mp4 mov mxf avi mkv webm m4v mts m2ts ts braw r3d ari cine crm mpg mpeg wmv flv wav mp3 aif aiff flac aac m4a ogg wma png jpg jpeg tif tiff bmp tga exr dpx dng psd gif webp srt vtt'):gmatch('%S+') do syncExtensions[ext]=true end
function M.sync_path(path)
    path=tostring(path or ''):gsub('/','\\'):gsub('^\\\\%?\\UNC\\','\\\\'):gsub('^\\\\%?\\','')
    path=path:gsub('\\+$','');if path:match('^%a:$') then path=path..'\\' end
    assert(path:match('^%a:\\') or path:match('^\\\\[^\\]+\\[^\\]+'),'请选择绝对路径的源文件夹')
    return path
end
function M.sync_key(path) return M.sync_path(path):lower() end
local function syncUtf8(value)
    local n=win.WideCharToMultiByte(65001,0,value,-1,nil,0,nil,nil)
    assert(n>0,'无法读取文件名')
    local buf=ffi.new('char[?]',n);assert(win.WideCharToMultiByte(65001,0,value,-1,buf,n,nil,nil)>0)
    return ffi.string(buf,n-1)
end
function M.sync_scan(source)
    source=M.sync_path(source)
    local exists,isdir=M.exists(source);assert(exists and isdir,'源文件夹不存在或暂不可访问')
    local handles={}
    local function closeAll() for key,h in pairs(handles) do win.FindClose(h);handles[key]=nil end end
    local co=coroutine.create(function()
        local function walk(path,relative)
            coroutine.yield({kind='folder',path=path,relative=relative})
            local data=ffi.new('BTE_SYNC_FINDDATA[1]')
            local h=win.FindFirstFileW(winpath(join(path,'*')),data)
            if h==invalid then
                local code=tonumber(win.GetLastError())
                if code~=2 and code~=18 then
                    if relative=='' then error('源文件夹无法读取，错误 '..code) end
                    coroutine.yield({kind='error',path=path,relative=relative,message='无法读取文件夹，错误 '..code})
                end
                return
            end
            handles[tostring(h)]=h
            repeat
                local name=syncUtf8(data[0].name)
                if name~='.' and name~='..' then
                    local item=data[0];local full=join(path,name);local rel=relative=='' and name or join(relative,name)
                    if syncBit.band(tonumber(item.attributes),0x10)~=0 then
                        if syncBit.band(tonumber(item.attributes),0x400)==0 then walk(full,rel)
                        else coroutine.yield({kind='skip',path=full,relative=rel,message='跳过链接文件夹'}) end
                    elseif syncExtensions[(name:match('%.([^%.]+)$') or ''):lower()] then
                        local now=ffi.new('BTE_SYNC_FILETIME[1]');win.GetSystemTimeAsFileTime(now)
                        local age=((tonumber(now[0].high)-tonumber(item.written.high))*4294967296+tonumber(now[0].low)-tonumber(item.written.low))/10000000
                        local fingerprint=table.concat({tonumber(item.sizeHigh),tonumber(item.sizeLow),tonumber(item.written.high),tonumber(item.written.low)},':')
                        coroutine.yield({kind='file',path=full,relative=rel,parent=relative,fingerprint=fingerprint,age=age})
                    else coroutine.yield({kind='skip',path=full,relative=rel,message='不支持的文件类型'}) end
                end
                local more=win.FindNextFileW(h,data)
                if more==0 then
                    local code=tonumber(win.GetLastError())
                    if code~=18 then
                        if relative=='' then error('源文件夹读取中断，错误 '..code) end
                        coroutine.yield({kind='error',path=path,relative=relative,message='读取中断，错误 '..code})
                    end
                    break
                end
            until false
            win.FindClose(h);handles[tostring(h)]=nil
        end
        walk(source,'')
    end)
    return co,closeAll
end
local function syncHex(value) return (tostring(value):gsub('.',function(c) return string.format('%02x',c:byte()) end)) end
local function syncUnhex(value)
    assert(#value%2==0 and not value:find('[^%da-f]'),'同步记录格式无效')
    return (value:gsub('..',function(pair) return string.char(tonumber(pair,16)) end))
end
function M.sync_save(file,binding,records)
    local lines={'XIAOLU_SYNC_1\t'..syncHex(binding)}
    for path,record in pairs(records) do
        lines[#lines+1]=table.concat({syncHex(path),syncHex(record.fingerprint or ''),syncHex(record.clipId or '')},'\t')
    end
    M.save_render_directory(file,table.concat(lines,'\n'))
end
function M.sync_load(file,binding)
    local ok,result=pcall(function()
        local data=M.read_text(file);local header,body=data:match('^([^\n]+)\n?(.*)$')
        assert(header=='XIAOLU_SYNC_1\t'..syncHex(binding),'同步绑定不匹配')
        local result={}
        for line in body:gmatch('[^\n]+') do
            local path,fingerprint,id=line:match('^([^\t]*)\t([^\t]*)\t([^\t]*)$')
            assert(path and fingerprint and id,'同步记录不完整')
            result[syncUnhex(path)]={fingerprint=syncUnhex(fingerprint),clipId=syncUnhex(id)}
        end
        return result
    end)
    return ok and result or {}
end
function M.sync_storage(binding)
    local directory=join(join(assert(os.getenv('USERPROFILE')),'Documents'),'DaVinciBatchUi')
    if not M.exists(directory) then assert(win.CreateDirectoryW(winpath(directory),nil)~=0,'无法创建同步配置目录') end
    local hash=0;for i=1,#binding do hash=(hash*131+binding:byte(i))%2147483647 end
    return join(directory,'folder-sync-'..string.format('%08x',hash)..'.txt')
end
function M.sync_lock(file)
    local h=win.CreateFileW(winpath(file..'.lock'),0xc0000000,0,nil,4,0x80,nil)
    assert(h~=invalid,'该同步任务已在其他工具窗口运行，或同步记录目录不可写')
    return h
end
function M.sync_unlock(handle) if handle then win.CloseHandle(handle) end end
function M.sync_child(pool,parent,name)
    local found
    for _,child in ipairs(parent:GetSubFolderList() or {}) do
        if child:GetName()==name then assert(not found,'媒体池存在同名文件夹：'..name);found=child end
    end
    if found then return found,false end
    local created=assert(pool:AddSubFolder(parent,name),'无法创建媒体池文件夹：'..name)
    assert(created:GetName()==name,'新建文件夹名称不一致')
    local verified=false
    for _,child in ipairs(parent:GetSubFolderList() or {}) do if sameFolder(created,child) then verified=true;break end end
    assert(verified,'未能确认新建文件夹：'..name)
    return created,true
end
function M.sync_ready(node,observed)
    local key=M.sync_key(node.path);local old=observed[key];local now=os.time()
    if not old or old.fingerprint~=node.fingerprint then old={fingerprint=node.fingerprint,since=now};observed[key]=old end
    if (node.age or 0)<3 and now-old.since<3 then return false end
    local h=win.CreateFileW(winpath(node.path),0x80000000,5,nil,3,0x80,nil)
    if h==invalid then return false end
    win.CloseHandle(h);return true
end
local function syncClipPath(clip)
    local ok,path=pcall(function() return clip:GetClipProperty('File Path') end)
    if not ok or type(path)~='string' or path=='' then return nil end
    local valid,key=pcall(M.sync_key,path);return valid and key or nil
end
function M.sync_file(pool,folder,node,records,observed,failed,retry,indexes)
    local key=M.sync_key(node.path);local record=records[key]
    local folderKey=identity(folder) or tostring(folder)
    local index=indexes and indexes[folderKey]
    if not index then
        index={byId={},byPath={},paths={}}
        for _,clip in ipairs(folder:GetClipList() or {}) do
            local id=identity(clip);local path=syncClipPath(clip)
            if id then index.byId[id]=clip;index.paths[id]=path end
            if path then index.byPath[path]=clip end
        end
        if indexes then indexes[folderKey]=index end
    end
    local existing=record and index.byId[record.clipId]
    local actual=record and index.paths[record.clipId]
    if actual and actual~=key and not actual:find('%[') then existing=nil end
    existing=existing or index.byPath[key]
    if existing then
        local id=identity(existing) or ''
        if record and record.fingerprint~=node.fingerprint then return 'updated','文件已修改' end
        records[key]={fingerprint=node.fingerprint,clipId=id};failed[key]=nil
        return 'existing','已同步'
    end
    if not retry and failed[key]==node.fingerprint then return 'failed','导入失败，点击立即同步重试' end
    if not M.sync_ready(node,observed) then return 'waiting','等待文件写入完成' end
    local original=assert(pool:GetCurrentFolder(),'无法读取媒体池当前位置')
    local ok,message=pcall(function()
        assert(pool:SetCurrentFolder(folder)==true and sameFolder(pool:GetCurrentFolder(),folder),'无法切换到同步文件夹')
        local clips=pool:ImportMedia({node.path});assert(type(clips)=='table' and next(clips),'格式不支持或导入失败')
        local present={};for _,clip in ipairs(folder:GetClipList() or {}) do local id=identity(clip);if id then present[id]=true end end
        local verified
        for _,clip in pairs(clips) do
            local id=identity(clip);local path=syncClipPath(clip)
            if id and present[id] and (not path or path==key or path:find('%[')) then verified=id;break end
        end
        assert(verified,'未能在目标文件夹确认素材，未移动现有素材')
        records[key]={fingerprint=node.fingerprint,clipId=verified};failed[key]=nil
        for _,clip in pairs(clips) do if identity(clip)==verified then index.byId[verified]=clip;index.byPath[key]=clip;index.paths[verified]=key;break end end
    end)
    local restoreOk,restored=pcall(function() return pool:SetCurrentFolder(original)==true and sameFolder(pool:GetCurrentFolder(),original) end)
    assert(restoreOk and restored,'无法恢复媒体池位置，自动同步已暂停')
    if not ok then failed[key]=node.fingerprint;return 'failed',tostring(message):gsub('^.-:%d+: ','') end
    return 'imported','已导入'
end

if rawget(_G,'BATCH_SRT_TEST') then return M end

local resolve=rawget(_G,'resolve') or (bmd and bmd.scriptapp('Resolve'))
assert(resolve,'请在达芬奇 工作区 > 脚本 菜单运行')
local project=resolve:GetProjectManager():GetCurrentProject()
assert(project,'请先打开项目')
local fusion=resolve:Fusion()
local ui=fusion and fusion.UIManager
assert(ui,'此界面需要 DaVinci Resolve Studio')
local dispatcher=bmd.UIDispatcher(ui)
local window=dispatcher:AddWindow({ID='BatchDelivery',WindowTitle='小鹿的妙妙工具箱 v5.7',Geometry={60,40,1280,700},MinimumSize={1200,620}},ui:VGroup{
    ui:HGroup{Weight=0,ui:Label{ID='Project',Text='当前项目：'..project:GetName(),Weight=1},
        ui:Label{Text='主题',Weight=0},ui:ComboBox{ID='Theme',MinimumSize={115,28},MaximumSize={140,32},Weight=0}},
    ui:HGroup{Weight=0,
        ui:Button{ID='OpenTracks',Text='轨道管理',MinimumSize={200,40},Weight=1},
        ui:Button{ID='OpenRename',Text='时间线管理',MinimumSize={240,40},Weight=1},
        ui:Button{ID='OpenSync',Text='文件夹同步',MinimumSize={200,40},Weight=1},
        ui:Button{ID='OpenRenderConfigs',Text='批量渲染',MinimumSize={240,40},Weight=1}},
    ui:HGroup{Weight=0,ui:Button{ID='All',Text='勾选当前列表'},ui:Button{ID='None',Text='取消当前列表'},
        ui:Button{ID='Invert',Text='反选当前列表'},ui:Button{ID='ClearAll',Text='清空全部勾选'},
        ui:Button{ID='CheckHighlighted',Text='勾选高亮行'},ui:Button{ID='UncheckHighlighted',Text='取消高亮行'}},
    ui:HGroup{Weight=0,ui:Label{Text='文件夹：',Weight=0},ui:ComboBox{ID='Folder'},
        ui:LineEdit{ID='Search',PlaceholderText='按时间线名称查找'},
        ui:ComboBox{ID='MainSort',Hidden=true,Weight=0},ui:Button{ID='ResetFilter',Text='清除筛选',Weight=0},ui:Button{ID='Refresh',Text='刷新时间线',Weight=0}},
    ui:HGroup{Weight=0,ui:Label{ID='SelectionSummary',Text='已勾选 0 条',MinimumSize={0,24},MaximumSize={16777215,24},Weight=1}},
    ui:HGroup{Weight=0,Spacing=0,
        ui:CheckBox{ID='HeaderAll',Text='全选',Checked=false,MinimumSize={60,28},MaximumSize={60,28},Weight=0},
        ui:Button{ID='SortIndex',Text='编号',Flat=true,MinimumSize={55,28},MaximumSize={55,28},Weight=0},
        ui:Button{ID='SortTimeline',Text='时间线 ↑',Flat=true,MinimumSize={100,28},MaximumSize={100,28},Weight=0},
        ui:Label{Text='所在文件夹',MinimumSize={280,28},MaximumSize={280,28},Weight=0},
        ui:Label{Text='字幕轨数',MinimumSize={80,28},MaximumSize={80,28},Weight=0},
        ui:Label{Text='导出文件名',MinimumSize={200,28},MaximumSize={200,28},Weight=0},
        ui:Label{Text='导出结果',Weight=1}},
    ui:Tree{ID='List',HeaderHidden=true,RootIsDecorated=false,AlternatingRowColors=true,SortingEnabled=false,ColumnCount=7,SelectionMode='ExtendedSelection',SelectionBehavior='SelectRows',
        AutoScroll=true,AutoScrollMargin=36,VerticalScrollMode='ScrollPerPixel',
        Events={ItemChanged=true,ItemSelectionChanged=true,ItemPressed=true,ItemEntered=true,ItemClicked=true}},
    ui:HGroup{Weight=0,ui:CheckBox{ID='DoDrt',Text='时间线 DRT',Checked=true,Weight=0},
        ui:LineEdit{ID='DrtDir'},ui:Button{ID='BrowseDrt',Text='选择目录',Weight=0}},
    ui:HGroup{Weight=0,ui:CheckBox{ID='DoSrt',Text='字幕 SRT',Checked=true,Weight=0},
        ui:LineEdit{ID='SrtDir'},ui:Button{ID='BrowseSrt',Text='选择目录',Weight=0}},
    ui:HGroup{Weight=0,ui:CheckBox{ID='DoMedia',Text='素材文件',Checked=true,Weight=0},
        ui:LineEdit{ID='MediaDir'},ui:Button{ID='BrowseMedia',Text='选择目录',Weight=0}},
    ui:HGroup{Weight=0,ui:Label{Text='字幕轨：',Weight=0},ui:ComboBox{ID='Track'},
        ui:Label{Text='空字幕处理：',Weight=0},ui:ComboBox{ID='BlankMode'}},
    ui:TextEdit{ID='Status',Text='',ReadOnly=true,MinimumSize={0,48},MaximumSize={16777215,48},Weight=0},
    ui:HGroup{Weight=0,ui:Button{ID='Export',Text='一键导出勾选内容'},ui:Button{ID='Progress',Text='查看复制进度 / 结果'},ui:Button{ID='Close',Text='关闭',Weight=0}}
})
local w=window:GetItems()
for _,name in ipairs({'时间线升序','时间线降序','编号升序','编号降序'}) do w.MainSort:AddItem(name) end
w.MainSort.CurrentIndex=0

local configWindow=dispatcher:AddWindow({ID='RenderConfigWindow',WindowTitle='小鹿的妙妙工具箱 · 渲染预设 / 目录列表',
    Geometry={180,80,1040,620},MinimumSize={800,420}},ui:VGroup{
    ui:HGroup{Weight=0,ui:Button{ID='RefreshPresets',Text='刷新预设'},
        ui:Button{ID='BrowseRender',Text='选择目录',MinimumSize={240,40}},ui:Button{ID='CopyConfig',Text='复制配置'},
        ui:Button{ID='RemoveConfig',Text='删除配置'}},
    ui:Label{ID='DirectoryContext',Text='',Hidden=true,WordWrap=true,Weight=0,Font=ui:Font{PixelSize=18,Bold=true}},
    ui:Tree{ID='RenderConfigs',ColumnCount=3,HeaderHidden=false,RootIsDecorated=false,
        AlternatingRowColors=true,SelectionMode='ExtendedSelection',SelectionBehavior='SelectRows',Weight=1,
        Events={ItemChanged=true}},
    ui:Button{ID='RenderNextStep',Hidden=true,Text=''},
    ui:TextEdit{ID='ConfigStatus',Text='',ReadOnly=true,MinimumSize={0,48},MaximumSize={16777215,48},Weight=0},
    ui:HGroup{Weight=0,ui:Label{ID='ConfigSelection',Text='',Weight=1},
        ui:Button{ID='QueueFromConfigs',Text='添加任务',MinimumSize={360,42}},
        ui:Button{ID='DoneConfigs',Text='关闭',Weight=0}}
})
local c=configWindow:GetItems()
for _,id in ipairs({'RenderConfigs','RefreshPresets','BrowseRender','CopyConfig','RemoveConfig'}) do w[id]=c[id] end


local renameWindow=dispatcher:AddWindow({ID='RenameWindow',WindowTitle='小鹿的妙妙工具箱 · 时间线管理',
    Geometry={180,80,1040,620},MinimumSize={800,420}},ui:VGroup{
    ui:HGroup{Weight=0,ui:Label{Text='操作',Weight=0},ui:ComboBox{ID='ManageMode'}},
    ui:VGroup{ID='RenameControls',Weight=0,
    ui:HGroup{Weight=0,ui:Label{Text='范围',Weight=0},ui:ComboBox{ID='RenameScope'},
        ui:Label{Text='方式',Weight=0},ui:ComboBox{ID='RenameMode'},
        ui:Label{Text='排序',Weight=0},ui:ComboBox{ID='RenameSort'}},
    ui:HGroup{Weight=0,ui:Label{Text='新名称',Weight=0},ui:LineEdit{ID='RenameName'}},
    ui:HGroup{Weight=0,ui:Label{Text='前缀',Weight=0},ui:LineEdit{ID='RenamePrefix'},
        ui:Label{Text='后缀',Weight=0},ui:LineEdit{ID='RenameSuffix'}},
    ui:HGroup{Weight=0,ui:Label{Text='查找',Weight=0},ui:LineEdit{ID='RenameFind'},
        ui:Label{Text='替换为',Weight=0},ui:LineEdit{ID='RenameReplacement'}},
    ui:HGroup{Weight=0,ui:Label{Text='起始编号',Weight=0},ui:SpinBox{ID='RenameStart',Minimum=0,Maximum=1000000000,Value=1},
        ui:Label{Text='编号位数',Weight=0},ui:SpinBox{ID='RenameDigits',Minimum=0,Maximum=10,Value=0}},
    ui:HGroup{Weight=0,ui:ComboBox{ID='RenameInsertTimeline'},
        ui:Button{ID='RenameInsert',Text='插入到选中行后'},ui:Button{ID='RenameUp',Text='上移'},
        ui:Button{ID='RenameDown',Text='下移'},ui:Button{ID='RenameRemove',Text='移出改名列表'}},
    },
    ui:VGroup{ID='CopyControls',Hidden=true,Weight=0,
        ui:HGroup{Weight=0,ui:Label{Text='源时间线',Weight=0},ui:ComboBox{ID='CopySource'}},
        ui:HGroup{Weight=0,ui:Label{Text='目标文件夹',Weight=0},ui:ComboBox{ID='CopyTarget'}},
        ui:HGroup{Weight=0,ui:Label{Text='复制数量',Weight=0},ui:SpinBox{ID='CopyCount',Minimum=1,Maximum=999,Value=1},
            ui:Label{Text='起始编号',Weight=0},ui:SpinBox{ID='CopyStart',Minimum=0,Maximum=1000000000,Value=1},
            ui:Label{Text='编号位数',Weight=0},ui:SpinBox{ID='CopyDigits',Minimum=0,Maximum=10,Value=0}},
        ui:HGroup{Weight=0,ui:Label{Text='前缀',Weight=0},ui:LineEdit{ID='CopyPrefix'},
            ui:Label{Text='后缀',Weight=0},ui:LineEdit{ID='CopySuffix'}}
    },
    ui:Button{ID='CopyNext',Hidden=true,Text=''},
    ui:Tree{ID='RenameList',ColumnCount=5,HeaderHidden=false,RootIsDecorated=false,AlternatingRowColors=true,Weight=1},
    ui:TextEdit{ID='RenameStatus',Text='',ReadOnly=true,MinimumSize={0,48},MaximumSize={16777215,48},Weight=0},
    ui:HGroup{Weight=0,ui:Button{ID='RenameApply',Text='应用改名',Enabled=false},ui:Button{ID='RenameClose',Text='关闭'}}
})

local trackWindow=dispatcher:AddWindow({ID='TrackWindow',WindowTitle='小鹿的妙妙工具箱 · 轨道管理',Geometry={180,80,1040,620},MinimumSize={800,420}},ui:VGroup{
    ui:HGroup{Weight=0,ui:Label{Text='轨道类型',Weight=0},ui:ComboBox{ID='TrackType'},
        ui:Label{Text='轨道编号',Weight=0},ui:LineEdit{ID='TrackNumbers',Text='1'},
        ui:Button{ID='TrackRefresh',Text='刷新状态',Weight=0}},
    ui:HGroup{Weight=0,ui:Label{Text='新增数量',Weight=0},ui:SpinBox{ID='TrackAddCount',Minimum=1,Maximum=99,Value=1},
        ui:Label{Text='音频格式',Weight=0},ui:ComboBox{ID='TrackAudioType'},
        ui:Button{ID='TrackAdd',Text='添加轨道',MinimumSize={180,40},Weight=0}},
    ui:HGroup{Weight=0,ui:Label{Text='添加位置',Weight=0},ui:ComboBox{ID='TrackPlacement'},
        ui:Label{Text='参考轨道编号',Weight=0},ui:SpinBox{ID='TrackAnchor',Minimum=1,Maximum=1000,Value=1,Enabled=false}},
    ui:Tree{ID='TrackList',ColumnCount=5,HeaderHidden=false,RootIsDecorated=false,AlternatingRowColors=true,Weight=1},
    ui:TextEdit{ID='TrackStatus',Text='',ReadOnly=true,MinimumSize={0,48},MaximumSize={16777215,48},Weight=0},
    ui:HGroup{Weight=0,ui:Button{ID='TrackEnable',Text='批量开启',MinimumSize={180,40}},
        ui:Button{ID='TrackDisable',Text='批量关闭',MinimumSize={180,40}},ui:Button{ID='TrackClose',Text='关闭',Weight=0}}
})
local syncWindow=dispatcher:AddWindow({ID='SyncWindow',WindowTitle='小鹿的妙妙工具箱 · 文件夹同步',Geometry={180,80,1040,620},MinimumSize={800,440}},ui:VGroup{
    ui:HGroup{Weight=0,ui:Label{Text='源文件夹',Weight=0},ui:LineEdit{ID='SyncSource'},ui:Button{ID='SyncBrowse',Text='选择文件夹',Weight=0}},
    ui:HGroup{Weight=0,ui:Label{Text='媒体池父文件夹',Weight=0},ui:ComboBox{ID='SyncTarget'},ui:Button{ID='SyncRefresh',Text='刷新文件夹',Weight=0}},
    ui:Label{ID='SyncDestination',Text='',WordWrap=true,MinimumSize={0,22},MaximumSize={16777215,48},Weight=0},
    ui:HGroup{Weight=0,ui:Label{Text='检查间隔',Weight=0},ui:SpinBox{ID='SyncInterval',Minimum=2,Maximum=300,Value=5,Suffix=' 秒',Weight=0},
        ui:Button{ID='SyncStart',Text='开始自动同步',MinimumSize={180,36}},ui:Button{ID='SyncNow',Text='立即同步',MinimumSize={180,36}},ui:Button{ID='SyncStop',Text='停止',Enabled=false,Weight=0}},
    ui:Tree{ID='SyncList',ColumnCount=4,HeaderHidden=false,RootIsDecorated=false,AlternatingRowColors=true,Weight=1},
    ui:Button{ID='SyncNext',Hidden=true,Text=''},
    ui:TextEdit{ID='SyncStatus',Text='未启动',ReadOnly=true,MinimumSize={0,64},MaximumSize={16777215,64},Weight=0},
    ui:HGroup{Weight=0,ui:Label{Text='',Weight=1},ui:Button{ID='SyncClose',Text='关闭',MinimumSize={100,36},Weight=0}}
})
local function setToolboxIcon(view)
    if scriptdir then return M.set_toolbox_icon(view.WindowTitle,join(scriptdir,'toolbox-icon.ico')) end
    return false
end
local t=trackWindow:GetItems()
for _,name in ipairs({'视频轨道','音频轨道','字幕轨道'}) do t.TrackType:AddItem(name) end
t.TrackType.CurrentIndex=0
for _,name in ipairs({'单声道','立体声','5.1'}) do t.TrackAudioType:AddItem(name) end
t.TrackAudioType.CurrentIndex=1; t.TrackAudioType.Enabled=false
for _,name in ipairs({'末尾','指定轨道上面','指定轨道下面'}) do t.TrackPlacement:AddItem(name) end
t.TrackPlacement.CurrentIndex=0
local trackOpen,trackEntries,trackPreviewItems=false,{},{}

local r=renameWindow:GetItems()
r.ManageMode:AddItem('批量改名');r.ManageMode:AddItem('批量复制');r.ManageMode.CurrentIndex=0
local themeFile=scriptdir and join(scriptdir,'BatchTimelineExport.theme.txt') or nil
local function applyTheme(index,persist)
    local p=M.themes[(tonumber(index) or 0)+1] or M.themes[1]
    if not themeIconPaths and scriptdir then
        local profile=os.getenv('USERPROFILE')
        local iconDirectory=profile and join(join(profile,'Documents'),'DaVinciBatchUi') or scriptdir
        local ok,paths=pcall(M.theme_icons,iconDirectory)
        if ok then themeIconPaths=paths end
    end
    local css=M.theme_style(p)
    for _,view in ipairs({window,configWindow,renameWindow,trackWindow,syncWindow}) do view.StyleSheet=css end
    local primary='QPushButton {background:'..p.accent..';color:'..p.onaccent..';border:1px solid '..p.accent..';border-radius:6px;padding:5px 14px;font-weight:600;} QPushButton:hover {background:'..p.selection..';color:'..p.text..';} QPushButton:disabled {background:'..p.button..';color:'..p.muted..';border-color:'..p.border..';}'
    for _,control in ipairs({w.Export,w.OpenRenderConfigs,c.QueueFromConfigs,r.RenameApply,t.TrackAdd,syncWindow:GetItems().SyncStart}) do control.StyleSheet=primary end
    w.OpenTracks.MinimumSize={200,40}; w.OpenRename.MinimumSize={240,40}
    w.Project.StyleSheet='QLabel {font-size:15px;font-weight:600;background:transparent;color:'..p.text..';}'
    for _,spec in ipairs({{w.SortIndex,55},{w.SortTimeline,100}}) do spec[1].StyleSheet='QPushButton {padding:0;min-height:0;min-width:'..spec[2]..'px;max-width:'..spec[2]..'px;border:0;border-radius:3px;background:transparent;color:'..p.text..';} QPushButton:hover {background:'..p.hover..';}' end
    w.HeaderAll.StyleSheet='QCheckBox {min-width:60px;max-width:60px;background:transparent;color:'..p.text..';}'
    for _,control in ipairs({w.DoDrt,w.DoSrt,w.DoMedia}) do control.MinimumSize={100,28};control.MaximumSize={100,28} end
    for _,control in ipairs({w.Export,w.Progress,w.Close,r.RenameApply,r.RenameClose,c.DoneConfigs,t.TrackClose}) do control.MinimumSize={90,36} end
    if persist and themeFile then
        local ok=pcall(M.save_render_directory,themeFile,p.id)
        if not ok then w.Status.Text='主题已切换，保存失败。' end
    end
end
for _,p in ipairs(M.themes) do w.Theme:AddItem(p.name) end
w.Theme.CurrentIndex=themeFile and M.load_theme(themeFile) or 0
applyTheme(w.Theme.CurrentIndex,false)
function window.On.Theme.CurrentIndexChanged(ev) applyTheme(w.Theme.CurrentIndex,true) end

r.RenameScope:AddItem('高亮行'); r.RenameScope:AddItem('已勾选时间线')
for _,name in ipairs({'直接改名','前缀 / 后缀','查找替换','连续编号'}) do r.RenameMode:AddItem(name) end
r.RenameMode.CurrentIndex=3; r.RenameScope.CurrentIndex=1
for _,name in ipairs({'原名称升序（数字顺序）','原名称降序（数字顺序）','当前列表顺序','手动顺序'}) do r.RenameSort:AddItem(name) end
r.RenameSort.CurrentIndex=0
local renamePlan,renameProjectId={},nil
local manualEntries,insertCandidates,manualFocus=nil,{},nil
local updateRenamePreview,renameOpen,renameUpdating=nil,false,false

w.BlankMode:AddItem('保留空字幕占位')
w.BlankMode:AddItem('去除空字幕占位')
w.BlankMode.CurrentIndex=1 -- Preserve the previous version's default behavior.
local rows,lastJob,busy,activeRows={},nil,false,{}
local checkDrag=nil
pcall(ffi.cdef, 'short GetAsyncKeyState(int);')
local user32=ffi.load('user32')
local function leftDown() return tonumber(user32.GetAsyncKeyState(1))<0 end
local folders,updating,presetNames,renderBusy={},false,{},false
local renderConfigs,configUpdating,lastPresetProject={},false,nil

local function exportRunning()
    if busy and lastJob then
        local ok,done=pcall(function()
            return M.exists(join(lastJob,'finished.txt')) or M.exists(join(lastJob,'完成标记.txt'))
        end)
        if ok and done then
            busy=false; w.Export.Enabled=not renderBusy
            for _,row in ipairs(activeRows) do
                row.item.Text[6]=row.item.Text[6]:gsub('素材：等待复制','素材：处理结束，详见报告')
            end
            activeRows={}
        end
    end
    return busy
end

local function selected(row) return row.item.CheckState[0]=='Checked' end
local function summary()
    if updating then return end
    local count,visible,hidden,highlighted,visibleChecked=0,0,0,0,0
    for _,row in ipairs(rows) do
        if row.visible then visible=visible+1 end
        if selected(row) then
            count=count+1
            if row.visible then visibleChecked=visibleChecked+1 end
            if not row.visible then hidden=hidden+1 end
        end
        if row.visible and row.item.Selected then highlighted=highlighted+1 end
    end
    w.SelectionSummary.Text='显示 '..visible..' / '..#rows..' 条；已勾选 '..count..' 条（隐藏 '..hidden..' 条）'
    updating=true; w.HeaderAll.Checked=visible>0 and visibleChecked==visible; updating=false
    w.Export.Text='一键导出勾选内容（'..count..' 条）'
    local configs=0
    for _,config in ipairs(renderConfigs) do if config.item.CheckState[0]=='Checked' then configs=configs+1 end end
    w.OpenRenderConfigs.Text='批量渲染（'..count..' 条）'
    c.QueueFromConfigs.Text='添加任务（'..count*configs..' 个）'
    if renameOpen and updateRenamePreview then updateRenamePreview() end
    c.ConfigSelection.Text='已选 '..configs..' 组 / '..count..' 条时间线'
end
local function filter()
    if updating then return end
    updating=true
    local folder=folders[w.Folder.CurrentIndex+1]
    local query=(w.Search.Text or ''):gsub('^%s+',''):gsub('%s+$',''):lower()
    for _,row in ipairs(rows) do
        row.visible=(not folder or folder==false or row.sourceFolder==folder)
            and (query=='' or row.name:lower():find(query,1,true)~=nil)
        row.item.Hidden=not row.visible
        if not row.visible then row.item.Selected=false end
    end
    updating=false; summary()
end
local function checkRows(mode,highlighted)
    updating=true
    for _,row in ipairs(rows) do
        if mode=='clear' or (row.visible and (not highlighted or row.item.Selected)) then
            row.item.CheckState[0]=(mode=='check' or (mode=='invert' and not selected(row))) and 'Checked' or 'Unchecked'
        end
    end
    updating=false; summary()
end
local function refresh()
    if exportRunning() or renderBusy then w.Status.Text='正在处理，请在完成后刷新。'; return end
    checkDrag=nil
    local previousProject=identity(project)
    local checked={}
    for _,row in ipairs(rows) do if selected(row) and row.timelineId~='' then checked[row.timelineId]=true end end
    project=resolve:GetProjectManager():GetCurrentProject(); assert(project,'请先打开项目')
    w.Project.Text='当前项目：'..project:GetName()
    updating=true
    w.List:Clear(); rows={}; activeRows={}
    w.Folder:Clear(); folders={false}; w.Folder:AddItem('全部文件夹')
    local folderSet={}
    local header=w.List:NewItem()
    header.Text[0]='选择'; header.Text[1]='编号'; header.Text[2]='时间线'; header.Text[3]='所在文件夹';
    header.Text[4]='字幕轨数'; header.Text[5]='导出文件名'; header.Text[6]='导出结果'
    w.List:SetHeaderItem(header)
    w.List.ColumnWidth[0]=60; w.List.ColumnWidth[1]=55; w.List.ColumnWidth[2]=100; w.List.ColumnWidth[3]=280;
    w.List.ColumnWidth[4]=80; w.List.ColumnWidth[5]=200; w.List.ColumnWidth[6]=310
    local maxtracks=1
    local entries,warnings=M.catalog(project)
    entries=M.sort_main_entries(entries,w.MainSort.CurrentIndex)
    for _,entry in ipairs(entries) do
        local timeline=entry.timeline
        local tracks=timeline:GetTrackCount('subtitle') or 0
        maxtracks=math.max(maxtracks,tracks)
        local item=w.List:NewItem()
        item.Text[0]=''; item.Text[1]=tostring(entry.index); item.Text[2]=entry.name;
        item.Text[3]=entry.sourceFolder; item.Text[4]=tostring(tracks); item.Text[5]=entry.outputName; item.Text[6]=''
        item.Flags={ItemIsSelectable=true,ItemIsEnabled=true,ItemIsUserCheckable=true}; item.CheckState[0]=(previousProject==identity(project) and entry.timelineId~='' and checked[entry.timelineId]) and 'Checked' or 'Unchecked'
        w.List:AddTopLevelItem(item); entry.item=item; entry.visible=true; rows[#rows+1]=entry
        folderSet[entry.sourceFolder]=true
    end
    local names={}; for path in pairs(folderSet) do names[#names+1]=path end; table.sort(names)
    for _,path in ipairs(names) do folders[#folders+1]=path; w.Folder:AddItem(path) end
    w.Folder.CurrentIndex=0; w.Search.Text=''
    updating=false; filter()
    w.Track:Clear(); for i=1,maxtracks do w.Track:AddItem('字幕轨 '..i) end; w.Track.CurrentIndex=0
    w.Status.Text=table.concat(warnings,'；')
end
function window.On.HeaderAll.Clicked()
    if not updating then checkRows(w.HeaderAll.Checked and 'check' or 'uncheck') end
end

function window.On.MainSort.CurrentIndexChanged()
    if updating then return end
    checkDrag=nil
    local mode=w.MainSort.CurrentIndex
    w.SortTimeline.Text='时间线'..(mode==0 and ' ↑' or mode==1 and ' ↓' or '')
    w.SortIndex.Text='编号'..(mode==2 and ' ↑' or mode==3 and ' ↓' or '')
    updating=true
    local highlights={}
    for _,row in ipairs(rows) do highlights[row]=row.item.Selected end
    local detached={}
    for i=1,#rows do detached[i]=w.List:TakeTopLevelItem(0) end
    rows=M.sort_main_entries(rows,w.MainSort.CurrentIndex)
    for _,row in ipairs(rows) do
        w.List:AddTopLevelItem(row.item); row.item.Selected=highlights[row]
    end
    updating=false; filter()
end


function window.On.SortTimeline.Clicked()
    w.MainSort.CurrentIndex=w.MainSort.CurrentIndex==0 and 1 or 0
    window.On.MainSort.CurrentIndexChanged()
end
function window.On.SortIndex.Clicked()
    w.MainSort.CurrentIndex=w.MainSort.CurrentIndex==2 and 3 or 2
    window.On.MainSort.CurrentIndexChanged()
end

local function dragRow(event)
    local item=event.item or event.Item
    if not item then return nil end
    local index=w.List:IndexOfTopLevelItem(item)+1
    if rows[index] and rows[index].visible then return index end
end
local function dragColumn(event)
    local column=event.col or event.column or event.Column
    return type(column)=='number' and column or w.List:CurrentColumn()
end
function window.On.List.ItemPressed(event)
    checkDrag=nil
    if dragColumn(event)~=0 or not leftDown() then return end
    local position=dragRow(event); if not position then return end
    -- Single clicks remain entirely native. Only record the intended drag state.
    checkDrag={first=position,last=position,state=selected(rows[position]) and 'Unchecked' or 'Checked',moved=false}
end
function window.On.List.ItemEntered(event)
    if not leftDown() then checkDrag=nil; return end
    if not checkDrag or dragColumn(event)~=0 then return end
    local position=dragRow(event); if not position or position==checkDrag.last then return end
    checkDrag.moved=true; updating=true
    for i=math.min(checkDrag.last,position),math.max(checkDrag.last,position) do
        if rows[i].visible then rows[i].item.CheckState[0]=checkDrag.state end
    end
    checkDrag.last=position; updating=false
end
function window.On.List.ItemClicked(event)
    -- A release may cause the native delegate to toggle the final checkbox.
    -- Reconcile only an actual drag, leaving ordinary native clicks untouched.
    if checkDrag and checkDrag.moved then
        local position=dragRow(event)
        if position and dragColumn(event)==0 then
            updating=true; rows[position].item.CheckState[0]=checkDrag.state; updating=false
        end
    end
    checkDrag=nil; summary()
end

function window.On.All.Clicked() checkRows('check') end
function window.On.None.Clicked() checkRows('uncheck') end
function window.On.Invert.Clicked() checkRows('invert') end
function window.On.ClearAll.Clicked() checkRows('clear') end
function window.On.CheckHighlighted.Clicked() checkRows('check',true) end
function window.On.UncheckHighlighted.Clicked() checkRows('uncheck',true) end
function window.On.Folder.CurrentIndexChanged() filter() end
function window.On.Search.TextChanged() filter() end
function window.On.ResetFilter.Clicked()
    updating=true; w.Folder.CurrentIndex=0; w.Search.Text=''; updating=false; filter()
end
function window.On.List.ItemChanged() summary() end
function window.On.List.ItemSelectionChanged()
    if not updating and renameOpen and updateRenamePreview then updateRenamePreview() end
end
function window.On.Refresh.Clicked() local ok,err=pcall(refresh); if not ok then updating=false; w.Status.Text=tostring(err) end end
local function browse(id)
    local path=fusion:RequestDir(w[id].Text~='' and w[id].Text or nil)
    if path then w[id].Text=path end
end
function window.On.BrowseDrt.Clicked() browse('DrtDir') end
function window.On.BrowseSrt.Clicked() browse('SrtDir') end
function window.On.BrowseMedia.Clicked() browse('MediaDir') end


local function rebuildConfigs()
    configUpdating=true
    w.RenderConfigs:Clear()
    local header=w.RenderConfigs:NewItem()
    header.Text[0]='选择'; header.Text[1]='渲染预设'; header.Text[2]='渲染目录'
    w.RenderConfigs:SetHeaderItem(header)
    w.RenderConfigs.ColumnWidth[0]=60; w.RenderConfigs.ColumnWidth[1]=260; w.RenderConfigs.ColumnWidth[2]=650
    for _,config in ipairs(renderConfigs) do
        local item=w.RenderConfigs:NewItem()
        item.Text[0]=''; item.Text[1]=config.preset; item.Text[2]=config.target or ''
        item.Flags={ItemIsSelectable=true,ItemIsEnabled=true,ItemIsUserCheckable=true}
        item.CheckState[0]=config.checked and 'Checked' or 'Unchecked'
        w.RenderConfigs:AddTopLevelItem(item); config.item=item
    end
    configUpdating=false; summary()
end
local function captureConfigs()
    for _,config in ipairs(renderConfigs) do config.checked=config.item.CheckState[0]=='Checked' end
end
local function refreshPresets()
    local names=M.render_presets(project)
    local available,represented={},{}
    for _,name in ipairs(names) do available[name]=true end
    local kept={}
    if lastPresetProject==project:GetUniqueId() then
        captureConfigs()
        for _,config in ipairs(renderConfigs) do
            if available[config.preset] then kept[#kept+1]=config; represented[config.preset]=true end
        end
    end
    for _,name in ipairs(names) do
        if not represented[name] then kept[#kept+1]={preset=name,target='',checked=false} end
    end
    presetNames=names; renderConfigs=kept; lastPresetProject=project:GetUniqueId()
    rebuildConfigs(); c.QueueFromConfigs.Enabled=#names>0
    if #names==0 then w.Status.Text='未读取到渲染预设。' end
end
function window.On.Refresh.Clicked()
    if exportRunning() or renderBusy then w.Status.Text='正在处理，请在完成后刷新。'; return end
    local ok,err=pcall(function() refresh(); refreshPresets() end)
    if not ok then updating=false; w.Status.Text=tostring(err) end
end
function window.On.RefreshPresets.Clicked()
    local ok,err=pcall(refreshPresets); if not ok then w.Status.Text=tostring(err) end
end
function window.On.RenderConfigs.ItemChanged()
    if not configUpdating then captureConfigs(); summary() end
end
local function highlightedConfigs()
    local chosen={}
    for _,config in ipairs(renderConfigs) do if config.item.Selected then chosen[#chosen+1]=config end end
    return chosen
end

local directoryMemoryFile=scriptdir and join(scriptdir,'BatchTimelineExport.render-directory.txt') or nil
local lastRenderDirectory=directoryMemoryFile and M.load_render_directory(directoryMemoryFile) or nil

local function requestRenderDirectory(configs,step,total)
    local chosen={}; for _,config in ipairs(configs) do chosen[config]=true end
    for _,config in ipairs(renderConfigs) do config.item.Selected=chosen[config] or false end
    if configs[1] then w.RenderConfigs:ScrollToItem(configs[1].item) end
    local context=M.directory_context(configs,step,total)
    local previousTitle=configWindow.WindowTitle
    configWindow.WindowTitle=context:gsub('\n',' ')
    c.DirectoryContext.Text=context; c.DirectoryContext.Hidden=false
    c.ConfigStatus.Text=context; c.ConfigStatus:Repaint(); configWindow:RecalcLayout()
    local initial=M.render_directory_initial(configs[1] and configs[1].target,lastRenderDirectory)
    -- Keep Resolve's original folder picker and its address/navigation controls.
    local ok,path=pcall(function() return fusion:RequestDir(initial) end)
    configWindow.WindowTitle=previousTitle; c.DirectoryContext.Hidden=true
    if not ok then c.ConfigStatus.Text=tostring(path); error(path) end
    if path and path~='' then
        lastRenderDirectory=path
        if directoryMemoryFile then pcall(M.save_render_directory,directoryMemoryFile,path) end
    end
    return path
end

function window.On.BrowseRender.Clicked()
    local chosen=highlightedConfigs()
    if #chosen==0 then
        for _,config in ipairs(renderConfigs) do if config.item.CheckState[0]=='Checked' then chosen[#chosen+1]=config end end
    end
    if #chosen==0 then w.Status.Text='请选择渲染配置行。'; return end
    local chosenOk,path=pcall(requestRenderDirectory,chosen)
    if not chosenOk then w.Status.Text=tostring(path); return end
    if path then
        for _,config in ipairs(chosen) do config.target=path; config.item.Text[2]=path end
        w.Status.Text=''
    end
end
function window.On.CopyConfig.Clicked()
    local chosen=highlightedConfigs()
    if #chosen==0 then w.Status.Text='请选择渲染配置行。'; return end
    captureConfigs()
    for _,config in ipairs(chosen) do renderConfigs[#renderConfigs+1]={preset=config.preset,target=config.target,checked=false} end
    rebuildConfigs(); w.Status.Text=''
end
function window.On.RemoveConfig.Clicked()
    captureConfigs()
    local kept={}; for _,config in ipairs(renderConfigs) do if not config.item.Selected then kept[#kept+1]=config end end
    renderConfigs=kept; rebuildConfigs(); w.Status.Text=''
end

local renderBatch=nil
local function renderControls(enabled)
    for _,id in ipairs({'RefreshPresets','BrowseRender','CopyConfig','RemoveConfig','RenderConfigs','DoneConfigs'}) do c[id].Enabled=enabled end
    c.QueueFromConfigs.Enabled=enabled and #presetNames>0
    w.Export.Enabled=enabled and not exportRunning()
end
local function renderFinish(errorMessage)
    local batch=renderBatch
    renderBatch=nil; renderBusy=false; renderControls(true)
    local message=errorMessage and ('添加未完成：'..tostring(errorMessage)) or
        ('已添加 '..batch.success..' 个渲染任务；失败 '..batch.failed..' 个；待确认 '..batch.unverified..' 个。'..
        (#batch.warnings>0 and ('；'..table.concat(batch.warnings,'；')) or ''))
    w.Status.Text=message; c.ConfigStatus.Text=message
    c.QueueFromConfigs.Text='添加任务'
    if not errorMessage and batch.failed==0 and batch.unverified==0 and #batch.warnings==0 then configWindow:Hide() end
end
function window.On.QueueRender.Clicked()
    if exportRunning() or renderBusy then c.ConfigStatus.Text=exportRunning() and '素材复制尚未结束。' or '渲染任务正在添加。'; return end
    local ok,message=pcall(function()
        local current=resolve:GetProjectManager():GetCurrentProject()
        assert(current and current:GetUniqueId()==project:GetUniqueId(),'项目已切换，请刷新时间线')
        local chosen,configs={},{}
        for _,row in ipairs(rows) do if selected(row) then chosen[#chosen+1]=row end end
        for _,config in ipairs(renderConfigs) do
            if config.item.CheckState[0]=='Checked' then configs[#configs+1]={preset=config.preset,target=config.target} end
        end
        M.render_validate(project,chosen,configs)
        local tasks={}
        for _,config in ipairs(configs) do for _,row in ipairs(chosen) do tasks[#tasks+1]={row=row,config=config} end end
        renderBatch={tasks=tasks,next=1,success=0,failed=0,unverified=0,warnings={},rowResults={},projectId=project:GetUniqueId()}
        renderBusy=true; renderControls(false)
        c.ConfigStatus.Text='正在添加 0 / '..#tasks
        c.QueueFromConfigs.Text='正在添加 0 / '..#tasks
        c.ConfigStatus:Repaint(); c.QueueFromConfigs:Repaint()
        ui:QueueEvent(c.RenderNextStep,'Clicked',{})
    end)
    if not ok then
        if renderBatch then renderFinish(message) else w.Status.Text=tostring(message); c.ConfigStatus.Text=w.Status.Text end
    end
end
function configWindow.On.RenderNextStep.Clicked()
    local batch=renderBatch; if not batch then return end
    local task=batch.tasks[batch.next]
    if not task then renderFinish(); return end
    local ok,message=pcall(function()
        local current=resolve:GetProjectManager():GetCurrentProject()
        assert(current and current:GetUniqueId()==batch.projectId,'项目已切换，已停止添加')
        local results,warning=M.queue_render(project,{task.row},task.config.preset,task.config.target)
        local result=results[1]
        if warning then batch.warnings[#batch.warnings+1]=warning end
        if result.status=='ok' then batch.success=batch.success+1
        elseif result.status=='unverified' then batch.unverified=batch.unverified+1
        else batch.failed=batch.failed+1 end
        local key=task.row.timelineId~='' and task.row.timelineId or tostring(task.row.index)
        batch.rowResults[key]=batch.rowResults[key] or {}
        batch.rowResults[key][#batch.rowResults[key]+1]=task.config.preset..'：'..result.message
        task.row.item.Text[6]=table.concat(batch.rowResults[key],'；')
        local progress='正在添加 '..batch.next..' / '..#batch.tasks..'；成功 '..batch.success..'，失败 '..batch.failed..
            '\n'..task.row.name..' / '..task.config.preset
        c.ConfigStatus.Text=progress; w.Status.Text=progress
        c.QueueFromConfigs.Text='正在添加 '..batch.next..' / '..#batch.tasks
        c.ConfigStatus:Repaint(); c.QueueFromConfigs:Repaint()
        batch.next=batch.next+1
        ui:QueueEvent(c.RenderNextStep,'Clicked',{})
    end)
    if not ok then renderFinish(message) end
end

function window.On.Progress.Clicked()
    if not lastJob then w.Status.Text='尚未开始导出。'; return end
    local ok,message=pcall(M.read_progress,lastJob)
    w.Status.Text=ok and message or ('暂时无法读取进度：'..tostring(message))
    exportRunning()
end
function window.On.Export.Clicked()
    if exportRunning() then w.Status.Text='上一批正在处理，请点“查看复制进度 / 结果”。'; return end
    local ok,message=pcall(function()
        local current=resolve:GetProjectManager():GetCurrentProject()
        assert(current and current:GetUniqueId()==project:GetUniqueId(),'项目已切换，请先刷新时间线')
        local options={drt=w.DoDrt.Checked,srt=w.DoSrt.Checked,media=w.DoMedia.Checked,
            drtDir=w.DrtDir.Text,srtDir=w.SrtDir.Text,mediaDir=w.MediaDir.Text,track=w.Track.CurrentIndex+1,keepBlank=w.BlankMode.CurrentIndex==0}
        M.validate(options)
        assert(scriptdir and M.exists(join(scriptdir,'BatchMediaCopy.ps1')),'请完整安装新版工具包')
        local chosen={}; for _,row in ipairs(rows) do if selected(row) then chosen[#chosen+1]=row end end
        assert(#chosen>0,'请至少勾选一条时间线')
        busy=true; w.Export.Enabled=false
        activeRows=chosen
        lastJob=M.job(options.drt and options.drtDir or (options.srt and options.srtDir or options.mediaDir))
        local plans={}
        for index,row in ipairs(chosen) do
            local prepared,plan=pcall(M.prepare,row.timeline,options,resolve,lastJob,index,row)
            if not prepared then
                plan={name=row.name,sourceFolder=row.sourceFolder,timelineIndex=row.index,timelineId=row.timelineId,outputName=row.outputName,folder='',files={},issues={{clip='',track='',reason=tostring(plan)}},
                    exports={setup={status='failed',path='',message=tostring(plan)}}}
            end
            plans[#plans+1]=plan
            row.item.Text[5]=plan.outputName or row.outputName
            local status={}
            for _,key in ipairs({'drt','srt','setup'}) do
                if plan.exports[key] then status[#status+1]=key:upper()..'：'..plan.exports[key].message end
            end
            if options.media then status[#status+1]='素材：等待复制' end
            row.item.Text[6]=table.concat(status,'；')
        end
        M.start_worker(plans,options,lastJob)
        return '时间线和字幕已处理，正在后台复制素材及汇总；完成后弹窗。报告：'..lastJob
    end)
    if not ok then busy=false; w.Export.Enabled=true; w.Status.Text='导出未完成：'..tostring(message)
    else w.Status.Text=message end
end


local copyPreview,startCopies,managementMode
local copyBusy=false
local function invalidateRename()
    renamePlan={}; r.RenameApply.Enabled=false
end
updateRenamePreview=function()
    if renameUpdating or not renameOpen then return end
    if r.ManageMode.CurrentIndex==1 then if copyPreview then copyPreview() end;return end
    r.RenameList.ColumnCount=5
    local selectedId=manualFocus
    if not selectedId then
        for _,entry in ipairs(renamePlan) do if entry.previewItem and entry.previewItem.Selected then selectedId=entry.timelineId; break end end
    end
    manualFocus=nil
    invalidateRename(); r.RenameList:Clear()
    local ok,message=pcall(function()
        assert(not exportRunning() and not renderBusy,'正在处理，请完成后再改名')
        local current=resolve:GetProjectManager():GetCurrentProject()
        assert(current and current:GetUniqueId()==project:GetUniqueId(),'项目已切换，请刷新时间线')
        local chosen={}
        for _,row in ipairs(rows) do
            if (r.RenameScope.CurrentIndex==0 and row.visible and row.item.Selected) or
                (r.RenameScope.CurrentIndex==1 and selected(row)) then chosen[#chosen+1]=row end
        end
        if r.RenameSort.CurrentIndex==3 then
            if not manualEntries then manualEntries=M.sort_rename_entries(chosen,0) end
            chosen=manualEntries
        end
        insertCandidates={}; r.RenameInsertTimeline:Clear()
        local present={}; for _,entry in ipairs(chosen) do present[entry.timelineId]=true end
        for _,entry in ipairs(rows) do
            if entry.timelineId~='' and not present[entry.timelineId] then
                insertCandidates[#insertCandidates+1]=entry
                r.RenameInsertTimeline:AddItem(entry.timeline:GetName()..' / '..entry.sourceFolder..' / #'..entry.index)
            end
        end
        r.RenameInsertTimeline.CurrentIndex=0; r.RenameInsert.Enabled=#insertCandidates>0
        renamePlan=M.rename_plan(chosen,{mode=r.RenameMode.CurrentIndex,sort=r.RenameSort.CurrentIndex,name=r.RenameName.Text,
            prefix=r.RenamePrefix.Text,suffix=r.RenameSuffix.Text,find=r.RenameFind.Text,replacement=r.RenameReplacement.Text,
            start=r.RenameStart.Value,digits=r.RenameDigits.Value})
        local header=r.RenameList:NewItem()
        header.Text[0]='编号'; header.Text[1]='所在文件夹'; header.Text[2]='原名称'; header.Text[3]='新名称'; header.Text[4]='结果'
        r.RenameList:SetHeaderItem(header)
        for i,width in ipairs({60,300,200,200,240}) do r.RenameList.ColumnWidth[i-1]=width end
        for _,entry in ipairs(renamePlan) do
            local item=r.RenameList:NewItem(); entry.previewItem=item
            item.Text[0]=tostring(entry.index); item.Text[1]=entry.sourceFolder
            item.Text[2]=entry.oldName; item.Text[3]=entry.newName; item.Text[4]=''
            r.RenameList:AddTopLevelItem(item)
            if entry.timelineId==selectedId then item.Selected=true; r.RenameList:ScrollToItem(item) end
        end
        M.rename_validate(project,renamePlan)
        renameProjectId=project:GetUniqueId(); r.RenameApply.Enabled=true
        return '预览 '..#renamePlan..' 条'
    end)
    r.RenameStatus.Text=ok and message or tostring(message)
end

local function renameModeFields()
    local mode=r.RenameMode.CurrentIndex
    r.RenameName.Enabled=mode==0
    r.RenamePrefix.Enabled=mode==1 or mode==3; r.RenameSuffix.Enabled=mode==1 or mode==3
    r.RenameFind.Enabled=mode==2; r.RenameReplacement.Enabled=mode==2
    r.RenameStart.Enabled=mode==3; r.RenameDigits.Enabled=mode==3
    updateRenamePreview()
end
local copyPlan,copySources,copyProjectId={}, {},nil
local copyFolders,copyFolderError={},nil
local copyJob=nil
copyPreview=function()
    if renameUpdating or copyBusy or r.ManageMode.CurrentIndex~=1 then return end
    copyPlan={}; r.RenameList:Clear(); r.RenameApply.Enabled=false
    local ok,message=pcall(function()
        assert(not exportRunning() and not renderBusy,'正在处理，请等待完成')
        local current=resolve:GetProjectManager():GetCurrentProject()
        assert(current and current:GetUniqueId()==project:GetUniqueId(),'项目已切换，请刷新时间线')
        assert(not copyFolderError,copyFolderError)
        local source=assert(copySources[r.CopySource.CurrentIndex],'请选择一条源时间线')
        local choice=r.CopyTarget.CurrentIndex==0 and M.copy_target(project,source.sourceFolderObject)
            or copyFolders[r.CopyTarget.CurrentIndex]
        local target=M.copy_target(project,choice and choice.folder)
        copyPlan=M.copy_plan(source,{target=target,count=r.CopyCount.Value,
            start=r.CopyStart.Value,digits=r.CopyDigits.Value,prefix=r.CopyPrefix.Text,suffix=r.CopySuffix.Text})
        r.RenameList.ColumnCount=6
        local header=r.RenameList:NewItem()
        header.Text[0]='序号'; header.Text[1]='源文件夹'; header.Text[2]='源时间线'; header.Text[3]='副本名称'; header.Text[4]='目标文件夹'; header.Text[5]='结果'
        r.RenameList:SetHeaderItem(header)
        for i,width in ipairs({60,180,150,150,230,220}) do r.RenameList.ColumnWidth[i-1]=width end
        for i,entry in ipairs(copyPlan) do
            local item=r.RenameList:NewItem();entry.previewItem=item
            item.Text[0]=tostring(i);item.Text[1]=entry.sourceFolder;item.Text[2]=entry.oldName;item.Text[3]=entry.newName;item.Text[4]=entry.targetPath;item.Text[5]=''
            r.RenameList:AddTopLevelItem(item)
        end
        M.copy_validate(project,copyPlan)
        copyProjectId=project:GetUniqueId();r.RenameApply.Enabled=true
        return '预览 '..#copyPlan..' 个副本'
    end)
    r.RenameStatus.Text=tostring(message):gsub('^.-:%d+: ','')
end
managementMode=function()
    local copying=r.ManageMode.CurrentIndex==1
    r.RenameControls.Hidden=copying;r.CopyControls.Hidden=not copying
    r.RenameApply.Text=copying and '复制并命名' or '应用改名'
    if copying then copyPreview() else renameModeFields() end
    renameWindow:RecalcLayout()
end
local function finishCopies(errorMessage)
    local job=copyJob; if not job then return end
    local warnings={}
    local current=resolve:GetProjectManager():GetCurrentProject()
    if current and current:GetUniqueId()==job.projectId then
        if job.original then
            local ok,result=pcall(function() return project:SetCurrentTimeline(job.original) end)
            if not ok or result~=true then warnings[#warnings+1]='无法恢复原当前时间线' end
        end
        if job.originalFolder then
            local ok,result=pcall(function()
                local pool=project:GetMediaPool()
                return pool:SetCurrentFolder(job.originalFolder)==true and sameFolder(pool:GetCurrentFolder(),job.originalFolder)
            end)
            if not ok or not result then warnings[#warnings+1]='无法恢复原媒体池位置' end
        end
    else warnings[#warnings+1]='项目已切换，请刷新列表' end
    copyBusy=false;renderBusy=false;copyJob=nil
    r.ManageMode.Enabled=true;r.CopyControls.Enabled=true;r.RenameApply.Enabled=false
    w.Export.Enabled=true
    local text='已复制 '..job.success..' / '..#job.plan..' 条'
    if errorMessage then text=text..'；已停止：'..tostring(errorMessage) end
    if #warnings>0 then text=text..'；'..table.concat(warnings,'；') end
    if current and current:GetUniqueId()==job.projectId then
        local folder=folders[w.Folder.CurrentIndex+1];local query=w.Search.Text
        renameUpdating=true;refresh()
        for i,path in ipairs(folders) do if path==folder then w.Folder.CurrentIndex=i-1 end end
        w.Search.Text=query;filter();renameUpdating=false
    end
    r.RenameStatus.Text=text;w.Status.Text=text
end
startCopies=function()
    local ok,message=pcall(function()
        assert(not copyBusy and not exportRunning() and not renderBusy,'正在处理，请等待完成')
        local current=resolve:GetProjectManager():GetCurrentProject()
        assert(current and current:GetUniqueId()==copyProjectId,'项目已切换，请重新预览')
        M.copy_validate(project,copyPlan)
        local originalFolder=assert(project:GetMediaPool():GetCurrentFolder(),'无法读取媒体池当前位置，未执行复制')
        copyJob={plan=copyPlan,index=1,success=0,original=project:GetCurrentTimeline(),originalFolder=originalFolder,projectId=copyProjectId}
        copyBusy=true;renderBusy=true
        r.ManageMode.Enabled=false;r.CopyControls.Enabled=false;r.RenameApply.Enabled=false;w.Export.Enabled=false
        r.RenameStatus.Text='正在复制 0 / '..#copyPlan
        ui:QueueEvent(r.CopyNext,'Clicked',{})
    end)
    if not ok then if copyBusy then finishCopies(message) else r.RenameStatus.Text=tostring(message) end end
end
function renameWindow.On.CopyNext.Clicked()
    if not copyBusy or not copyJob then return end
    local job=copyJob; local entry=job.plan[job.index]
    local ok,message=pcall(function()
        local current=resolve:GetProjectManager():GetCurrentProject()
        assert(current and current:GetUniqueId()==job.projectId,'项目已切换')
        M.copy_one(project,entry)
    end)
    entry.previewItem.Text[5]=ok and '已复制' or tostring(message):gsub('^.-:%d+: ','')
    if not ok then finishCopies(message);return end
    job.success=job.success+1;job.index=job.index+1
    r.RenameStatus.Text='正在复制 '..job.success..' / '..#job.plan..'：'..entry.newName
    if job.index>#job.plan then finishCopies() else ui:QueueEvent(r.CopyNext,'Clicked',{}) end
end
function renameWindow.On.ManageMode.CurrentIndexChanged() managementMode() end
function renameWindow.On.CopySource.CurrentIndexChanged() copyPreview() end
function renameWindow.On.CopyTarget.CurrentIndexChanged() copyPreview() end
for _,id in ipairs({'CopyCount','CopyStart','CopyDigits'}) do renameWindow.On[id].ValueChanged=copyPreview end
for _,id in ipairs({'CopyPrefix','CopySuffix'}) do renameWindow.On[id].TextChanged=copyPreview end

function window.On.OpenRename.Clicked()
    if exportRunning() or renderBusy then w.Status.Text='正在处理，请完成后再改名。'; return end
    local highlighted=0
    for _,row in ipairs(rows) do if row.visible and row.item.Selected then highlighted=highlighted+1 end end
    renameUpdating=true; manualEntries=nil
    r.RenameScope.CurrentIndex=1
    local chosen={}
    for _,row in ipairs(rows) do
        if (highlighted>0 and row.visible and row.item.Selected) or (highlighted==0 and selected(row)) then chosen[#chosen+1]=row end
    end
    r.RenameMode.CurrentIndex=3
    r.RenameName.Text=#chosen==1 and chosen[1].timeline:GetName() or ''
    renamePlan={}; r.RenameList:Clear(); r.RenameStatus.Text=''; r.RenameApply.Enabled=false
    copySources={};r.CopySource:Clear();r.CopySource:AddItem('请选择源时间线')
    local sourceIndex=0
    for i,row in ipairs(rows) do
        copySources[i]=row;r.CopySource:AddItem(row.name..' / '..row.sourceFolder..' / #'..row.index)
        if #chosen==1 and row.timelineId==chosen[1].timelineId then sourceIndex=i end
    end
    r.CopySource.CurrentIndex=sourceIndex
    r.CopyTarget:Clear();r.CopyTarget:AddItem('源时间线所在文件夹');r.CopyTarget.CurrentIndex=0
    local foldersOk,folderResult=pcall(M.media_folders,project)
    copyFolders=foldersOk and folderResult or {};copyFolderError=not foldersOk and tostring(folderResult) or nil
    for _,entry in ipairs(copyFolders) do r.CopyTarget:AddItem(entry.path) end
    renameUpdating=false; renameOpen=true
    managementMode(); renameWindow:Show(); setToolboxIcon(renameWindow); renameWindow:Raise()
end
function renameWindow.On.RenameMode.CurrentIndexChanged() renameModeFields() end
function renameWindow.On.RenameScope.CurrentIndexChanged() manualEntries=nil; updateRenamePreview() end
function renameWindow.On.RenameSort.CurrentIndexChanged()
    if r.RenameSort.CurrentIndex==3 then
        if not manualEntries and #renamePlan>0 then manualEntries=M.manual_entries(renamePlan) end
    else manualEntries=nil end
    updateRenamePreview()
end
for _,id in ipairs({'RenameName','RenamePrefix','RenameSuffix','RenameFind','RenameReplacement'}) do
    renameWindow.On[id].TextChanged=updateRenamePreview
end
for _,id in ipairs({'RenameStart','RenameDigits'}) do renameWindow.On[id].ValueChanged=updateRenamePreview end

local function renameSelectedPosition()
    for i,entry in ipairs(renamePlan) do if entry.previewItem and entry.previewItem.Selected then return i end end
end
local function useManualOrder()
    if not manualEntries then manualEntries=M.manual_entries(renamePlan) end
    renameUpdating=true; r.RenameSort.CurrentIndex=3; renameUpdating=false
end
function renameWindow.On.RenameInsert.Clicked()
    local ok,message=pcall(function()
        local entry=assert(insertCandidates[r.RenameInsertTimeline.CurrentIndex+1],'没有可添加的时间线')
        local position=renameSelectedPosition() or #renamePlan
        useManualOrder(); M.manual_insert(manualEntries,entry,position)
        manualFocus=entry.timelineId; updateRenamePreview()
    end)
    if not ok then r.RenameStatus.Text=tostring(message) end
end
local function moveManual(offset)
    local ok,message=pcall(function()
        local position=assert(renameSelectedPosition(),'请选择改名列表中的一行')
        useManualOrder(); local target=M.manual_move(manualEntries,position,offset)
        manualFocus=manualEntries[target].timelineId; updateRenamePreview()
    end)
    if not ok then r.RenameStatus.Text=tostring(message) end
end
function renameWindow.On.RenameUp.Clicked() moveManual(-1) end
function renameWindow.On.RenameDown.Clicked() moveManual(1) end
function renameWindow.On.RenameRemove.Clicked()
    local position=renameSelectedPosition()
    if not position then r.RenameStatus.Text='请选择改名列表中的一行'; return end
    useManualOrder(); table.remove(manualEntries,position)
    local nextEntry=manualEntries[math.min(position,#manualEntries)]
    manualFocus=nextEntry and nextEntry.timelineId or nil; updateRenamePreview()
end

function renameWindow.On.RenameApply.Clicked()
    if r.ManageMode.CurrentIndex==1 then startCopies();return end
    renameUpdating=true
    local ok,message=pcall(function()
        assert(not exportRunning() and not renderBusy,'正在处理，请完成后再改名')
        local current=resolve:GetProjectManager():GetCurrentProject()
        assert(current and current:GetUniqueId()==renameProjectId,'项目已切换，请重新预览')
        local results=M.rename_apply(project,renamePlan)
        local changed,failed=0,0
        for _,result in ipairs(results) do
            result.entry.previewItem.Text[4]=result.message
            if not result.ok then failed=failed+1 elseif result.message=='已改名' then changed=changed+1 end
        end
        local folder=folders[w.Folder.CurrentIndex+1]; local query=w.Search.Text
        refresh()
        for i,path in ipairs(folders) do if path==folder then w.Folder.CurrentIndex=i-1 end end
        w.Search.Text=query; filter()
        return '已改名 '..changed..' 条；失败 '..failed..' 条'
    end)
    r.RenameApply.Enabled=false; renamePlan={}; renameUpdating=false
    r.RenameStatus.Text=ok and message or tostring(message)
end
function renameWindow.On.RenameClose.Clicked() if copyBusy then r.RenameStatus.Text='正在复制，请等待完成。';return end; renameOpen=false; renameWindow:Hide() end
function renameWindow.On.RenameWindow.Close() if copyBusy then r.RenameStatus.Text='正在复制，请等待完成。';return end; renameOpen=false; renameWindow:Hide() end


local trackKinds={'video','audio','subtitle'}
local function trackPreview()
    if not trackOpen then return end
    t.TrackList:Clear(); trackEntries={}; trackPreviewItems={}
    local ok,message=pcall(function()
        local current=resolve:GetProjectManager():GetCurrentProject()
        assert(current and current:GetUniqueId()==project:GetUniqueId(),'项目已切换，请刷新时间线')
        local kind=trackKinds[t.TrackType.CurrentIndex+1]
        local indices=M.track_indices(t.TrackNumbers.Text)
        local header=t.TrackList:NewItem()
        header.Text[0]='编号'; header.Text[1]='时间线'; header.Text[2]='所在文件夹'; header.Text[3]='当前状态'; header.Text[4]='结果'
        t.TrackList:SetHeaderItem(header)
        for i,width in ipairs({60,140,300,230,300}) do t.TrackList.ColumnWidth[i-1]=width end
        for _,row in ipairs(rows) do
            if selected(row) then
                trackEntries[#trackEntries+1]=row
                local item=t.TrackList:NewItem(); trackPreviewItems[row]=item
                item.Text[0]=tostring(row.index); item.Text[1]=row.timeline:GetName(); item.Text[2]=row.sourceFolder
                local got,state=pcall(M.track_state,row.timeline,kind,indices)
                item.Text[3]=got and state or tostring(state); item.Text[4]=''; t.TrackList:AddTopLevelItem(item)
            end
        end
        assert(#trackEntries>0,'请先勾选时间线')
        return '已勾选 '..#trackEntries..' 条时间线'
    end)
    t.TrackEnable.Enabled=ok; t.TrackDisable.Enabled=ok
    t.TrackStatus.Text=ok and message or tostring(message)
end
function window.On.OpenTracks.Clicked()
    if exportRunning() or renderBusy then w.Status.Text='正在处理，请完成后再修改轨道。'; return end
    trackOpen=true; trackPreview(); trackWindow:Show(); setToolboxIcon(trackWindow); trackWindow:Raise()
end
function trackWindow.On.TrackType.CurrentIndexChanged()
    t.TrackAudioType.Enabled=t.TrackType.CurrentIndex==1; trackPreview()
end
function trackWindow.On.TrackNumbers.TextChanged() trackPreview() end
function trackWindow.On.TrackRefresh.Clicked() trackPreview() end
local function setTracks(enabled)
    local ok,message=pcall(function()
        assert(not exportRunning() and not renderBusy,'正在处理，请完成后再修改轨道')
        local current=resolve:GetProjectManager():GetCurrentProject()
        assert(current and current:GetUniqueId()==project:GetUniqueId(),'项目已切换，请刷新时间线')
        local chosen={}; for _,row in ipairs(rows) do if selected(row) then chosen[#chosen+1]=row end end
        local kind=trackKinds[t.TrackType.CurrentIndex+1]; local indices=M.track_indices(t.TrackNumbers.Text)
        local results,totals,restoreWarning=M.track_apply(project,chosen,kind,indices,enabled)
        trackPreview()
        for _,result in ipairs(results) do
            local item=trackPreviewItems[result.entry]; if item then item.Text[4]=result.message; item.ToolTip[4]=result.message end
            result.entry.item.Text[6]=result.message; result.entry.item.ToolTip[6]=result.message
        end
        return '已修改 '..totals.changed..' 条轨道；状态相同 '..totals.unchanged..'；不存在 '..totals.missing..'；失败 '..totals.failed..(restoreWarning and ('；'..restoreWarning) or '')
    end)
    t.TrackStatus.Text=ok and message or tostring(message); w.Status.Text=t.TrackStatus.Text
end

function trackWindow.On.TrackPlacement.CurrentIndexChanged() t.TrackAnchor.Enabled=t.TrackPlacement.CurrentIndex~=0 end
function trackWindow.On.TrackAdd.Clicked()
    local ok,message=pcall(function()
        assert(not exportRunning() and not renderBusy,'正在处理，请完成后再添加轨道')
        local current=resolve:GetProjectManager():GetCurrentProject()
        assert(current and current:GetUniqueId()==project:GetUniqueId(),'项目已切换，请刷新时间线')
        local chosen={}; for _,row in ipairs(rows) do if selected(row) then chosen[#chosen+1]=row end end
        local kind=trackKinds[t.TrackType.CurrentIndex+1]
        local audioTypes={'mono','stereo','5.1'}
        local results,totals,warning=M.track_add(project,chosen,kind,t.TrackAddCount.Value,audioTypes[t.TrackAudioType.CurrentIndex+1],t.TrackPlacement.CurrentIndex,t.TrackAnchor.Value)
        trackPreview()
        for _,result in ipairs(results) do
            local item=trackPreviewItems[result.entry]
            if item then item.Text[4]=result.message; item.ToolTip[4]=result.message end
            result.entry.item.Text[6]=result.message; result.entry.item.ToolTip[6]=result.message
        end
        local maxtracks=1
        for _,row in ipairs(rows) do
            local tracks=row.timeline:GetTrackCount('subtitle') or 0
            row.item.Text[4]=tostring(tracks); maxtracks=math.max(maxtracks,tracks)
        end
        local selectedTrack=w.Track.CurrentIndex
        w.Track:Clear(); for i=1,maxtracks do w.Track:AddItem('字幕轨 '..i) end
        w.Track.CurrentIndex=math.min(selectedTrack,maxtracks-1)
        return '已添加 '..totals.added..' 条轨道；跳过 '..totals.skipped..' 条；未确认 '..totals.failed..' 条'..(warning and ('；'..warning) or '')
    end)
    t.TrackStatus.Text=ok and message or tostring(message); w.Status.Text=t.TrackStatus.Text
end

function trackWindow.On.TrackEnable.Clicked() setTracks(true) end
function trackWindow.On.TrackDisable.Clicked() setTracks(false) end
function trackWindow.On.TrackClose.Clicked() trackOpen=false; trackWindow:Hide() end
function trackWindow.On.TrackWindow.Close() trackOpen=false; trackWindow:Hide() end

function window.On.OpenRenderConfigs.Clicked()
    c.ConfigStatus.Text=''; configWindow:Show(); setToolboxIcon(configWindow); configWindow:Raise()
end
for _,id in ipairs({'RefreshPresets','BrowseRender','CopyConfig','RemoveConfig'}) do
    local controlId=id
    configWindow.On[controlId].Clicked=function(event)
        window.On[controlId].Clicked(event); c.ConfigStatus.Text=w.Status.Text
    end
end
function configWindow.On.RenderConfigs.ItemChanged(event) window.On.RenderConfigs.ItemChanged(event) end
function configWindow.On.QueueFromConfigs.Clicked(event)
    if exportRunning() or renderBusy then c.ConfigStatus.Text=exportRunning() and '素材复制尚未结束。' or '渲染任务正在添加。'; return end
    local timelineCount,configCount=0,0
    for _,row in ipairs(rows) do if selected(row) then timelineCount=timelineCount+1 end end
    for _,config in ipairs(renderConfigs) do if config.item.CheckState[0]=='Checked' then configCount=configCount+1 end end
    if timelineCount==0 then c.ConfigStatus.Text='请勾选时间线。'; return end
    if configCount==0 then c.ConfigStatus.Text='请勾选渲染配置。'; return end
    local pending={}
    for _,config in ipairs(renderConfigs) do
        if config.item.CheckState[0]=='Checked' and (not config.target or config.target=='') then pending[#pending+1]=config end
    end
    -- Collect all missing directories before any render job can be created.
    local chosen={}
    for index,config in ipairs(pending) do
        local chosenOk,path=pcall(requestRenderDirectory,{config},index,#pending)
        if not chosenOk then c.ConfigStatus.Text=tostring(path); return end
        if not path then c.ConfigStatus.Text='已取消；未添加任务。'; return end
        chosen[#chosen+1]={config=config,path=path}
    end
    for _,choice in ipairs(chosen) do
        choice.config.target=choice.path; choice.config.item.Text[2]=choice.path
    end
    window.On.QueueRender.Clicked(event)
end
function configWindow.On.DoneConfigs.Clicked() if not renderBusy then configWindow:Hide() end end
function configWindow.On.RenderConfigWindow.Close() if not renderBusy then configWindow:Hide() end end

local s=syncWindow:GetItems()
local syncHeader=s.SyncList:NewItem()
syncHeader.Text[0]='类型';syncHeader.Text[1]='相对路径';syncHeader.Text[2]='媒体池位置';syncHeader.Text[3]='状态'
s.SyncList:SetHeaderItem(syncHeader)
for i,width in ipairs({65,310,365,260}) do s.SyncList.ColumnWidth[i-1]=width end
local syncTimer=ui:Timer{ID='FolderSyncClock',Interval=5000,SingleShot=true}
local syncEnabled,syncJob,syncSession=false,nil,nil
local syncGeneration,syncTargets=0,{}
local syncSuspended={}
local syncProjectPause
local syncRows,syncRowCount={},0
local function syncClean(message) return tostring(message):gsub('^.-:%d+: ','') end
local function syncRootName(path)
    return M.sync_path(path):match('([^\\]+)$') or (path:sub(1,1)..'盘')
end
local function syncControls()
    local running=syncEnabled or syncJob~=nil
    s.SyncSource.Enabled=not running;s.SyncBrowse.Enabled=not running;s.SyncTarget.Enabled=not running
    s.SyncRefresh.Enabled=not running;s.SyncInterval.Enabled=not running
    s.SyncStart.Enabled=not running;s.SyncNow.Enabled=syncJob==nil;s.SyncStop.Enabled=running
    w.OpenSync.Text=syncEnabled and '文件夹同步（运行中）' or '文件夹同步'
end
local function syncArm()
    if syncEnabled then syncTimer:SetInterval(s.SyncInterval.Value*1000);syncTimer:Start() end
end
local function syncRow(key,kind,relative,target,status)
    local item=syncRows[key]
    if not item then
        if syncRowCount>=5000 then return end
        item=s.SyncList:NewItem();s.SyncList:AddTopLevelItem(item);syncRows[key]=item;syncRowCount=syncRowCount+1
    end
    item.Text[0]=kind;item.Text[1]=relative;item.Text[2]=target;item.Text[3]=status
    item.ToolTip[1]=relative;item.ToolTip[2]=target;item.ToolTip[3]=status
end
local function syncDestination()
    local target=syncTargets[s.SyncTarget.CurrentIndex+1]
    local ok,name=pcall(syncRootName,s.SyncSource.Text)
    s.SyncDestination.Text=target and ok and (target.path..' / '..name) or ''
end
local function syncRemember()
    if not syncSession then return end
    local cfg=M.sync_storage('config:'..syncSession.projectId)
    M.sync_save(cfg,'config:'..syncSession.projectId,{[syncSession.source]={fingerprint=syncSession.targetId,clipId=tostring(s.SyncInterval.Value)}})
end
local function syncSave()
    if syncSession then M.sync_save(syncSession.file,syncSession.binding,syncSession.records) end
end
local function syncUnlock()
    if syncSession and syncSession.lock then M.sync_unlock(syncSession.lock);syncSession.lock=nil end
end
local function syncFinish(message)
    local job=syncJob;if not job then return end
    job.close();syncJob=nil
    local ok,err=pcall(syncSave)
    if not ok then syncEnabled=false;message='同步记录保存失败，已暂停：'..syncClean(err) end
    local count=job.count
    s.SyncStatus.Text=(message or '本轮完成')..'；新增 '..count.imported..'，已有 '..count.existing..'，修改 '..count.updated..'，等待 '..count.waiting..'，失败 '..count.failed..'，源文件移除 '..count.removed
    if syncRowCount>=5000 then s.SyncStatus.Text=s.SyncStatus.Text..'；列表最多显示 5000 项' end
    if not syncEnabled then syncUnlock() end
    syncControls();syncArm()
end
local function syncStop(message)
    syncEnabled=false;syncGeneration=syncGeneration+1;pcall(function() syncTimer:Stop() end)
    if syncJob then syncFinish(message or '已停止') elseif message then s.SyncStatus.Text=message end
    syncUnlock()
    syncControls()
end
syncProjectPause=function()
    if syncEnabled and syncSession then
        syncSuspended[syncSession.projectId]={source=syncSession.source,targetId=syncSession.targetId,interval=s.SyncInterval.Value}
    end
    syncStop('项目已切换，同步已暂停；回到原项目后自动恢复')
end
local function syncBinding()
    assert(not exportRunning() and not renderBusy,'其他任务正在处理，请完成后再同步')
    local current=resolve:GetProjectManager():GetCurrentProject()
    assert(current and current:GetUniqueId()==project:GetUniqueId(),'项目已切换，请先刷新主列表')
    local target=assert(syncTargets[s.SyncTarget.CurrentIndex+1],'请选择媒体池父文件夹')
    target=M.copy_target(project,target.folder)
    local source=M.sync_path(s.SyncSource.Text)
    local exists,isdir=M.exists(source);assert(exists and isdir,'源文件夹不存在或暂不可访问')
    local projectId=project:GetUniqueId();local targetId=identity(target.folder) or target.path
    local binding=projectId..'\n'..targetId..'\n'..M.sync_key(source)
    return {source=source,target=target,targetId=targetId,projectId=projectId,binding=binding,
        file=M.sync_storage(binding),records={},observed={},failed={}}
end
local function syncBegin(retry)
    if syncJob or not syncSession then return end
    local ok,message=pcall(function()
        local current=resolve:GetProjectManager():GetCurrentProject()
        if not current or current:GetUniqueId()~=syncSession.projectId then syncProjectPause();return end
        if exportRunning() or renderBusy or current:IsRenderingInProgress() then
            s.SyncStatus.Text='其他任务正在处理，等待下一次检查';syncArm();return
        end
        syncSession.target=M.copy_target(project,syncSession.target.folder)
        local scan,close=M.sync_scan(syncSession.source)
        syncGeneration=syncGeneration+1
        syncJob={scan=scan,close=close,token=syncGeneration,bins={},seen={},seenFolders={},indexes={},retry=retry,
            count={imported=0,existing=0,updated=0,waiting=0,failed=0,removed=0}}
        local header=s.SyncList:NewItem();header.Text[0]='类型';header.Text[1]='相对路径';header.Text[2]='媒体池位置';header.Text[3]='状态';s.SyncList:SetHeaderItem(header)
        for i,width in ipairs({65,310,365,260}) do s.SyncList.ColumnWidth[i-1]=width end
        s.SyncStatus.Text='正在检查文件夹…';syncControls()
        ui:QueueEvent(s.SyncNext,'Clicked',{Token=syncJob.token})
    end)
    if not ok then syncStop(syncClean(message)) end
end
function syncWindow.On.SyncNext.Clicked(ev)
    local job=syncJob
    if not job or not ev or ev.Token~=job.token then return end
    local ok,message=pcall(function()
        local current=resolve:GetProjectManager():GetCurrentProject()
        if not current or current:GetUniqueId()~=syncSession.projectId then syncProjectPause();return end
        if exportRunning() or renderBusy or current:IsRenderingInProgress() then syncFinish('其他任务正在处理，本轮暂停');return end
        local resumed,node=coroutine.resume(job.scan)
        assert(resumed,node)
        if coroutine.status(job.scan)=='dead' then
            for path in pairs(syncSession.records) do
                if not job.seen[path] then
                    local exists=M.exists(path)
                    if not exists then
                        job.count.removed=job.count.removed+1
                        syncRow(path,'素材',path,'','源文件已移除，媒体池条目保留')
                    end
                end
            end
            for key,item in pairs(syncRows) do
                if key:sub(1,7)=='folder:' and not job.seenFolders[key] then item.Text[3]='源文件夹已移除，媒体池保留' end
            end
            syncFinish();return
        end
        local pool=project:GetMediaPool()
        local rootPath=syncSession.target.path..' / '..syncRootName(syncSession.source)
        if node.kind=='folder' then
            job.seenFolders['folder:'..node.relative]=true
            local parent,name
            if node.relative=='' then parent=syncSession.target.folder;name=syncRootName(syncSession.source)
            else local rel=node.relative:match('^(.*)\\[^\\]+$') or '';parent=assert(job.bins[rel],'父文件夹未建立');name=node.relative:match('([^\\]+)$') end
            local bin,created=M.sync_child(pool,parent,name);job.bins[node.relative]=bin
            syncRow('folder:'..node.relative,'文件夹',node.relative=='' and name or node.relative,rootPath..(node.relative=='' and '' or (' / '..node.relative:gsub('\\',' / '))),created and '已新建' or '已存在')
        elseif node.kind=='file' then
            local key=M.sync_key(node.path);job.seen[key]=true
            local state,status=M.sync_file(pool,assert(job.bins[node.parent],'目标文件夹未建立'),node,syncSession.records,syncSession.observed,syncSession.failed,job.retry,job.indexes)
            job.count[state]=job.count[state]+1
            local target=rootPath..(node.parent=='' and '' or (' / '..node.parent:gsub('\\',' / ')))
            syncRow(key,'素材',node.relative,target,status)
        elseif node.kind=='error' then
            job.count.failed=job.count.failed+1;syncRow('error:'..node.path,'文件夹',node.relative,'',node.message)
        end
        if syncJob==job then
            s.SyncStatus.Text='正在同步：新增 '..job.count.imported..'，已有 '..job.count.existing..'，修改 '..job.count.updated..'，等待 '..job.count.waiting..'，失败 '..job.count.failed
            ui:QueueEvent(s.SyncNext,'Clicked',{Token=job.token})
        end
    end)
    if not ok then syncStop(syncClean(message)) end
end
local function syncLaunch(automatic)
    if syncJob then return end
    local ok,message=pcall(function()
        if not syncEnabled then
            syncSession=syncBinding();syncSession.records=M.sync_load(syncSession.file,syncSession.binding)
            syncSession.lock=M.sync_lock(syncSession.file)
            s.SyncList:Clear();syncRows={};syncRowCount=0
            syncRemember()
        end
        syncEnabled=automatic or syncEnabled
        syncControls()
        syncBegin(true)
        if not syncEnabled and not syncJob then syncUnlock() end
    end)
    if not ok then syncStop(syncClean(message)) end
end
function dispatcher.On.Timeout(ev)
    if ev.who~='FolderSyncClock' then return end
    syncTimer:Stop();if syncEnabled then syncBegin(false) end
end
local function syncRefreshTargets()
    local pool=project:GetMediaPool();local selectedFolder=pool:GetCurrentFolder()
    syncTargets=M.media_folders(project);s.SyncTarget:Clear()
    for i,target in ipairs(syncTargets) do s.SyncTarget:AddItem(target.path);if sameFolder(selectedFolder,target.folder) then s.SyncTarget.CurrentIndex=i-1 end end
    syncDestination()
end
local function syncLoadProject()
    syncRefreshTargets()
    local binding='config:'..project:GetUniqueId();local config=M.sync_load(M.sync_storage(binding),binding)
    local source,record=next(config)
    if source then
        s.SyncSource.Text=source;s.SyncInterval.Value=math.min(300,math.max(2,tonumber(record.clipId) or 5))
        for i,target in ipairs(syncTargets) do if (identity(target.folder) or target.path)==record.fingerprint then s.SyncTarget.CurrentIndex=i-1 end end
    end
    syncDestination()
end
function window.On.OpenSync.Clicked()
    if exportRunning() or renderBusy then w.Status.Text='其他任务正在处理，请完成后打开同步设置。';return end
    local ok,message=pcall(function()
        local current=resolve:GetProjectManager():GetCurrentProject()
        assert(current and current:GetUniqueId()==project:GetUniqueId(),'项目已切换，请先刷新主列表')
        if not syncEnabled and not syncJob then
            syncLoadProject()
        end
        syncControls();syncWindow:Show();setToolboxIcon(syncWindow);syncWindow:Raise()
    end)
    if not ok then w.Status.Text=syncClean(message) end
end
function syncWindow.On.SyncBrowse.Clicked()
    local ok,path=pcall(function()
        local initial=s.SyncSource.Text~='' and s.SyncSource.Text or nil
        return fusion:RequestDir(initial)
    end)
    if ok and path and path~='' then s.SyncSource.Text=path;syncDestination()
    elseif not ok then s.SyncStatus.Text=syncClean(path) end
end
function syncWindow.On.SyncRefresh.Clicked() local ok,err=pcall(syncRefreshTargets);if not ok then s.SyncStatus.Text=syncClean(err) end end
function syncWindow.On.SyncSource.TextChanged() syncDestination() end
function syncWindow.On.SyncTarget.CurrentIndexChanged() syncDestination() end
function syncWindow.On.SyncStart.Clicked() syncSuspended[project:GetUniqueId()]=nil;syncLaunch(true) end
function syncWindow.On.SyncNow.Clicked() syncLaunch(false) end
function syncWindow.On.SyncStop.Clicked() syncSuspended[project:GetUniqueId()]=nil;syncStop('已停止') end
function syncWindow.On.SyncClose.Clicked() syncWindow:Hide() end
function syncWindow.On.SyncWindow.Close() syncWindow:Hide() end
syncControls()

-- Project identity is authoritative; names may be identical in different projects.
M.projectWatch={id=project:GetUniqueId(),uiId=project:GetUniqueId(),suspended=syncSuspended}
M.projectWatch.clock=ui:Timer{ID='ToolboxProjectClock',Interval=1000,SingleShot=true}
function M.project_watch_controls(enabled)
    for _,control in ipairs({w.List,w.HeaderAll,w.OpenSync,w.OpenRename,w.OpenTracks,w.OpenRenderConfigs,w.Export}) do control.Enabled=enabled end
end
function M.project_watch_reset()
    renameOpen=false;manualEntries=nil;renamePlan={};copyPlan={};trackEntries={};trackPreviewItems={}
    renameWindow:Hide();trackWindow:Hide();configWindow:Hide()
    r.RenameList:Clear();t.TrackList:Clear()
    syncSession=nil;syncTargets={};s.SyncTarget:Clear();s.SyncList:Clear();syncRows={};syncRowCount=0
    s.SyncSource.Text='';s.SyncDestination.Text='';s.SyncStatus.Text='未启动';syncControls()
end
function M.project_watch_tick()
    local state=M.projectWatch
    local current=resolve:GetProjectManager():GetCurrentProject()
    local currentId=current and current:GetUniqueId() or false
    if syncSession and (syncEnabled or syncJob) and currentId~=syncSession.projectId then syncProjectPause() end
    if currentId~=state.id then
        state.id=currentId
        M.project_watch_controls(false)
    end
    -- A queued render/copy step has its own identity guard and must finish unwinding first.
    if exportRunning() or renderBusy then
        if state.uiId~=currentId then w.Status.Text='项目已切换，等待当前任务结束后刷新' end
        return
    end
    if not current then
        if state.uiId~=false then
            M.project_watch_reset();updating=true;w.List:Clear();rows={};w.Folder:Clear();folders={false};w.Search.Text=''
            updating=false;w.Project.Text='当前未打开项目';summary();state.uiId=false
        end
        M.project_watch_controls(false);w.Status.Text='等待打开项目';return
    end
    if state.uiId~=currentId then
        -- A user may have refreshed and started a task before this timer observed the switch.
        if syncEnabled or syncJob then syncProjectPause() end
        M.project_watch_reset();refresh();refreshPresets();syncLoadProject()
        state.uiId=currentId
        w.Status.Text='已切换到项目：'..current:GetName()
    end
    M.project_watch_controls(true)
    local saved=syncSuspended[currentId]
    if saved and not syncEnabled and not syncJob then
        syncSuspended[currentId]=nil -- Failed validation requires an explicit restart, never an endless retry.
        syncRefreshTargets();s.SyncSource.Text=saved.source;s.SyncInterval.Value=saved.interval
        local found=false
        for i,target in ipairs(syncTargets) do
            if (identity(target.folder) or target.path)==saved.targetId then s.SyncTarget.CurrentIndex=i-1;found=true;break end
        end
        syncDestination()
        if found then syncLaunch(true)
        else s.SyncStatus.Text='原同步目标文件夹不存在，请重新选择后开始同步' end
        if syncEnabled then w.Status.Text='已回到原项目，自动同步已恢复'
        else w.Status.Text=s.SyncStatus.Text end
    end
end
M.projectWatch.previousTimeout=dispatcher.On.Timeout
function dispatcher.On.Timeout(ev)
    if ev.who~='ToolboxProjectClock' then return M.projectWatch.previousTimeout(ev) end
    M.projectWatch.clock:Stop()
    local ok,err=pcall(M.project_watch_tick)
    if not ok then
        updating=false;M.project_watch_controls(false)
        w.Status.Text='项目刷新暂未完成：'..syncClean(err)
    end
    M.projectWatch.clock:Start()
end
M.projectWatch.clock:Start()

function window.On.Close.Clicked() if not renderBusy then syncStop();dispatcher:ExitLoop() end end
function window.On.BatchDelivery.Close() if not renderBusy then syncStop();dispatcher:ExitLoop() end end
refresh(); local presetsOk,presetsError=pcall(refreshPresets); if not presetsOk then w.Status.Text=tostring(presetsError) end
window:Show(); setToolboxIcon(window); dispatcher:RunLoop(); trackWindow:Hide(); renameWindow:Hide(); configWindow:Hide(); window:Hide(); M.projectWatch.clock:Stop();syncStop(); syncWindow:Hide(); M.restore_toolbox_icons()
