local M=dofile('src/connectors/resolve/core.lua')
local checks=0
local function check(value,message) checks=checks+1;assert(value,message) end
local current,enumerated,counts,writes,switches=nil,0,0,0,0
local entries={}
for i=1,15 do
    local t={id='t'..i,states={}}
    t.GetUniqueId=function(self) return self.id end
    t.GetTrackCount=function() counts=counts+1;return 17 end
    t.GetIsTrackEnabled=function(self,kind,index) assert(self==current);return self.states[index]==true end
    t.SetTrackEnable=function(self,kind,index,on) assert(self==current);writes=writes+1;self.states[index]=on;return false end
    entries[i]={timeline=t,timelineId='unique:'..t.id}
end
current=entries[1].timeline
local project={
    GetUniqueId=function() return 'project' end,
    IsRenderingInProgress=function() return false end,
    GetTimelineCount=function() return #entries end,
    GetTimelineByIndex=function(_,i) enumerated=enumerated+1;return entries[i].timeline end,
    GetCurrentTimeline=function() return current end,
    SetCurrentTimeline=function(_,t) switches=switches+1;current=t;return true end
}
local progress=0
local function run(on)
    return M.read_timeline_batch(project,function()
        return {M.track_apply(project,entries,'audio',{11,12,13,14,15,16,17},on,function() progress=progress+1 end,function() check(true,'project guard') end)}
    end)
end
local result=run(true)
check(enumerated==15 and counts==15,'one catalog enumeration and one track-count read per timeline')
check(writes==105 and progress==15 and result[2].changed==105,'each changed track is written once and independently read back despite false return')
check(switches==15 and current==entries[1].timeline,'skip already-current timeline and restore only once')
run(true)
check(writes==105,'already enabled tracks cause no additional writes')
run(false)
check(writes==210,'batch close uses the same single-write path')
for _,entry in ipairs(entries) do local states=entry.timeline.states;states[3]=true;states[6]=true;states[7]=true;states[17]=true end
local indices,targets=M.track_switch_plan('1-2,5','6-7,17')
local beforeWrites,beforeEnumerated,beforeCounts=writes,enumerated,counts
result=M.read_timeline_batch(project,function() return {M.track_apply(project,entries,'audio',indices,targets)} end)
check(writes-beforeWrites==90 and result[2].changed==90,'mixed targets modify each requested track once in one batch')
check(enumerated-beforeEnumerated==15 and counts-beforeCounts==15,'mixed enable/disable groups share one timeline traversal')
for _,entry in ipairs(entries) do local states=entry.timeline.states
    check(states[1] and states[2] and states[5] and not states[6] and not states[7] and not states[17],'each timeline enables and disables its respective ranges')
    check(states[3]==true and states[4]==nil,'unmentioned tracks are preserved')
end
check(current==entries[1].timeline,'mixed batch restores original timeline')
for _,pair in ipairs({{'',''},{'1-5','5-7'},{'0',''},{'5-1',''},{'1--3',''},{'1,',''},{'1001',''},{'1','1'}}) do
    check(not pcall(M.track_switch_plan,pair[1],pair[2]),'invalid/overlapping mixed rule rejected before any write')
end
check(writes==beforeWrites+90,'invalid plans leave tracks untouched')
indices,targets=M.track_switch_plan('1，2-3,2','')
check(#indices==3 and targets[1]==true and targets[3]==true,'Chinese commas and deduplicated ranges accepted')
indices,targets=M.track_switch_plan('','1-2')
check(#indices==2 and targets[1]==false and targets[2]==false,'one empty group permits close-only rules')
beforeEnumerated,beforeWrites=enumerated,writes
local mismatched={timeline=entries[2].timeline,timelineId=entries[1].timelineId}
check(not pcall(M.track_apply,project,{mismatched},'audio',{1},false),'active timeline ID cannot authorize writes to another proxy')
check(writes==beforeWrites and enumerated==beforeEnumerated,'mismatched active entry stops before writes')
result={M.track_apply(project,{entries[2]},'audio',{1},true)}
check(result[2].unchanged==1 and enumerated-beforeEnumerated==15 and current==entries[1].timeline,'inactive single selection still validates membership and restores the previous timeline')
print('PASS '..checks..' batched track checks')
