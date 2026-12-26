local factory=dofile('src/connectors/resolve/video_overlay.lua')
local core=dofile('src/connectors/resolve/core.lua')
local checks=0
local function check(value,label) assert(value,label);checks=checks+1;print('PASS '..label) end
local serial=0
local activeTimeline
local function setup()
    local state={imports=0,appends=0,fps='25',frames='150',active=true,switches={},catalogCalls=0,folderReads=0,trackReads={}}
    local function item(clip,start,duration)
        return {GetStart=function() return start end,GetEnd=function() return start+duration end,GetDuration=function() return duration end,GetName=function() return 'clip' end,GetMediaPoolItem=function()
            if state.requireActiveSource and activeTimeline~=state.targets.timeline then return nil end
            return clip
        end}
    end
    local folder={clips={__flags=0},GetUniqueId=function() return 'folder' end,GetName=function() return 'Master' end};folder.GetClipList=function() state.folderReads=state.folderReads+1;return folder.clips end
    local original={GetName=function() return 'original' end,GetUniqueId=function() return 'original' end}
    local t={tracks={{},{}},audio={{item(nil,100,100)}},locked={},disabled={}}
    function t:GetUniqueId() return 'timeline' end
    function t:GetName() return state.name or (self:GetUniqueId()=='timeline2' and '62' or '61') end
    state.targets={timeline=t}
    function t:GetTrackCount(kind) return #(kind=='video' and self.tracks or self.audio) end
    function t:GetItemListInTrack(kind,index) state.trackReads[kind..index]=(state.trackReads[kind..index] or 0)+1;local list=(kind=='video' and self.tracks or self.audio)[index];list.__flags=0;return list end
    function t:GetStartFrame() return 100 end
    function t:GetEndFrame() return state.finish or 200 end
    function t:GetSetting(key) assert(key=='timelineFrameRate');return tostring(state.timelineFps or 25) end
    function t:GetIsTrackLocked(_,index) assert(activeTimeline==self,'track flags require active timeline');return self.locked[index] or false end
    function t:GetIsTrackEnabled(_,index) if activeTimeline~=self then return false end;return not self.disabled[index] end
    function t:AddTrack(kind) assert(kind=='video');self.tracks[#self.tracks+1]={};return true end
    local pool={current=folder,children={}}
    folder.GetSubFolderList=function() return pool.children end
    function pool:GetRootFolder() return folder end
    function pool:AddSubFolder(parent,name)
        assert(parent==folder);local child={clips={},GetUniqueId=function() return 'child-'..name end,GetName=function() return name end}
        child.GetClipList=function() state.folderReads=state.folderReads+1;return child.clips end
        self.children[#self.children+1]=child;return child
    end
    function pool:GetCurrentFolder() return self.current end
    function pool:SetCurrentFolder(value) self.current=value;return true end
    function pool:ImportMedia(paths)
        state.imports=state.imports+1
        local out=state.emptyMarks and '' or '124';local mark=state.emptyMarks and {} or {out=124};local clip={GetClipProperty=function(_,key) return key=='File Path' and paths[1] or key=='FPS' and ((state.fpsByPath or {})[paths[1]] or state.fps) or key=='Frames' and state.frames or key=='Type' and ((state.typeByPath or {})[paths[1]] or state.type or 'Video') or key=='Out' and out or key=='In' and (mark['in'] and tostring(mark['in']) or '') or '' end}
        function clip:GetMarkInOut() return {video={['in']=mark['in'],out=mark.out},__flags=0} end
        function clip:SetMarkInOut(first,last,kind) assert(kind=='video');if state.refuseOut then return false end;mark={['in']=first,out=last};out=tostring(last);return true end
        function clip:ClearMarkInOut(kind) assert(kind=='video');mark={};out='';state.lastOut='';return true end
        function clip:SetClipProperty(key,value) assert(key=='Out' or key=='In');if key=='Out' then out=tostring(value);mark.out=tonumber(value);state.lastOut=out else mark['in']=tonumber(value) end;return true end
        self.current.clips[#self.current.clips+1]=clip;return {clip,__flags=0}
    end
    function pool:AppendToTimeline(clips)
        state.appends=state.appends+1;local info=clips[1];state.info=info
        local target=state.currentTimeline or t
        local duration=target:GetEndFrame()-target:GetStartFrame()
        local sourceFps=tonumber(info.mediaPoolItem:GetClipProperty('FPS'));if not sourceFps or sourceFps<=0 then sourceFps=tonumber(target:GetSetting('timelineFrameRate')) end
        local timelineFps=tonumber(target:GetSetting('timelineFrameRate'))
        local expectedEnd=duration*sourceFps/timelineFps
        if info.mediaPoolItem:GetClipProperty('Type')~='Still' and sourceFps-timelineFps>=0.001 then expectedEnd=math.ceil(expectedEnd-0.0001) end
        assert(info.mediaType==1 and info.startFrame==0 and math.abs(info.endFrame-expectedEnd)<0.00001 and info.recordFrame==100,'video only, source trim and timeline start frame')
        if state.type=='Still' then local mark=info.mediaPoolItem:GetMarkInOut().video;assert(mark.out==0 and mark['in']==0,'still marks must be explicitly initialized before append') end
        local actualDuration=duration
        if state.resolve21Rounding then actualDuration=math.floor(math.floor(info.endFrame+0.5)*timelineFps/sourceFps) end
        if state.badStillDuration then actualDuration=25 end
        local added=item(info.mediaPoolItem,100,actualDuration);target.tracks[info.trackIndex][#target.tracks[info.trackIndex]+1]=added
        if state.badAudio then t.audio[1][#t.audio[1]+1]=item(nil,100,100) end
        if state.badReadback then return {} end
        return {added,__flags=0}
    end
    local p={current=original,GetUniqueId=function() return 'project' end,GetMediaPool=function() return pool end,GetCurrentTimeline=function(self) return self.current end,SetCurrentTimeline=function(self,value) if state.failActivation and value==t then return false end;state.switches[#state.switches+1]=value:GetUniqueId();self.current=value;state.currentTimeline=value;activeTimeline=value;return true end,IsRenderingInProgress=function() return state.rendering or false end}
    local M={read_timeline_context=core.read_timeline_context,read_timeline_batch=core.read_timeline_batch,exists=function(path) return path~='D:\\missing.mp4',false end,sync_key=function(path) assert(type(path)=='string');return path:lower() end,media_folders=function() return {{folder=folder,folderId='unique:folder'}} end}
    setmetatable(M,{__index=core})
    local api=factory(M,function(id) assert(id=='project' and state.active,'wrong project');return p end,function(_,ids) state.catalogCalls=state.catalogCalls+1;local result={};for _,id in ipairs(ids) do local target=assert(state.targets[id],'unknown timeline');result[#result+1]={timeline=target,timelineId=id,name=id=='timeline' and '61' or '62'} end;return result end,function() end)
    local function preview(mode,track,path,kind)
        serial=serial+1;return api.preview({id=tostring(serial),projectId='project',args={mappings={{id='timeline',path=path or 'D:\\61.mp4'}},mode=mode or 'top',track=track,kind=kind}})
    end
    local function apply(plan,confirmed) return api.apply({projectId='project',args={token=plan.token,confirmRateMismatch=confirmed}}) end
    return state,t,p,pool,folder,api,preview,apply,original,item
end
do local s,t,p,pool,folder,api,preview,apply,original=setup();local plan=preview();check(s.imports==0 and s.appends==0 and p.current==original,'preview is read only');check(plan.rows[1].track==2 and not plan.rows[1].newTrack,'reuse empty highest video track');local result=apply(plan);check(result.failed==0 and s.appends==1 and s.info.trackIndex==2,'append only video to planned track');check(#t.audio[1]==1 and p.current==original and pool.current==folder,'keep original audio and restore timeline/folder');check(not pcall(apply,plan),'preview token cannot replay');check(not pcall(preview),'already covered video cannot be inserted twice') end
do local s,t,p,pool,folder,api,preview,apply,original,item=setup();t.tracks[2]={item(nil,150,10)};local plan=preview();check(plan.rows[1].newTrack and plan.rows[1].track==3,'occupied highest track plans new top');check(apply(plan).failed==0 and #t.tracks==3,'create one top video track without deleting existing clips') end
do local s,t,p,pool,folder,api,preview,apply=setup();local plan=preview('new');check(plan.rows[1].track==3 and apply(plan).failed==0,'explicit new top mode') end
do local s,t,p,pool,folder,api,preview,apply=setup();local plan=preview('track',1);check(plan.rows[1].track==1 and apply(plan).failed==0,'explicit empty target video track') end
for _,kind in ipairs({'locked','disabled'}) do local s,t,p,pool,folder,api,preview=setup();t[kind][2]=true;check(not pcall(preview,'track',2) and s.imports==0,'reject explicit '..kind..' target without importing');check(preview().rows[1].track==3 and s.imports==0,'automatic top creates above '..kind..' track') end
do local s,t,p,pool,folder,api,preview=setup();check(not pcall(preview,'track',5) and not pcall(preview,'top',nil,'D:\\missing.mp4') and not pcall(preview,'top',nil,'D:\\music.mp3') and not pcall(preview,'top',nil,'relative.mp4'),'invalid track, file, media type and relative path reject') end
do local s,t,p,pool,folder,api,preview,apply=setup();local plan=preview();t.tracks[3]={};check(apply(plan).failed==1 and s.imports==0,'changed track count rejects before import') end
do local s,t,p,pool,folder,api,preview,apply=setup();local plan=preview();s.finish=201;check(apply(plan).failed==1 and s.imports==0,'changed timeline duration rejects before import') end
do local s,t,p,pool,folder,api,preview,apply,original,item=setup();local plan=preview();t.tracks[2]={item(nil,140,20)};check(apply(plan).failed==1 and s.imports==0,'new content on destination rejects without overwrite') end
do local s,t,p,pool,folder,api,preview,apply=setup();local plan=preview();s.active=false;check(not pcall(apply,plan) and s.imports==0,'project switch rejects before import') end
do local s,t,p,pool,folder,api,preview,apply=setup();s.rendering=true;check(not pcall(preview) and s.imports==0,'active render rejects read/write workflow') end
for _,field in ipairs({'fps','frames'}) do local s,t,p,pool,folder,api,preview,apply,original=setup();s[field]=field=='fps' and '30' or '80';local result=apply(preview('new'));check((field=='fps' and result.needsConfirmation or field=='frames' and result.failed==1) and s.imports==1 and s.appends==0 and #t.tracks==2 and p.current==original,'pause mismatched source or reject insufficient '..field..' before track changes') end
for _,field in ipairs({'badAudio','badReadback'}) do local s,t,p,pool,folder,api,preview,apply=setup();s[field]=true;local result=apply(preview());check(result.failed==1 and s.appends==1 and not pcall(apply,{token='bad'}),'uncertain '..field..' stops without automatic replay') end
do local s,t,p,pool,folder,api=setup();check(not pcall(api.preview,{id='dup',projectId='project',args={mode='top',mappings={{id='timeline',path='D:\\61.mp4'},{id='timeline',path='D:\\62.mp4'}}}}),'duplicate timeline mapping rejected') end
do local s,t,p,pool,folder,api=setup();local _,other=setup();other.GetUniqueId=function() return 'timeline2' end;s.targets.timeline2=other
    local plan=api.preview({id='batch',projectId='project',args={mode='top',mappings={{id='timeline',path='D:\\61.mp4'},{id='timeline2',path='D:\\62.mp4'}}}})
    check(table.concat(s.switches,',')=='timeline,timeline2,original','batch preview reads consecutively and restores original only once')
    s.switches={}
    local result=api.apply({projectId='project',args={token=plan.token}})
    check(result.failed==0 and #result.results==2 and s.appends==2 and #t.tracks[2]==1 and #other.tracks[2]==1,'batch maps each file into its own timeline')
    check(t.tracks[2][1]:GetMediaPoolItem():GetClipProperty('File Path')=='D:\\61.mp4' and other.tracks[2][1]:GetMediaPoolItem():GetClipProperty('File Path')=='D:\\62.mp4','batch never crosses timeline/video pairing')
    local originals=0;for _,id in ipairs(s.switches) do if id=='original' then originals=originals+1 end end;check(originals==1 and s.switches[#s.switches]=='original','batch apply restores original only at final completion')
end
do local s,t,p,pool,folder,api=setup();local _,other=setup();other.GetUniqueId=function() return 'timeline2' end;s.targets.timeline2=other
    local plan=api.preview({id='batch-fail',projectId='project',args={mode='top',mappings={{id='timeline',path='D:\\61.mp4'},{id='timeline2',path='D:\\62.mp4'}}}});s.badReadback=true
    local result=api.apply({projectId='project',args={token=plan.token}});check(result.failed==1 and s.appends==1 and #other.tracks[2]==0,'uncertain first result stops remaining timelines')
end
do local s,t,p,pool,folder,api,preview,apply=setup();s.type='Still';s.fps='0';s.frames='1';s.finish=2100
    local plan=preview('top',nil,'D:\\61.png','image');check(s.imports==0 and plan.rows[1].duration==2000,'image preview records original full timeline duration without writes')
    local result=apply(plan);check(result.failed==0 and t.tracks[2][1]:GetEnd()==2100 and t.tracks[2][1]:GetDuration()==2000,'single-frame image stretches through original end instead of default duration')
    check(s.lastOut=='124' and #t.audio[1]==1,'restore source image Out and keep audio unchanged')
end
do local s,t,p,pool,folder,api,preview,apply=setup();s.type='Still';s.emptyMarks=true;s.frames='1';s.fps='0';check(apply(preview('top',nil,'D:\\61.png','image')).failed==0 and s.lastOut=='','unset source image marks remain unset after filling') end
do local s,t,p,pool,folder,api,preview,apply=setup();s.type='Still';s.fps='24';s.timelineFps=30;s.finish=2500;local result=apply(preview('top',nil,'D:\\61.png','image'));check(result.failed==0 and s.info.endFrame==1920 and t.tracks[2][1]:GetDuration()==2400,'image uses source/timebase conversion for 24fps source on 30fps timeline') end
for _,flag in ipairs({'refuseOut','badStillDuration'}) do local s,t,p,pool,folder,api,preview,apply=setup();s.type='Still';s[flag]=true;local result=apply(preview('top',nil,'D:\\61.jpg','image'));check(result.failed==1 and s.appends==(flag=='refuseOut' and 0 or 1),'unsupported or clamped image duration never reports success: '..flag);check(s.lastOut=='124','restore image source Out after '..flag) end
do local s,t,p,pool,folder,api,preview,apply=setup();check(apply(preview('top',nil,'D:\\61.png','image')).failed==1 and s.appends==0,'image sequence or video masquerading as still is rejected') end
do local s,t,p,pool,folder,api=setup();local otherState,other=setup();otherState.finish=300;other.GetUniqueId=function() return 'timeline2' end;s.targets.timeline2=other;s.type='Still';s.fps='0';s.frames='1'
    local plan=api.preview({id='shared-image',projectId='project',args={kind='image',mode='top',mappings={{id='timeline',path='D:\\same.png'},{id='timeline2',path='D:\\same.png'}}}})
    local result=api.apply({projectId='project',args={token=plan.token}});check(result.failed==0 and s.imports==1 and s.appends==2,'one shared image can fill multiple timelines with different lengths')
    check(t.tracks[2][1]:GetDuration()==100 and other.tracks[2][1]:GetDuration()==200,'each shared image gets its own timeline duration')
end
do local s,t,p,pool,folder,api,preview,apply,original=setup();check(t:GetIsTrackEnabled('video',2)==false,'inactive timeline reproduces false disabled result');local plan=preview('track',2);check(plan.rows[1].track==2 and p.current==original and s.imports==0,'explicit track preview activates target only for reading and restores selection') end
do local s,t,p,pool,folder,api,preview,apply,original=setup();t.disabled[2]=true;local ok,err=pcall(preview,'track',2);check(not ok and tostring(err):find('61',1,true) and p.current==original,'real disabled state includes timeline name and restores original selection') end
do local s,t,p,pool,folder,api,preview,apply,original=setup();s.failActivation=true;check(not pcall(preview,'track',2) and p.current==original and s.imports==0,'failed context activation stops without importing') end
do local s,t,p,pool,folder,api=setup();local _,other=setup();other.GetUniqueId=function() return 'timeline2' end;other.disabled[2]=true;s.targets.timeline2=other
    local ok=pcall(api.preview,{id='failed-batch',projectId='project',args={mode='track',track=2,mappings={{id='timeline',path='D:\\61.mp4'},{id='timeline2',path='D:\\62.mp4'}}}})
    check(not ok and table.concat(s.switches,',')=='timeline,timeline2,original' and s.imports==0,'failed batch restores once after consecutive reads without writes')
end
do local s,t,p,pool,folder,api,preview,apply,original=setup();local _,other=setup();other.GetUniqueId=function() return 'timeline2' end
    local function proxy() return setmetatable({}, {__index=function(_,key) local value=p[key];if type(value)=='function' then return function(_,...) return value(p,...) end end;return value end}) end
    core.read_timeline_batch(p,function()
        core.read_timeline_context(proxy(),t,function() return t:GetIsTrackEnabled('video',2) end)
        core.read_timeline_context(proxy(),other,function() return other:GetIsTrackEnabled('video',2) end)
    end)
    check(table.concat(s.switches,',')=='timeline,timeline2,original','different proxies of same project share one batch context')
end
do local s,t,p,pool,folder,api,preview,apply=setup();s.fps='30';local plan=preview();local paused=apply(plan)
    check(paused.needsConfirmation and paused.completed==0 and paused.rateMismatch.sourceFps==30 and paused.rateMismatch.timelineFps==25 and s.appends==0,'mismatched video pauses before append and reports both frame rates')
    local result=apply(plan,true);check(result.failed==0 and s.appends==1 and s.info.endFrame==120,'explicit confirmation converts source frame range at normal speed')
    check(s.imports==1 and s.folderReads==0 and s.catalogCalls==1,'confirmation resumes cached plan without rescanning or reimporting')
    check(not pcall(apply,plan,true),'completed confirmed plan cannot replay')
end
do local s,t,p,pool,folder,api,preview,apply=setup();s.fps='30';local plan=preview();apply(plan);local result=api.cancel({projectId='project',args={token=plan.token}});check(result.completed==0 and not pcall(apply,plan,true) and s.appends==0,'cancelling confirmation invalidates the plan without append') end
do local s,t,p,pool,folder,api,preview,apply=setup();check(not pcall(apply,preview(),true) and s.appends==0,'confirmation flag is accepted only after a real mismatch pause') end
do local s,t,p,pool,folder,api,preview,apply=setup();s.fps='30';local plan=preview();apply(plan);t.locked[2]=true;check(apply(plan,true).failed==1 and s.appends==0,'changed destination during confirmation is blocked by lightweight guard') end
do local s,t,p,pool,folder,api,preview,apply=setup();s.fps='12';s.frames='60';local plan=preview();check(apply(plan).needsConfirmation and apply(plan,true).failed==0 and s.info.endFrame==48,'source length is checked in seconds rather than comparing raw frame counts') end
do local s,t,p,pool,folder,api,preview,apply=setup();s.fps='30';s.frames='100';local result=apply(preview());check(result.failed==1 and not result.needsConfirmation and s.appends==0,'insufficient real duration cannot be bypassed by confirmation') end
do local s,t,p,pool,folder,api,preview,apply=setup();s.fps='30';s.timelineFps=24;s.frames='2289';s.finish=1931;local plan=preview();apply(plan);check(apply(plan,true).failed==0 and s.info.endFrame==2289,'round fractional source boundary within the available frames') end
do local s,t,p,pool,folder,api,preview,apply=setup();s.fps='30';s.timelineFps=24;s.frames='4032';s.finish=3325;s.resolve21Rounding=true
    local plan=preview();check(apply(plan).needsConfirmation,'30 fps clip on a 24 fps timeline still needs confirmation')
    local done=apply(plan,true)
    check(done.completed==1 and s.appends==1 and s.info.endFrame==4032 and t.tracks[2][1]:GetEnd()==3325,'Resolve 21 source rounding fills all 3225 timeline frames exactly')
end
do local s,t,p,pool,folder,api,preview,apply,original,item=setup()
    s.requireActiveSource=true
    local source={GetClipProperty=function() return 'D:\\61.mp4' end}
    t.tracks[2]={item(source,100,99)}
    local ok,err=pcall(preview)
    check(not ok and tostring(err):find('片尾差 1 帧',1,true) and s.imports==0 and p.current==original,'preview detects previous one-frame-short clip in its active context')
end
do local s,t,p,pool,folder,api,preview,apply=setup();local plan=preview('track',2);s.trackReads={};s.catalogCalls=0;local result=apply(plan);check(result.failed==0 and not s.trackReads.video1 and s.catalogCalls==0,'execution checks destination only and does not repeat full track/catalog preview') end
do local s,t,p,pool,folder,api=setup();local _,other=setup();other.GetUniqueId=function() return 'timeline2' end;s.targets.timeline2=other;s.fps='30'
    local plan=api.preview({id='confirm-batch',projectId='project',args={mode='track',track=2,mappings={{id='timeline',path='D:\\61.mp4'},{id='timeline2',path='D:\\62.mp4'}}}})
    local paused=api.apply({projectId='project',args={token=plan.token}});check(paused.needsConfirmation and s.appends==0,'batch asks once at first rate mismatch')
    local done=api.apply({projectId='project',args={token=plan.token,confirmRateMismatch=true}});check(done.failed==0 and not done.needsConfirmation and s.appends==2 and s.folderReads==0,'one explicit confirmation covers remaining rate mismatches in this batch')
end
do local s,t,p,pool,folder,api=setup();local _,other=setup();other.GetUniqueId=function() return 'timeline2' end;s.targets.timeline2=other;s.fpsByPath={['D:\\62.mp4']='30'}
    local plan=api.preview({id='partial-confirm',projectId='project',args={mode='track',track=2,mappings={{id='timeline',path='D:\\61.mp4'},{id='timeline2',path='D:\\62.mp4'}}}})
    local paused=api.apply({projectId='project',args={token=plan.token}});check(paused.needsConfirmation and paused.completed==1 and s.appends==1,'confirmation retains already completed rows')
    s.switches={};local done=api.apply({projectId='project',args={token=plan.token,confirmRateMismatch=true}});check(done.failed==0 and done.completed==2 and s.appends==2 and table.concat(s.switches,',')=='timeline2,original','resume starts at pending row without rereading or duplicating completed timeline')
end
do local s,t,p,pool,folder,api=setup();s.typeByPath={['D:\\61.png']='Still'}
    local plan=api.preview({id='mixed',projectId='project',args={binBaseName='超清素材',mappings={{id='timeline',path='D:\\61.png',kind='image',mode='above'},{id='timeline',path='D:\\61.mp4',kind='video',mode='top'}}}})
    check(#pool.children==0 and #plan.rows==2 and plan.folder:find('超清素材_',1,true),'mixed preview proposes named root bin without creating it')
    check(plan.rows[1].kind=='video' and plan.rows[1].track==2 and plan.rows[2].track==3 and plan.rows[2].trackCount==2,'mixed plan reserves separate tracks and puts image above video')
    local done=api.apply({projectId='project',args={token=plan.token}})
    check(done.failed==0 and done.completed==2 and #pool.children==1 and #pool.children[1].clips==2 and #folder.clips==0,'mixed media imported together in one new root bin')
    check(#t.tracks[2]==1 and #t.tracks[3]==1 and #t.audio[1]==1 and pool.current==folder,'mixed append fills both tracks and restores original selection and audio')
end
do local s,t,p,pool,folder,api=setup();s.typeByPath={['D:\\61.png']='Still'};s.fps='30'
    local plan=api.preview({id='mixed-confirm',projectId='project',args={mappings={{id='timeline',path='D:\\61.mp4',kind='video',mode='new'},{id='timeline',path='D:\\61.png',kind='image',mode='above'}}}})
    check(plan.rows[1].track==3 and plan.rows[2].track==4 and plan.rows[2].trackCount==3,'two new tracks are planned sequentially')
    local paused=api.apply({projectId='project',args={token=plan.token}});local done=api.apply({projectId='project',args={token=plan.token,confirmRateMismatch=true}})
    check(paused.needsConfirmation and done.failed==0 and #pool.children==1 and s.imports==2 and s.appends==2,'mixed confirmation reuses new bin and completes video plus image once')
end
do local s,t,p,pool,folder,api=setup();local ok=pcall(api.preview,{id='conflict',projectId='project',args={mappings={{id='timeline',path='D:\\61.mp4',kind='video',mode='track',track=2},{id='timeline',path='D:\\61.png',kind='image',mode='track',track=2}}}})
    check(not ok and #pool.children==0 and s.imports==0,'shared destination conflict rejected during read-only preview')
end
do local s,t,p,pool,folder,api,preview,apply=setup();local plan=preview();local name=plan.folder:match(' / (.+)$');pool.children[1]={GetName=function() return name end};local done=apply(plan)
    check(done.failed==0 and #pool.children==2 and pool.children[2]:GetName()~=name,'root folder name collision creates a fresh bin rather than reusing existing content')
end
-- Highest occupied track, not the highest existing track or a gap below content.
local function occupied(t,highest,count,item)
    t.tracks={};for i=1,count do t.tracks[i]={} end
    t.tracks[highest][1]=item(nil,100,100)
end
for _,highest in ipairs({3,6}) do
    local s,t,p,pool,folder,api,preview,apply,original,item=setup();occupied(t,highest,9,item)
    local plan=preview('first')
    check(plan.rows[1].track==highest+1 and not plan.rows[1].newTrack,'first empty above content chooses V'..(highest+1)..' despite empty V9 and lower gaps')
    check(s.imports==0 and #t.tracks==9 and p.current==original,'first-empty preview leaves tracks, media and selection unchanged')
    check(apply(plan).failed==0 and #t.tracks[highest+1]==1 and #t.audio[1]==1,'first-empty video applies at its planned episode-specific track')
end
do local s,t,p,pool,folder,api,preview,apply,original,item=setup();occupied(t,3,9,item)
    local _,other=setup();occupied(other,6,9,item);other.GetUniqueId=function() return 'timeline2' end;s.targets.timeline2=other
    local plan=api.preview({id='first-batch',projectId='project',args={mode='first',mappings={{id='timeline',path='D:\\25.mp4'},{id='timeline2',path='D:\\26.mp4'}}}})
    check(plan.rows[1].track==4 and plan.rows[2].track==7,'same batch calculates V4 and V7 independently')
    check(apply(plan).failed==0 and #t.tracks[4]==1 and #other.tracks[7]==1,'batch applies each computed destination')
end
do local s,t,p,pool,folder,api,preview,apply,original,item=setup();occupied(t,3,8,item);s.type='Still'
    local plan=preview('first',nil,'D:\\25.png','image')
    check(plan.rows[1].track==4 and apply(plan).failed==0 and #t.tracks[4]==1,'image-only uses the same first-empty rule')
end
for _,count in ipairs({3,4,9}) do
    local s,t,p,pool,folder,api,preview,apply,original,item=setup();occupied(t,3,count,item);s.typeByPath={['D:\\25.png']='Still'}
    local plan=api.preview({id='first-mixed-'..count,projectId='project',args={mode='first',mappings={{id='timeline',path='D:\\25.png',kind='image'},{id='timeline',path='D:\\25.mp4',kind='video'}}}})
    check(plan.rows[1].track==4 and plan.rows[2].track==5,'mixed first-empty places video V4 and image V5 with '..count..' existing tracks')
    local result=apply(plan)
    check(result.failed==0 and #t.tracks==math.max(count,5) and #t.tracks[4]==1 and #t.tracks[5]==1,'mixed first-empty creates only missing tracks and applies both items')
end
do local s,t,p,pool,folder,api,preview,apply,original,item=setup();occupied(t,3,7,item);t.locked[4]=true;t.disabled[5]=true
    local plan=preview('first');check(plan.rows[1].track==6 and apply(plan).failed==0 and t.locked[4] and t.disabled[5],'skip unusable empty tracks without changing lock or enable state')
end
do local s,t,p,pool,folder,api,preview,apply,original,item=setup();occupied(t,3,4,item);t.locked[4]=true
    local plan=preview('first');check(plan.rows[1].track==5 and plan.rows[1].newTrack and apply(plan).failed==0,'create top track when all available upper tracks are unusable')
end
do local s,t,p,pool,folder,api,preview,apply=setup();local plan=preview('first')
    check(plan.rows[1].track==1,'audio-only timeline uses V1, ignoring metadata entries')
end
for _,changed in ipairs({4,7}) do
    local s,t,p,pool,folder,api,preview,apply,original,item=setup();occupied(t,3,9,item);local plan=preview('first');t.tracks[changed][1]=item(nil,100,100)
    check(apply(plan).failed==1 and s.appends==0 and s.imports==0,'content added after preview on V'..changed..' stops before importing or appending')
end
do
    local s,t,p,pool,folder,api,preview,apply,original,item=setup()
    local setting=t.GetSetting
    function t:GetSetting(key)
        if key=='timelineResolutionWidth' then return '1920' end
        if key=='timelineResolutionHeight' then return '1080' end
        return setting(self,key)
    end
    local function title(start,length,source,enabled)
        local clip=item(source,start,length)
        clip.GetName=function() return source and '底图.png' or 'ai标记横屏' end
        clip.GetClipEnabled=function() return enabled~=false end
        clip.GetFusionCompCount=function() return 1 end
        clip.GetUniqueId=function() return 'title-'..start end
        clip.GetFusionCompByIndex=function()
            return {
                GetToolList=function() return {
                    {GetAttrs=function() return {TOOLS_RegID='TextPlus'} end,GetInputList=function() return {} end,GetInput=function() return 'AI GENERATED' end},
                    {GetAttrs=function() return {TOOLS_RegID='MediaOut'} end,Input={GetConnectedOutput=function() return true end}}
                } end,
                GetAttrs=function() return {COMPN_GlobalStart=0,COMPN_GlobalEnd=length-1} end
            }
        end
        clip.ExportFusionComp=function() return true end
        clip.GetProperty=function() return {} end
        clip.ImportFusionComp=clip.GetFusionCompByIndex
        return clip
    end
    local carrier='D:\\AI.png'
    local source={GetClipProperty=function() return carrier end}
    t.tracks[1]={title(107,40),title(149,50)}
    t.tracks[2]={title(100,100,nil,false),title(145,3,source)}
    local args={timelineId='timeline',clipId='title-107',ids={'timeline'},width=1920,height=1080,carrier=carrier}
    local original=t.tracks[2]
    local picture=title(100,100,{GetClipProperty=function() return 'D:\\enhanced.MOV' end})
    t.tracks[2]={picture}
    local hidden=api.fusion_preview({id='hidden-title',projectId='project',args=args})
    check(hidden.ready==1 and hidden.rows[1].track==3 and hidden.rows[1].missingFrames==100,'full length enhanced video masks lower AI marks')
    t.tracks[2]=original
    local preview=api.fusion_preview({id='partial-fusion',projectId='project',args=args})
    local row=preview.rows[1]
    check(preview.ready==1 and row.track==3 and row.missingFrames==9 and #row.gaps==3,'static AI coverage merges active native and carrier intervals and ignores disabled clips')
    check(row.gaps[1].start==100 and row.gaps[1].finish==107 and row.gaps[2].start==148 and row.gaps[2].finish==149 and row.gaps[3].start==199 and row.gaps[3].finish==200,'AI coverage finds head, interior and one-frame tail exactly')
    t.tracks[2][3]=title(148,1,source)
    local stale=api.fusion_apply({projectId='project',args={token=preview.token,compPath='unused.comp'}})
    check(stale.failed==1 and s.imports==0 and s.appends==0,'coverage changed after preview stops before creating or importing')
    t.tracks[2][3]=nil
    s.emptyMarks=true
    local appended={}
    function pool:AppendToTimeline(clips)
        local info=clips[1]
        assert(info.mediaType==1 and info.trackIndex==3 and info.startFrame==0)
        local clip=title(info.recordFrame,info.endFrame,info.mediaPoolItem)
        appended[#appended+1]=clip
        t.tracks[3][#t.tracks[3]+1]=clip
        return {clip}
    end
    local plan=api.fusion_preview({id='repair-fusion',projectId='project',args=args})
    local repaired=api.fusion_apply({projectId='project',args={token=plan.token,compPath='unused.comp'}})
    check(repaired.completed==1 and #appended==3 and #t.tracks[1]==2 and #t.audio[1]==1,'repair appends only gaps on the empty track and leaves the earlier markers and audio intact')
    check(appended[1]:GetStart()==100 and appended[1]:GetEnd()==107 and appended[2]:GetStart()==148 and appended[2]:GetEnd()==149 and appended[3]:GetStart()==199 and appended[3]:GetEnd()==200,'repair writes exact head, interior and single-frame tail intervals')
    local done=api.fusion_preview({id='complete-fusion',projectId='project',args=args})
    check(done.ready==0 and done.token=='' and done.rows[1].message:find('已铺满',1,true),'combined complete marking skips with no writes')
    args.afterVideo=true
    local future=api.fusion_preview({id='before-enhanced-video',projectId='project',args=args})
    check(future.ready==1 and future.rows[1].missingFrames==100 and future.token=='','combined preflight checks full title even when old marks cover the original timeline')
    args.afterVideo=nil
    local _,other=setup()
    other.GetUniqueId=function() return 'timeline2' end
    function other:GetSetting(key)
        if key=='timelineResolutionWidth' then return '1080' end
        if key=='timelineResolutionHeight' then return '1920' end
        return '25'
    end
    s.targets.timeline2=other;args.ids={'timeline2'}
    other.tracks[1]={title(100,100)}
    local mismatched=api.fusion_preview({id='mismatch-complete',projectId='project',args=args})
    check(mismatched.ready==0 and mismatched.covered==1 and mismatched.rows[1].covered,'fully marked timeline skips despite incompatible template resolution')
    other.tracks[1]={title(100,99)}
    local incompatible=api.fusion_preview({id='mismatch-gap',projectId='project',args=args})
    check(incompatible.ready==0 and incompatible.covered==0 and incompatible.rows[1].message:find('与目标画幅一致',1,true),'portrait target requires a portrait title for actual gaps')
    local portraitTitle=other.tracks[1][1]
    portraitTitle.GetName=function() return 'ai标记横屏' end
    args.timelineId='timeline2';args.clipId=portraitTitle:GetUniqueId();args.width=1080;args.height=1920;args.ids={'timeline'}
    t.tracks[1]={title(100,99)}
    t.tracks[2]={};t.tracks[3]={}
    local mixed=api.fusion_preview({id='landscape-title-in-portrait',projectId='project',args=args})
    check(mixed.ready==1 and mixed.rows[1].adjustCanvas and mixed.rows[1].width==1920 and mixed.rows[1].height==1080 and mixed.rows[1].missingFrames==1,'explicit landscape title in portrait template fills a landscape target')
    args.timelineId='timeline';args.clipId='title-100';args.width=1920;args.height=1080;args.ids={'timeline2'}
    args.carrier='D:\\overlay-assets\\AI 标记 1920x1080.png'
    local portraitCarrier={GetClipProperty=function() return 'D:\\overlay-assets\\AI 标记 1080x1920.png' end}
    other.tracks[1]={title(100,100,portraitCarrier)}
    local prior=api.fusion_preview({id='mismatch-existing-carrier',projectId='project',args=args})
    check(prior.covered==1 and prior.ready==0,'existing toolbox mark is recognized across carrier resolutions')
end
-- Ordinary titles use a separate nested timeline per destination canvas.
for _,reject in ipairs({false,true}) do
    local s,t,p,pool,folder,api,_,_,original=setup()
    local function canvas(timeline,id,w,h)
        timeline.GetUniqueId=function() return id end
        timeline.GetName=function() return id=='timeline' and '61' or '62' end
        timeline.GetSetting=function(_,k)
            if k=='timelineResolutionWidth' then return tostring(w) end
            if k=='timelineResolutionHeight' then return tostring(h) end
            if k=='useCustomSettings' then return '1' end
            return '25'
        end
        timeline.SetSetting=function() error('source or episode must not be resized') end
        s.targets[id]=timeline
    end
    canvas(t,'timeline',1080,1920)
    local _,wide=setup();canvas(wide,'wide',1920,1080)
    local _,vertical=setup();canvas(vertical,'vertical',1080,1920)
    local _,bad=setup();canvas(bad,'bad',1280,720)
    local id='XL_AI_ABC123'
    local args={timelineId='timeline',clipId=id,ids={'wide','vertical','bad'},width=1080,height=1920,carrier='D:\\AI.png',afterVideo=true}
    local function preview() return api.fusion_preview({id='mix',projectId='project',args=args}) end
    local before=preview()
    check(before.ready==2 and before.rows[1].adjustCanvas and not before.rows[2].adjustCanvas and not before.rows[3].track and s.appends==0,'video + combo preflight accepts swapped dimensions only, with no writes')
    args.afterVideo=false;args.ids={'wide','vertical'}
    local plan=preview()
    local archives={['1920x1080']='D:\\XL_AI_ABC123_wide.drt',['1080x1920']='D:\\XL_AI_ABC123_vertical.drt'}
    local imported={}
    function pool:ImportTimelineFromFile(path)
        local _,nested=setup()
        local key=path==archives['1920x1080'] and 'wide' or 'vertical'
        local name=id..'_'..key
        canvas(nested,name,1080,1920)
        nested.GetName=function() return name end
        nested.audio={};imported[key]=nested
        function nested:SetSetting(k,v)
            if reject then return false end
            local prev=self.GetSetting
            self.GetSetting=function(self,k2) if k==k2 then return v end;return prev(self,k2) end
            return true
        end
        local layer={GetDuration=function() return 100 end,GetClipEnabled=function() return true end}
        nested.tracks={{},{},{},{layer},{layer}}
        nested.GetMediaPoolItem=function() return {GetName=nested.GetName,GetMarkInOut=function() return {} end,GetClipProperty=function(_,k) return k=='FPS' and '25' or '' end} end
        return nested
    end
    local append=pool.AppendToTimeline
    function pool:AppendToTimeline(infos)
        local list=append(self,infos)
        list[1].GetClipEnabled=function() return true end
        list[1].GetFusionCompCount=function() return 0 end
        return list
    end
    local result=api.fusion_apply({projectId='project',args={token=plan.token,archives=archives,frames=100,tracks={4,5}}})
    if reject then
        check(result.failed==1 and s.appends==0 and p.current==original,'rejected resize stops before episode edits')
    else
        check(result.completed==2 and s.appends==2 and p.current==original,'combo placed on both canvases and original selection restored: '..result.results[1].message)
        check(imported.wide:GetSetting('timelineResolutionWidth')=='1920' and imported.wide:GetSetting('timelineResolutionHeight')=='1080' and imported.vertical:GetSetting('timelineResolutionWidth')=='1080','separate sources with verified landscape and portrait dimensions')
        check(preview().covered==2,'both nested marks recognized on repeat preview')
    end
end
print('PASS '..checks..' video/image overlay checks; simulated Resolve only')
