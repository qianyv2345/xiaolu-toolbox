local M=dofile('src/connectors/resolve/core.lua')
local function item(name,media)
    return {GetName=function() return name end,GetMediaPoolItem=function() if media=='error' then error('read failed') end;return media end}
end
local function media(path) return {GetClipProperty=function() return {['File Path']=path} end} end
local items={item('调整片段'),item('改名后的生成器'),item('普通文件',media('C:\\fixture\\clip.mp4')),item('调整片段',media('C:\\fixture\\missing.mov')),item('复合内容',media('')),item('序列',media('C:\\fixture\\img[1-20].png')),item('读取异常','error')}
local timeline={GetName=function() return 'test' end,GetTrackCount=function(_,kind) return kind=='video' and 1 or 0 end,GetItemListInTrack=function() return items end}
local result=M.media(timeline)
assert(#result.files==2 and #result.issues==5,'preserve files even if renamed to adjustment clip')
assert(result.files[2].source=='C:\\fixture\\missing.mov','missing physical file remains a copy request and cannot be silently skipped by name')
for i=1,4 do assert(result.issues[i].severity=='review','no-source, nested and sequence content remains explicit review') end
assert(result.issues[5].severity=='error','API failure remains an error')
assert(result.issues[1].reason:find('无独立源文件',1,true),'no-source explanation')
print('PASS 8 export media checks')
