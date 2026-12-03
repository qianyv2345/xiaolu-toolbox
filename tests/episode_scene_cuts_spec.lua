local M=dofile('src/connectors/resolve/core.lua')
local detect=dofile('src/connectors/resolve/episode_scene_cuts.lua')
local read=dofile('src/connectors/resolve/episode_duration.lua')
local function fixture(fault)
    local p={copies=0,detects=0,writes=0}
    local media={GetClipProperty=function() return 'D:\\视频\\第０２集.mp4' end}
    local function clip(a,b,color)
        return {color=color,GetStart=function() return 86400+a end,GetEnd=function() return 86400+b end,
            GetMediaPoolItem=function() return media end,GetClipEnabled=function() return true end,
            GetClipColor=function(self) return self.color end,SetClipColor=function(self,v) self.color=v;p.writes=p.writes+1;return true end}
    end
    local function timeline(id,name)
        return {id=id,name=name,items={clip(0,96,'Green')},GetUniqueId=function(self) return self.id end,
            GetName=function(self) return self.name end,GetTrackCount=function() return 1 end,
            GetTrackName=function() return '分类画面' end,GetIsTrackEnabled=function() return true end,
            GetSetting=function() return '24' end,GetStartFrame=function() return 86400 end,GetStartTimecode=function() return '01:00:00:00' end,
            GetItemListInTrack=function(self,kind,i) assert(kind=='video' and i==1);return self.items end,
            DetectSceneCuts=function(self)
                assert(self.id=='copy' and p.current==self,'detect ran on the wrong timeline')
                p.detects=p.detects+1
                if fault=='api' then return false end
                local color=self.items[1].color
                if fault~='one shot' then self.items={clip(0,24,color),clip(24,48,color),clip(48,96,color)} end
                if fault=='switch during detection' then p.current=p.original end
                return true
            end}
    end
    p.original=timeline('original','剪辑');p.current=p.original
    p.GetName=function() return '模拟探测' end
    p.GetCurrentTimeline=function(self) return self.current end
    p.SetCurrentTimeline=function(self,t) self.current=t;return true end
    p.original.DuplicateTimeline=function(self,name)
        assert(self==p.original and p.current==self);p.copies=p.copies+1
        if fault=='same' then return self end
        p.copy=timeline('copy',name)
        if fault=='autoactivate' then p.current=p.copy end
        if fault=='switch before activation' then p.current=timeline('other','其他') end
        return p.copy
    end
    return p
end
local function action(p,id)
    return detect(M,p,{timelineId=id or 'original',classTrack=1,token='abcdef01'},function() return p end)
end
for _,scenario in ipairs({'normal','autoactivate','one shot'}) do
    local p=fixture(scenario)
    local result=action(p)
    assert(result.before==1 and result.after==(scenario=='one shot' and 1 or 3))
    assert(p.current==p.copy and p.detects==1 and p.original.items[1].color=='Green' and #p.original.items==1)
    for _,clip in ipairs(p.copy.items) do assert(clip.color=='Beige') end
    assert(not pcall(action,p) and p.copies==1,'stale original must not be cut twice')
end
for _,fault in ipairs({'api','same','switch before activation','switch during detection'}) do
    local p=fixture(fault)
    local ok,msg=pcall(action,p)
    assert(not ok and msg:find('分类副本',1,true) and p.copies==1 and #p.original.items==1)
    local touched=(fault=='api' or fault=='switch during detection') and 1 or 0
    assert(p.detects==touched and p.writes==touched and p.original.items[1].color=='Green')
end
local p=fixture()
assert(not pcall(action,p,'stale') and p.copies==0)
p.original.DetectSceneCuts=nil
assert(not pcall(action,p) and p.copies==0)
p=fixture()
local res=action(p)
local function colors() return read(M,p,{mode='color',classTrack=1,timelineId=res.timelineId},function() return p end) end
local unresolved=colors()
assert(unresolved.clipCount==3 and unresolved.sources[1].clips[1][4]=='Beige')
p.copy.items[1].color='Green';p.copy.items[2].color='Green';p.copy.items[3].color='Orange'
local done=colors()
assert(#done.tracks==1 and done.mode=='color' and done.sources[1].clips[2][5]=='01:00:01:00')
assert(p.copies==1 and p.detects==1 and p.writes==1,'reading labels must not edit the project')

-- Replay the same edit and subsequent manual classification through the
-- desktop's actual request protocol. Its response feeds the workbook/UI tests.
p=fixture()
p.GetUniqueId=function() return 'scene-project' end
bmd={scriptapp=function() return {GetProjectManager=function() return {GetCurrentProject=function() return p end} end} end}
local requests={
    {id='1',action='episode_scene_cuts',projectId='scene-project',args={timelineId='original',classTrack=1,token='1234abcd'}},
    {id='2',action='episode_duration',projectId='scene-project',args={timelineId='copy',mode='color',classTrack=1}},
    {id='3',action='exit'}}
local output,lines=print,io.lines
local decode=dofile('src/connectors/resolve/json.lua')
local responses={}
print=function(line)
    if line:sub(1,7)=='XIAOLU:' then
        local response=decode(line:sub(8))
        if response.type=='response' then responses[response.id]=response end
    end
end
io.lines=function()
    local i=0
    return function()
        i=i+1
        if i==2 then
            assert(responses['1'].ok and responses['1'].data.after==3, responses['1'].error)
            for n,c in ipairs(p.copy.items) do c.color=n==3 and 'Orange' or 'Green' end
        end
        if requests[i] then return M.json(requests[i]) end
    end
end
assert(loadfile('src/connectors/resolve/bridge.lua'))(M.read_text)
print,io.lines=output,lines
assert(responses['2'].ok and responses['2'].data.clipCount==3 and p.detects==1,responses['2'].error)
print('SCENE_FIXTURE '..M.json(responses['2'].data))
