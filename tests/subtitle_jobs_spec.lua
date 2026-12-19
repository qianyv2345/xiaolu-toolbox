local M=dofile('src/connectors/resolve/core.lua')
local dispatch=dofile('src/connectors/resolve/subtitle_jobs.lua')(M)
local rate,origin,startTC='25',90250,'01:00:10:00'
local timelineId,binId,locked,enabled='T','B',false,true
local captions={}
local t={
    GetUniqueId=function() return timelineId end,GetSetting=function() return rate end,
    GetStartFrame=function() return origin end,GetEndFrame=function() return origin+500 end,
    GetStartTimecode=function() return startTC end,GetTrackCount=function() return 1 end,
    GetTrackName=function() return 'ST' end,GetIsTrackLocked=function() return locked end,
    GetIsTrackEnabled=function() return enabled end,
    GetItemListInTrack=function(_,kind) return kind=='subtitle' and captions or {} end
}
local folder={GetUniqueId=function() return binId end,GetClipList=function() return {} end}
local p={GetCurrentTimeline=function() return t end,GetMediaPool=function()
    return {GetCurrentFolder=function() return folder end} end}
local b={bin_id='B',track=1,track_name='ST',render_start=origin,render_end=origin+500,
    origin=origin,timeline_end=origin+500,picture_signature='audio1true\nvideo1true'}
local a={timeline_id='T',frame_rate='25',timeline_start=startTC,render_binding=b,path='X.srt',
    cues={{start_ms=2000,end_ms=3000,text='甲\n乙'}}}
local function inspect()return dispatch('subtitle_job_inspect',p,a,function() return p end)end
p.GetTimelineCount=function() return 1 end
p.GetTimelineByIndex=function() return t end
t.GetName=function() return '第1集' end
local standalone=dispatch('subtitle_job_overlay_bind',p,{selected_id='unique:T',track=1},function() return p end)
standalone.path=a.path;standalone.cues=a.cues
assert(standalone.timeline_id=='T' and dispatch('subtitle_job_inspect',p,standalone,function() return p end).first=='01:00:12:00')
local v=inspect();assert(not v.aligned and v.first=='01:00:12:00' and v.plan[1].start_frame==90300)
captions={{GetStart=function()return 90300 end,GetEnd=function()return 90325 end,
    GetName=function()return '甲\226\128\168乙' end}}
