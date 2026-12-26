local M=dofile('src/connectors/resolve/core.lua')
-- Simulate settling gaps without sleeping through the 40-job fixture.
local waits={}
M.wait_milliseconds=function(ms) waits[ms]=(waits[ms] or 0)+1 end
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
check(waits[160]==41 and waits[100]==80 and waits[80]==40,'timeline, preset, settings and queue are paced')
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
    M.wait_milliseconds=function(ms) if ms==250 and onWait then onWait(state) end end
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
f=fixture(1)
local reads=0
f.project.GetRenderJobList=function()
    if f.adds>0 then reads=reads+1;if reads<3 then return {} end end
    return f.jobs
end
results=f.run()
check(reads==3 and f.adds==1 and results[1].status=='ok','late queue visibility retries only reads')
for _,delay in ipairs({160,100,80}) do
    f=fixture(1)
    M.wait_milliseconds=function(ms) if ms==delay then f.current=f.original end end
    results=f.run()
    check(f.adds==0 and results[1].status=='failed','timeline changed during settling gap '..delay)
end
f=fixture(1)
M.wait_milliseconds=function(ms) if ms==80 then f.cancelled=true end end
local cancelRows,_,cancelStop=M.queue_configs(f.project,f.entries,{{preset='A'}},nil,f.check,function() return f.cancelled end)
check(cancelStop and f.adds==0 and cancelRows[1].status=='failed','cancel before add never submits')
M.wait_milliseconds=realWait
f=fixture(1)
f.entries[1].timeline.GetUniqueId=function() return nil end
results=f.run()
check(f.adds==0 and results[1].status=='failed','missing target identity prevents queue writes')
f=fixture(1)
f.project.SetRenderSettings=function()
    f.project.IsRenderingInProgress=function() return nil end
    return true
