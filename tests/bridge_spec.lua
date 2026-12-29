local M=dofile('src/connectors/resolve/core.lua');TEST_CORE=M
local decode=dofile('src/connectors/resolve/json.lua')
assert(decode('{"名字":"\\u5c0f\\u9e7f\\ud83e\\udd8c","数组":[false,true,1]}')['名字']=='小鹿🦌')
assert(decode('[1,null,3]')[3]==3);assert(M.json(M.object({}))=='{}')
assert(not pcall(decode,'{"x":function()end}'));assert(not pcall(decode,'{"x":"\\ud800"}'))
local root=assert(os.getenv('SYNC_TEST_ROOT'));local source=root..'\\SyncInput'
local realTime=os.time;local now=realTime();os.time=function(value) if value then return realTime(value) end;return now end
local serial=0;local function uid() serial=serial+1;return 'test-'..serial end
local function folder(name)
    return {name=name,id=uid(),clips={},children={},GetUniqueId=function(self) return self.id end,GetName=function(self) return self.name end,GetClipList=function(self) return self.clips end,GetSubFolderList=function(self) return self.children end}
end
local active,imports,wrongImports=nil,0,0
local function makeProject(name,id)
    local p={name=name,id=id,root=folder('Master'),timelines={},jobs={}}
    local pool={current=p.root,GetRootFolder=function() return p.root end,GetCurrentFolder=function(self) return self.current end,SetCurrentFolder=function(self,value) assert(active==p);self.current=value;return true end}
    pool.AddSubFolder=function(_,parent,name) assert(active==p);local f=folder(name);parent.children[#parent.children+1]=f;return f end
    pool.ImportMedia=function(self,paths)
        if active~=p then wrongImports=wrongImports+1;error('wrong project') end
        local result={__flags=0}
        for _,path in ipairs(paths) do
            imports=imports+1;local c={id=uid(),GetUniqueId=function(self) return self.id end,GetClipProperty=function() return path end};self.current.clips[#self.current.clips+1]=c;result[#result+1]=c
        end
        return result
    end
    p.GetUniqueId=function() return p.id end;p.GetName=function() return p.name end;p.GetMediaPool=function() return pool end
    p.GetTimelineCount=function() return #p.timelines end;p.GetTimelineByIndex=function(_,i) return p.timelines[i] end
    p.switchLog={};p.GetCurrentTimeline=function() return p.current end;p.SetCurrentTimeline=function(_,t) assert(active==p);p.switchLog[#p.switchLog+1]=t;if p.failRestoreTo==t then return false end;p.current=t;return true end
    p.IsRenderingInProgress=function() return false end;p.GetRenderPresetList=function() return {'成片','无字幕'} end
    p.LoadRenderPreset=function() assert(active==p);return true end;p.SetRenderSettings=function(_,settings) assert(active==p);assert(settings.CustomName and not settings.CustomName:find('Master',1,true));return true end
    p.addCalls=0;p.startCalls=0
    p.AddRenderJob=function() p.addCalls=p.addCalls+1;if p.failAddAt==p.addCalls then return nil end;local id=uid();p.jobs[#p.jobs+1]={JobId=id};return id end
    p.GetRenderJobList=function() if p.hideJobs then return {} end;return p.jobs end
    p.StartRendering=function(_,jobIds) p.startCalls=p.startCalls+1;assert(type(jobIds)=='table' and #jobIds>0,'must specify batch IDs');assert(p.current==p.timelines[1],'restore timeline before starting render');p.started=jobIds;return not p.failStart end
    p.timeline=function(name,target)
        local t={name=name,id=uid(),counts={video=2,audio=2,subtitle=1},states={}}
        local media={id=uid(),GetUniqueId=function(self) return self.id end};(target or p.root).clips[#(target or p.root).clips+1]=media
        t.GetMediaPoolItem=function() return media end;t.GetName=function() return t.name end;t.GetUniqueId=function() return t.id end
        t.SetName=function(_,name) assert(active==p);t.name=name;return true end;t.GetTrackCount=function(_,kind) return t.counts[kind] end
        t.GetIsTrackEnabled=function(_,kind,index) return p.current==t and t.states[kind..index]~=false end;t.SetTrackEnable=function(_,kind,index,on) assert(active==p and p.current==t);t.states[kind..index]=on;return true end
        t.AddTrack=function(_,kind,options) assert(active==p and p.current==t);t.counts[kind]=t.counts[kind]+1;return true end
        t.DuplicateTimeline=function(_,name) assert(active==p);return p.timeline(name,pool.current) end
        t.GetSetting=function() return '25' end;t.GetStartFrame=function() return 0 end;t.GetItemListInTrack=function() return {{GetName=function() return '原文对白' end,GetStart=function() return 0 end,GetEnd=function() return 50 end}} end
        p.timelines[#p.timelines+1]=t;p.current=p.current or t;return t
    end
    return p
end
local a=makeProject('同名项目','a-'..root);local b=makeProject('同名项目','b-'..root);active=a
local t1=a.timeline('0000');local t2=a.timeline('10');b.timeline('另一个项目')
local failProjectRead=false
local resolve={GetProjectManager=function() return {GetCurrentProject=function() if failProjectRead then failProjectRead=false;error('temporary project API failure') end;return active end} end}
local validManager=resolve.GetProjectManager
local nextResolve,acquireCalls=nil,0
bmd={scriptapp=function() acquireCalls=acquireCalls+1;return nextResolve or resolve end}
local checks,responses=0,{}
local auditEvents={}
local originalPrint=print
print=function(text)
    if text:sub(1,12)=='XIAOLU_SYNC ' then auditEvents[#auditEvents+1]=decode(text:sub(13)) end
    if text:sub(1,7)=='XIAOLU:' then local message=decode(text:sub(8));if message.type=='response' then responses[message.id]=message end end
end
local function check(condition,message) checks=checks+1;assert(condition,message) end
local requests={};local previous=nil
local function request(action,args,after,id)
    local value={id=tostring(#requests+1),action=action,projectId=id or a.id,args=args or {}};requests[#requests+1]={request=value,after=after}
end
local ids={'unique:'..t1.id,'unique:'..t2.id}
local oldItems,oldStart=t1.GetItemListInTrack,t1.GetStartFrame
local reads=0
local endReads=0
t1.GetEndFrame=function() endReads=endReads+1;return 90900 end
t1.GetStartFrame=function() return 90000 end
t1.GetStartTimecode=function() return '01:00:00:00' end
t1.GetCurrentTimecode=function() return '01:00:02:00' end
t1.GetItemListInTrack=function()
    reads=reads+1
    return {{GetUniqueId=function() return 'cue1' end,GetName=function() return 'Hello!\n你好' end,
        GetStart=function() return 90050 end,GetEnd=function() return 90075 end}}
end
request('subtitle_head',{timelineId=ids[1]},function(r)
    check(r.ok and r.data.frame==90050 and reads==0 and endReads==0,'light poll never enumerates subtitles or reads duration')
end)
request('subtitle_snapshot',{timelineId=ids[1],track=0},function(r)
    check(r.ok and r.data.track==1 and r.data.tracks[1].enabled and reads==1,'auto enabled track')
    check(r.data.startFrame==90000 and r.data.endFrame==90900 and endReads==1,'absolute bounds for script playback')
    t1.GetEndFrame=function() error('end frame unavailable') end
    local c=r.data.cues[1]
    check(c.id=='unique:cue1' and c.text=='Hello!\n你好' and c.tc=='01:00:02:00' and c.last==90075,'raw identity and absolute clock')
    t1.states.subtitle1=false
end)
request('subtitle_snapshot',{timelineId=ids[1],track=0},function(r)
    check(r.ok and r.data.track==0 and reads==1 and not r.data.endFrame,'disabled track excluded even if duration is unavailable')
    t1.GetEndFrame=nil
end)
request('subtitle_snapshot',{timelineId=ids[1],track=1},function(r)
    check(r.ok and r.data.track==1 and reads==2,'explicit disabled track readable')
    t1.states.subtitle1=nil;t1.GetItemListInTrack=function() return nil end
end)
request('subtitle_snapshot',{timelineId=ids[1],track=1},function(r)
    check(not r.ok,'failure is not empty track')
    t1.GetItemListInTrack=oldItems;t1.GetStartFrame=oldStart
end)
request('subtitle_head',{timelineId=ids[2]},function(r) check(not r.ok,'reject stale timeline') end)
for _,fps in ipairs({24,25,30,29.97}) do
    local drop=fps==29.97
    local start=drop and '01:00:00;00' or '01:00:00:00'
    local clock=M.timeline_clock({GetStartFrame=function() return 1234 end,GetStartTimecode=function() return start end},fps)
    check(clock.at(1234)==start and clock.position(clock.at(1234+1800))==3034,'offset and DF round trip')
    if drop then check(clock.at(3034)=='01:01:00;02','drop skips 00 and 01') end
end
local originalPool=a.GetMediaPool
a.GetMediaPool=function() error('freeze_context must not scan media folders') end
request('probe',{},function(r)
    check(r.ok and r.data.projectId==a.id and r.data.sync==nil and r.data.timelines==nil and r.data.rendering==nil,'startup probe reads identity without tick or snapshot')
end)
request('freeze_context',{},function(r)
    check(r.ok and r.data.projectId==a.id and r.data.projectName==a.name and r.data.timelines==nil,'freeze context reads identity without catalog traversal')
    check(imports==0 and #a.jobs==0 and #a.switchLog==0,'freeze context performs no editing or sync imports');active=nil
end)
request('freeze_context',{},function(r) check(r.ok and r.data.projectId=='','freeze context handles closed project');active=b end)
request('freeze_context',{},function(r) check(r.ok and r.data.projectId==b.id,'freeze context uses actual current project');active=a;a.GetMediaPool=originalPool end)
request('snapshot',{},function(r) check(r.ok and #r.data.timelines==2,'snapshot') end)
request('tick',{},function(r) check(r.ok,'cached connection works');resolve.GetProjectManager=nil;nextResolve={GetProjectManager=validManager} end)
request('snapshot',{},function(r)
    check(r.ok and #r.data.timelines==2 and acquireCalls==2,'stale Resolve proxy reacquired before reading project')
    nextResolve.GetProjectManager=nil
end)
request('snapshot',{},function(r)
    check(not r.ok and r.error:find('正在重新连接',1,true) and not r.error:find('nil value',1,true),'unavailable replacement reports actionable connection message')
    nextResolve={GetProjectManager=validManager}
end)
request('snapshot',{},function(r)
    check(r.ok and #r.data.timelines==2,'next request recovers after unavailable proxy')
    nextResolve.GetProjectManager=function() return nil end
end)
request('snapshot',{},function(r)
    check(not r.ok and r.error:find('正在重新连接',1,true),'missing project manager retries without crashing')
    local savedScriptapp,nilCalls=bmd.scriptapp,0
    bmd.scriptapp=function() nilCalls=nilCalls+1;return nil end
    nextResolve={GetProjectManager=validManager}
    _G._restoreScriptapp=function() bmd.scriptapp=savedScriptapp;return nilCalls end
end)
request('tick',{},function(r)
    local nilCalls=_G._restoreScriptapp();_G._restoreScriptapp=nil
    check(r.ok and r.data.connected==false and r.data.projectId=='' and nilCalls==1,'fresh nil scriptapp does not double-call Resolve IPC')
end)
request('snapshot',{},function(r) check(r.ok and imports==0 and #a.jobs==0 and t1.name=='0000','reconnection reads never mutate project') end)
request('rename',{ids=ids,oldNames={'0000','10'},newNames={'293','294'},options={mode=3,sort=3,start=293,digits=0,prefix='',suffix=''}},function(r) check(r.ok and t1.name=='293' and t2.name=='294','rename') end)
request('copy',{ids={ids[1]},targetId='unique:'..a.root.id,options={count=2,start=300,digits=0,prefix='',suffix=''}},function(r) check(r.ok and #a.timelines==4 and t1.name=='293','duplicate keeps original') end)
request('copy',{ids={ids[2]},targetId='',options={count=5,numbers={20,1,2,4,5},digits=3,prefix='第',suffix='集'}},function(r)
    check(r.ok and #a.timelines==9 and t2.name=='294' and a.current==t1,'explicit copy uses one source and restores the active timeline')
    for i,expected in ipairs({'第020集','第001集','第002集','第004集','第005集'}) do
        check(a.timelines[4+i].name==expected,'copy preserves specified order and gaps at '..i)
    end
end)
for _,invalid in ipairs({
    {count=2,numbers={21}}, {count=1,numbers={21,22}}, {count=1,numbers='21'}, {count=2,numbers={21,21}},
    {count=2,numbers={21,300}}, {count=2,numbers={21,293}}, {count=2,numbers={21,0.5}},
    {count=2,numbers={21,-1}}, {count=2,numbers={21,1000000001}}, {count=2,numbers={21,'22'}}
}) do
    invalid.start=401;invalid.digits=0
    request('copy',{ids={ids[1]},targetId='unique:'..a.root.id,options=invalid},function(r)
        check(not r.ok and #a.timelines==9 and t1.name=='293','invalid or occupied episode rejects the full batch before the first copy')
    end)
end
request('snapshot',{},function(r) a.switchLog={} end)
for _,kind in ipairs({'video','audio','subtitle'}) do local trackKind=kind;request('track_state',{ids=ids,kind=trackKind,indices='1'},function(r)
    check(r.ok and #r.data.results==2 and r.data.results[1].message:find('开启',1,true) and r.data.results[2].message:find('开启',1,true),'batch track state reads active context for '..trackKind)
    check(a.current==t1,'track state query restores original timeline for '..trackKind)
    check(#a.switchLog==2 and a.switchLog[1]==t2 and a.switchLog[2]==t1,'track state restores once at batch end for '..trackKind);a.switchLog={}
end) end
request('track_set',{ids=ids,kind='video',indices='1-2',enabled=false},function(r) check(r.ok and t1.states.video1==false and t2.states.video2==false,'track toggle') end)
request('track_set_mixed',{ids=ids,kind='video',enableIndices='1',disableIndices='2'},function(r)
    check(r.ok and r.data.failed==0 and t1.states.video1==true and t1.states.video2==false and t2.states.video1==true and t2.states.video2==false,'mixed track request applies both targets to selected timelines')
    check(a.current==t1,'mixed track request restores original timeline')
end)
request('track_set_mixed',{ids=ids,kind='video',enableIndices='1',disableIndices='1-2'},function(r)
    check(not r.ok and t1.states.video1==true and t1.states.video2==false,'overlapping mixed request rejects without mutations')
end)
request('track_add',{ids=ids,kind='video',count=2,audioType='stereo',placement=1,anchor=1},function(r) check(r.ok and t1.counts.video==4 and t2.counts.video==4,'track insertion') end)
request('snapshot',{},function(r) a.switchLog={} end)
request('timeline_qc',{ids=ids,rules={names=true}},function(r)
    check(r.ok and #r.data.timelines==2 and r.data.checked==2 and #r.data.findings==0 and #a.switchLog==0,'QC bridge reads chosen timelines without navigation')
end)
request('render',{ids=ids,qualityRules={width=1920},configs={{preset='成片',target=root}},autoStart=true},function(r)
    check(r.ok and r.data.gateStatus=='blocked' and r.data.added==0 and #a.jobs==0 and #a.switchLog==0,'delivery preflight blocks before any native queue mutation')
end)
request('render',{ids=ids,configs={{preset='成片',target=root},{preset='无字幕',target=root}}},function(r)
    check(r.ok and #a.jobs==4 and r.data.failed==0 and a.startCalls==0,'render configs do not start without explicit option')
    check(#a.switchLog==4 and a.switchLog[1]==t2 and a.switchLog[2]==t1 and a.switchLog[3]==t2 and a.switchLog[4]==t1,'render bridge restores once across all presets, skipping already active timeline')
end)
request('render',{ids=ids,configs={{preset='成片',target=root}},autoStart=true},function(r)
    check(r.ok and r.data.renderStarted and r.data.added==2 and a.startCalls==1,'auto start confirmed new batch')
    check(#a.started==2 and a.started[1]==a.jobs[5].JobId and a.started[2]==a.jobs[6].JobId,'old queue IDs excluded from automatic render')
    a.failStart=true
end)
request('render',{ids=ids,configs={{preset='成片',target=root}},autoStart=true},function(r)
    check(r.ok and not r.data.renderStarted and r.data.failed==0 and r.data.added==2 and r.data.renderStartError and a.startCalls==2,'start refusal preserves added jobs and reports separately')
    a.failStart=false;a.failAddAt=a.addCalls+2
end)
request('render',{ids=ids,configs={{preset='成片',target=root}},autoStart=true},function(r)
    check(r.ok and not r.data.renderStarted and r.data.failed==1 and r.data.added==1 and a.startCalls==2,'partial add never starts rendering')
    a.failAddAt=nil;a.hideJobs=true
end)
request('render',{ids=ids,configs={{preset='成片',target=root}},autoStart=true},function(r)
    check(r.ok and not r.data.renderStarted and r.data.failed==2 and r.data.added==2 and a.startCalls==2,'unverified jobs never start rendering')
    a.hideJobs=false;a.failRestoreTo=t1
end)
request('render',{ids={ids[2]},configs={{preset='成片',target=root}},autoStart=true},function(r)
    check(r.ok and r.data.added==1 and r.data.failed==0 and not r.data.renderStarted and r.data.restoreWarning~='' and a.startCalls==2,'restore warning preserves job IDs and prevents automatic rendering')
    a.failRestoreTo=nil;a.current=t1
end)
request('snapshot',{},function()
    a.jobs[#a.jobs+1]={JobId='rename-complete'};a.jobs[#a.jobs+1]={JobId='rename-pending'}
    a.GetRenderJobStatus=function(_,jobId) return {JobStatus=jobId=='rename-complete' and 'Complete' or 'Rendering',CompletionPercentage=jobId=='rename-complete' and 100 or 50} end
end)
request('audio_stems_rename_check',{jobIds={'rename-complete','rename-pending','rename-missing'}},function(r)
    check(r.ok and r.data.projectId==a.id and r.data.results[1].complete==true and r.data.results[2].complete==false and r.data.results[3].complete==false,'rename checks only completed existing render jobs')
    a.IsRenderingInProgress=function() return true end
end)
request('audio_stems_rename_check',{jobIds={'rename-complete'}},function(r)
    check(not r.ok,'rename checks reject active rendering');a.IsRenderingInProgress=function() return false end
end)
for _,state in ipairs({{name='完成',pct=100,done=true},{name='Complete',pct=100,done=true},{name='完成',pct=99,done=false},{name='失败',pct=100,done=false},{name='Rendering',pct=100,done=false},{name='未知',pct=100,done=false}}) do
    request('snapshot',{},function() a.GetRenderJobStatus=function() return {JobStatus=state.name,CompletionPercentage=state.pct} end end)
    request('audio_stems_rename_check',{jobIds={'rename-complete','rename-missing'}},function(r)
        check(r.ok and r.data.results[1].complete==state.done and r.data.results[2].complete==false,'localized status '..state.name..' at '..state.pct)
    end)
end

local realWorker=M.start_worker
M.start_worker=function(plans,options,job) check(#plans==2 and plans[1].outputName=='293','export plans');assert(M.write_new(job..'\\finished.txt','done')) end
request('export',{ids=ids,reportRoot=root,options={drt=false,srt=true,media=false,srtDir=root,track=1,keepBlank=false}},function(r) check(r.ok and M.exists(root..'\\293.srt'),'real SRT export') end)
request('sync_start',{source=source,targetId='unique:'..a.root.id,interval=2},function(r)
    check(r.ok,'sync starts')
end)
request('tick',{omitSyncRows=true},function(r) check(r.ok and r.data.sync.rowsOmitted and not r.data.sync.rows and r.data.sync.state=='running','background sync skips details but keeps monitoring') end)
for i=1,3 do request('tick',{},function(r) check(r.ok,'sync tick') end) end
request('tick',{},function(r)
    local count=0;for _,row in ipairs(r.data.sync.rows) do if row.kind=='素材' then count=count+1;check(row.status=='已同步','newly imported media displays synced') elseif row.kind=='文件夹' then check(row.status=='已新建','new folder displays created') end end
    check(count==3,'newly imported statuses verified')
    check(imports==3 and wrongImports==0,'recursive Unicode sync')
    check(r.data.sync.state=='running' and r.data.sync.checking==false and r.data.sync.message:find('自动监控中，等待下次检查',1,true),'completed scan remains enabled but reports waiting')
end)
request('tick',{},function(r) check(r.data.sync.checking==false and imports==3,'waiting tick does not import unchanged files');active=b end)
request('tick',{},function(r) check(r.ok and r.data.paused==1 and r.data.projectId==b.id,'same-name project pauses') end)
request('rename',{ids=ids,options={mode=3,sort=3,start=500,digits=0,prefix='',suffix=''}},function(r) check(not r.ok and t1.name=='293','cross-project mutation guard');active=a end)
request('tick',{},function(r) check(r.ok and r.data.sync.state=='running' and imports==3,'return resumes without duplicates') end)
request('tick',{},function(r) failProjectRead=true end)
request('tick',{},function(r) check(not r.ok,'temporary project API failure is reported') end)
request('tick',{},function(r) check(r.ok and r.data.sync.state=='running' and imports==3,'retry preserves sync after temporary project API failure') end)
request('sync_stop',{},function(r) check(r.ok and r.data.sync.state=='stopped','manual stop');active=b end)
request('tick',{},function(r) active=a end)
request('tick',{},function(r) check(r.ok and r.data.sync.state=='stopped','manual stop is not resurrected');active=nil end)
request('tick',{},function(r) check(r.ok and r.data.projectId=='','missing project');active=a end)
request('tick',{},function(r) check(r.ok and r.data.sync.state=='stopped','reopen stopped project') end)
request('sync_now',{source=source,targetId='unique:'..a.root.id,interval=2},function(r) check(r.ok,'one-off sync') end)
request('sync_stop',{},function(r) check(r.ok,'one-off stop') end)
request('tick',{},function(r) check(r.ok and r.data.sync.state=='stopped','one-off stop is not resurrected') end)
-- Multiple roots preserve their own journals and run round-robin under one project.
local other=root..'\\OtherInput'
request('sync_start',{sources={source,source..'\\',other},targetId='unique:'..a.root.id,interval=2},function(r) check(r.ok and #r.data.sync.sources==2,'multiple sources deduplicate') end)
for i=1,4 do request('tick',{},function(r) check(r.ok,'multi-source tick') end) end
request('tick',{},function(r) check(imports==4 and wrongImports==0,'both roots sync without repeating existing imports');active=b end)
request('tick',{},function(r) check(r.ok and r.data.paused==1,'multiple roots pause together');active=a end)
request('tick',{},function(r) check(r.ok and #r.data.sync.sources==2 and r.data.sync.state=='running','multiple roots resume together') end)
request('sync_stop',{},function(r) check(r.ok and r.data.sync.state=='stopped','multiple roots stop together') end)
request('sync_start',{sources={root..'\\queued_folder',root..'\\missing'},targetId='unique:'..a.root.id},function(r)
    check(not r.ok and imports==4,'invalid second root prevents importing valid first root')
    local found=false;for _,child in ipairs(a.root.children) do if child.name=='queued_folder' then found=true end end
    check(not found,'all roots validate before creating media pool folders')
end)
request('sync_start',{sources={source,source..'\\音乐'},targetId='unique:'..a.root.id},function(r) check(not r.ok and imports==4,'nested roots rejected without writes') end)
request('sync_start',{sources={source,root..'\\alias\\SyncInput'},targetId='unique:'..a.root.id},function(r) check(not r.ok and imports==4,'same-name roots rejected without writes') end)
local heldLock
request('snapshot',{},function(r) heldLock=M.sync_lock(M.sync_storage(a.id..'\nunique:'..a.root.id..'\n'..M.sync_key(other))) end)
request('sync_start',{sources={root..'\\queued_folder',other},targetId='unique:'..a.root.id},function(r)
    check(not r.ok and imports==4,'busy second source prevents partial imports')
    M.sync_unlock(heldLock);heldLock=nil
    local firstLock=M.sync_lock(M.sync_storage(a.id..'\nunique:'..a.root.id..'\n'..M.sync_key(root..'\\queued_folder')));M.sync_unlock(firstLock)
    check(true,'failed group start releases earlier source locks')
end)
request('sync_now',{sources={source,other},targetId='unique:'..a.root.id},function(r) check(r.ok and r.data.sync.checking==true,'multi-source one-off reports pending checks') end)
for i=1,4 do request('tick',{},function(r) check(r.ok,'multi-source one-off tick') end) end
request('tick',{},function(r) check(r.data.sync.state=='stopped' and r.data.sync.checking==false and r.data.sync.message:find('本次同步完成',1,true) and not r.data.sync.message:find('自动监控中',1,true) and imports==4,'one-off completes without claiming monitoring or repeating imports') end)
request('sync_start',{sources={source,other},targetId='unique:'..a.root.id,interval=2},function(r) check(r.ok,'monitoring restarts after one-off') end)
for i=1,3 do request('tick',{},function(r) check(r.ok,'monitoring completes all roots') end) end
request('tick',{},function(r)
    check(r.data.sync.checking==false and imports==4,'multiple roots idle without duplicate imports')
    now=now+3
end)
for i=1,4 do request('tick',{},function(r) check(r.ok,'scheduled unchanged rescan') end) end
request('tick',{},function(r)
    check(r.data.sync.state=='running' and r.data.sync.checking==false and imports==4,'scheduled rescan returns to waiting without importing unchanged files')
    local count=0;for _,row in ipairs(r.data.sync.rows) do if row.kind=='文件夹' or row.kind=='素材' then count=count+1;check(row.status=='已存在','existing folder or media displays already present') end end
    check(count>0,'existing folder statuses were checked')
end)
request('sync_stop',{},function(r) check(r.data.sync.state=='stopped' and r.data.sync.checking==false,'stopping monitoring clears checking status') end)
-- Recording markers must block partial MP4s; pending files retry promptly without a manual sync.
local recording=other..'\\recording.mp4';local marker=recording..'.recording'
local ffi=require('ffi');local kernel=ffi.load('kernel32')
local function delete_test_file(path)
    local n=kernel.MultiByteToWideChar(65001,8,path,#path,nil,0);local wide=ffi.new('wchar_t[?]',n+1)
    assert(kernel.MultiByteToWideChar(65001,8,path,#path,wide,n)==n);assert(kernel.DeleteFileW(wide)~=0)
end
request('sync_saved',{path=recording},function(r) check(r.ok and r.data.sync.state=='stopped' and imports==4,'save notification never enables stopped monitoring') end)
request('sync_start',{sources={source,other},targetId='unique:'..a.root.id,interval=180},function(r) check(r.ok,'long-interval monitoring starts') end)
for i=1,3 do request('tick',{},function(r) check(r.ok,'initial long-interval scan') end) end
request('tick',{},function(r) assert(M.write_new(recording,'test-mp4'));assert(M.write_new(marker,'active'));now=now+181 end)
for i=1,4 do request('tick',{},function(r) check(r.ok,'recording scan') end) end
request('tick',{},function(r)
    check(r.data.sync.counts.waiting==1 and imports==4,'in-progress MP4 waits instead of importing')
    local found=false;for _,row in ipairs(r.data.sync.rows) do if row.status=='正在录制，保存后自动同步' then found=true end end;check(found,'recording wait has specific explanation')
    delete_test_file(marker);now=now+3
end)
for i=1,4 do request('tick',{},function(r) check(r.ok,'automatic pending-file retry') end) end
request('tick',{},function(r) now=now+3 end)
for i=1,4 do request('tick',{},function(r) check(r.ok,'automatic stable-file retry') end) end
request('tick',{},function(r) check(imports==5,'finished recording imports automatically before 180-second interval') end)
local saved=other..'\\saved.mp4'
request('tick',{},function(r) assert(M.write_new(saved,'saved-mp4')) end)
request('sync_saved',{path=saved},function(r) check(r.ok and r.data.sync.counts.waiting==1,'saved notification expedites the matching root');now=now+4 end)
for i=1,4 do request('tick',{},function(r) check(r.ok,'saved recording stable retry') end) end
request('tick',{},function(r) check(imports==6,'saved recording notification completes automatically') end)
request('sync_stop',{},function(r) check(r.ok,'stop after recording checks') end)
request('sync_saved',{path=saved},function(r) check(r.ok and r.data.sync.state=='stopped' and imports==6,'late save notification preserves manual stop') end)
local externallyAdded='D:\\下载\\external-observed.jpg'
request('snapshot',{},function(r)
    for _,bin in ipairs(a.root.children) do if bin.name=='SyncInput' then
        local external={id=uid(),GetUniqueId=function(self) return self.id end,GetClipProperty=function(_,key) return key=='Date Added' and 'external-test-time' or externallyAdded end}
        bin.clips[#bin.clips+1]=external
    end end
end)
request('sync_start',{sources={source},targetId='unique:'..a.root.id,interval=180},function(r) check(r.ok and imports==6,'observing outside media does not import it') end)
request('sync_stop',{},function(r) check(r.ok,'stop after external observation') end)
local singlePath='\\\\NAS\\音效 素材\\打雷02.WAV'
local beforeSingle
request('snapshot',{},function(r) beforeSingle=imports end)
request('import_media',{path=singlePath},function(r)
    check(r.ok and imports==beforeSingle+1,'single UNC audio imports exactly once: '..tostring(r.error)..' '..tostring(imports)..' / '..tostring(beforeSingle))
    check(a:GetMediaPool():GetCurrentFolder()==a.root,'single import preserves current bin')
end)
request('import_media',{path=singlePath:lower()},function(r) check(r.ok and imports==beforeSingle+1 and r.data.message:find('已存在',1,true),'same-path existing clip does not import twice') end)
request('import_media',{path=''},function(r) check(not r.ok and imports==beforeSingle+1,'empty path rejected without import');active=b end)
request('import_media',{path=singlePath},function(r) check(not r.ok and imports==beforeSingle+1,'changed project rejected before import');active=a end)
local realImport
request('snapshot',{},function(r) realImport=a:GetMediaPool().ImportMedia;a:GetMediaPool().ImportMedia=function() return {__flags=0} end end)
request('import_media',{path='D:\\unsupported.xyz'},function(r) check(not r.ok and r.error:find('达芬奇未导入该文件',1,true),'metadata-only return is rejected as unsupported, not missing target');a:GetMediaPool().ImportMedia=realImport end)
local musicTarget=folder('音乐');local sfxTarget=folder('音效');a.root.children[#a.root.children+1]=musicTarget;a.root.children[#a.root.children+1]=sfxTarget
local categorizedImports
request('snapshot',{},function(r) categorizedImports=imports end)
request('import_media',{path=singlePath,targetId='unique:'..musicTarget.id,category='music'},function(r)
    check(r.ok and #musicTarget.clips==1 and imports==categorizedImports+1,'music imports into explicit target')
    check(a:GetMediaPool():GetCurrentFolder()==a.root,'categorized import restores original bin')
end)
request('import_media',{path=singlePath:lower(),targetId='unique:'..musicTarget.id,category='music'},function(r) check(r.ok and imports==categorizedImports+1,'categorized duplicate does not import twice') end)
request('import_media',{path=singlePath,targetId='unique:'..sfxTarget.id,category='sfx'},function(r) check(r.ok and #sfxTarget.clips==1 and imports==categorizedImports+2,'sound effects use independent target') end)
request('import_media',{path=singlePath,category='music'},function(r) check(not r.ok and imports==categorizedImports+2,'categorized import never falls back to current folder') end)
request('import_media',{path=singlePath,targetId='missing',category='sfx'},function(r) check(not r.ok and imports==categorizedImports+2,'missing target rejects without import') end)
request('import_media',{path=singlePath,targetId='unique:'..musicTarget.id,category='unknown'},function(r) check(not r.ok and imports==categorizedImports+2,'unknown import category rejects') end)
request('video_overlay_cancel',{token='missing-token'},function(r) check(r.ok and r.data.completed==0,'cancel expired preview is a data-only operation across project switches') end,'previous-project')
local mappedBefore,childBefore
request('sync_stop',{},function() mappedBefore=imports;childBefore=#musicTarget.children end)
request('sync_start',{sources={source,other},targetId='unique:'..a.root.id,mappings={{source=source,targetId='unique:'..musicTarget.id},{source=other,targetId='missing-target'}}},function(r)
    check(not r.ok and imports==mappedBefore and #musicTarget.children==childBefore,'invalid later mapped target prevents all media-pool writes')
end)
local mappedArgs={sources={source,other},targetId='unique:'..a.root.id,interval=300,mappings={{source=source,targetId='unique:'..musicTarget.id},{source=other,targetId='unique:'..sfxTarget.id}}}
request('sync_start',mappedArgs,function(r) check(r.ok and #r.data.sync.mappings==2,'per-source targets returned in status') end)
for i=1,8 do request('tick',{},function(r) check(r.ok,'mapped source scan') end) end
request('tick',{},function(r)
    check(#musicTarget.children==1 and musicTarget.children[1].name=='SyncInput','first source routed to selected parent')
    check(#sfxTarget.children==1 and sfxTarget.children[1].name=='OtherInput','second source routed to independent parent')
    check(#musicTarget.children[1].clips>0 and #sfxTarget.children[1].clips>0,'mapped sources actually import into their own bins')
    check(r.data.sync.checking==false,'mapped sources finish');mappedBefore=imports
end)
request('sync_stop',{},function(r) check(r.ok,'stop mapped sources') end)
request('sync_start',mappedArgs,function(r) check(r.ok,'restart mapped sources') end)
for i=1,5 do request('tick',{},function(r) check(r.ok and imports==mappedBefore,'mapped restart deduplicates against original targets') end) end
request('sync_stop',{},function(r) check(r.ok,'stop before same-name routes') end)
request('sync_now',{sources={source,root..'\\alias\\SyncInput'},targetId='unique:'..a.root.id,mappings={{source=root..'\\alias\\SyncInput',targetId='unique:'..sfxTarget.id}}},function(r) check(r.ok,'same-name roots allowed at different targets') end)
for i=1,4 do request('tick',{},function(r) check(r.ok,'same-name mapped roots finish') end) end
request('sync_now',{sources={source,root..'\\alias\\SyncInput'},targetId='unique:'..a.root.id,mappings={{source=root..'\\alias\\SyncInput',targetId='unique:'..a.root.id}}},function(r) check(not r.ok,'same-name collision rejects explicit target equal to default') end)
local xjFile=root..'\\xj_out.srt'
request('snapshot',{},function() assert(M.write_new(xjFile,'1\r\n00:00:00,000 --> 00:00:01,000\r\nhi\r\n')) end)
request('import_to_bin',{targetId='unique:'..musicTarget.id,files={xjFile}},function(r)
    check(r.ok and r.data.imported==1 and r.data.bin=='音乐','import_to_bin routes to selected targetId folder')
    check(a:GetMediaPool():GetCurrentFolder()==a.root,'import_to_bin restores original bin')
end)
request('import_to_bin',{targetId='unique:'..musicTarget.id,files={xjFile}},function(r)
    check(r.ok and r.data.imported==0 and r.data.already==1,'import_to_bin skips already imported files')
end)
request('import_to_bin',{targetId='',binName='智能修正输出',files={xjFile}},function(r)
    check(r.ok and r.data.imported==1 and r.data.bin=='智能修正输出','import_to_bin auto-creates named child bin under Master')
end)
request('import_to_bin',{targetId='missing-bin',files={xjFile}},function(r)
    check(not r.ok,'import_to_bin rejects missing explicit targetId')
end)
local xjTwo=root..'\\exact-2.srt'
local xjThree=root..'\\exact-3.srt'
local originalImport,priorImports
request('snapshot',{},function()
    assert(M.write_new(xjTwo,'2') and M.write_new(xjThree,'3'));priorImports=imports
end)
request('import_to_bin',{targetId='unique:'..musicTarget.id,files={xjTwo,root..'\\missing-4.srt'}},function(r)
    check(not r.ok and imports==priorImports,'missing file in explicit list fails before any import')
    local pool=a:GetMediaPool();originalImport=pool.ImportMedia
    pool.ImportMedia=function(self,files) return originalImport(self,{files[1]}) end
end)
request('import_to_bin',{targetId='unique:'..musicTarget.id,files={xjTwo,xjThree}},function(r)
    check(not r.ok and r.error:find('1 / 2',1,true) and a:GetMediaPool():GetCurrentFolder()==a.root,'partial import reports actual number and restores folder')
    a:GetMediaPool().ImportMedia=originalImport
end)
request('import_to_bin',{targetId='unique:'..musicTarget.id,files={xjTwo,xjThree,xjThree}},function(r)
    check(r.ok and r.data.imported==1 and r.data.already==2 and imports==priorImports+2,'retry imports only missing item and drops duplicate request entries')
    for _,c in ipairs(musicTarget.clips) do c.GetName=function(self) return M.basename(self:GetClipProperty('File Path')) end end
end)
request('media_bin_view',{folderId='unique:'..musicTarget.id},function(r)
    check(r.ok and #r.data.rows==#musicTarget.clips and r.data.folder=='音乐' and a:GetMediaPool():GetCurrentFolder()==a.root,'read chosen folder without visiting subfolder clips or switching folder')
end)
local jobStatuses={}
local isRenderingNow=false
local queueReads=0
local getJobs=a.GetRenderJobList
request('snapshot',{},function()
    b.IsRenderingInProgress=function() return isRenderingNow end
    b.GetRenderJobStatus=function(_,jobId) return jobStatuses[jobId] or {JobStatus='就绪',CompletionPercentage=0} end
    b.jobs[#b.jobs+1]={JobId='b-old-xj',PresetName='星酱横屏',TargetDir='D:\\下载',OutputFilename='b-old.mp4',TimelineName='b-old',IsExportVideo=true}
    jobStatuses['b-old-xj']={JobStatus='完成',CompletionPercentage=100}
    active=b
end)
request('tick',{},function(r)
    check(r.ok and r.data.projectId==b.id and type(r.data.xingJiangRenderJobs)=='table' and #r.data.xingJiangRenderJobs==0,'pre-existing completed XingJiang job is baselined without triggering')
    active=a
    a.IsRenderingInProgress=function() return isRenderingNow end
    a.GetRenderJobStatus=function(_,jobId) return jobStatuses[jobId] or {JobStatus='就绪',CompletionPercentage=0} end
    a.jobs[#a.jobs+1]={JobId='old-xj',PresetName='星酱横屏',TargetDir='D:\\下载',OutputFilename='old.mp4',TimelineName='old',IsExportVideo=true}
    jobStatuses['old-xj']={JobStatus='完成',CompletionPercentage=100}
end)
request('tick',{},function(r)
    check(r.ok and r.data.projectId==a.id and type(r.data.xingJiangRenderJobs)=='table' and #r.data.xingJiangRenderJobs==0,'returning to project baselines pre-existing completed job without triggering')
    a.jobs[#a.jobs+1]={JobId='audio-1',PresetName='Audio Only',TargetDir='D:\\下载',OutputFilename='79.wav',TimelineName='79',IsExportVideo=false}
    a.jobs[#a.jobs+1]={JobId='xj-no-video',PresetName='星酱竖屏',TargetDir='D:\\下载',OutputFilename='mute.wav',TimelineName='80',IsExportVideo=false}
    a.GetRenderJobList=function(...) queueReads=queueReads+1;return getJobs(...) end
end)
request('tick',{background=true},function(r)
    check(r.ok and queueReads==0,'idle background does not repeatedly scan the queue')
    isRenderingNow=true
end)
request('tick',{background=true},function(r)
    check(queueReads==1,'active render bypasses idle delay')
    check(r.ok and #r.data.xingJiangRenderJobs==0,'audio/non-video render start emits nothing')
    jobStatuses['audio-1']={JobStatus='完成',CompletionPercentage=100}
    jobStatuses['xj-no-video']={JobStatus='完成',CompletionPercentage=100}
    isRenderingNow=false
end)
request('tick',{background=true},function(r)
    check(queueReads==2,'render completion bypasses idle delay')
    a.GetRenderJobList=getJobs
    check(r.ok and #r.data.xingJiangRenderJobs==0,'audio and disabled-video jobs never emit XingJiang render events')
    a.jobs[#a.jobs+1]={JobId='xj-portrait-1',PresetName='星酱竖屏',TargetDir='D:\\下载',OutputFilename='37.mp4',TimelineName='37',IsExportVideo=true}
    a.jobs[#a.jobs+1]={JobId='xj-cancelled',PresetName='星酱横屏',TargetDir='D:\\下载',OutputFilename='38.mp4',TimelineName='38',IsExportVideo=true}
    jobStatuses['xj-portrait-1']={JobStatus='正在渲染',CompletionPercentage=40}
    jobStatuses['xj-cancelled']={JobStatus='排队',CompletionPercentage=0}
    isRenderingNow=true
end)
request('tick',{},function(r)
    check(r.ok and #r.data.xingJiangRenderJobs==0,'active render buffers pending completions until render finishes')
    jobStatuses['xj-portrait-1']={JobStatus='完成',CompletionPercentage=100}
    jobStatuses['xj-cancelled']={JobStatus='已取消',CompletionPercentage=50}
end)
request('tick',{},function(r)
    check(r.ok and #r.data.xingJiangRenderJobs==0,'still rendering second job holds flush until IsRenderingInProgress becomes false')
    isRenderingNow=false
end)
request('tick',{},function(r)
    check(r.ok and #r.data.xingJiangRenderJobs==1,'flushes completed XingJiang preset job once rendering ends')
    local j=r.data.xingJiangRenderJobs[1]
    check(j.jobId=='xj-portrait-1' and j.preset=='星酱竖屏' and j.targetDir=='D:\\下载' and j.outputFilename=='37.mp4','completed job carries exact preset, targetDir and outputFilename')
end)
request('tick',{},function(r)
    check(r.ok and #r.data.xingJiangRenderJobs==0,'completed XingJiang job is not emitted twice')
    isRenderingNow=true
    jobStatuses['old-xj']={JobStatus='正在渲染',CompletionPercentage=25}
end)
request('tick',{},function(r)
    check(r.ok and #r.data.xingJiangRenderJobs==0,'re-rendered existing XingJiang job clears done flag while active')
    jobStatuses['old-xj']={JobStatus='完成',CompletionPercentage=100}
    isRenderingNow=false
end)
request('tick',{},function(r)
    check(r.ok and #r.data.xingJiangRenderJobs==1 and r.data.xingJiangRenderJobs[1].jobId=='old-xj','re-rendered existing XingJiang job emits upon completion')
    active=b
end)
request('tick',{},function(r)
    check(r.ok and r.data.projectId==b.id and #r.data.xingJiangRenderJobs==0,'project switch resets render watch cleanly')
    active=a
end)
request('tick',{},function(r)
    check(r.ok and r.data.projectId==a.id and #r.data.xingJiangRenderJobs==0,'returning to project re-baselines completed jobs without false trigger')
end)
local importedPaths={}
local failImports=false
request('snapshot',{},function()
    a.presets={'成片','音频'}
    b.presets={'成片'}
    a.GetRenderPresetList=function() return a.presets end
    b.GetRenderPresetList=function() return b.presets end
    local importer=function(_,presetPath)
        importedPaths[#importedPaths+1]=presetPath
        if failImports then return false end
        local name=tostring(presetPath):match('([^\\/]+)%.xml$')
        assert(M.exists(presetPath),'preset XML exists on disk: '..tostring(presetPath))
        if name then active.presets[#active.presets+1]=name end
        return true
    end
    resolve.ImportRenderPreset=importer
    if nextResolve then nextResolve.ImportRenderPreset=importer end
end)
request('snapshot',{},function(r)
    check(r.ok and #importedPaths==2,'missing XingJiang presets auto-imported on snapshot')
    check(importedPaths[1]:match('星酱横屏%.xml$') and importedPaths[2]:match('星酱竖屏%.xml$'),'imported preset filenames match 星酱横屏.xml and 星酱竖屏.xml')
    check(r.data.xingJiangPresetInstall and #r.data.xingJiangPresetInstall.installed==2,'snapshot reports auto-installed preset names')
    local hasL,hasP=false,false
    for _,n in ipairs(r.data.presets) do if n=='星酱横屏' then hasL=true elseif n=='星酱竖屏' then hasP=true end end
    check(hasL and hasP,'snapshot returns updated preset list including newly installed XingJiang presets')
end)
request('snapshot',{},function(r)
    check(r.ok and #importedPaths==2 and r.data.xingJiangPresetInstall==nil,'existing XingJiang presets are not imported again')
    active=b; isRenderingNow=true
end)
request('snapshot',{},function(r)
    check(r.ok and #importedPaths==2,'auto-install waits while Resolve is rendering')
    isRenderingNow=false
end)
request('snapshot',{},function(r)
    check(r.ok and #importedPaths==4 and r.data.xingJiangPresetInstall and #r.data.xingJiangPresetInstall.installed==2,'new project missing presets auto-installs when idle')
    b.presets={'成片','星酱横屏'}
    failImports=true
    active=makeProject('失败测试','c-'..root)
    active.presets={'成片'}
    active.GetRenderPresetList=function() return active.presets end
end)
request('snapshot',{},function(r)
    check(r.ok and #importedPaths==6 and r.data.xingJiangPresetInstall and #r.data.xingJiangPresetInstall.warnings==2,'failed preset auto-import warns without failing snapshot')
end)
request('snapshot',{},function(r)
    check(r.ok and #importedPaths==6 and r.data.xingJiangPresetInstall==nil,'failed preset import does not spam retries on same project')
    active=a; resolve.ImportRenderPreset=nil; if nextResolve then nextResolve.ImportRenderPreset=nil end
end)
request('exit',{},function(r) check(r.ok,'graceful exit') end)
local index=0;local oldLines=io.lines
io.lines=function()
    return function()
        if previous and previous.after then previous.after(assert(responses[previous.request.id],'missing response')) end
        index=index+1;previous=requests[index]
        return previous and M.json(previous.request) or nil
    end
end
local read=function(path)
    if path:match('core.lua$') then return 'return TEST_CORE' end
    return M.read_text(path)
end
assert(loadfile('src/connectors/resolve/bridge.lua'))(read)
if previous and previous.after then previous.after(assert(responses[previous.request.id])) end
io.lines=oldLines;print=originalPrint;os.time=realTime
local beginEvent,inventoryEvent,verifiedEvent=false,false,false
for _,event in ipairs(auditEvents) do
 if event.event=='request_begin' then beginEvent=event.requestId~='' and event.action~='' end
 if event.event=='inventory_baseline' or event.event=='inventory_added' then inventoryEvent=event.data.attribution=='observed_only' and #event.data.clips<=40 end
 if event.event=='import_verified' then verifiedEvent=event.data.path~='' and event.data.clipId~='' end
end
local observedExternal,importedExternal=false,false
for _,event in ipairs(auditEvents) do
 if event.event=='inventory_added' then for _,clip in ipairs(event.data.clips) do if clip.path==externallyAdded:lower() then observedExternal=event.data.attribution=='observed_only' end end end
 if event.event=='import_request' and event.data.path==externallyAdded then importedExternal=true end
end
check(observedExternal and not importedExternal,'external media-pool change is observed without falsely claiming this app imported it')
check(beginEvent and inventoryEvent and verifiedEvent,'audit events carry request correlation, chunked inventory attribution and verified imports')
local outside=pcall(M.sync_file,{}, {},{path=root..'\\outside.wav'}, {},{},{},false,{}, {source=source})
check(not outside,'out-of-source paths reject before any media-pool write')
check(not pcall(M.sync_path,source..'\\..\\outside.wav'),'parent traversal cannot bypass source-directory boundary')
local foreign={GetUniqueId=function() return 'foreign-id' end,GetClipProperty=function() return 'D:\\下载\\image[1-5].png' end}
local bin={GetUniqueId=function() return 'bin-id' end,GetClipList=function() return {foreign} end}
local fakePool={GetCurrentFolder=function() return bin end,SetCurrentFolder=function() return true end,ImportMedia=function() return {foreign} end}
local key=M.sync_key(source..'\\music.wav')
local matched=pcall(M.sync_file,fakePool,bin,{path=source..'\\music.wav',age=30,fingerprint='stable'},{[key]={clipId='unique:foreign-id',fingerprint='stable'}},{},{},false,{}, {source=source})
check(not matched,'foreign image-sequence path cannot count as existing or pass import verification')
local starts=0
local renderMock={IsRenderingInProgress=function() return false end,GetRenderJobList=function() return {{JobId='new-job'}} end,StartRendering=function(_,list) starts=starts+1;return true end}
local verified={{status='ok',jobId='new-job'}}
check(not pcall(M.start_render_batch,renderMock,verified,2) and starts==0,'batch size mismatch blocks start')
check(not pcall(M.start_render_batch,renderMock,{{status='ok',jobId='missing'}},1) and starts==0,'removed job blocks start')
check(not pcall(M.start_render_batch,renderMock,{verified[1],verified[1]},2) and starts==0,'duplicate batch IDs block start')
check(not pcall(M.start_render_batch,renderMock,verified,1,function() error('project changed') end) and starts==0,'project checked again immediately before start')
renderMock.IsRenderingInProgress=function() return true end
check(not pcall(M.start_render_batch,renderMock,verified,1) and starts==0,'another active render blocks automatic start')
print('PASS '..checks..' bridge checks: JSON, project guards, rename, copy, tracks, render, SRT, recursive sync, pause/resume and stop')
