local core=dofile('src/connectors/resolve/core.lua')
local factory=dofile('src/connectors/resolve/freeze_frame.lua');local checks=0
local function check(value,message) checks=checks+1;assert(value,message) end
local function reject(action,message) check(not pcall(action),message) end
local function fixture(options)
    options=options or {};local p={active=true,deletes=0};local t={clips={},position=35,fps=options.fps or 24};local serial=0;local document
    local function clip(kind,track,start,duration,media,source,name)
        serial=serial+1;local c={id='c'..serial,kind=kind,track=track,start=start,duration=duration,media=media,source=source or 0,name=name or media,frozen=false}
        c.GetUniqueId=function() return c.id end;c.GetName=function() return c.name end;c.GetStart=function() return c.start end;c.GetDuration=function() return c.duration end;c.GetEnd=function() return c.start+c.duration end
        c.GetSourceStartFrame=function() return c.source end;c.GetSourceEndFrame=function() return c.source+c.duration-1 end;c.GetFusionCompCount=function() return c.fusion and 1 or 0 end
        c.GetMediaPoolItem=function() return {GetUniqueId=function() return c.media end} end;t.clips[#t.clips+1]=c;return c
    end
    local source=clip('video',1,10,100,'source-video',50,'所选下层视频');local overlay=clip('video',2,0,110,'overlay',0,'上层文字视频');local audio=clip('audio',1,0,110,'audio',0,'原音频')
    t.GetUniqueId=function() return 'timeline' end;t.GetName=function() return '叠层测试' end;t.GetSetting=function() return tostring(t.fps) end;t.GetTrackCount=function(_,kind) return kind=='video' and 2 or kind=='audio' and 1 or 0 end
    t.GetItemListInTrack=function(_,kind,index) local list={};for _,c in ipairs(t.clips) do if c.kind==kind and c.track==index then list[#list+1]=c end end;return list end
    t.GetIsTrackEnabled=function() return true end;t.GetIsTrackLocked=function() return false end
    t.GetEndFrame=function() local value=0;for _,c in ipairs(t.clips) do value=math.max(value,c.start+c.duration) end;return value end
    t.displayOffset=options.displayOffset or 0
    t.GetStartFrame=function() return 0 end;t.GetStartTimecode=function() return core.frame_timecode(t.displayOffset,24) end
    t.GetCurrentTimecode=function() return core.frame_timecode(t.position+t.displayOffset,24) end
    t.SetCurrentTimecode=function(_,value) t.position=core.timecode_frame(value,24)-t.displayOffset;return true end
    t.GetCurrentVideoItem=function() local found;for _,c in ipairs(t.clips) do if c.kind=='video' and t.position>=c.start and t.position<c.start+c.duration and (not found or c.track>=found.track) then found=c end end;return found end
    t.DeleteClips=function(_,list,ripple) assert(p.active and ripple==false);for _,c in ipairs(list) do assert(c~=audio and c.kind=='audio','never delete original or video');for i=#t.clips,1,-1 do if t.clips[i]==c then table.remove(t.clips,i);p.deletes=p.deletes+1 end end end;return true end
    local function rate(value) return {value=value,rate=24} end
    t.Export=function()
        if p.failExport then return false end
        document={global_start_time=rate(t.displayOffset),tracks={children={}}}
        for index=1,2 do
            local lane={kind='Video',children={}};document.tracks.children[#document.tracks.children+1]=lane;local cursor=0
            local list=t:GetItemListInTrack('video',index);table.sort(list,function(a,b) return a.start<b.start end)
            for _,c in ipairs(list) do
                if c.start>cursor then lane.children[#lane.children+1]={OTIO_SCHEMA='Gap.1',source_range={start_time=rate(0),duration=rate(c.start-cursor)}} end
                local effects={};if c.frozen then effects={{OTIO_SCHEMA='FreezeFrame.1',time_scalar=0}} elseif c.retime then effects={{OTIO_SCHEMA='LinearTimeWarp.1',time_scalar=.5}} elseif c.timeEffect then effects={c.timeEffect} end
                lane.children[#lane.children+1]={OTIO_SCHEMA='Clip.2',source_range={start_time=rate(c.source),duration=rate(c.duration)},effects=effects};cursor=c.start+c.duration
            end
        end
        return true
    end
    p.GetCurrentTimeline=function() return t end;p.IsRenderingInProgress=function() return p.rendering end
    local api=factory(setmetatable({fps=tonumber,read_text=function() return document end},{__index=core}),function(v) return v end,function() assert(p.active,'project switched');return p end,function() return {GetCurrentPage=function() return p.page or 'edit' end,EXPORT_OTIO=1} end)
    local token='preview';local function step(name) return api.step{projectId='p',args={token=token,step=name}} end
    local function preview() return api.preview{id=token,projectId='p',args={path='C:/test.otio',seconds=options.seconds}} end
    local function paste(original,withAudio)
        local c=clip('video',1,110,original.duration,original.media,original.source,original.name);c.frozen=original.frozen
        if withAudio then clip('audio',1,110,100,'audio-copy',0,'新增音频') end
        return c
    end
    return {api=api,p=p,t=t,source=source,overlay=overlay,audio=audio,preview=preview,step=step,paste=paste,create=clip}
end
local function copied(f,source)
    f.preview();f.step('before_copy');f.step('before_paste');local copy=f.paste(source or f.source,true);check(f.step('paste_ready').ready,'paste observation');local info=f.step('after_paste');return copy,info
end
local f=fixture();check(f.t:GetCurrentVideoItem()==f.overlay,'viewer reports upper layer');local preview=f.preview();check(#preview.candidates==2 and preview.clip==nil,'preview does not label upper layer as selection')
local copy=copied(f);check(f.p.deletes==1 and f.audio:GetStart()==0,'remove only new linked audio');check(copy.media==f.source.media and f.t:GetCurrentVideoItem()==copy,'manual lower clip copied and targeted at end')
f.step('before_freeze');copy.frozen=true;copy.source=75;f.step('after_freeze');f.step('before_duration');copy.duration=48;check(f.step('duration_ready').ready,'two second duration observed');local result=f.step('finish');check(result.verified and f.t:GetEndFrame()==158,'verified freeze appended for 2 seconds');check(f.source.source==50 and f.source.duration==100 and f.overlay.duration==110,'original stacked clips untouched');reject(function() f.step('finish') end,'no duplicate finish')
f=fixture();f.source.frozen=true;copy,preview=copied(f);check(preview.frozen,'already frozen source skips toggle');f.step('before_freeze');f.step('after_freeze');copy.duration=48;check(f.step('finish').verified,'already frozen source retains original frame')
f=fixture();f.preview();f.t.position=36;reject(function() f.step('before_copy') end,'moved playhead blocks copy');check(f.p.deletes==0,'no mutation on stale preview')
f=fixture();f.preview();f.p.active=false;reject(function() f.step('before_copy') end,'project switch blocks copy')
f=fixture({fps=23.976});reject(f.preview,'fractional fps explicitly blocked')
f=fixture();f.p.page='color';reject(f.preview,'wrong page blocked')
f=fixture();f.p.failExport=true;reject(f.preview,'cannot verify export blocks preview')
f=fixture();f.preview();f.step('before_copy');f.step('before_paste');f.paste(f.source);f.paste(f.overlay);reject(function() f.step('after_paste') end,'multiple selected video clips blocked')
f=fixture();f.create('video',2,200,100,'source-video',50,'所选下层视频');f.preview();f.step('before_copy');f.step('before_paste');local duplicate=f.paste(f.source);duplicate.start=300;check(f.step('after_paste').frozen==false,'identical source outside playhead does not make the actual source ambiguous')
f=fixture();local elsewhere=f.create('video',1,200,50,'elsewhere',0,'外部片段');f.preview();f.step('before_copy');f.step('before_paste');copy=f.paste(elsewhere);copy.start=250;reject(function() f.step('after_paste') end,'selected clip outside playhead rejected')
f=fixture();copy=copied(f);f.step('before_freeze');reject(function() f.step('after_freeze') end,'unfrozen native response never called success')
f=fixture();copy=copied(f);f.step('before_freeze');copy.frozen=true;copy.source=76;reject(function() f.step('after_freeze') end,'wrong source frame rejected')
f=fixture();copy=copied(f);f.step('before_freeze');copy.frozen=true;copy.source=75;f.step('after_freeze');copy.duration=49;reject(function() f.step('finish') end,'wrong final duration rejected')
f=fixture();f.preview();f.step('before_copy');f.step('before_paste');copy=f.paste(f.source,true);f.source.duration=99;reject(function() f.step('after_paste') end,'outside edit stops before cleanup');check(f.p.deletes==0,'never clean audio after baseline changed')
f=fixture();f.source.retime=true;reject(function() copied(f) end,'retimed source rejected')
f=fixture();f.source.timeEffect={OTIO_SCHEMA='TimeEffect.1',metadata={Resolve_OTIO={['Speed Ratio']=0.95,['Key Frames']={{0,0,false,0,0,0,0},{1.125,0.125,false,0,0,0,0},{20,19,false,0,0,0,0}}}}};reject(function() copied(f) end,'resolve TimeEffect speed ramp rejected')
f=fixture();f.overlay.timeEffect={OTIO_SCHEMA='TimeEffect.1',metadata={Resolve_OTIO={['Speed Ratio']=0.95}}};check(f.preview().candidates~=nil and not copied(f,f.source).frozen,'retimed overlay does not block normal selected lower layer')
f=fixture();f.overlay.start=0;f.overlay.duration=5;f.source.timeEffect={OTIO_SCHEMA='TimeEffect.1',metadata={Resolve_OTIO={['Speed Ratio']=0.95,['Key Frames']={{0,0},{1.125,0.125},{20,19}}}}};reject(f.preview,'single retimed clip under playhead blocked at preview before copy')
reject(function() f.api.test.freezeState({effects={{OTIO_SCHEMA='TimeEffect.1',metadata={Resolve_OTIO={['Speed Ratio']=1,['Key Frames']={{0,0},{1,2},{2,2}}}}}}}) end,'curved retime averaging 1x speed ratio still rejected')
check(f.api.test.freezeState({effects={{OTIO_SCHEMA='TimeEffect.1',metadata={Resolve_OTIO={['Speed Ratio']=1,['Key Frames']={{0,0},{2,2}}}}}}})==false,'identity 1:1 TimeEffect allowed')
f=fixture();f.preview();check(f.step('resume_check').phase=='preview','backup before copy preserves preview');f.step('before_copy');check(f.step('resume_check').phase=='copy','backup after copy preserves copy phase');f.step('before_paste');check(f.step('resume_check').phase=='paste','backup before paste resumes without redoing seek');check(not f.step('paste_ready').ready,'resume never pastes by itself');copy=f.paste(f.source,true);check(f.step('resume_check').phase=='paste','backup after paste accepts pending verification');check(f.p.deletes==0,'resume check never cleans audio');f.step('after_paste');check(f.step('resume_check').phase=='freeze','backup after verified paste retains exact copy');f.step('before_freeze');check(not f.step('freeze_ready').ready,'delayed freeze remains pending without toggling');copy.frozen=true;copy.source=75;check(f.step('freeze_ready').ready,'freeze becomes ready after delayed application');check(f.step('resume_check').phase=='duration','backup before duration retains phase');f.step('before_duration');copy.duration=48;check(f.step('resume_check').ready,'backup after duration resumes final verification');check(f.step('finish').verified,'backup at every boundary still finishes with one copy')
f=fixture();f.preview();f.step('before_copy');f.step('before_paste');f.t.position=20;reject(function() f.step('resume_check') end,'moved empty-tail playhead blocks resumed paste')
f=fixture();copy=copied(f);f.source.duration=99;reject(function() f.step('resume_check') end,'changed original blocks resuming after backup')
f=fixture();copy=copied(f);f.create('video',1,250,40,'foreign');reject(function() f.step('resume_check') end,'extra new clip blocks resume')
f=fixture();copy=copied(f);copy.media='different';reject(function() f.step('resume_check') end,'replacement copy identity blocks resume')
f=fixture();copy=copied(f);f.t.position=f.t.position+1;reject(function() f.step('resume_check') end,'moved copy playhead blocks resume before freeze')
f=fixture();copy=copied(f);f.step('before_freeze');copy.frozen=true;copy.source=76;reject(function() f.step('freeze_ready') end,'polling still rejects a frozen wrong frame')
f=fixture();f.preview();f.p.active=false;reject(function() f.step('resume_check') end,'project switch blocks resume')
f=fixture();f.preview();f.step('before_copy');f.step('before_paste');check(not f.step('paste_ready').ready,'pending paste stays pending');copy=f.paste(f.source,true);f.source.duration=99;check(f.step('paste_ready').ready,'readiness only detects arrival');reject(function() f.step('after_paste') end,'full baseline check still blocks changed original after fast polling');check(f.p.deletes==0,'fast readiness never authorizes cleanup')
f=fixture();copy=copied(f);f.step('before_freeze');copy.frozen=true;copy.source=75;f.step('after_freeze');check(not f.step('duration_ready').ready,'pending duration stays pending');copy.duration=48;f.audio.duration=109;check(f.step('duration_ready').ready,'duration readiness only observes target length');reject(function() f.step('finish') end,'final baseline still rejects original audio change after fast polling')
f=fixture();copy=copied(f);f.step('before_freeze');copy.frozen=true;copy.source=75;f.step('after_freeze');f.source.duration=99;reject(function() f.step('before_duration') end,'dialog submission still verifies originals after OCR')
f=fixture({seconds=3.5});preview=f.preview();check(preview.durationFrames==84 and preview.durationTimecode=='00:00:03:12','custom project duration converted to exact frames');copy=copied(f);f.step('before_freeze');copy.frozen=true;copy.source=75;f.step('after_freeze');copy.duration=84;check(f.step('finish').verified,'custom duration verified end to end')
f=fixture({seconds=0.1});preview=f.preview();check(preview.durationFrames==2,'duration rounds to nearest frame')
for _,seconds in ipairs({0,-1,3601,'invalid'}) do f=fixture({seconds=seconds});reject(f.preview,'invalid duration blocked before copy') end
f=fixture();f.create('video',2,10,100,'source-video',50,'所选下层视频');f.preview();f.step('before_copy');f.step('before_paste');f.paste(f.source);reject(function() f.step('after_paste') end,'overlapping identical candidates remain ambiguous')
local document={global_start_time={value=0,rate=24},tracks={children={{kind='Video',children={{OTIO_SCHEMA='Clip.2',source_range={duration={value=10,rate=24}}},{OTIO_SCHEMA='Transition.1',in_offset={value=2,rate=24},out_offset={value=2,rate=24}},{OTIO_SCHEMA='Clip.2',name='target',source_range={duration={value=20,rate=24}}}}}}}}
check(f.api.test.otioClip(document,1,10,20,24).name=='target','transition has no sequential duration and does not offset following clips')
f=fixture({displayOffset=86400});preview=f.preview()
check(preview.timecode=='01:00:01:11' and preview.endTimecode=='01:00:04:14' and preview.durationTimecode=='00:00:02:00','display timecode and duration use separate origins')
copy=copied(f);f.step('before_freeze');copy.frozen=true;copy.source=75;f.step('after_freeze');copy.duration=48
check(f.step('finish').verified and f.t.position==110,'nonzero display offset preserves copy, source selection and final seek')
f=fixture();f.preview();f.t.displayOffset=86400;reject(function() f.step('before_copy') end,'changed timeline start timecode expires preview')
print('PASS '..checks..' freeze frame checks including selected lower layer, ambiguity, clipboard outcomes, frame and duration verification')
