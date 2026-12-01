local M=dofile('src/connectors/resolve/core.lua')
local action=dofile('src/connectors/resolve/bin_sort.lua')(M)
local count,writes=0,0
local function check(ok,msg)count=count+1;assert(ok,msg)end
local function obj(id,name)
    return {GetUniqueId=function()return id end,GetName=function()return name end,GetSubFolderList=function()return {} end}
end
local c=obj('clip','a.mov');local shown='a.mov';local usage='0'
c.GetName=function()return shown end;c.SetName=function(_,n)writes=writes+1;shown=n;return true end
c.GetClipProperty=function(_,k)
    local v={['Clip Name']=shown,['File Name']='a.mov',['File Path']='C:\\QA\\a.mov',['Date Added']='2026-11-29 12:00:00',Usage=usage}
    return k and v[k] or v
end
local bin=obj('b','录屏');bin.GetClipList=function()return {c}end
local fx=obj('fx','音效');fx.GetSubFolderList=function()return {bin}end
local root=obj('r','Master');local children={bin,fx};root.GetSubFolderList=function()return children end
local p={GetMediaPool=function()return {GetRootFolder=function()return root end,SetCurrentFolder=function()error('scan changed bin')end}end,
    GetUniqueId=function()return 'project' end,IsRenderingInProgress=function()return false end}
local a={bin='unique:b',path='Master / 录屏',key=string.rep('a',32),id='unique:clip',old='a.mov',new='2026-11-29_12-00-00__a.mov',date='2026-11-29 12:00:00',file='a.mov',filePath='C:\\QA\\a.mov'}
local function run(name)return action(name,p,a,function()return p end)end
local function denied(name)check(not pcall(run,name),'expected refusal '..name)end
check(#run('sort_scan').rows==1 and writes==0,'preview')
denied('sort_write');run('sort_confirm');local original=a.path
for _,path in ipairs({'Master','Master / 音效 / 录屏','Master / 不存在'}) do a.path=path;denied('sort_write') end
a.path=original;children={bin,bin};denied('sort_write');children={bin,fx}
usage='';denied('sort_write');usage='1';denied('sort_write');usage='0'
a.bin='unique:other';denied('sort_write');a.bin='unique:b'
shown='changed';denied('sort_write');shown='a.mov';check(writes==0,'no rejected write reached SetName')
local result=run('sort_write');check(result.name==a.new and writes==1,'write and readback');denied('sort_write')
print('PASS '..count..' bin guard checks')
