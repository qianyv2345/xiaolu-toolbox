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
            local id='job'..f.adds;f.jobs[#f.jobs+1]={JobId=id,timeline=f.current,preset=f.preset,name=f.settings.CustomName}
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
print('PASS '..checks..' render batch checks')
