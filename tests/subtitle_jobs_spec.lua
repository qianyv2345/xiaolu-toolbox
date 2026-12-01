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