end
results=f.run()
check(f.adds==0 and results[1].status=='failed','missing render state prevents queue writes')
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
local root=M.job(os.getenv('SYNC_TEST_ROOT') or assert(os.getenv('TEMP')),'XiaoluRenderSpec_')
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
local function withOutputs(count)
    local case=fixture(count or 1)
    case.project.GetCurrentRenderMode=function() return 1 end
    case.project.GetCurrentRenderFormatAndCodec=function() return {format='mp4'} end
    case.project.GetRenderJobStatus=function(_,id) return {JobStatus=case.oldStatus or 'Ready'} end
    local add=case.project.AddRenderJob
    case.project.AddRenderJob=function()
        local id=add()
        local job=case.jobs[#case.jobs]
        job.TargetDir=case.settings.TargetDir or first
        job.OutputFilename=case.nativeName or case.settings.CustomName..'.mp4'
        job.replace=case.settings.ReplaceExistingFilesInPlace
        return id
    end
    case.queue=function() return case.run({{preset='A',target=first}}) end
    case.review=function(accepted,configs)
        return M.queue_configs(case.project,case.entries,configs or {{preset='A',target=first}},
            nil,case.check,nil,nil,nil,accepted or {},root,'fixture')
    end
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
-- Real temporary output files, simulated Resolve queue and encoder.
assert(M.write_new(path,'old movie'))
local otherPath=second..'\\时间线1.mp4'
assert(M.write_new(otherPath,'other version'))
f=withOutputs(2)
local paired={{preset='A',target=first},{preset='A',target=second}}
local reviewed,gate
results,_,_,gate=f.review({},paired)
check(#results==0 and f.adds==0 and #gate.conflicts==2 and gate.gateStatus=='existingFiles','all conflicts across directories are presented before the first job')
check(gate.conflicts[1].path==path and gate.conflicts[2].path==otherPath and M.read_text(path)=='old movie','review lists the actual preset filename without touching it')
reviewed=gate.conflicts
results,_,_,gate=f.review({reviewed[1]},paired)
check(gate.gateStatus=='existingFiles' and f.adds==0,'consent for one absolute path cannot cover the same filename in another directory')
results,_,_,gate=f.review({{path=path,signature=reviewed[1].signature,preset='B',timelineId='1'}})
check(gate.gateStatus=='existingFiles' and f.adds==0,'review is also bound to the preset')
results,_,_,gate=f.review(reviewed,paired)
check(not gate and #results==4 and results[1].finalPath==path and not results[2].finalPath and results[3].finalPath==otherPath and not results[4].finalPath,'only confirmed paths get private render destinations')
check(f.jobs[1].OutputFilename=='时间线1.mp4' and f.jobs[1].TargetDir~=first and f.jobs[2].TargetDir==first,'queue keeps final filenames and isolates only replacements')
check(M.read_text(path)=='old movie' and M.read_text(otherPath)=='other version','queueing preserves both old files')
local starts=0
f.project.StartRendering=function(_,ids) starts=starts+1;return #ids==4 end
check(M.start_render_batch(f.project,results,4) and starts==1,'automatic start accepts only new job IDs')
local decode=dofile('src/connectors/resolve/json.lua')
local function finish(case,job,project,module)
    return (module or M).finish_render_replacement(case.project,project or 'fixture',job,root,decode,case.check)
end
local held=f.jobs[1]
assert(M.write_new(results[1].outputPath,'rendered first'))
local fresh=withOutputs();fresh.jobs={held}
local _,_,_,occupiedGate=fresh.review(reviewed)
check(occupiedGate and occupiedGate.gateStatus=='outputConflict','pending staged job reserves the final path')
check(finish(f,held)=='waiting' and M.read_text(path)=='old movie','pending jobs cannot publish')
f.oldStatus='失败';check(finish(f,held)=='paused' and M.read_text(path)=='old movie','encoder failure preserves existing file')
f.oldStatus='取消';check(finish(f,held)=='paused' and M.exists(results[1].outputPath),'cancellation preserves both files')
f.oldStatus='完成'
check(finish(f,held,'other')=='untracked' and M.read_text(path)=='old movie','approvals are project-specific')
check(finish(f,{JobId='foreign',TargetDir=held.TargetDir,OutputFilename=held.OutputFilename})=='untracked','another job cannot reuse an approval')
check(not pcall(finish,f,{JobId=held.JobId,TargetDir=held.TargetDir,OutputFilename='changed.mp4'}),'queue filename changes cannot redirect a replacement')
local reloaded=dofile('src/connectors/resolve/core.lua')
check(finish(f,held,nil,reloaded)=='done' and M.read_text(path)=='rendered first' and not M.exists(held.TargetDir),'restart publishes a verified replacement and cleans its stage')
check(finish(f,held)=='untracked','completed job publishes exactly once')
M.delete_temp_file(otherPath);assert(M.write_new(otherPath,'changed by editor'))
assert(M.write_new(results[3].outputPath,'new second'))
local okChange,detail=pcall(finish,f,f.jobs[3])
check(not okChange and tostring(detail):find('已变化',1,true) and M.read_text(otherPath)=='changed by editor' and M.read_text(results[3].outputPath)=='new second','external edit preserves both versions')
local _,token=M.render_stage_parent(f.jobs[3].TargetDir)
M.delete_temp_file(results[3].outputPath);M.delete_temp_file(root..'\\'..token..'.json');assert(M.delete_temp_dir(f.jobs[3].TargetDir))
check(not pcall(M.start_render_batch,f.project,results,4) and starts==1,'changed output stops automatic rendering')
f=withOutputs();results,_,_,gate=f.review(reviewed)
check(gate and gate.gateStatus=='existingFiles' and f.adds==0,'files changed after prompt require another confirmation')
reviewed=gate.conflicts
f=withOutputs();f.jobs={{JobId='pending',TargetDir=first,OutputFilename='时间线1.mp4'}}
results,_,_,gate=f.review(reviewed);check(gate.gateStatus=='outputConflict' and f.adds==0 and #f.jobs==1,'disk approval cannot replace a pending job')
f.jobs={};results,_,_,gate=f.review(reviewed,{{preset='A',target=first},{preset='B',target=first}})
check(gate.gateStatus=='outputConflict' and f.adds==0,'two jobs cannot claim one output')
f.project.GetCurrentRenderMode=function() return 0 end
results,_,_,gate=f.review(reviewed);check(gate.gateStatus=='outputConflict' and f.adds==0,'single-file approval cannot cover individual clips')
f=withOutputs();f.nativeName='另一文件.mp4'
f.project.DeleteRenderJob=function(_,id) assert(id=='job1');f.jobs={};return true end
results=f.review(reviewed);check(results[1].status=='failed' and not results[1].jobId and #f.jobs==0,'mismatched output withdraws only newly created job')
f=withOutputs();local baseSet=f.project.SetRenderSettings
f.project.SetRenderSettings=function(p,settings)
    if settings.ReplaceExistingFilesInPlace~=nil then return false end
    return baseSet(p,settings)
end
results=f.review(reviewed)
check(results[1].status=='ok' and f.adds==1 and f.settings.TargetDir==first,'Resolve rejecting native overwrite queues and restores normal directory')
f.oldStatus='Complete'
check(not pcall(finish,f,f.jobs[1]) and M.read_text(path)=='rendered first','missing output cannot replace original')
assert(M.write_new(results[1].outputPath,''))
check(not pcall(finish,f,f.jobs[1]) and M.read_text(path)=='rendered first','zero-byte output cannot replace original')
M.delete_temp_file(results[1].outputPath);assert(M.write_new(results[1].outputPath,'complete file'))
local ffi=require('ffi');local win=ffi.load('kernel32');local function wide(s)
    local w=ffi.new('wchar_t[?]',#s+1);assert(win.MultiByteToWideChar(65001,8,s,#s,w,#s)>0);return w
end
local lock=win.CreateFileW(wide(path),0x80000000,1,nil,3,0x80,nil)
assert(lock~=ffi.cast('void*',-1))
local busy,why=pcall(finish,f,f.jobs[1]);win.CloseHandle(lock)
check(not busy and tostring(why):find('替换成片失败',1,true) and M.read_text(path)=='rendered first','locked destination preserves both files')
check(finish(f,f.jobs[1])=='done' and M.read_text(path)=='complete file','retries successfully after unlock')
local episodes={'35','36','37','38','39','40','59','60','61','62','63'}
f=withOutputs(#episodes);local regularSet=f.project.SetRenderSettings
f.project.SetRenderSettings=function(p,s) return s.ReplaceExistingFilesInPlace==nil and regularSet(p,s) end
for i,name in ipairs(episodes) do f.entries[i].name=name;assert(M.write_new(first..'\\'..name..'.mp4','original '..name)) end
results,_,_,gate=f.review({})
check(gate.gateStatus=='existingFiles' and #gate.conflicts==11 and f.adds==0,'all eleven existing episodes are reviewed together before adding')
results=f.review(gate.conflicts)
f.project.StartRendering=function(_,ids) return #ids==11 end
check(#results==11 and M.start_render_batch(f.project,results,11),'all eleven confirmed episodes queue and start despite rejection of the old flag')
f.oldStatus='Complete'
for i,name in ipairs(episodes) do
    local out=first..'\\'..name..'.mp4'
    assert(M.write_new(results[i].outputPath,'completed '..name))
    check(finish(f,f.jobs[i])=='done' and M.read_text(out)=='completed '..name,'publishes only the approved output for '..name)
    M.delete_temp_file(out)
end
M.delete_temp_file(path);M.delete_temp_file(otherPath)
assert(M.delete_temp_dir(first) and M.delete_temp_dir(second) and M.delete_temp_dir(root))
print('PASS '..checks..' render batch checks')
