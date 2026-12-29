-- Windows / DaVinci Resolve Studio. Run from Workspace > Scripts > Utility.
-- Shared Resolve operations; mutations are invoked by explicit bridge commands.
local M = {}
local ffi = require('ffi')
pcall(ffi.cdef, [[
int MultiByteToWideChar(unsigned int, unsigned long, const char*, int, wchar_t*, int);
void* CreateFileW(const wchar_t*, unsigned long, unsigned long, void*, unsigned long, unsigned long, void*);
int WriteFile(void*, const void*, unsigned long, unsigned long*, void*);
int ReadFile(void*, void*, unsigned long, unsigned long*, void*);
int CloseHandle(void*);
int DeleteFileW(const wchar_t*);
int RemoveDirectoryW(const wchar_t*);
int MoveFileExW(const wchar_t*, const wchar_t*, unsigned long);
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
function M.delete_temp_dir(path)
    if type(path)~='string' or path=='' then return false end
    local ok,w=pcall(winpath,path)
    return ok and win.RemoveDirectoryW(w)~=0 or false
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
    local a,b = s:match('^%s*(%d+)%s*/%s*(%d+)%s*$')
    local f
    if a and tonumber(b)>0 then f=tonumber(a)/tonumber(b)
    elseif not s:find('/',1,true) then
        local decimal,suffix=s:lower():match('^%s*(%d+%.?%d*)%s*(.-)%s*$')
        if ({['']=true,fps=true,df=true,ndf=true,p=true})[suffix] then f=tonumber(decimal) end
    end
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
local function timecode_rate(fps,drop)
    assert(type(fps)=='number' and fps>=1 and fps<1000,'时间码帧率无效')
    local nominal=math.floor(fps+0.5)
    if not drop then return nominal,0 end
    assert((nominal==30 or nominal==60) and math.abs(fps-nominal*1000/1001)<0.001,'丢帧时间码需要 29.97 或 59.94 fps')
    return nominal,nominal==30 and 2 or 4
end
function M.timecode_frame(text,fps)
    local h,m,s,sep,f=tostring(text):match('^(%d+):(%d%d):(%d%d)([:;])(%d%d%d?)$')
    assert(h,'无法读取时间码：'..tostring(text))
    h,m,s,f=tonumber(h),tonumber(m),tonumber(s),tonumber(f)
    local nominal,skip=timecode_rate(fps,sep==';')
    assert(m<60 and s<60 and f<nominal,'时间码超出帧率范围')
    assert(skip==0 or m%10==0 or s~=0 or f>=skip,'该帧号在丢帧时间码中不存在')
    local minutes=h*60+m
    return (minutes*60+s)*nominal+f-skip*(minutes-math.floor(minutes/10))
end
function M.frame_timecode(frame,fps,drop)
    assert(type(frame)=='number' and frame>=0 and frame%1==0,'时间码位置必须为非负整数帧')
    local nominal,skip=timecode_rate(fps,drop)
    if skip>0 then
        local shortMinute=nominal*60-skip
        local tenMinutes=nominal*600-skip*9
        local rest=frame%tenMinutes
        frame=frame+skip*(9*math.floor(frame/tenMinutes)+math.max(0,math.floor((rest-skip)/shortMinute)))
    end
    return string.format('%02d:%02d:%02d%s%02d',math.floor(frame/nominal/3600),math.floor(frame/nominal/60)%60,
        math.floor(frame/nominal)%60,drop and ';' or ':',frame%nominal)
end
function M.timeline_clock(t,fps)
    local origin=tonumber(t:GetStartFrame())
    assert(origin and origin%1==0,'无法确认时间线起始帧')
    local start=t:GetStartTimecode()
    local offset=M.timecode_frame(start,fps)-origin
    local drop=start:find(';',1,true)~=nil
    return {origin=origin,offset=offset,
        at=function(position) return M.frame_timecode(position+offset,fps,drop) end,
        position=function(timecode) return M.timecode_frame(timecode,fps)-offset end}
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
    local tracks = tonumber(timeline:GetTrackCount('subtitle'))
    assert(tracks and tracks >= 0 and tracks == math.floor(tracks), '无法读取字幕轨道数量，请检查达芬奇连接后重试')
    -- A timeline without subtitles is normal in a mixed batch, not an export failure.
    if tracks == 0 then return '', 0, 0, 0, 'no_subtitle_track' end
    assert(type(track) == 'number' and track >= 1 and track == math.floor(track), '字幕轨道编号无效')
    assert(track <= tracks, '所选第 '..track..' 条字幕轨不存在（该时间线共 '..tracks..' 条字幕轨），请调整字幕轨道后重试')
    local fps = M.fps(timeline:GetSetting('timelineFrameRate'))
    local origin = assert(tonumber(timeline:GetStartFrame()), '无法读取时间线起点')
    local items = timeline:GetItemListInTrack('subtitle', track)
    assert(type(items) == 'table', '无法读取字幕列表，请检查达芬奇连接后重试')
    local cues, skipped, kept = {}, 0, 0
    for _, item in ipairs(items) do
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
    if rh == invalid then win.DeleteFileW(p); error('文件已写入，但回读失败：' .. path) end
    local buffer = ffi.new('char[?]', #data + 1)
    local count = ffi.new('unsigned long[1]')
    local read = win.ReadFile(rh, buffer, #data + 1, count, nil) ~= 0
    win.CloseHandle(rh)
    if not (read and tonumber(count[0]) == #data and ffi.string(buffer,#data) == data) then
        win.DeleteFileW(p)
        error('文件回读校验失败：' .. path)
    end
    return true
end
pcall(ffi.cdef, [[
int CreateDirectoryW(const wchar_t*, void*);
void* ShellExecuteW(void*, const wchar_t*, const wchar_t*, const wchar_t*, const wchar_t*, int);
]])
local shell = ffi.load('shell32')
pcall(ffi.cdef, [[
typedef struct {
    unsigned long cbSize; unsigned long fMask; void* hwnd;
    const wchar_t* lpVerb; const wchar_t* lpFile; const wchar_t* lpParameters;
    const wchar_t* lpDirectory; int nShow; void* hInstApp; void* lpIDList;
    const wchar_t* lpClass; void* hkeyClass; unsigned long dwHotKey;
    void* hIcon; void* hProcess;
} XIAOLU_SHELLEXECUTEINFOW;
int ShellExecuteExW(XIAOLU_SHELLEXECUTEINFOW*);
unsigned long WaitForSingleObject(void*, unsigned long);
]])
local exportProcesses={}
function M.export_worker_state(job)
    local handle=exportProcesses[job]
    if M.exists(job..'\\finished.txt') or M.exists(job..'\\完成标记.txt') then
        if handle then win.CloseHandle(handle);exportProcesses[job]=nil end
        return 'finished'
    end
    if M.exists(job..'\\worker-ended.txt') then
        if handle then win.CloseHandle(handle);exportProcesses[job]=nil end
        return 'interrupted'
    end
    if not handle then return 'unknown' end
    local state=tonumber(win.WaitForSingleObject(handle,0))
    if state==258 then return 'running' end
    if state==0 then win.CloseHandle(handle);exportProcesses[job]=nil;return 'interrupted' end
    return 'unknown'
end
local scriptdir = debug.getinfo(1,'S').source:sub(2):match('^(.*)[/\\]')
local OBJECT_MT={}
function M.object(t)
    return setmetatable(t or {},OBJECT_MT)
end
function M.json(value)
    if type(value)=='string' then
        return '"' .. value:gsub('[%z\1-\31\\"]', function(c)
            if c=='"' then return '\\"' end
            if c=='\\' then return '\\\\' end
            return string.format('\\u%04x', c:byte())
        end) .. '"'
    end
    if type(value)=='number' then
        assert(value==value and value~=math.huge and value~=-math.huge,'不支持的清单数值')
        return tostring(value)
    end
    if type(value)=='boolean' then return tostring(value) end
    if type(value)=='table' then
        local out={}
        if getmetatable(value)==OBJECT_MT then
            for k,v in pairs(value) do out[#out+1]=M.json(type(k)=='string' and k or tostring(k))..':'..M.json(v) end
            return '{' .. table.concat(out,',') .. '}'
        end
        local count,maxIndex,hasNonArrayKey=0,0,false
        for k in pairs(value) do
            count=count+1
            if type(k)=='number' and k>=1 and math.floor(k)==k then
                if k>maxIndex then maxIndex=k end
            else
                hasNonArrayKey=true
            end
        end
        if count==0 then return '[]' end
        if not hasNonArrayKey and maxIndex==count then
            for i=1,count do out[i]=M.json(value[i]) end
            return '[' .. table.concat(out,',') .. ']'
        end
        for k,v in pairs(value) do out[#out+1]=M.json(type(k)=='string' and k or tostring(k))..':'..M.json(v) end
        return '{' .. table.concat(out,',') .. '}'
    end
    error('不支持的清单类型')
end
local stillTypes={exr=true,dpx=true,cin=true,png=true,jpg=true,jpeg=true,tif=true,tiff=true,bmp=true}
function M.source_file(item)
    local media=item:GetMediaPoolItem()
    if not media then return nil,'无独立源文件，未单独复制。调整片段、标题或生成器通常无需复制源文件；复合内容及外部依赖仍需核对' end
    local props=media:GetClipProperty() or {}
    local source=props['File Path']
    if type(source)~='string' or source=='' then return nil,'没有可复制的源路径：复合/多机位/嵌套内容需用原生媒体管理检查' end
    local ext=source:lower():match('%.([^.]+)$') or ''
    if source:match('%[%d+%-%d+%]') or source:match('%%0?%d*d') or source:find('##',1,true)
       or (stillTypes[ext] and (tonumber(props['Frames']) or 0)>1) then
        return nil,'检测到图像序列，未按单帧复制；请用原生媒体管理导出整段序列'
    end
    return source
end
function M.media(timeline)
    local files,issues,nested={},{},false
    for _,kind in ipairs({'video','audio'}) do
        for track=1,timeline:GetTrackCount(kind) do
            for _,item in ipairs(M.resolve_items(timeline:GetItemListInTrack(kind,track))) do
                local name=item:GetName() or '未命名片段'
                local ok,path,reason=pcall(M.source_file,item)
                if ok and path then
                    files[#files+1]={source=path,clip=name,track=kind..' '..track}
                else
                    if ok and reason and reason:find('没有可复制的源路径',1,true) then nested=true end
                    issues[#issues+1]={clip=name,track=kind..' '..track,reason=ok and reason or tostring(path),severity=ok and 'review' or 'error'}
                end
            end
        end
    end
    return {name=timeline:GetName(),files=files,issues=issues,nested=nested}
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
function M.mkdir_new(path)
    assert(win.CreateDirectoryW(winpath(path),nil)~=0,'无法新建输出文件夹：'..path..'，Windows '..tonumber(win.GetLastError()))
    return path
end
function M.delete_temp_file(path)
    assert(win.DeleteFileW(winpath(path))~=0,'无法清理本次临时设置文件：'..path)
end
function M.job(root,prefix)
    for i=1,999 do
        local path=join(root,(prefix or '_导出报告_')..os.date('%Y%m%d_%H%M%S')..'_'..i)
        if win.CreateDirectoryW(winpath(path),nil)~=0 then return path end
        local code=tonumber(win.GetLastError()); assert(code==183,'无法创建报告目录，Windows '..code)
    end
    error('无法创建报告目录')
end
function M.reserve(name,options)
    local base=M.basename(name)
    for i=1,10000 do
        local stem=base..(i==1 and '' or '__'..i)
        local paths,folders,seenFolders={},{},{}
        local occupied=false
        for _,key in ipairs({'drt','srt','media'}) do
            if options[key] then
                local inFolder=(key=='media') or (options[key..'InFolder']==true)
                if inFolder then
                    local folder=join(options[key..'Dir'],stem)
                    local folderKey=M.sync_key(folder)
                    if not seenFolders[folderKey] then
                        seenFolders[folderKey]=true
                        folders[#folders+1]=folder
                    end
                    paths[key]=key=='media' and folder or join(folder,stem..'.'..key)
                    paths[key..'Folder']=folder
                    if M.exists(folder) then occupied=true end
                else
                    paths[key]=join(options[key..'Dir'],stem..'.'..key)
                    if M.exists(paths[key]) then occupied=true end
                end
            end
        end
        if options.exactDeliveryNames and (occupied or i>1) then
            error('交付文件已存在或目录发生变化，已停止自动编号，请核对后重试：'..base)
        end
        if not occupied then
            local created={}
            local conflict=false
            for _,folder in ipairs(folders) do
                if win.CreateDirectoryW(winpath(folder),nil)~=0 then
                    created[#created+1]=folder
                else
                    local code=tonumber(win.GetLastError())
                    for j=#created,1,-1 do pcall(function() win.RemoveDirectoryW(winpath(created[j])) end) end
                    assert(code==183,'创建输出文件夹失败，Windows '..code)
                    conflict=true
                    break
                end
            end
            if not conflict then return stem,paths end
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
    if not ok then pcall(M.delete_temp_file,stage); error('DRT 导出文件为空') end
    -- The staging report is local even when the DRT belongs on another volume or NAS.
    -- COPY_ALLOWED | WRITE_THROUGH, without REPLACE_EXISTING.
    assert(win.MoveFileExW(winpath(stage),winpath(destination),10)~=0,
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
-- Resolve Lua lists can include __flags and have holes. A failed read is
-- different from an empty track, particularly before a timeline write.
function M.resolve_items(list)
    assert(type(list)=='table','无法读取达芬奇对象列表，请刷新后重试')
    local keys,items={},{}
    for key,item in pairs(list) do
        if type(key)=='number' then
            assert(key>=1 and key%1==0 and (type(item)=='table' or type(item)=='userdata'),'达芬奇对象列表包含无效条目')
            keys[#keys+1]=key
        end
    end
    table.sort(keys)
    for _,key in ipairs(keys) do items[#items+1]=list[key] end
    return items
end
function M.track_flags(timeline,kind,index)
    local enabled=timeline:GetIsTrackEnabled(kind,index)
    local locked=timeline:GetIsTrackLocked(kind,index)
    assert(type(enabled)=='boolean' and type(locked)=='boolean','无法确认轨道开关或锁定状态，请刷新后重试')
    return {enabled=enabled,locked=locked}
end
function M.require_writable_track(timeline,kind,index)
    local flags=M.track_flags(timeline,kind,index)
    local label=({video='V',audio='A',subtitle='ST'})[kind]..index
    assert(flags.enabled,label..' 已禁用')
    assert(not flags.locked,label..' 已锁定')
end
local audioRoleNames={
    {'对白',{'对白','台词','对话','配音','人声'},{'dialogue','dialog','voice','dx','vo'}},
    {'环境音',{'环境','氛围'},{'ambience','ambient','amb','atmos'}},
    {'背景音乐',{'音乐','配乐'},{'bgm','music','mx'}},
    {'普通音效',{'音效'},{'sfx','fx','effects'}}
}
function M.audio_role(name,index,overrides)
    local manual=type(overrides)=='table' and overrides[tostring(index)]
    if type(manual)=='string' and manual:find('%S') then return manual,'项目指定' end
    local s=tostring(name or ''):lower()
    if s:find('片尾音效',1,true) or s:find('定帧音效',1,true) or s:match('%f[%a]end[%s_%-]+sfx%f[%A]') then return '定帧音效','轨道名称' end
    local match=nil
    for _,def in ipairs(audioRoleNames) do
        local found=false
        for _,word in ipairs(def[2]) do if s:find(word,1,true) then found=true;break end end
        for _,word in ipairs(def[3]) do if s:match('%f[%a]'..word..'%f[%A]') then found=true;break end end
        if found then
            if match then return '未知','名称含多种角色' end
            match=def[1]
        end
    end
    if match then return match,'轨道名称' end
    return '未知','未指定'
end
local function sorted_folders(folder)
    local children={}
    for _,child in ipairs(M.resolve_items(folder:GetSubFolderList())) do
        children[#children+1]={folder=child,name=child:GetName()}
    end
    table.sort(children,function(a,b) return a.name<b.name end)
    return children
end
function M.catalog(project)
    local locations, warnings, folders = {}, {}, {}
    local function walk(folder,parts)
        local path=table.concat(parts,' / ')
        folders[#folders+1]={folder=folder,path=path,folderId=identity(folder)}
        for _,clip in ipairs(folder:GetClipList() or {}) do
            local id=identity(clip)
            if id then
                if locations[id] then locations[id].ambiguous=true
                else locations[id]={path=path,folder=folder} end
            end
        end
        for _,child in ipairs(sorted_folders(folder)) do
            local nextparts={}; for _,p in ipairs(parts) do nextparts[#nextparts+1]=p end
            nextparts[#nextparts+1]=child.name
            walk(child.folder,nextparts)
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
    return entries,warnings,folders
end

function M.selected_timelines(project,ids,withFolders)
    assert(type(ids)=='table' and #ids>0,'请至少勾选一条时间线')
    local positions,result={},{}
    for i,id in ipairs(ids) do
        assert(type(id)=='string' and id~='','时间线标识无效，请刷新列表')
        assert(not positions[id],'时间线重复')
        positions[id]=i
    end
    if withFolders then
        for _,entry in ipairs(M.catalog(project)) do
            local pos=positions[entry.timelineId]
            if pos then result[pos]=entry end
        end
    else
        for i=1,project:GetTimelineCount() do
            local timeline=project:GetTimelineByIndex(i)
            local id=identity(timeline)
            local pos=positions[id]
            if pos then
                local name=timeline:GetName()
                result[pos]={timeline=timeline,timelineId=id,index=i,name=name,outputName=M.basename(name)}
            end
        end
    end
    for i=1,#ids do assert(result[i],'时间线已变更，请刷新') end
    return result
end

function M.prepare(timeline,options,resolve,job,index,entry)
    local stem,paths=M.reserve(entry and entry.outputName or timeline:GetName(),options)
    local plan={name=timeline:GetName(),outputName=stem,sourceFolder=entry and entry.sourceFolder or '',
        timelineIndex=entry and entry.index or index,timelineId=entry and entry.timelineId or '',folder=paths.media or '',
        files={},issues={},exports=M.object({})}
    if options.drt then
        local ok,message=pcall(M.drt,timeline,resolve,join(job,'timeline_'..index..'.drt'),paths.drt)
        plan.exports.drt={status=ok and 'ok' or 'failed',path=paths.drt,message=tostring(message)}
    end
    if options.srt then
        local mode=options.keepBlank and '保留空字幕' or '去除空字幕'
        local ok,data,count,skipped,kept,reason=pcall(M.srt,timeline,options.track,options.keepBlank)
        if not ok then
            plan.exports.srt={status='failed',path=paths.srt,message=tostring(data),mode=mode}
        elseif count==0 then
            if options.srtInFolder and paths.srtFolder then
                local sk=M.sync_key(paths.srtFolder)
                local shared=(options.media and paths.mediaFolder and M.sync_key(paths.mediaFolder)==sk)
                    or (options.drt and paths.drtFolder and M.sync_key(paths.drtFolder)==sk)
                if not shared then pcall(function() win.RemoveDirectoryW(winpath(paths.srtFolder)) end) end
            end
            plan.exports.srt={status='skipped',path='',message=reason=='no_subtitle_track'
                and '时间线没有字幕轨，已跳过 SRT 导出'
                or ('没有有效字幕，未生成 SRT；跳过 '..skipped..' 条空白占位'),skipped=skipped,kept=kept,count=0,mode=mode}
        else
            local wrote,result=pcall(M.write_new,paths.srt,data)
            plan.exports.srt={status=(wrote and result) and 'ok' or 'failed',path=paths.srt,
                message=(wrote and result) and ('已导出 '..count..' 条；保留 '..kept..' 条空白占位；去除 '..skipped..' 条空白占位')
                    or (wrote and '同名文件已存在，未覆盖' or tostring(result)),count=count,skipped=skipped,kept=kept,mode=mode}
        end
    end
    if options.media then
        local ok,media=pcall(M.media,timeline)
        if ok then
            plan.files=media.files; plan.issues=media.issues
            if options.delivery and media.nested then
                local drt=plan.exports.drt
                if drt and drt.status=='ok' then plan.nestedDrt=drt.path
                else
                    local path=join(job,'nested_'..index..'.drt')
                    local exported,reason=pcall(function() assert(timeline:Export(path,resolve.EXPORT_DRT),'临时 DRT 导出失败') end)
                    if exported then plan.nestedDrt=path;plan.temporaryDrt=true
                    else plan.issues[#plan.issues+1]={severity='error',clip=plan.name,track='',reason='无法核查复合素材：'..tostring(reason)} end
                end
            end
        else plan.issues={{clip=timeline:GetName(),track='',reason='素材清单读取失败：'..tostring(media),severity='error'}} end
    end
    return plan
end
-- A DRT may contain paths from before a relink. Only trust current pool
-- locations, never open an arbitrary path taken from the archived XML.
function M.delivery_pool(project,plans)
    local needed=false
    for _,plan in ipairs(plans) do if plan.nestedDrt then needed=true end end
    if not needed then return end
    local result={}
    local function walk(folder)
        for _,clip in ipairs(M.resolve_items(folder:GetClipList())) do
            local ok=pcall(function()
                local props=clip:GetClipProperty() or {}
                local path=props['File Path']
                if type(path)~='string' or path=='' then return end
                local ext=path:lower():match('%.([^.]+)$') or ''
                if path:match('%[%d+%-%d+%]') or path:match('%%0?%d*d') or path:find('##',1,true)
                   or (stillTypes[ext] and (tonumber(props.Frames) or 0)>1) then return end
                local id=identity(clip)
                if id then result[#result+1]={id=id:gsub('^%w+:',''),source=path} end
            end)
        end
        for _,sub in ipairs(M.resolve_items(folder:GetSubFolderList())) do walk(sub) end
    end
    walk(project:GetMediaPool():GetRootFolder())
    return result
end
function M.start_worker(plans,options,job)
    assert(scriptdir,'无法定位复制组件，请重新安装完整工具包')
    local helper=join(scriptdir,'BatchMediaCopy.ps1')
    assert(M.exists(helper),'缺少 BatchMediaCopy.ps1，请完整安装新版')
    local manifest=join(job,'任务.json')
    local encoded=os.getenv('XIAOLU_APP_EXE_UTF8') or ''
    local notifyExecutable=encoded~='' and not encoded:find('[^%x]') and #encoded%2==0 and encoded:gsub('%x%x',function(byte) return string.char(tonumber(byte,16)) end) or nil
    local data={schema=3,notifyExecutable=notifyExecutable,output=options.media and options.mediaDir or '',copyMedia=options.media,timelines=plans,delivery=options.delivery,pool=options.deliveryPool}
    assert(M.write_new(manifest,M.json(data)))
    assert(M.write_new(join(job,'进度.txt'),'时间线和字幕处理完毕，正在启动素材复制及结果汇总…'))
    local args='-NoProfile -ExecutionPolicy Bypass -File "'..helper..'" -Manifest "'..manifest..'"'
    if options.delivery then args=args..' -NoNotify' end
    local exe=(os.getenv('WINDIR') or 'C:\\Windows')..'\\System32\\WindowsPowerShell\\v1.0\\powershell.exe'
    local verb,file,parameters=wide('open'),wide(exe),wide(args)
    local info=ffi.new('XIAOLU_SHELLEXECUTEINFOW');info.cbSize=ffi.sizeof(info);info.fMask=0x140
    info.lpVerb=verb;info.lpFile=file;info.lpParameters=parameters;info.nShow=0
    assert(shell.ShellExecuteExW(info)~=0 and info.hProcess~=nil,'无法启动复制组件；时间线与字幕结果已保存在任务清单')
    exportProcesses[job]=info.hProcess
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
local audio_render_formats={aac=true,aif=true,aiff=true,flac=true,m4a=true,mp3=true,ogg=true,wav=true,wave=true}
local function preset_uses_timeline_resolution(xml)
    local explicit=xml:match('<UseTimelineResolution>%s*(%w+)%s*</UseTimelineResolution>')
    if explicit then return explicit~='false' and explicit~='0' end
    local blob=xml:match('<FieldsBlob>(.-)</FieldsBlob>')
    if not blob then return true end
    blob=blob:gsub('%s',''):lower()
    -- Resolve stores extended settings as a versioned Qt data stream in this field.
    -- Keep native sizing if the stream or the flag's type is unrecognized.
    if #blob<16 or #blob%2~=0 or blob:find('[^%x]') or blob:sub(1,8)~='00000001' then return true end
    local key=('UseTimelineResolution'):gsub('.',function(c) return ('00%02x'):format(c:byte()) end)
    local start,finish=blob:find(key,17,true)
    if not start then return false end
    if blob:sub(start-8,start-1)~='0000002a' or blob:sub(finish+1,finish+10)~='0000000100' then return true end
    return blob:sub(finish+11,finish+12)~='00'
end
local function custom_render_size(resolve,preset,tempRoot)
    if not resolve or not resolve.ExportRenderPreset then return end
    assert(M.basename(preset)==preset,'渲染预设名称无法用于临时校验：'..preset)
    local dir=M.job(tempRoot or assert(os.getenv('TEMP')),'XiaoluRenderPreset_')
    local path=join(dir,preset..'.xml')
    local ok,size=pcall(function()
        -- Resolve exports user presets. Built-in presets return false and use native loading.
        if resolve:ExportRenderPreset(preset,dir)~=true then return end
        local xml=M.read_text(path)
        local function field(name) return xml:match('<'..name..'>%s*(.-)%s*</'..name..'>') end
        local format=field('RecordFormatType')
        -- Timeline resolution can also store a width/height and FormatOption=-1.
        if not format or audio_render_formats[format:lower()] or field('FormatOption')~='-1'
            or field('RenderAtSourceResolution')~='false' or preset_uses_timeline_resolution(xml) then return end
        local width,height=tonumber(field('FormatWidth')),tonumber(field('FormatHeight'))
        assert(width and width>0 and width%1==0 and height and height>0 and height%1==0,
            '预设的自定义分辨率无效')
        return {width=width,height=height}
    end)
    local cleaned,cleanupError=pcall(function()
        if M.exists(path) then M.delete_temp_file(path) end
        assert(M.delete_temp_dir(dir),'无法清理临时预设目录')
    end)
    assert(ok and cleaned,'无法核对渲染预设“'..preset..'”：'..tostring(ok and cleanupError or size))
    return size
end
local function check_render_size(job,size)
    if not size or job.IsExportVideo==false then return end
    local width,height=tonumber(job.FormatWidth),tonumber(job.FormatHeight)
    assert(width==size.width and height==size.height,
        '队列分辨率与预设不符（预设 '..size.width..'×'..size.height..'，队列 '
        ..tostring(width or '?')..'×'..tostring(height or '?')..'）')
end
local singleFileFormats={mp4=true,mov=true,mxf=true,wav=true,avi=true,mkv=true,webm=true,m4v=true,
    aif=true,aiff=true,mp3=true,aac=true,m4a=true,flac=true}
local function render_path(folder,name)
    if type(folder)~='string' or folder=='' or type(name)~='string' or name~=M.basename(name) then return nil end
    local ext=name:lower():match('%.(%w+)$')
    if not singleFileFormats[ext] then return nil end
    return join(folder,name)
end
-- Each confirmed replacement renders under its final filename on the same volume.
-- The token links the queue job to a local receipt even after the toolbox restarts.
local stagePrefix='.xiaolu-render-'
local function stage_parent(folder)
    if type(folder)~='string' then return end
    local path=folder:gsub('/','\\'):gsub('\\+$','')
    local parent,token=path:match('^(.*)\\%.xiaolu%-render%-(%x+)$')
    if parent and #token==32 then return parent,token end
end
M.render_stage_parent=stage_parent
local function new_render_stage(target)
    pcall(ffi.cdef,'long CoCreateGuid(void*);')
    local bytes=ffi.new('unsigned char[16]')
    assert(ffi.load('ole32').CoCreateGuid(bytes)==0,'无法分配本次覆盖任务编号')
    local parts={};for i=0,15 do parts[#parts+1]=('%02x'):format(bytes[i]) end
    local token=table.concat(parts)
    return M.mkdir_new(join(target,stagePrefix..token)),token
end
local function render_outputs(jobs)
    local index={}
    for _,job in pairs(jobs) do
        if type(job)=='table' then
            local path=render_path(job.TargetDir,job.OutputFilename)
            if path then
                local key=M.sync_key(path)
                index[key]=index[key] or {};index[key][#index[key]+1]=job.JobId or job.JobID or job.jobId or ''
                local parent=stage_parent(job.TargetDir)
                if parent then
                    key=M.sync_key(join(parent,job.OutputFilename))
                    index[key]=index[key] or {};index[key][#index[key]+1]=job.JobId or job.JobID or job.jobId or ''
                end
            end
        end
    end
    return index
end
local function check_render_queue_path(project,index,path,ownId)
    if not path then return end
    for _,id in ipairs(index[M.sync_key(path)] or {}) do
        if id~=ownId then
            local ok,st=pcall(function() return project:GetRenderJobStatus(id) end)
            local status=ok and type(st)=='table' and tostring(st.JobStatus):lower() or ''
            local finished=({complete=true,completed=true,failed=true,cancelled=true,canceled=true,['完成']=true,['已完成']=true,['失败']=true,['已取消']=true,['取消']=true})[status]
            assert(finished,'队列已有相同输出的任务，请先核对队列：'..path)
        end
    end
end
local function render_file_signature(path)
    local item=ffi.new('BTE_SYNC_FINDDATA[1]')
    local handle=win.FindFirstFileW(winpath(path),item)
    if handle==invalid then
        local code=tonumber(win.GetLastError())
        if code==2 or code==3 then return nil end
        error('无法核对渲染文件，Windows '..code..'：'..path)
    end
    win.FindClose(handle)
    local f=item[0]
    assert(bit.band(f.attributes,16)==0,'同名目标是文件夹：'..path)
    return table.concat({tonumber(f.sizeHigh),tonumber(f.sizeLow),tonumber(f.written.high),
        tonumber(f.written.low),tonumber(f.created.high),tonumber(f.created.low)},':')
end
local function check_render_path(project,index,path,ownId,signature)
    if not path then return end
    check_render_queue_path(project,index,path,ownId)
    if signature then
        assert(render_file_signature(path)==signature,'已确认覆盖的文件发生变化，请重新核对：'..path)
    else
        assert(not M.exists(path),'渲染输出已存在，请重新确认：'..path)
    end
end
function M.finish_render_replacement(project,projectId,job,root,decode,guard,jobs)
    local parent,token=stage_parent(job.TargetDir)
    if not token or not root then return 'untracked' end
    local ticket=join(root,token..'.json')
    if not M.exists(ticket) then return 'untracked' end
    local receipt=decode(M.read_text(ticket))
    local id=job.JobId or job.JobID or job.jobId
    if receipt.projectId~=projectId or receipt.jobId~=id then return 'untracked' end
    local source=render_path(job.TargetDir,job.OutputFilename)
    local destination=render_path(parent,job.OutputFilename)
    assert(source and destination and M.sync_key(source)==M.sync_key(receipt.source)
        and M.sync_key(destination)==M.sync_key(receipt.path),'覆盖任务的队列路径已改变，请核对：'..receipt.source)
    local status=project:GetRenderJobStatus(id) or {}
    local state=tostring(status.JobStatus or ''):lower()
    if ({failed=true,cancelled=true,canceled=true,['失败']=true,['取消']=true,['已取消']=true})[state] then
        return 'paused','渲染未完成，已保留原文件：'..destination
    end
    local complete=({complete=true,completed=true,['完成']=true,['已完成']=true})[state]
    local percent=tonumber(status.CompletionPercentage)
    if not complete or (percent and percent<100) then return 'waiting' end
    if guard then guard() end
    local ready=join(root,token..'.ready')
    local original=render_file_signature(destination)
    local staged=render_file_signature(source)
    if not staged and M.exists(ready) and original==M.read_text(ready) then
        -- The process stopped after the rename and before the receipt was cleared.
    else
        assert(original==receipt.signature,'确认后原文件已变化。新渲染保留在：'..source)
        assert(staged and not staged:match('^0:0:'),'暂未读到完整的新渲染：'..source)
        check_render_queue_path(project,render_outputs(jobs or assert(project:GetRenderJobList(),'无法核对渲染队列')),destination,id)
        local file=win.CreateFileW(winpath(source),0x80000000,5,nil,3,0x80,nil)
        assert(file~=invalid,'等待新渲染文件写入结束：'..source)
        local ok,err=pcall(function()
            staged=render_file_signature(source)
            assert(staged and not staged:match('^0:0:'),'新渲染文件为空：'..source)
            if M.exists(ready) and M.read_text(ready)~=staged then M.delete_temp_file(ready) end
            if not M.exists(ready) then assert(M.write_new(ready,staged),'无法记录本次渲染结果') end
            if guard then guard() end
            assert(render_file_signature(destination)==receipt.signature,'确认后原文件已变化。新渲染保留在：'..source)
            -- Same-volume replace and write-through. Never remove the original first.
            if win.MoveFileExW(winpath(source),winpath(destination),9)==0 then
                error('替换成片失败，Windows '..tonumber(win.GetLastError())..'。新渲染保留在：'..source)
            end
        end)
        win.CloseHandle(file)
        if not ok then error(err,0) end
    end
    M.delete_temp_file(ticket)
    if M.exists(ready) then M.delete_temp_file(ready) end
    local cleared=M.delete_temp_dir(job.TargetDir)
    return 'done','已覆盖成片：'..destination..(cleared and '' or '　附加输出保留在：'..job.TargetDir)
end
local function current_render_extension(project)
    local ok,fmt=pcall(function() return project:GetCurrentRenderFormatAndCodec() end)
    if not ok or type(fmt)~='table' then return nil end
    local format=tostring(fmt.format):lower()
    if singleFileFormats[format] then return format end
    local found,formats=pcall(function() return project:GetRenderFormats() end)
    if found and type(formats)=='table' then
        for label,extension in pairs(formats) do
            local ext=tostring(extension):lower()
            if tostring(label):lower()==format and singleFileFormats[ext] then return ext end
        end
    end
end
local function render_call(name,fn)
    if not M.sync_trace then return fn() end
    local started=M.sync_milliseconds()
    M.sync_trace('render_call_begin',{api=name})
    local ok,value=pcall(fn)
    M.sync_trace('render_call_end',{api=name,elapsedMs=M.sync_milliseconds()-started,ok=ok and value~=nil and value~=false})
    if not ok then error(value,0) end
    return value
end
-- Sleep in the external worker. Recheck live state after every settling gap.
local function render_ready(project,timelineId,check,cancelled,ms)
    M.wait_milliseconds(ms)
    if check then check() end
    assert(not cancelled or not cancelled(),'渲染任务已取消')
    assert(project:IsRenderingInProgress()==false,'正在渲染或无法确认渲染状态')
    if timelineId then assert(identity(project:GetCurrentTimeline())==timelineId,'目标时间线已变化') end
end
local function load_render_preset(project,preset,timelineId,check,cancelled)
    local function load() return project:LoadRenderPreset(preset) end
    if render_call('LoadRenderPreset',load)==true then return end
    -- Resolve can reject the first load after a timeline switch. No job exists at this step.
    render_ready(project,timelineId,check,cancelled,250)
    assert(timelineId,'目标时间线已变化')
    assert(render_call('LoadRenderPreset',load)==true,'无法加载渲染预设：'..preset)
end
local function confirm_render_job(project,id,check)
    -- Only retry the read. A missing/late reply never authorizes a second add.
    for _,delay in ipairs({100,200,400}) do
        M.wait_milliseconds(delay)
        if check then check() end
        local list=render_call('GetRenderJobList',function() return project:GetRenderJobList() end)
        if type(list)=='table' then
            for _,job in pairs(list) do
                if type(job)=='table' and (job.JobId==id or job.JobID==id or job.jobId==id) then return list end
            end
        end
    end
end
local function review_render_outputs(project,entries,configs,accepted,check,cancelled)
    local approvals,approved,conflicts,seen,formats={},{},{},{},{}
    for _,file in ipairs(accepted) do
        approvals[M.sync_key(file.path)]=file
    end
    local jobs=assert(project:GetRenderJobList(),'无法读取现有渲染队列')
    local index=render_outputs(jobs)
    for _,config in ipairs(configs) do
        if check then check() end
        if cancelled and cancelled() then return nil,{} end
        if config.target and config.target~='' then
            if formats[config.preset]==nil then
                local current=identity(project:GetCurrentTimeline())
                load_render_preset(project,config.preset,current,check,cancelled)
                render_ready(project,current,check,cancelled,100)
                local ok,mode=pcall(function() return project:GetCurrentRenderMode() end)
                formats[config.preset]={ext=current_render_extension(project),single=ok and tonumber(mode)==1}
            end
            local ext=formats[config.preset].ext
            if ext then
                for _,entry in ipairs(entries) do
                    if cancelled and cancelled() then return nil,{} end
                    local path=render_path(config.target,(entry.outputName or M.basename(entry.name))..'.'..ext)
                    if path then
                        local key=M.sync_key(path)
                        assert(not seen[key],'本批有多个任务写入同一个文件，请调整渲染目录：'..path)
                        seen[key]=true
                        check_render_queue_path(project,index,path)
                        local signature=render_file_signature(path)
                        if signature then
                            assert(formats[config.preset].single,'请使用单个片段渲染模式以覆盖指定文件：'..path)
                            local file={path=path,signature=signature,timelineId=entry.timelineId,name=entry.name,preset=config.preset}
                            conflicts[#conflicts+1]=file
                            local ok=approvals[key]
                            if ok and ok.signature==signature and ok.timelineId==file.timelineId and ok.preset==file.preset then
                                approved[key]=file
                            end
                        end
                    end
                end
            end
        end
    end
    for _,file in ipairs(conflicts) do
        if not approved[M.sync_key(file.path)] then
            return {gateStatus='existingFiles',conflicts=conflicts,message='渲染目录有 '..#conflicts..' 个同名文件。'}
        end
    end
    return nil,approved
end
local function restore_render_timeline(project,original,check)
    if not original then return end
    local ok,err=pcall(function()
        if check then check() end
        local originalId=identity(original)
        if not originalId or identity(project:GetCurrentTimeline())~=originalId then
            assert(project:IsRenderingInProgress()==false,'正在渲染或无法确认渲染状态')
            assert(render_call('SetCurrentTimeline',function() return project:SetCurrentTimeline(original) end)==true,'无法恢复原来的当前时间线')
            M.wait_milliseconds(160)
            if check then check() end
            if originalId then assert(identity(project:GetCurrentTimeline())==originalId,'原时间线选择未恢复') end
        end
    end)
    if not ok then return '无法恢复原来的当前时间线：'..tostring(err) end
end
function M.queue_render(project,entries,preset,target,onResult,context)
    context=context or {}
    if context.check then context.check() end
    if not context.validated then
        assert(not project:IsRenderingInProgress(),'正在渲染，请等待渲染结束后再添加任务')
        assert(#entries>0,'请至少勾选一条时间线')
        local found=false
        for _,name in ipairs(M.render_presets(project)) do if name==preset then found=true end end
        assert(found,'请选择现有渲染预设；预设已变更时请刷新预设')
        if target and target~='' then
            local exists,isdir=M.exists(target); assert(exists and isdir,'渲染输出目录不存在：'..target)
        end
    end
    local original
    if not context.deferRestore then original=project:GetCurrentTimeline() end
    local results={}
    local outputs=context.outputs or {}
    if not outputs.index then
        local jobs=project:GetRenderJobList()
        assert(type(jobs)=='table','无法读取现有渲染队列')
        outputs.index=render_outputs(jobs)
    end
    local ok,err=pcall(function()
        for _,entry in ipairs(entries) do
            if context.cancelled and context.cancelled() then results.stopped=true;break end
            if context.check then context.check() end
            local result={name=entry.name,sourceFolder=entry.sourceFolder,timelineId=entry.timelineId,
                timelineIndex=entry.index,preset=preset,status='failed'}
            local approvedPath,approvedSignature,stage,stageToken
            local outputName=context.overwrites and (entry.outputName or M.basename(entry.name)) or entry.name
            local added,message=pcall(function()
                assert(not project:IsRenderingInProgress(),'正在渲染，请等待渲染结束后再添加任务')
                local targetId=assert(identity(entry.timeline),'无法确认目标时间线，请刷新列表')
                if identity(project:GetCurrentTimeline())~=targetId then
                    assert(not context.currentOnly,'当前时间线已改变，本次任务已停止')
                    assert(render_call('SetCurrentTimeline',function() return project:SetCurrentTimeline(entry.timeline) end)==true,'无法切换到该时间线')
                    render_ready(project,targetId,context.check,context.cancelled,160)
                end
                load_render_preset(project,preset,targetId,context.check,context.cancelled)
                render_ready(project,targetId,context.check,context.cancelled,100)
                if target and target~='' then
                    local ext=current_render_extension(project)
                    if context.requireOutput then
                        assert(tonumber(project:GetCurrentRenderMode())==1,'交付预设需要使用“单个片段”渲染模式：'..preset)
                    end
                    if ext then
                        local path=render_path(target,outputName..'.'..ext)
                        local file=path and context.overwrites and context.overwrites[M.sync_key(path)]
                        if file and file.timelineId==entry.timelineId and file.preset==preset then
                            assert(tonumber(project:GetCurrentRenderMode())==1,'覆盖指定文件需要使用单个片段渲染模式：'..preset)
                            approvedPath=path;approvedSignature=file.signature
                        end
                        check_render_path(project,outputs.index,path,nil,approvedSignature)
                    end
                end
                local settings={CustomName=outputName,SelectAllFrames=true}
                if target and target~='' then settings.TargetDir=target end
                if approvedPath then
                    assert(context.replacementRoot and context.projectId,'缺少覆盖任务记录目录')
                    stage,stageToken=new_render_stage(target)
                    settings.TargetDir=stage
                end
                if context.size then
                    settings.FormatWidth=context.size.width;settings.FormatHeight=context.size.height
                    result.expectedSize=context.size
                end
                assert(render_call('SetRenderSettings',function() return project:SetRenderSettings(settings) end)==true,'达芬奇未接受渲染目录、文件名或范围：'..tostring(settings.TargetDir or preset))
                render_ready(project,targetId,context.check,context.cancelled,80)
                local id=render_call('AddRenderJob',function() return project:AddRenderJob() end)
                assert(type(id)=='string' and id~='','添加渲染任务失败，请检查预设和输出目录')
                result.jobId=id
                local verified,list=pcall(confirm_render_job,project,id,context.check)
                assert(verified and type(list)=='table','任务已添加，但无法读取队列确认；任务 ID：'..id)
                outputs.index=render_outputs(list)
                for _,job in pairs(list) do
                    if type(job)=='table' and (job.JobId==id or job.JobID==id or job.jobId==id) then
                        check_render_size(job,context.size)
                        local path=render_path(job.TargetDir,job.OutputFilename)
                        if context.requireOutput then
                            assert(path and M.sync_key(job.TargetDir)==M.sync_key(target),
                                '无法确认单文件交付输出，请检查预设及队列中的目标文件')
                        end
                        if approvedPath then
                            local expected=join(stage,approvedPath:match('[^\\/]+$'))
                            assert(path and M.sync_key(path)==M.sync_key(expected),'队列输出与确认的暂存文件不一致：'..approvedPath)
                            check_render_path(project,outputs.index,approvedPath,id,approvedSignature)
                            result.finalPath=approvedPath;result.overwriteSignature=approvedSignature
                        end
                        result.outputPath=path
                        check_render_path(project,outputs.index,path,id)
                        if approvedPath then
                            assert(M.write_new(join(context.replacementRoot,stageToken..'.json'),M.json({
                                projectId=context.projectId,jobId=id,source=path,path=approvedPath,signature=approvedSignature})),
                                '无法保存覆盖任务，请重新核对')
                        end
                        return id
                    end
                end
                error('任务已添加，但队列中未能确认；任务 ID：'..id)
            end)
            if not added and approvedPath and result.jobId then
                local ok,removed=pcall(function()
                    if context.check then context.check() end
                    return not project:IsRenderingInProgress() and project:DeleteRenderJob(result.jobId)
                end)
                if ok and removed==true then result.jobId=nil;message=tostring(message)..'；已撤回这条覆盖任务。'
                else message=tostring(message)..'；请核对队列中的覆盖任务 '..result.jobId end
            end
            if not added and stage and not result.jobId then M.delete_temp_dir(stage) end
            if stage then
                local ok,restored=pcall(function()
                    if context.check then context.check() end
                    return not project:IsRenderingInProgress() and project:SetRenderSettings({TargetDir=target})
                end)
                if not ok or restored~=true then result.settingsWarning='达芬奇交付页仍可能显示暂存目录。' end
            end
            result.status=added and 'ok' or (result.jobId and 'unverified' or 'failed')
            result.message=added and ('已加入渲染列表：'..preset) or tostring(message)
            if result.settingsWarning then result.message=result.message..'　'..result.settingsWarning end
            results[#results+1]=result
            if onResult then onResult(entry,result) end
            if results.stopped then break end
        end
    end)
    local restoreError=restore_render_timeline(project,original,context.check)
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
function M.start_render_batch(project,results,expected,guard,verifyJob)
    assert(expected>0 and #results==expected,'本批任务数量未确认，不自动开始渲染')
    assert(not project:IsRenderingInProgress(),'已有渲染正在进行，本批任务已添加但未启动')
    local ids,seen={},{}
    local jobs=project:GetRenderJobList();assert(type(jobs)=='table','无法读取渲染队列，本批任务未启动')
    local outputs=render_outputs(jobs)
    local available={};for _,job in pairs(jobs) do if type(job)=='table' then available[job.JobId or job.JobID or job.jobId or '']=job end end
    for _,result in ipairs(results) do
        local id=result.jobId
        assert(result.status=='ok' and type(id)=='string' and id~='' and not seen[id] and available[id],'新增任务未全部确认，本批任务未启动')
        if verifyJob then verifyJob(result,available[id]) end
        check_render_size(available[id],result.expectedSize)
        local path=render_path(available[id].TargetDir,available[id].OutputFilename)
        if result.finalPath then
            assert(path and M.sync_key(path)==M.sync_key(result.outputPath),'队列中的覆盖路径已变化，本批任务未启动')
            check_render_path(project,outputs,result.finalPath,id,result.overwriteSignature)
        end
        check_render_path(project,outputs,path,id)
        seen[id]=true;ids[#ids+1]=id
    end
    -- Always supply explicit IDs; calling without IDs would render old queued jobs too.
    if guard then guard() end
    assert(render_call('StartRendering',function() return project:StartRendering(ids) end)==true,'达芬奇未接受开始渲染；任务已保留在队列中，请在达芬奇中检查后启动')
    return true
end
function M.queue_configs(project,entries,configs,onResult,check,cancelled,resolve,tempRoot,acceptedOverwrites,replacementRoot,projectId)
    if check then check() end
    M.render_validate(project,entries,configs)
    local original=project:GetCurrentTimeline()
    local results,warnings,stopped={},{},false
    local gate,overwrites
    if acceptedOverwrites then
        local ok,review,approved=pcall(review_render_outputs,project,entries,configs,acceptedOverwrites,check,cancelled)
        if not ok then review={gateStatus='outputConflict',message=tostring(review)} end
        gate,overwrites=review,approved
        if gate then return results,warnings,false,gate end
    end
    local ok,err=pcall(function()
        local sizes,outputs={},{}
        for _,config in ipairs(configs) do
            if cancelled and cancelled() then stopped=true;return end
            if check then check() end
            if sizes[config.preset]==nil then sizes[config.preset]=custom_render_size(resolve,config.preset,tempRoot) or false end
        end
        for _,config in ipairs(configs) do
            local batch=M.queue_render(project,entries,config.preset,config.target or '',function(entry,result)
                result.target=config.target or ''
                if onResult then onResult(entry,result) end
            end,{validated=true,deferRestore=true,check=check,cancelled=cancelled,size=sizes[config.preset],outputs=outputs,requireOutput=config.delivery==true,overwrites=overwrites,replacementRoot=replacementRoot,projectId=projectId})
            for _,result in ipairs(batch) do results[#results+1]=result end
            if batch.stopped then stopped=true;break end
        end
    end)
    local warning=restore_render_timeline(project,original,check)
    if cancelled and cancelled() then stopped=true end
    if not ok then error(tostring(err)..(warning and '；'..warning or ''),0) end
    if warning then warnings[#warnings+1]=warning end
    return results,warnings,stopped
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

function M.rename_plan(entries,options,copyNumbers)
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
            local value
            if copyNumbers then
                value=copyNumbers[i]
                assert(type(value)=='number' and value>=0 and value<=1000000000 and value==math.floor(value),'指定集数无效，请重新预览')
            else
                local start=assert(tonumber(options.start),'请输入有效起始编号')
                assert(start>=0 and start==math.floor(start) and start<=1000000000,'起始编号须为非负整数')
                value=start+i-1
            end
            local digits=assert(tonumber(options.digits),'请输入有效位数')
            assert(digits>=0 and digits<=10 and digits==math.floor(digits),'位数须为 0 至 10 的整数')
            local number=string.format('%0'..math.max(digits,1)..'d',value)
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
function M.rename_apply(project,plan,guard,onResult,context)
    if not (context and context.validated) then M.rename_validate(project,plan) end
    local results={}
    local total=#plan
    for i,entry in ipairs(plan) do
        if guard then guard() end
        local ok,message=pcall(function()
            if entry.newName==entry.oldName then return '未改变' end
            assert(entry.timeline:SetName(entry.newName)==true,'达芬奇拒绝改名')
            assert(entry.timeline:GetName()==entry.newName,'名称回读不一致')
            return '已改名'
        end)
        local item={entry=entry,ok=ok,message=tostring(message)}
        results[#results+1]=item
        if onResult then onResult(i,item,total) end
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
function M.track_switch_plan(enableText,disableText)
    local indices,targets={},{}
    for _,group in ipairs({{text=enableText,on=true},{text=disableText,on=false}}) do
        if tostring(group.text or ''):gsub('%s','')~='' then
            for _,index in ipairs(M.track_indices(group.text)) do
                assert(targets[index]==nil,'轨道 '..index..' 同时填写在开启和关闭范围，请移除重叠编号')
                targets[index]=group.on;indices[#indices+1]=index
            end
        end
    end
    assert(#indices>0,'请至少填写一组开启或关闭的轨道编号')
    table.sort(indices);return indices,targets
end
local timelineReadScopes={}
function M.read_timeline_batch(project,read,check)
    local key=assert(identity(project),'无法确认项目身份')
    if timelineReadScopes[key] then if check then check() end;return read() end
    if check then check() end
    local original=assert(project:GetCurrentTimeline(),'请先在达芬奇中打开一条时间线')
    local originalId=assert(identity(original),'无法确认原时间线身份')
    timelineReadScopes[key]=true
    local ok,result=pcall(read)
    timelineReadScopes[key]=nil
    local restored,err=pcall(function()
        if check then check() end
        if identity(project:GetCurrentTimeline())~=originalId then
            assert(project:SetCurrentTimeline(original)==true,'无法恢复原时间线')
            assert(identity(project:GetCurrentTimeline())==originalId,'原时间线选择未恢复')
        end
    end)
    assert(restored,'原时间线选择未恢复，请检查当前项目并重试：'..tostring(err or ''))
    if not ok then error(result,0) end
    return result
end
function M.read_timeline_context(project,timeline,read,check)
    return M.read_timeline_batch(project,function()
        if check then check() end
        local targetId=assert(identity(timeline),'无法确认目标时间线身份')
        if identity(project:GetCurrentTimeline())~=targetId then assert(project:SetCurrentTimeline(timeline)==true,'无法激活目标时间线以读取轨道状态') end
        assert(identity(project:GetCurrentTimeline())==targetId,'目标时间线尚未激活，请重试')
        local result=read()
        if check then check() end
        assert(identity(project:GetCurrentTimeline())==targetId,'读取时当前时间线发生变化，请重试')
        return result
    end,check)
end
function M.track_state(timeline,kind,indices,project,check)
    if project then return M.read_timeline_context(project,timeline,function() return M.track_state(timeline,kind,indices) end,check) end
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
function M.track_apply(project,entries,kind,indices,enabled,onResult,check)
    assert(#entries>0,'请先勾选时间线')
    assert(trackPrefix[kind] and #indices>0 and (type(enabled)=='boolean' or type(enabled)=='table'),'轨道参数无效')
    if type(enabled)=='table' then for _,index in ipairs(indices) do assert(type(enabled[index])=='boolean','轨道目标状态无效') end end
    assert(not project:IsRenderingInProgress(),'正在渲染，请在渲染结束后修改轨道')
    local originalTimeline=project:GetCurrentTimeline()
    -- The active timeline is already a live member of this project. WAV stems
    -- edit one freshly activated copy at a time, even in projects with many copies.
    local first=entries[1]
    if #entries==1 and first.timelineId and identity(originalTimeline)==first.timelineId then
        assert(identity(first.timeline)==first.timelineId,'时间线已变更，请刷新列表')
    else
        local live={}
        for i=1,project:GetTimelineCount() do local id=identity(project:GetTimelineByIndex(i)); if id then live[id]=true end end
        for _,entry in ipairs(entries) do assert(entry.timelineId and live[entry.timelineId],'时间线已变更，请刷新列表') end
    end
    local results,totals={},{changed=0,unchanged=0,missing=0,failed=0}
    local completed,fatal=pcall(function()
        for _,entry in ipairs(entries) do
            if check then check() end
            local result={entry=entry,details={},states={}}
            local switched,switchError=pcall(function()
                if identity(project:GetCurrentTimeline())~=entry.timelineId then project:SetCurrentTimeline(entry.timeline) end
                assert(identity(project:GetCurrentTimeline())==entry.timelineId,'无法切换到对应时间线')
            end)
            local countOk,count=pcall(function() return assert(tonumber(entry.timeline:GetTrackCount(kind)),'无法读取轨道数量') end)
            for _,index in ipairs(indices) do
                local label=trackPrefix[kind]..index
                local target=enabled;if type(enabled)=='table' then target=enabled[index] end
                local state={track=index,wanted=target};result.states[#result.states+1]=state
                local ok,status,message=pcall(function()
                    if check then check() end
                    assert(switched,track_error(switchError))
                    assert(countOk,count)
                    if index>count then return 'missing','不存在，已跳过' end
                    local original=entry.timeline:GetIsTrackEnabled(kind,index)
                    state.before=original
                    assert(type(original)=='boolean','无法读取原状态')
                    if original==target then state.after=original;return 'unchanged',target and '已是开启' or '已是关闭' end
                    state.setterReturned='exception'
                    local accepted=entry.timeline:SetTrackEnable(kind,index,target)
                    state.setterReturned=tostring(accepted)
                    if check then check() end
                    assert(identity(project:GetCurrentTimeline())==entry.timelineId,'音轨设置期间当前时间线已切换')
                    local actual=entry.timeline:GetIsTrackEnabled(kind,index);state.after=actual
                    assert(actual==target,accepted==false and '轨道开关接口返回失败，状态未改变' or '修改后的轨道状态未确认')
                    return 'changed',target and '已开启' or '已关闭'
                end)
                if not ok then message=track_error(status); status='failed' end
                state.status=status=='changed' and 'verified' or status;if status=='failed' then state.error=message end
                totals[status]=totals[status]+1
                result.details[#result.details+1]=label..'：'..message
            end
            if check then check() end
            result.message=table.concat(result.details,'；'); results[#results+1]=result
            if onResult then onResult(entry,result,#results,#entries) end
        end
    end)
    local restoreWarning=nil
    if originalTimeline and not timelineReadScopes[identity(project)] and identity(project:GetCurrentTimeline())~=identity(originalTimeline) then
        local restored=pcall(function()
            if check then check() end
            project:SetCurrentTimeline(originalTimeline)
            assert(identity(project:GetCurrentTimeline())==identity(originalTimeline))
        end)
        if not restored then restoreWarning='未能恢复原来的当前时间线' end
    end
    if not completed then error(track_error(fatal)..(restoreWarning and ('；'..restoreWarning) or '')) end
    return results,totals,restoreWarning
end


function M.track_add(project,entries,kind,count,audioType,placement,anchor,guard,onResult)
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
        local totalEntries=#entries
        for entryIndex,entry in ipairs(entries) do
            if guard then guard() end
            local result={entry=entry,details={}}
            local switched,switchError=pcall(function()
                if identity(project:GetCurrentTimeline())~=entry.timelineId then
                    project:SetCurrentTimeline(entry.timeline)
                end
                assert(identity(project:GetCurrentTimeline())==entry.timelineId,'无法切换到对应时间线')
            end)
            local initialCount=entry.timeline:GetTrackCount(kind)
            if placement~=0 and type(initialCount)=='number' and anchor>initialCount then
                totals.skipped=totals.skipped+count
                result.details[#result.details+1]=trackPrefix[kind]..anchor..' 不存在，已跳过'
            else
            for number=1,count do
                if guard then guard() end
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
            if onResult then onResult(entry,result,entryIndex,totalEntries) end
        end
    end)
    local restoreWarning=nil
    if originalTimeline and not timelineReadScopes[identity(project)] then
        local restored=pcall(function()
            if guard then guard() end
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
function M.write_atomic(file,data)
    local tmp=file..'.tmp'
    local wt=winpath(tmp)
    local h=win.CreateFileW(wt,0x40000000,7,nil,2,0x80,nil)
    assert(h~=invalid,'无法写入临时文件：'..tmp)
    local written=ffi.new('unsigned long[1]')
    local ok=win.WriteFile(h,data,#data,written,nil)~=0 and tonumber(written[0])==#data
    local closed=win.CloseHandle(h)~=0
    if not (ok and closed) then win.DeleteFileW(wt); error('文件写入失败：'..tmp) end
    if win.MoveFileExW(wt,winpath(file),1)==0 then win.DeleteFileW(wt); error('文件替换失败：'..file) end
end
M.save_render_directory=M.write_atomic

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
-- Cache only stable IDs. Reacquire proxies from the live root on every scan.
function M.find_media_folder(project,wanted,route)
    assert(type(wanted)=='string' and wanted~='','请重新选择目标文件夹')
    local root=assert(project:GetMediaPool():GetRootFolder(),'无法读取媒体池文件夹')
    local function walk(folder,path,ids,hint)
        local id=identity(folder)
        if hint and hint[#ids+1]~=id then return end
        ids[#ids+1]=id or false
        if id==wanted then return {folder=folder,path=path,folderId=id,route=ids} end
        local nextId=hint and hint[#ids+1]
        if not hint or nextId then
            for _,child in ipairs(M.resolve_items(folder:GetSubFolderList())) do
                if not hint or identity(child)==nextId then
                    local found=walk(child,path..' / '..child:GetName(),ids,hint)
                    if found then return found end
                end
            end
        end
        ids[#ids]=nil
    end
    local name=root:GetName()
    local found=route and walk(root,name,{},route)
    if found then return found,true end
    return assert(walk(root,name,{},nil) or false,'目标文件夹不存在，请重新选择'),false
end
function M.media_folders(project)
    local result={}
    local function walk(folder,path)
        result[#result+1]={folder=folder,path=path,folderId=identity(folder)}
        for _,child in ipairs(sorted_folders(folder)) do walk(child.folder,path..' / '..child.name) end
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
    if options.numbers~=nil then
        assert(type(options.numbers)=='table' and #options.numbers==count,'指定集数与复制数量不一致，请重新预览')
    end
    local target=assert(options.target,'请选择目标文件夹')
    assert(target.folder and target.path,'请选择有效的目标文件夹')
    local entries={}
    for i=1,count do entries[i]=source end
    local plan=M.rename_plan(entries,{mode=3,sort=3,start=options.start,digits=options.digits,
        prefix=options.prefix,suffix=options.suffix},options.numbers)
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
function M.copy_one(project,entry,guard,context)
    guard=guard or function() end
    context=context or {}
    guard()
    if not context.validated then M.copy_validate(project,{entry}) end
    local pool=context.pool or project:GetMediaPool()
    context.pool=pool
    local target=context.target or M.copy_target(project,entry.targetFolder)
    context.target=target
    local before=context.before
    if not before then
        before={}
        for i=1,project:GetTimelineCount() do before[identity(project:GetTimelineByIndex(i)) or tostring(i)]=true end
        context.before=before
    end
    guard()
    if identity(project:GetCurrentTimeline())~=entry.timelineId then
        assert(project:SetCurrentTimeline(entry.timeline)==true,'无法切换到源时间线')
    end
    guard()
    if not sameFolder(pool:GetCurrentFolder(),target.folder) then
        assert(pool:SetCurrentFolder(target.folder)==true,'无法选择目标文件夹')
    end
    assert(sameFolder(pool:GetCurrentFolder(),target.folder),'目标文件夹切换未生效，未执行复制')
    guard();local copy=assert(entry.timeline:DuplicateTimeline(entry.newName),'达芬奇未能复制时间线')
    guard()
    local id=identity(copy)
    assert(id and not before[id],'未能确认新副本，已停止后续复制')
    before[id]=true
    if copy:GetName()~=entry.newName then
        guard();assert(copy:SetName(entry.newName)==true,'副本已创建，但命名失败：'..tostring(copy:GetName()))
    end
    assert(copy:GetName()==entry.newName,'副本已创建，但名称回读不一致')
    local found=false
    for i=project:GetTimelineCount(),1,-1 do if identity(project:GetTimelineByIndex(i))==id then found=true; break end end
    assert(found,'副本已返回，但未能在项目中确认，已停止后续复制')
    local media=assert(copy:GetMediaPoolItem(),'副本已创建，但无法读取其媒体池条目')
    local mediaId=assert(identity(media),'副本已创建，但无法确认其媒体池标识')
    local sourceMediaId=context.sourceMediaId
    if not sourceMediaId then
        local sourceMedia=assert(entry.timeline:GetMediaPoolItem(),'无法确认源时间线的媒体池标识')
        sourceMediaId=assert(identity(sourceMedia),'无法确认源时间线的媒体池标识')
        context.sourceMediaId=sourceMediaId
    end
    assert(mediaId~=sourceMediaId,'副本标识与原时间线不区分，已停止放置')
    if not folderContains(target.folder,mediaId) then
        guard();assert(pool:MoveClips({media},target.folder)==true,'副本已创建，但放入目标文件夹失败：'..entry.targetPath)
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
pcall(ffi.cdef,'unsigned long long GetTickCount64(void);')
pcall(ffi.cdef,'void Sleep(unsigned long);')
function M.sync_milliseconds() return tonumber(win.GetTickCount64()) end
function M.wait_milliseconds(ms) win.Sleep(ms) end
local syncBit=require('bit')
local syncExtensions={}
for ext in ('mp4 mov mxf avi mkv webm m4v mts m2ts ts braw r3d ari cine crm mpg mpeg wmv flv wav mp3 aif aiff flac aac m4a ogg wma png jpg jpeg tif tiff bmp tga exr dpx dng psd gif webp srt vtt'):gmatch('%S+') do syncExtensions[ext]=true end
function M.sync_path(path)
    path=tostring(path or ''):gsub('/','\\'):gsub('^\\\\%?\\UNC\\','\\\\'):gsub('^\\\\%?\\','')
    path=path:gsub('\\+$','');if path:match('^%a:$') then path=path..'\\' end
    assert(path:match('^%a:\\') or path:match('^\\\\[^\\]+\\[^\\]+'),'请选择绝对路径的源文件夹')
    for component in path:gmatch('[^\\]+') do assert(component~='.' and component~='..','同步路径必须规范化，不能包含 . 或 .. 目录') end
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
    if M.sync_trace then local count=0;if ok then for _ in pairs(result) do count=count+1 end end;M.sync_trace('journal_load',{file=file,exists=M.exists(file),ok=ok,records=count,error=not ok and M.exists(file) and tostring(result) or ''}) end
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
    if M.sync_trace then M.sync_trace('create_folder',{parentId=identity(parent),name=name}) end
    local created=assert(pool:AddSubFolder(parent,name),'无法创建媒体池文件夹：'..name)
    assert(created:GetName()==name,'新建文件夹名称不一致')
    local verified=false
    for _,child in ipairs(parent:GetSubFolderList() or {}) do if sameFolder(created,child) then verified=true;break end end
    assert(verified,'未能确认新建文件夹：'..name)
    return created,true
end
function M.sync_ready(node,observed)
    if M.exists(node.path..'.recording') then return false,'正在录制，保存后自动同步' end
    local key=M.sync_key(node.path);local old=observed[key];local now=os.time()
    if not old or old.fingerprint~=node.fingerprint then old={fingerprint=node.fingerprint,since=now};observed[key]=old end
    if (node.age or 0)<3 and now-old.since<3 then return false,'等待文件稳定，稍后自动重试' end
    local h=win.CreateFileW(winpath(node.path),0x80000000,5,nil,3,0x80,nil)
    if h==invalid then return false,'文件仍被写入或占用，稍后自动重试' end
    win.CloseHandle(h);return true
end
local function syncClipPath(clip)
    local ok,path=pcall(function() return clip:GetClipProperty('File Path') end)
    if not ok or type(path)~='string' or path=='' then return nil end
    local valid,key=pcall(M.sync_key,path);return valid and key or nil
end
local syncAuditMetadata={}
local syncWaiting={}
local function syncAuditClip(clip,id,path)
    local key=id or path;local old=syncAuditMetadata[key]
    if not old or old.path~=path then
        local ok,added=pcall(function() return clip:GetClipProperty('Date Added') end)
        old={id=id,path=path or '',dateAdded=ok and type(added)=='string' and added or ''};syncAuditMetadata[key]=old
    end
    return old
end
function M.sync_inventory(folder)
    local clips={}
    for _,clip in ipairs(folder:GetClipList() or {}) do
        clips[#clips+1]=syncAuditClip(clip,identity(clip),syncClipPath(clip) or '')
    end
    return clips
end
local function syncPathMatches(actual,key)
    return actual==key or (actual and actual:find('%[') and actual:match('^(.*)\\')==key:match('^(.*)\\'))
end
-- Only ordinary audio/video files use list imports. Images, RAW/spanned media
-- and subtitles retain the single-file path (including sequence handling).
local syncBatchExtensions={}
for ext in ('mp4 mov mxf avi mkv webm m4v mpg mpeg wmv flv wav mp3 aif aiff flac aac m4a ogg wma'):gmatch('%S+') do syncBatchExtensions[ext]=true end
function M.sync_can_batch(node)
    return node.kind=='file' and syncBatchExtensions[(node.path:match('%.([^%.]+)$') or ''):lower()]==true
end
function M.sync_import_batch(pool,folder,pending,context)
    assert(#pending>0 and #pending<=16,'同步批次大小无效')
    local function guard() if context and context.guard then context.guard() end end
    guard()
    local original=assert(pool:GetCurrentFolder(),'无法读取媒体池当前位置')
    local paths,byPath,results={},{},{}
    for _,entry in ipairs(pending) do
        assert(not byPath[entry.key],'同步批次包含重复路径')
        paths[#paths+1]=entry.node.path;byPath[entry.key]=entry
    end
    local anomalous=false
    local ok,message=pcall(function()
        guard()
        assert(pool:SetCurrentFolder(folder)==true and sameFolder(pool:GetCurrentFolder(),folder),'无法切换到同步文件夹')
        for _,entry in ipairs(pending) do if M.sync_trace then M.sync_trace('import_request',{path=entry.node.path,folderId=identity(folder),source=context and context.source or '',originalFolderId=identity(original),batchSize=#pending}) end end
        guard()
        local clips=pool:ImportMedia(paths)
        guard()
        assert(type(clips)=='table','格式不支持或导入失败')
        local returned,matched={},{}
        -- Resolve arrays may contain non-item metadata such as __flags.
        for _,clip in ipairs(clips) do
            local id,path=identity(clip),syncClipPath(clip)
            returned[#returned+1]={id=id,path=path or ''}
            if path and not byPath[path] then
                if M.sync_trace then M.sync_trace('import_anomaly',{requested=paths,returned=path,folderId=identity(folder)}) end
                anomalous=true;error('导入返回了其他路径的素材，已停止该同步任务，请检查详细日志')
            end
            if id and path then matched[path]={id=id,clip=clip} end
        end
        if M.sync_trace then M.sync_trace('import_result',{requested=paths,folderId=identity(folder),clips=returned,batchSize=#pending}) end
        -- One destination read per batch, validating both identity and path.
        local present={}
        for _,clip in ipairs(folder:GetClipList() or {}) do local id=identity(clip);if id then present[id]=syncClipPath(clip) end end
        for i,entry in ipairs(pending) do
            local match=matched[entry.key]
            if match and present[match.id]==entry.key then
                entry.records[entry.key]={fingerprint=entry.node.fingerprint,clipId=match.id};entry.failed[entry.key]=nil
                entry.index.byId[match.id]=match.clip;entry.index.byPath[entry.key]=match.clip;entry.index.paths[match.id]=entry.key
                results[i]={kind='imported',message='已同步'}
            else results[i]={kind='failed',message='未能在目标文件夹确认素材，未移动现有素材'} end
        end
    end)
    -- Never restore an old folder handle after the user changes projects.
    guard()
    local restoreOk,restored=pcall(function() return pool:SetCurrentFolder(original)==true and sameFolder(pool:GetCurrentFolder(),original) end)
    assert(restoreOk and restored,'无法恢复媒体池位置，自动同步已暂停')
    if anomalous then error(message) end
    for i,entry in ipairs(pending) do
        local result=ok and results[i] or {kind='failed',message=tostring(message):gsub('^.-:%d+: ','')}
        results[i]=result
        if result.kind=='imported' then
            if M.sync_trace then M.sync_trace('import_verified',{path=entry.node.path,clipId=entry.records[entry.key].clipId,folderId=identity(folder),restoredFolderId=identity(original),batchSize=#pending}) end
        else
            entry.failed[entry.key]=entry.node.fingerprint
            if M.sync_trace then M.sync_trace('import_failed',{path=entry.node.path,folderId=identity(folder),error=result.message,batchSize=#pending}) end
        end
    end
    return results
end
function M.sync_file(pool,folder,node,records,observed,failed,retry,indexes,context)
    local key=M.sync_key(node.path);local record=records[key]
    if context and context.source then
        local root=M.sync_key(context.source):gsub('\\+$','')..'\\'
        assert(key:sub(1,#root)==root,'拒绝同步源目录以外的文件：'..node.path)
    end
    local folderKey=identity(folder) or tostring(folder)
    local index=indexes and indexes[folderKey]
    if not index then
        index={byId={},byPath={},paths={}};local inventory={}
        for _,clip in ipairs(folder:GetClipList() or {}) do
            local id=identity(clip);local path=syncClipPath(clip)
            if id then index.byId[id]=clip;index.paths[id]=path end
            if path then index.byPath[path]=clip end
            inventory[#inventory+1]=syncAuditClip(clip,id,path or '')
        end
        if M.sync_trace then M.sync_trace('folder_inventory',{folderId=folderKey,clips=inventory}) end
        if indexes then indexes[folderKey]=index end
    end
    local existing=record and index.byId[record.clipId]
    local actual=record and index.paths[record.clipId]
    if actual and not syncPathMatches(actual,key) then existing=nil end
    existing=existing or index.byPath[key]
    if existing then
        local id=identity(existing) or ''
        if record and record.fingerprint~=node.fingerprint then return 'updated','文件已修改' end
        records[key]={fingerprint=node.fingerprint,clipId=id};failed[key]=nil
        return 'existing','已存在'
    end
    if not retry and failed[key]==node.fingerprint then return 'failed','导入失败，点击立即同步重试' end
    local ready,reason=M.sync_ready(node,observed)
    if not ready then
        reason=reason or '等待文件写入完成'
        if syncWaiting[key]~=reason and M.sync_trace then M.sync_trace('file_wait',{path=node.path,reason=reason,source=context and context.source or ''}) end
        syncWaiting[key]=reason;return 'waiting',reason
    end
    if syncWaiting[key] then if M.sync_trace then M.sync_trace('file_ready',{path=node.path}) end;syncWaiting[key]=nil end
    if context and context.pending and M.sync_can_batch(node) then
        context.pending[#context.pending+1]={key=key,node=node,index=index,records=records,failed=failed}
        return 'queued','等待本批导入'
    end
    local original=assert(pool:GetCurrentFolder(),'无法读取媒体池当前位置')
    local anomalous=false
    local ok,message=pcall(function()
        assert(pool:SetCurrentFolder(folder)==true and sameFolder(pool:GetCurrentFolder(),folder),'无法切换到同步文件夹')
        if M.sync_trace then M.sync_trace('import_request',{path=node.path,folderId=identity(folder),source=context and context.source or '',originalFolderId=identity(original)}) end
        local clips=pool:ImportMedia({node.path});assert(type(clips)=='table' and clips[1],'格式不支持或导入失败')
        if M.sync_trace then
            local returned={}
            for _,clip in pairs(clips) do returned[#returned+1]={id=identity(clip),path=syncClipPath(clip) or ''} end
            M.sync_trace('import_result',{requested=node.path,folderId=identity(folder),clips=returned})
        end
        for _,clip in pairs(clips) do
            local returnedPath=syncClipPath(clip)
            if identity(clip) and returnedPath and not syncPathMatches(returnedPath,key) then
                if M.sync_trace then M.sync_trace('import_anomaly',{requested=node.path,returned=returnedPath,folderId=identity(folder)}) end
                anomalous=true;error('导入返回了其他路径的素材，已停止该同步任务，请检查详细日志')
            end
        end
        local present={};for _,clip in ipairs(folder:GetClipList() or {}) do local id=identity(clip);if id then present[id]=true end end
        local verified
        for _,clip in pairs(clips) do
            local id=identity(clip);local path=syncClipPath(clip)
            if id and present[id] and (not path or syncPathMatches(path,key)) then verified=id;break end
        end
        assert(verified,'未能在目标文件夹确认素材，未移动现有素材')
        records[key]={fingerprint=node.fingerprint,clipId=verified};failed[key]=nil
        for _,clip in pairs(clips) do if identity(clip)==verified then index.byId[verified]=clip;index.byPath[key]=clip;index.paths[verified]=key;break end end
    end)
    local restoreOk,restored=pcall(function() return pool:SetCurrentFolder(original)==true and sameFolder(pool:GetCurrentFolder(),original) end)
    assert(restoreOk and restored,'无法恢复媒体池位置，自动同步已暂停')
    if anomalous then error(message) end
    if not ok then if M.sync_trace then M.sync_trace('import_failed',{path=node.path,folderId=identity(folder),error=tostring(message)}) end;failed[key]=node.fingerprint;return 'failed',tostring(message):gsub('^.-:%d+: ','') end
    if M.sync_trace then M.sync_trace('import_verified',{path=node.path,clipId=records[key].clipId,folderId=identity(folder),restoredFolderId=identity(original)}) end
    return 'imported','已同步'
end

-- One-to-many episode mapping. Keep the first timeline and duplicate only the
-- additional targets. Validate the entire batch before any project mutation.
function M.episode_split_plan(project,entries,rows)
    assert(type(rows)=='table' and #rows==#entries and #rows>0,'拆集表与时间线不一致，请重新预览')
    assert(not project:IsRenderingInProgress(),'正在渲染，请等待渲染结束')
    local selected,targets,plan,total={},{},{},0
    local live={}
    for i=1,project:GetTimelineCount() do local t=assert(project:GetTimelineByIndex(i));local id=assert(identity(t),'无法确认时间线标识');live[id]=t end
    for i,entry in ipairs(entries) do
        local row=rows[i]
        assert(type(row)=='table' and row.id==entry.timelineId and not selected[row.id],'拆集表中的时间线重复或顺序已变化')
        assert(live[row.id] and live[row.id]:GetName()==row.oldName,'原名称已变化，请重新预览')
        selected[row.id]=true
        assert(type(row.names)=='table' and #row.names>0,'目标集数不能为空')
        local item={timeline=entry.timeline,timelineId=entry.timelineId,oldName=row.oldName,names={},expected=row.oldName}
        for _,name in ipairs(row.names) do
            assert(type(name)=='string' and name:find('%S') and not name:find('[%z\1-\31]'),'目标名称不能为空或包含控制字符')
            assert(not targets[name],'目标名称重复：'..name);targets[name]=true
            item.names[#item.names+1]=name;total=total+1;assert(total<=999,'每批最多生成 999 条目标时间线')
        end
        if #item.names>1 then
            local target=M.copy_target(project,entry.sourceFolderObject)
            item.targetFolder=target.folder;item.targetPath=target.path
        end
        plan[#plan+1]=item
    end
    for id,t in pairs(live) do assert(selected[id] or not targets[t:GetName()],'目标名称被表外时间线占用：'..t:GetName()) end
    return plan,total
end

function M.episode_split_apply(project,plan,guard,progress)
    guard=guard or function() end;progress=progress or function() end
    guard()
    local pool=project:GetMediaPool();local oldTimeline=project:GetCurrentTimeline();local oldFolder=pool:GetCurrentFolder()
    local initial,used={},{}
    for i=1,project:GetTimelineCount() do local t=project:GetTimelineByIndex(i);initial[identity(t)]=true;used[t:GetName()]=true end
    for _,entry in ipairs(plan) do for _,name in ipairs(entry.names) do used[name]=true end end
    local serial=0
    local function temporary()
        local name
        repeat serial=serial+1;name='__小鹿拆集_'..os.time()..'_'..serial until not used[name]
        used[name]=true;return name
    end
    local function rename(entry,name)
        guard();assert(not project:IsRenderingInProgress(),'正在渲染，拆集已停止')
        assert(entry.timeline:GetName()==entry.expected,'时间线名称在执行期间变化：'..entry.oldName)
        local found=false
        for i=1,project:GetTimelineCount() do local t=project:GetTimelineByIndex(i)
            if identity(t)==entry.timelineId then found=true else assert(t:GetName()~=name,'名称在执行期间被占用：'..name) end
        end
        assert(found,'原时间线已移除：'..entry.oldName)
        -- Retain both possible values if SetName throws or its reply is lost.
        entry.attempted=name;guard();local accepted=entry.timeline:SetName(name)
        guard();local actual=entry.timeline:GetName()
        assert(accepted==true and actual==name,'改名未确认：'..entry.oldName..' → '..name)
        entry.expected=name;entry.attempted=nil
    end
    local total,done,copies=0,0,0
    for _,entry in ipairs(plan) do total=total+#entry.names-1;if entry.oldName~=entry.names[1] then total=total+2 end end
    local copying=false
    local ok,err=pcall(function()
        -- Stage every changed source first, so swaps and arbitrary ordering work.
        for _,entry in ipairs(plan) do if entry.oldName~=entry.names[1] then
            entry.temp=temporary();rename(entry,entry.temp);done=done+1;progress(done,total,'正在腾出编号：'..entry.oldName,entry)
        end end
        for _,entry in ipairs(plan) do if entry.temp then
            rename(entry,entry.names[1]);done=done+1;progress(done,total,'已改名：'..entry.oldName..' → '..entry.names[1],entry)
        end end
        copying=true
        for _,entry in ipairs(plan) do for index=2,#entry.names do
            guard()
            M.copy_one(project,{timeline=entry.timeline,timelineId=entry.timelineId,oldName=entry.names[1],newName=entry.names[index],targetFolder=entry.targetFolder,targetPath=entry.targetPath},guard)
            copies=copies+1;done=done+1;progress(done,total,'已复制：'..entry.names[index],entry)
        end end
    end)
    local recovery=''
    -- Before any duplication, a failed rename can be restored without deleting
    -- timelines. Two passes also handle a failed swap. Never restore a project
    -- that is no longer active or overwrite an externally edited name.
    if not ok and not copying then
        local restored,reason=pcall(function()
            guard()
            for _,entry in ipairs(plan) do
                local current=entry.timeline:GetName()
                assert(current==entry.expected or current==entry.attempted,'名称已被其他操作修改，停止恢复：'..entry.oldName)
                entry.expected=current;entry.attempted=nil
            end
            for _,entry in ipairs(plan) do if entry.expected~=entry.oldName then rename(entry,temporary()) end end
            for _,entry in ipairs(plan) do if entry.expected~=entry.oldName then rename(entry,entry.oldName) end end
        end)
        recovery=restored and '；原时间线名称已恢复' or ('；名称恢复未完成：'..tostring(reason))
    end
    local results={}
    local readOk,readError=pcall(function()
        guard()
        local live={}
        for i=1,project:GetTimelineCount() do local t=project:GetTimelineByIndex(i);live[identity(t)]=t end
        for _,entry in ipairs(plan) do local t=live[entry.timelineId]
            results[#results+1]={id=entry.timelineId,message=entry.oldName..' → '..(t and t:GetName() or '时间线已不存在')}
        end
        for id,t in pairs(live) do if not initial[id] then results[#results+1]={id=id,message='新增时间线（当前名称）：'..t:GetName()} end end
    end)
    if not readOk then results[#results+1]={message='无法回读实际结果，请切回原项目核对：'..tostring(readError)} end
    local restoreOk,restoreError=pcall(function()
        guard()
        if oldTimeline then guard();assert(project:SetCurrentTimeline(oldTimeline)==true and identity(project:GetCurrentTimeline())==identity(oldTimeline),'恢复原时间线失败') end
        if oldFolder then guard();assert(pool:SetCurrentFolder(oldFolder)==true and sameFolder(pool:GetCurrentFolder(),oldFolder),'恢复原媒体池位置失败') end
    end)
    local message=ok and ('拆集处理完成，已确认新增 '..copies..' 条副本；时间线内容未删减。') or ('拆集已停止：'..tostring(err)..recovery..'。已确认新增 '..copies..' 条副本；请核对下方实际名称，不要直接重试原表。')
    if not restoreOk then message=message..' 原工作位置未恢复：'..tostring(restoreError) end
    return {message=message,failed=(ok and readOk and restoreOk) and 0 or 1,results=results,copies=copies}
end

return M
