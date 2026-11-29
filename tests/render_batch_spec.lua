local M=dofile('src/connectors/resolve/core.lua')
local checks=0
local function check(value,message) checks=checks+1;assert(value,message) end
local function timeline(id) return {GetUniqueId=function() return id end} end
local function fixture(count)
    local f={original=timeline('original'),entries={},switches={},jobs={},presets=0,active=true,adds=0}
    f.current=f.original
    for i=1,count do f.entries[i]={timeline=timeline(tostring(i)),name='时间线'..i,timelineId=tostring(i)} end
    f.check=function() assert(f.active,'project changed') end
    f.project={
        GetCurrentTimeline=function() return f.current end,
        SetCurrentTimeline=function(_,t)
            assert(f.active,'cross-project write');f.switches[#f.switches+1]=t
            if f.failRestore and t==f.original then return false end
            if f.failSwitch and t==f.entries[2].timeline then return true end
            f.current=t;return true
        end,
        IsRenderingInProgress=function() return false end,
        GetRenderPresetList=function() f.presets=f.presets+1;return {'A','B'} end,
        LoadRenderPreset=function(_,preset) f.preset=preset;return true end,
        SetRenderSettings=function(_,settings) f.settings=settings;return true end,
        AddRenderJob=function()
            f.adds=f.adds+1;if f.failAdd==f.adds then return nil end
            local id='job'..f.adds;f.jobs[#f.jobs+1]={JobId=id,timeline=f.current,preset=f.preset,name=f.settings.CustomName,
                FormatWidth=not f.resetSize and f.settings.FormatWidth or 1920,FormatHeight=not f.resetSize and f.settings.FormatHeight or 1080}
            if f.switchProject then f.active=false end
            return id
        end,
        GetRenderJobList=function() if f.hideJobs then return {} end;return f.jobs end
    }
    f.run=function(configs,callback) return M.queue_configs(f.project,f.entries,configs or {{preset='A'}},callback,f.check) end
    return f
end
local f=fixture(40);local progress=0
local results,warnings=f.run(nil,function(entry,result)
    progress=progress+1
    check(f.current==entry.timeline and result.status=='ok','progress emitted on target timeline')
end)
check(#results==40 and #f.jobs==40 and progress==40 and #warnings==0,'40 jobs confirmed with progress')
check(#f.switches==41 and f.current==f.original,'40 jobs switch directly then restore only once (80 -> 41)')
check(f.presets==1,'preset catalogue read once per batch (41 -> 1)')
for i=1,40 do check(f.switches[i]==f.entries[i].timeline and f.jobs[i].name==f.entries[i].name,'job identity and direct switch order') end
f=fixture(2);results,warnings=f.run({{preset='A'},{preset='B'}})
check(#results==4 and #f.switches==5 and f.current==f.original,'multiple presets share one restoration')
check(f.jobs[1].preset=='A' and f.jobs[2].preset=='A' and f.jobs[3].preset=='B','existing queue ordering preserved')
f=fixture(1);f.current=f.entries[1].timeline;results=f.run()
check(#results==1 and #f.switches==0,'already active timeline never switched unnecessarily')
local realWait=M.wait_milliseconds
local function retry_fixture(onWait,secondLoad)
    local state=fixture(1);local loads=0
    state.project.LoadRenderPreset=function()
        loads=loads+1
        return loads==2 and secondLoad
    end
    M.wait_milliseconds=function() if onWait then onWait(state) end end
    local ok,rows=pcall(M.queue_configs,state.project,state.entries,{{preset='A'}},nil,state.check,
        function() return state.cancelled end)
    M.wait_milliseconds=realWait
    return state,loads,ok,rows
end
local rf,loads,ran,rows=retry_fixture(nil,true)
check(ran and loads==2 and rf.adds==1 and rows[1].status=='ok','one transient preset load failure creates exactly one job')
rf,loads,ran,rows=retry_fixture(nil,false)
check(ran and loads==2 and rf.adds==0 and rows[1].status=='failed','a persistent preset failure does not queue a job')
rf,loads,ran,rows=retry_fixture(function(s) s.current=s.original end,true)
check(ran and loads==1 and rf.adds==0 and rows[1].status=='failed','a changed timeline during the retry delay is never written')
rf,loads,ran,rows=retry_fixture(function(s) s.active=false end,true)
check(ran and rows[1].status=='failed' and loads==1 and rf.adds==0 and #rf.switches==1,'a changed project prevents the second preset load and restoration')
rf,loads,ran,rows=retry_fixture(function(s) s.cancelled=true end,true)
check(ran and rows[1].status=='failed' and loads==1 and rf.adds==0,'a cancelled batch never retries the preset')
rf,loads,ran,rows=retry_fixture(function(s) s.project.IsRenderingInProgress=function() return true end end,true)
check(ran and rows[1].status=='failed' and loads==1 and rf.adds==0,'an active render prevents the second preset load')
f=fixture(2);f.failAdd=1;results=f.run()
check(results[1].status=='failed' and results[2].status=='ok' and f.current==f.original,'partial failure preserves other jobs and restores')
f=fixture(2);f.hideJobs=true;results=f.run()
check(results[1].status=='unverified' and results[2].status=='unverified' and f.current==f.original,'unverified IDs preserved and original restored')
f=fixture(2);f.failSwitch=true;results=f.run()
check(results[2].status=='failed' and f.adds==1 and f.current==f.original,'incorrect active timeline cannot queue a job')
f=fixture(2);f.failRestore=true;results,warnings=f.run()
check(#results==2 and #warnings==1 and #f.jobs==2,'restoration failure reports warning without discarding added IDs')
f=fixture(2);local ok=pcall(f.run,nil,function() error('progress failed') end)
check(not ok and f.current==f.original and f.adds==1,'unexpected exception restores once and stops')
f=fixture(2);f.switchProject=true;ok=pcall(f.run)
check(not ok and f.adds==1 and #f.switches==1,'project change stops and never writes old timeline back')
f=fixture(2);ok=pcall(f.run,{{preset='A'},{preset='missing'}})
check(not ok and f.adds==0 and #f.switches==0,'all presets prevalidated before any mutation')
f=fixture(2);results=M.queue_render(f.project,f.entries,'A','')
check(#results==2 and f.current==f.original,'standalone queue_render still restores original timeline')
f=fixture(3);local stop=false
local stopped
results,warnings,stopped=M.queue_configs(f.project,f.entries,{{preset='A'},{preset='B'}},function() stop=true end,f.check,function() return stop end)
check(stopped and #results==1 and f.adds==1 and results[1].jobId=='job1','stop preserves confirmed job and prevents remaining entries and presets')
check(f.current==f.original,'cancel restores original timeline')
f=fixture(2);results,warnings,stopped=M.queue_configs(f.project,f.entries,{{preset='A'}},nil,f.check,function() return true end)
check(stopped and #results==0 and f.adds==0 and f.current==f.original,'pre-cancel edits nothing')
f=fixture(1);stop=false
results,warnings,stopped=M.queue_configs(f.project,f.entries,{{preset='A'}},function() stop=true end,f.check,function() return stop end)
check(stopped and #results==1,'stop after final addition still suppresses automatic rendering')
local root=M.job(assert(os.getenv('TEMP')),'XiaoluRenderSpec_')
local exported={}
local xml='<SyRecordInfo><FieldsBlob>0000000100000000</FieldsBlob><RecordFormatType>mp4</RecordFormatType><FormatOption>-1</FormatOption>'
    ..'<RenderAtSourceResolution>false</RenderAtSourceResolution><FormatWidth>854</FormatWidth><FormatHeight>480</FormatHeight></SyRecordInfo>'
local resolve={ExportRenderPreset=function(_,name,dir)
    exported[#exported+1]=dir
    if name=='B' then return false end
    M.write_new(dir..'\\'..name..'.xml',xml)
    return true
end}
f=fixture(2);local first=M.job(root,'out_');local second=M.job(root,'out_')
results=M.queue_configs(f.project,f.entries,{{preset='A',target=first},{preset='A',target=second},{preset='B'}},nil,f.check,nil,resolve,root)
check(#exported==2,'export once per distinct preset, even with multiple destinations')
for _,dir in ipairs(exported) do check(not M.exists(dir),'temporary XML and directory cleaned') end
for i=1,4 do
    check(results[i].status=='ok' and f.jobs[i].FormatWidth==854 and f.jobs[i].FormatHeight==480,'custom dimensions survive timeline switches')
end
check(f.jobs[5].FormatWidth==1920 and not results[5].expectedSize,'built-in preset keeps Resolve sizing')
f.project.StartRendering=function() error('must not start a mismatched batch') end
f.jobs[1].FormatWidth=1920
ok=pcall(M.start_render_batch,f.project,results,6)
check(not ok,'queue size is verified again before auto-start')
f=fixture(2);f.resetSize=true
results=M.queue_configs(f.project,f.entries,{{preset='A'}},nil,f.check,nil,resolve,root)
check(results[1].status=='unverified' and results[1].jobId=='job1' and results[1].message:find('1920×1080',1,true),'mismatch preserves job ID and reports actual dimensions')
local timelineFlag='00000001000000010000002a00550073006500540069006d0065006c0069006e0065005200650073006f006c007500740069006f006e000000010001'
for _,variant in ipairs({
    xml:gsub('<FormatOption>%-1</FormatOption>','<FormatOption>0</FormatOption>'),
    xml:gsub('<RenderAtSourceResolution>false','<RenderAtSourceResolution>true'),
    xml:gsub('<RecordFormatType>mp4','<RecordFormatType>wav'),
    xml:gsub('0000000100000000',timelineFlag),
    xml:gsub('0000000100000000',timelineFlag:sub(1,-7)..'020001'),
    xml:gsub('<FieldsBlob>.-</FieldsBlob>',''),
    (xml:gsub('<FormatWidth>','<UseTimelineResolution>true</UseTimelineResolution><FormatWidth>'))
}) do
    local originalXml=xml;xml=variant
    f=fixture(2);results=M.queue_configs(f.project,f.entries,{{preset='A'}},nil,f.check,nil,resolve,root)
    check(f.settings.FormatWidth==nil and f.settings.FormatHeight==nil and results[1].status=='ok'
        and results[2].status=='ok','native sizing preserved for dynamic, unknown and audio presets')
    check(f.settings.ExportSubtitle==nil and f.settings.ExportAudio==nil and f.settings.AudioCodec==nil,
        'render settings preserve native audio and subtitle configuration')
    xml=originalXml
end
local originalXml=xml
xml=xml:gsub('0000000100000000',timelineFlag:sub(1,-3)..'00')
f=fixture(2);results=M.queue_configs(f.project,f.entries,{{preset='A'}},nil,f.check,nil,resolve,root)
check(f.jobs[1].FormatWidth==854 and f.jobs[2].FormatHeight==480,'explicit false timeline flag still permits a fixed custom size')
xml=originalXml
f=fixture(2);xml=xml:gsub('854','invalid')
ok=pcall(M.queue_configs,f.project,f.entries,{{preset='A'}},nil,f.check,nil,resolve,root)
check(not ok and f.adds==0 and #f.switches==0 and not M.exists(exported[#exported]),'invalid custom settings abort before queue changes and clean up')
local function withOutputs()
    local case=fixture(1)
    case.project.GetCurrentRenderFormatAndCodec=function() return {format='mp4'} end
    case.project.GetRenderJobStatus=function(_,id) return {JobStatus=case.oldStatus or 'Ready'} end
    local add=case.project.AddRenderJob
    case.project.AddRenderJob=function()
        local id=add()
        local job=case.jobs[#case.jobs]
        job.TargetDir=first
        job.OutputFilename=case.nativeName or case.settings.CustomName..'.mp4'
        return id
    end
    case.queue=function() return case.run({{preset='A',target=first}}) end
    return case
end
local path=first..'\\时间线1.mp4'
f=withOutputs();assert(M.write_new(path,'existing'))
results=f.queue()
check(results[1].status=='failed' and f.adds==0 and M.read_text(path)=='existing','existing file blocks adding without changing the file')
M.delete_temp_file(path)
f=withOutputs();f.jobs[1]={JobId='old',TargetDir=first:upper(),OutputFilename='时间线1.MP4'}
results=f.queue();check(results[1].status=='failed' and f.adds==0,'another pending job blocks same output across batches and letter case')
f.oldStatus='完成';results=f.queue();check(results[1].status=='ok' and f.adds==1,'completed older job and absent file allow deliberate requeue')
f=withOutputs();f.project.GetCurrentRenderFormatAndCodec=nil;f.nativeName='碰撞.mp4'
f.jobs[1]={JobId='old',TargetDir=first,OutputFilename=f.nativeName};results=f.queue()
check(results[1].status=='unverified' and results[1].jobId=='job1','native naming conflict after adding keeps job ID and blocks auto-start')
f=withOutputs();results=f.queue();f.project.StartRendering=function() error('unexpected start') end
assert(M.write_new(path,'new file after queue'))
local allowed,reason=pcall(M.start_render_batch,f.project,results,1)
check(not allowed and tostring(reason):find('已存在',1,true),'new file between queue and start blocks dispatch')
M.delete_temp_file(path)
f.jobs[#f.jobs+1]={JobId='newer',TargetDir=first,OutputFilename='时间线1.mp4'}
allowed,reason=pcall(M.start_render_batch,f.project,results,1)
check(not allowed and tostring(reason):find('相同输出',1,true),'new competing job between queue and start blocks dispatch')
assert(M.delete_temp_dir(first) and M.delete_temp_dir(second) and M.delete_temp_dir(root))
print('PASS '..checks..' render batch checks')
