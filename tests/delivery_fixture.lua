-- Resolve is simulated. All filesystem, export worker and bridge operations are real.
io.stdout:setvbuf('no')
local M=dofile('src/connectors/resolve/core.lua')
local root=assert(os.getenv('SYNC_TEST_ROOT'))
local presets={'完整成片','压缩720p','无字幕有音乐','无字幕无音乐'}
local clips,timelines,jobs={},{},{}
local current,renderSettings,preset
local function clip(name,path)
    return {GetName=function() return name end,GetUniqueId=function() return name end,
        GetClipProperty=function() return {['File Path']=path} end}
end
for i=61,62 do
    local name=tostring(i)
    local media=clip('media-'..name,'')
    clips[#clips+1]=media
    local timeline={GetName=function() return name end,GetUniqueId=function() return 'timeline-'..name end,
        GetMediaPoolItem=function() return media end,GetTrackCount=function() return 1 end,
        GetSetting=function() return '25' end,GetStartFrame=function() return 0 end,
        Export=function(_,path,kind) assert(kind=='DRT');return M.write_new(path,'DRT fixture '..name) end}
    timeline.GetItemListInTrack=function(_,kind)
        if kind=='subtitle' then return {{GetName=function() return '第'..name..'集对白' end,GetStart=function() return 12 end,GetEnd=function() return 43 end}} end
        local file=kind=='video' and ('画面'..name..'.mov') or '配乐.wav'
        local poolItem=clip(file,root..'\\source\\'..file)
        return {{GetName=function() return file end,GetMediaPoolItem=function() return poolItem end}}
    end
    timelines[#timelines+1]=timeline
end
local folder={GetName=function() return 'Master' end,GetUniqueId=function() return 'root' end,
    GetClipList=function() return clips end,GetSubFolderList=function() return {} end}
current=timelines[1]
local p={GetName=function() return '模拟交付' end,GetUniqueId=function() return 'media-fixture' end,
    GetTimelineCount=function() return #timelines end,GetTimelineByIndex=function(_,i) return timelines[i] end,
    GetMediaPool=function() return {GetRootFolder=function() return folder end} end,
    GetCurrentTimeline=function() return current end,SetCurrentTimeline=function(_,t) current=t;return true end,
    GetRenderPresetList=function() return presets end,LoadRenderPreset=function(_,v) preset=v;return true end,
    GetCurrentRenderMode=function() return 1 end,GetCurrentRenderFormatAndCodec=function() return {format='mp4'} end,
    SetRenderSettings=function(_,s) renderSettings=s;return true end,GetRenderJobList=function() return jobs end}
p.AddRenderJob=function()
    local id='job-'..(#jobs+1);jobs[#jobs+1]={JobId=id,TargetDir=renderSettings.TargetDir,OutputFilename=renderSettings.CustomName..'.mp4',preset=preset,count=0}
    return id
end
p.StartRendering=function(_,ids)
    for _,id in ipairs(ids) do
        local job=assert(jobs[tonumber(id:match('^job%-(%d+)$'))])
        assert(not job.started,'render job started twice')
        job.started=true
    end
    return true
end
p.IsRenderingInProgress=function()
    for _,job in ipairs(jobs) do if job.started and not job.done then return true end end
    return false
end
p.GetRenderJobStatus=function(_,id)
    for _,job in ipairs(jobs) do if job.JobId==id then
        job.count=job.count+1
        if job.started and not job.done and job.count>=2 then
            assert(M.write_new(job.TargetDir..'\\'..job.OutputFilename,'video fixture '..job.preset..' '..job.OutputFilename))
            job.done=true
        end
        return {JobStatus=job.done and 'Complete' or 'Rendering',CompletionPercentage=job.done and 100 or 40}
    end end
end
bmd={scriptapp=function() return {EXPORT_DRT='DRT',GetProjectManager=function() return {GetCurrentProject=function() return p end} end} end}
assert(loadfile('src/connectors/resolve/bridge.lua'))(M.read_text)
