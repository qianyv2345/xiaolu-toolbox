local M=assert(loadfile('src/connectors/resolve/core.lua'))()
local read=assert(loadfile('src/connectors/resolve/episode_duration.lua'))()
local function media(path,id)
    return {GetClipProperty=function(_,key) assert(key=='File Path');return path end,
        GetUniqueId=function() return id end}
end
local origin=86400
local function clip(m,a,b,name,enabled)
    return {GetMediaPoolItem=function() return m end,GetName=function() return name end,
        GetStart=function() return origin+a end,GetEnd=function() return origin+b end,
        GetClipEnabled=function() return enabled~=false end}
end
local primary=media('D:\\画面\\EP_02.mp4','m1')
local duplicate=media('D:\\其他\\第2集 备选.mov','m2')
local tracks={
    {[1]=clip(primary,0,10),[3]=clip(primary,10,30),[5]=clip(primary,21,27),
        [8]=clip(duplicate,55,64),[9]=clip(nil,100,121,'=片段&测试'),__flags=0},
    {clip(primary,20,40),clip(primary,50,60),clip(primary,60,90,'',false)},
    {clip(primary,0,1000)},
    {clip(media('', 'compound'),220,245,'EP10')}}
local enabled={true,true,false,true}
local reads,count,rate={},4,'29.97 DF'
local t={GetUniqueId=function() return 'timeline' end,GetName=function() return '有长名称的混剪时间线' end,
    GetTrackCount=function(_,kind) assert(kind=='video');return count end,GetSetting=function() return rate end,
    GetTrackName=function(_,kind,i) return '视频 '..i end,GetIsTrackEnabled=function(_,kind,i) return enabled[i] end,
    GetItemListInTrack=function(_,kind,i) reads[i]=(reads[i] or 0)+1;return tracks[i] end}
local current=t
local p={GetName=function() return '分集统计测试' end,GetCurrentTimeline=function() return current end}
local function scan(args) return read(M,p,args or {},function() return p end) end
local first=scan()
assert(first.live==1 and first.ai==2 and #first.sources==3 and first.clipCount==7)
assert(first.numerator=='30000' and first.denominator=='1001')
assert(reads[1]==1 and reads[2]==1 and not reads[3] and not reads[4])
assert(#first.sources[1].clips==5 and first.sources[1].clips[1][2]==origin)
local alternate=scan({timelineId='timeline',live=3,ai=4})
assert(#alternate.sources==1 and alternate.sources[1].name=='EP10' and not reads[3] and reads[4]==1)
assert(not pcall(scan,{timelineId='another',live=1,ai=2}))
assert(not pcall(scan,{timelineId='timeline',live=2,ai=2}))
assert(not pcall(scan,{timelineId='timeline',live=8,ai=1}))
assert(not pcall(read,M,p,{},function() current=nil;return p end))
current=t
count=1
local short=scan()
assert(#short.tracks==1 and short.clipCount==0)
count=4
for _,fps in ipairs({'23.976','24000/1001','59.94 DF','119.88','24','25','12.5'}) do
    rate=fps
    local result=scan()
    assert(tonumber(result.numerator)/tonumber(result.denominator)==M.fps(fps))
end
rate='24';tracks[2]={[2]=clip(primary,5,5)}
local invalid=scan()
assert(invalid.readError and #invalid.sources==0 and invalid.clipCount==0 and #invalid.tracks==4)
tracks[2]=nil
assert(scan().readError)
assert(not scan({live=1,ai=4}).readError)
print('DURATION_FIXTURE '..M.json(first))