assert(inspect().aligned)
captions[1].GetName=function()return '人工校订' end
local ok,reason=pcall(inspect);assert(not ok and reason:find('文字已修改',1,true))
captions[1].GetName=function()return '甲\n乙' end
captions[1].GetEnd=function()return 90326 end;assert(not pcall(inspect));captions={}
timelineId='wrong';assert(not pcall(inspect));timelineId='T'
binId='wrong';assert(not pcall(inspect));binId='B'
locked=true;assert(not pcall(inspect));locked=false
enabled=false;assert(not pcall(inspect));enabled=true
b.render_start=origin+25;assert(inspect().first=='01:00:13:00')
b.render_end=origin+60;assert(not pcall(inspect))
rate='29.97 DF';origin=107892;startTC='01:00:00;00'
a.frame_rate='30000/1001';a.timeline_start=startTC
b.origin=origin;b.timeline_end=origin+500;b.render_start=origin;b.render_end=origin+500
local df=inspect().plan[1];assert(df.start_frame==origin+60 and df.start_tc=='01:00:02;00')
print('PASS subtitle frame plans, range, drop-frame, line separators, identity, locks and existing edits')
-- Exercise the same preview/apply dispatch used by the folder workflow.
do
    rate='25';origin=90250;startTC='01:00:10:00'
    p.GetUniqueId=function() return 'project' end
    p.IsRenderingInProgress=function() return false end
    local tracks,files,offset,calls={}, {},0,0
    local pool={GetCurrentFolder=function() return folder end}
    p.GetMediaPool=function() return pool end
    folder.GetClipList=function() return files end
    local function caption(key,first,last,words)
        return {GetUniqueId=function()return key end,GetStart=function()return first end,
            GetEnd=function()return last end,GetName=function()return words end}
    end
    t.GetTrackCount=function(_,kind)return kind=='subtitle' and #tracks or 1 end
    t.GetItemListInTrack=function(_,kind,i)return kind=='subtitle' and tracks[i] or {} end
    t.AddTrack=function(_,kind,options)
        assert(kind=='subtitle' and (#tracks==0 or options.index==1))
        table.insert(tracks,1,{});return true
    end
    function pool:ImportMedia(paths)
        files[1]={GetClipProperty=function()return paths[1] end}
        return files
    end
    function pool:AppendToTimeline(entries)
        calls=calls+1
        local x=entries[1]
        assert(x.mediaPoolItem==files[1] and x.trackIndex==1 and x.recordFrame==origin and x.startFrame==nil and x.endFrame==nil)
        local v=caption('written'..calls,origin+50+offset,origin+75+offset,'甲\n乙')
        table.insert(tracks[1],v);return {v}
    end
    t.DeleteClips=function(_,remove,ripple)
        assert(not ripple and tracks[1][1]==remove[1]);tracks[1]={};return true
    end
    local args={selected_id='unique:T',cues=a.cues,path='D:\\01.srt'}
    local function run(suffix)return dispatch('subtitle_job_batch_'..suffix,p,args,function()return p end)end
    local function preview(method)
        args.expected=run('preview');assert(args.expected.method==method)
    end
    preview('insert');assert(#tracks==0 and #files==0)
    run('apply');assert(#tracks==1 and #tracks[1]==1)
    preview('skip');run('apply');assert(calls==1)
    local old1=caption('old',origin+1,origin+4,'之前的字幕')
    local old2=caption('upper',origin+22,origin+45,'原 ST2')
    tracks={{old1},{old2}};preview('insert')
    run('apply');assert(#tracks==3 and tracks[2][1]==old1 and tracks[3][1]==old2)
    tracks={{},{old2}};preview('empty');run('apply');assert(#tracks==2 and tracks[2][1]==old2)
    tracks={{},{old2}};preview('empty');tracks[1]={old1}
    assert(not pcall(run,'apply') and calls==3 and #tracks==2)
    tracks={{},{old2}};preview('empty');offset=500
    assert(not pcall(run,'apply') and calls==4 and #tracks[1]==0 and tracks[2][1]==old2)
    print('PASS empty ST1, insert at ST1, preserve upper subtitles, repeat skip, stale preview and wrong-frame rollback')

    rate='24';origin=0;startTC='00:00:00:00'
    t.GetEndFrame=function()return 1442 end
    args.cues={{start_ms=5465,end_ms=5955,text='叮'}}
    tracks={{old1},{old2}}
    files[1].GetUniqueId=function()return 'srt59' end
    local app={GetVersion=function()return {21,0} end,GetCurrentPage=function()return 'edit' end}
    local function native(action,data)return dispatch('subtitle_job_'..action,p,data,function()return p end,app)end
    local picture=caption('video-id',0,1442,'画面')
    picture.GetMediaPoolItem=function()end
    picture.GetSourceStartFrame=function()return 0 end
    picture.GetSourceEndFrame=function()return 1442 end
    t.GetItemListInTrack=function(_,kind,i)
        if kind=='video' or kind=='audio' then return {picture} end
        return tracks[i]
    end
    preview('insert')
    local binding=native('batch_apply',args)
    assert(binding.native and binding.frame_rate=='24' and calls==4 and #tracks[1]==0)
    binding.selected_id=args.selected_id;binding.path=args.path;binding.cues=args.cues
    local selected,timecode
    pool.SetSelectedClip=function(_,clip)selected=clip;return true end
    pool.GetSelectedClips=function()return {selected} end
    t.SetCurrentTimecode=function(_,tc)timecode=tc;return true end
    t.GetCurrentTimecode=function()return timecode end
    local locks={subtitle3=true}
    local failAudio=true
    t.GetIsTrackLocked=function(_,kind,i)return locks[kind..i]==true end
    t.SetTrackLock=function(_,kind,i,on)
        if failAudio and kind=='audio' then return false end
        locks[kind..i]=on;return true
    end
    local failed=native('batch_locate',binding)
    assert(#failed.locks==0 and failed.lock_error~='' and not locks.video1 and locks.subtitle3)
    failAudio=false
    local placement=native('batch_locate',binding)
    assert(#placement.locks==3 and locks.video1 and locks.audio1 and locks.subtitle2 and not locks.subtitle1)
    assert(selected==files[1] and timecode==startTC and not native('inspect',binding).aligned)
    assert(native('before_insert',binding).matches)
    local chosen=selected
    selected={GetUniqueId=function()return 'other-srt' end}
    assert(not native('before_insert',binding).matches)
    selected=chosen;timecode='00:00:01:00'
    assert(not pcall(native,'before_insert',binding))
    timecode=startTC;locks.video1=false
    assert(not pcall(native,'before_insert',binding))
    locks.video1=true
    tracks[1]={caption('native',131,143,'叮')}
    assert(not pcall(native,'before_insert',binding))
    assert(native('inspect',binding).aligned and calls==4)
    binding.locks=placement.locks
    assert(#native('batch_unlock',binding).locks==0 and not locks.audio1 and not locks.video1 and not locks.subtitle2 and locks.subtitle3)
    tracks[2]={}
    assert(not pcall(native,'inspect',binding))
    print('PASS Resolve 21 native insertion, 59th episode frame range, lock checks and existing track verification')

    local targets={t}
    for _,key in ipairs({'B','C'}) do
        targets[#targets+1]=setmetatable({GetUniqueId=function()return key end},{__index=t})
    end
    local active,visits=t,{}
    p.GetTimelineCount=function()return #targets end
    p.GetTimelineByIndex=function(_,i)return targets[i] end
    p.GetCurrentTimeline=function()return active end
    p.SetCurrentTimeline=function(_,v)active=v;visits[#visits+1]=v:GetUniqueId();return true end
    local all=native('batch_preview_all',{rows={{selected_id='unique:B',cues=args.cues},
        {selected_id='unique:missing',cues=args.cues},{selected_id='unique:C',cues=args.cues}}})
    assert(#all.rows==3 and all.rows[1].plan and all.rows[2].error and all.rows[3].plan)
    assert(table.concat(visits,',')=='B,C,T' and active==t)
    print('PASS single batch preview, per-row errors, one return to the original timeline')
end
