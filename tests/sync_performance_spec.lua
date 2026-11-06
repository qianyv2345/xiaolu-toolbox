-- Large in-memory media pool: exercises the real bridge scheduler without Resolve writes.
local M=dofile('src/connectors/resolve/core.lua');TEST_CORE=M
local decode=dofile('src/connectors/resolve/json.lua')
local source=assert(os.getenv('SYNC_TEST_ROOT'))..'\\SyncInput'
local mode=os.getenv('SYNC_PERF_MODE') or 'existing';local total=mode=='slow' and 200 or mode=='import' and 40 or 5000
local imports,guardReads,clipReads,importCalls,folderReads,folderSwitches=0,0,0,0,0,0
local bin={GetUniqueId=function() return 'source-bin' end,GetName=function() return 'SyncInput' end,GetSubFolderList=function() return {} end,clips={}}
bin.GetClipList=function() folderReads=folderReads+1;return bin.clips end
local function clip(index)
 return {GetUniqueId=function() return 'clip-'..index end,GetClipProperty=function(_,key) clipReads=clipReads+1;return key=='Date Added' and 'fixture-only' or source..'\\'..index..'.wav' end}
end
if mode~='import' then for i=1,total do bin.clips[i]=clip(i) end end
local root={GetUniqueId=function() return 'root' end,GetName=function() return 'Master' end,GetSubFolderList=function() return {bin} end,GetClipList=function() return {} end}
local pool={GetRootFolder=function() return root end,GetCurrentFolder=function() return root end,SetCurrentFolder=function() return true end}
-- Track the current folder for the same restoration verification used in production.
local current=root;pool.GetCurrentFolder=function() return current end;pool.SetCurrentFolder=function(_,value) folderSwitches=folderSwitches+1;current=value;return true end
pool.ImportMedia=function(_,paths)
 assert(mode=='import','existing files must never import');importCalls=importCalls+1;local result={__flags=0}
 for _,path in ipairs(paths) do imports=imports+1;local item=clip(tonumber(path:match('(%d+)%.wav$')));bin.clips[#bin.clips+1]=item;result[#result+1]=item end
 return result
end
local project={GetUniqueId=function() guardReads=guardReads+1;return 'perf-project' end,GetName=function() return 'performance fixture' end,GetMediaPool=function() return pool end,IsRenderingInProgress=function() return false end}
bmd={scriptapp=function() return {GetProjectManager=function() return {GetCurrentProject=function() return project end} end} end}
M.sync_scan=function() return coroutine.create(function() coroutine.yield({kind='folder',path=source,relative=''})
 for i=1,total do coroutine.yield({kind='file',path=source..'\\'..i..'.wav',relative=i..'.wav',parent='',age=30,fingerprint='unchanged'}) end
 end),function() end end
M.sync_load=function() return {} end;M.sync_save=function() end;M.sync_storage=function() return 'fixture-journal' end;M.sync_lock=function() return {} end;M.sync_unlock=function() end
if mode=='import' then M.sync_ready=function() return true end end
if mode=='slow' then local simulated=0;M.sync_milliseconds=function() simulated=simulated+20;return simulated end end
local originalPrint=print;local response,metrics;local requests=0;local maxFiles=0;local maxImports=0;local lastFiles=0;local importedBefore=0
print=function(line)
 if line:sub(1,7)=='XIAOLU:' then local message=decode(line:sub(8));if message.type=='response' then response=message end
 elseif line:sub(1,12)=='XIAOLU_SYNC ' then local event=decode(line:sub(13));if event.event=='scan_complete' then metrics=event.data end end
end
local finished=false;local oldLines=io.lines
io.lines=function() return function()
 if response then
  assert(response.ok,response.error)
  local status=response.data.sync;local counts=status.counts;local files=(counts.existing or 0)+(counts.imported or 0)
  maxFiles=math.max(maxFiles,files-lastFiles);lastFiles=files;maxImports=math.max(maxImports,imports-importedBefore);importedBefore=imports
  if not status.checking then assert(files==total,'scan skipped files');finished=true;return nil end
 end
 requests=requests+1;assert(requests<1000,'scan stalled')
 return M.json({id=tostring(requests),action=requests==1 and 'sync_start' or 'tick',projectId='perf-project',args=requests==1 and {source=source,targetId='unique:root',interval=300} or {}})
 end end
local code=os.getenv('SYNC_PERF_BRIDGE');code=code and source:match('^(.*)\\work\\')..'\\'..code:gsub('/','\\') or os.getenv('XIAOLU_PAYLOAD')..'\\bridge.lua'
local function read(path) if path:match('core.lua$') then return 'return TEST_CORE' end;return M.read_text(path) end
local started=os.clock();assert(loadstring(M.read_text(code),'@'..code))(read);local elapsed=os.clock()-started
io.lines=oldLines;print=originalPrint
assert(finished and guardReads>=total,'project guard must remain per item')
if mode=='existing' then assert(imports==0);if not os.getenv('SYNC_PERF_BRIDGE') then assert(requests<40,'existing files still limited to tiny batches') end end
if mode=='slow' then assert(maxFiles<=4 and requests>=50,'wall time budget did not yield') end
if mode=='import' then
 assert(imports==total and maxImports<=16,'import burst exceeded the safety cap')
 if not os.getenv('SYNC_PERF_BRIDGE') then assert(importCalls==3 and folderSwitches==6 and folderReads==6,'batch imports still repeat per-file API work') end
end
print(M.json({mode=mode,files=total,requests=requests,maxFilesPerRequest=maxFiles,maxImportsPerRequest=maxImports,importCalls=importCalls,folderReads=folderReads,folderSwitches=folderSwitches,guardReads=guardReads,clipPropertyReads=clipReads,testSeconds=elapsed,metrics=metrics}))
