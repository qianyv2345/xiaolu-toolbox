-- Isolated export preparation; no Resolve connection or production files.
local M=dofile('src/connectors/resolve/core.lua')
local checks=0
local function check(ok,message) checks=checks+1;assert(ok,message) end
local written={}
M.reserve=function(name) return name,{srt='C:\\fixture\\'..name..'.srt',drt='C:\\fixture\\'..name..'.drt',media='C:\\fixture\\'..name} end
M.write_new=function(path,data) written[path]=data;return true end
M.drt=function() return '已导出' end
local function cue(text,start,finish)
    return {GetName=function() return text end,GetStart=function() return start end,GetEnd=function() return finish end}
end
local function timeline(count,items)
    return {GetName=function() return '37' end,GetTrackCount=function(_,kind) if kind=='subtitle' then return count end;return 0 end,
        GetSetting=function() return '25' end,GetStartFrame=function() return 90000 end,
        GetItemListInTrack=function() return items end}
end
local function prepare(t,keep,track)
    written={}
    return M.prepare(t,{drt=true,srt=true,media=true,track=track or 1,keepBlank=keep},{},'C:\\fixture',1)
end
for _,keep in ipairs({false,true}) do
    local t=timeline(0,{})
    t.GetSetting=function() error('no subtitle must not read timing') end
    t.GetItemListInTrack=function() error('no subtitle must not read cues') end
    local plan=prepare(t,keep,3)
    check(plan.exports.srt.status=='skipped','no subtitle tracks is a normal skip in either blank mode')
    check(plan.exports.srt.message=='时间线没有字幕轨，已跳过 SRT 导出','specific reason for no subtitle tracks')
    check(plan.exports.srt.path=='' and next(written)==nil,'skip creates no SRT or advertised output path')
    check(plan.exports.drt.status=='ok' and #plan.issues==0,'no subtitle must preserve other selected exports')
end
local plan=prepare(timeline(1,{}),false,2)
check(plan.exports.srt.status=='failed' and plan.exports.srt.message:find('第 2 条字幕轨',1,true),'missing selected track still fails')
check(plan.exports.drt.status=='ok','SRT failure does not discard DRT')
plan=prepare(timeline(nil,{}),false)
check(plan.exports.srt.status=='failed','unreadable track count is not no-subtitle skip')
local broken=timeline(1,{})
broken.GetTrackCount=function() error('API unavailable') end
check(prepare(broken,false).exports.srt.status=='failed','API exception remains a failure')
for _,count in ipairs({-1,0.5}) do check(prepare(timeline(count,{}),false).exports.srt.status=='failed','invalid count is not absence') end
check(prepare(timeline(1,nil),false).exports.srt.status=='failed','unreadable cue list is not empty subtitles')
check(prepare(timeline(1,{}),false).exports.srt.status=='skipped','existing empty track is skipped')
local cues={cue('第一句',90025,90050),cue(' \t　',90050,90075),cue('第二句\n下一行',90100,90150)}
plan=prepare(timeline(1,cues),false)
local srt=written['C:\\fixture\\37.srt']
check(plan.exports.srt.status=='ok' and plan.exports.srt.count==2 and plan.exports.srt.skipped==1,'remove blank keeps two cues')
check(srt=='1\r\n00:00:01,000 --> 00:00:02,000\r\n第一句\r\n\r\n2\r\n00:00:04,000 --> 00:00:06,000\r\n第二句\r\n下一行\r\n\r\n','text and timing stay exact without closing gaps')
plan=prepare(timeline(1,cues),true)
srt=written['C:\\fixture\\37.srt']
check(plan.exports.srt.status=='ok' and plan.exports.srt.count==3 and plan.exports.srt.kept==1,'keep blank retains three cues')
check(srt:find('00:00:02,000 --> 00:00:03,000\r\n\226\128\139',1,true) and srt:find('00:00:04,000 --> 00:00:06,000',1,true),'blank placeholder and valid cue timing preserved')
check(prepare(timeline(1,{cue(' ',90025,90050)}),false).exports.srt.status=='skipped','all blank removal skips file')
check(prepare(timeline(1,{cue(' ',90025,90050)}),true).exports.srt.status=='ok','all blank retention exports file')
print('PASS '..checks..' SRT export checks')
