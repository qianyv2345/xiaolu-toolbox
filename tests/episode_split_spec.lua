local M=dofile('src/connectors/resolve/core.lua')
local checks=0
local function check(value,message) checks=checks+1;assert(value,message) end
local function fixture(names)
    local p={timelines={},writes=0,renameCalls=0,copyCalls=0,active=true}
    local folder={GetUniqueId=function() return 'folder' end,GetName=function() return 'Master' end,GetSubFolderList=function() return {} end,clips={}}
    folder.GetClipList=function() return folder.clips end
    local pool={GetRootFolder=function() return folder end,GetCurrentFolder=function() return folder end,SetCurrentFolder=function() assert(p.active);return not p.failFolderRestore end}
    p.GetMediaPool=function() return pool end;p.IsRenderingInProgress=function() return p.rendering end
    p.GetTimelineCount=function() return #p.timelines end;p.GetTimelineByIndex=function(_,i) return p.timelines[i] end
    p.GetCurrentTimeline=function() return p.current end;p.SetCurrentTimeline=function(_,t) assert(p.active);p.current=t;return not p.failTimelineRestore end
    local function create(name,content)
        local t={name=name,id='timeline-'..(#p.timelines+1),content=content or '完整视频+音频+字幕'}
        local media={GetUniqueId=function() return 'media-'..t.id end};folder.clips[#folder.clips+1]=media
        t.GetName=function() return t.name end;t.GetUniqueId=function() return t.id end;t.GetMediaPoolItem=function() return media end
        t.SetName=function(_,value)
            assert(p.active);p.writes=p.writes+1;p.renameCalls=p.renameCalls+1
            if p.beforeRename then p.beforeRename(t,value) end
            if p.failRename==p.renameCalls then return false end
            for _,other in ipairs(p.timelines) do assert(other==t or other.name~=value,'name occupied: '..value) end
            t.name=value
            if p.afterRename then p.afterRename(t,value) end
            if p.falseAfterRename==p.renameCalls then return false end
            return true
        end
        t.DuplicateTimeline=function(_,value)
            assert(p.active);p.writes=p.writes+1;p.copyCalls=p.copyCalls+1
            if p.failCopy==p.copyCalls then return nil end
            local copy=create(value,t.content)
            if p.unknownCopy==p.copyCalls then error('copy reply lost') end
            return copy
        end
        p.timelines[#p.timelines+1]=t;p.current=p.current or t;return t
    end
    for _,name in ipairs(names) do create(name) end
    p.create=create
    p.entries=function()
        local list={};for i,t in ipairs(p.timelines) do list[i]={timeline=t,timelineId='unique:'..t.id,sourceFolderObject=folder,sourceFolder='Master',index=i} end;return list
    end
    p.rows=function(targets)
        local rows={};for i,targetsForRow in ipairs(targets) do local t=p.timelines[i];rows[i]={id='unique:'..t.id,oldName=t.name,names=targetsForRow} end;return rows
    end
    p.guard=function() assert(p.active,'project switched') end
    return p
end
local function run(p,targets)
    local entries=p.entries();while #entries>#targets do table.remove(entries) end
    local plan=M.episode_split_plan(p,entries,p.rows(targets));return M.episode_split_apply(p,plan,p.guard)
end
local function rejected(p,targets,alter)
    local entries=p.entries();while #entries>#targets do table.remove(entries) end
    local rows=p.rows(targets);if alter then alter(rows,entries) end
    check(not pcall(M.episode_split_plan,p,entries,rows),'invalid batch rejected');check(p.writes==0,'validation has no writes')
end
local names={};for n=35,55 do names[#names+1]=tostring(n) end
local targets={{'36','37'},{'38','39'},{'40','41'},{'42'},{'43'},{'44'},{'45'},{'46'},{'47'},{'48'},{'49'},{'50'},{'51'},{'52','53'},{'54','55','56'},{'57','58'},{'59','60'},{'61','62'},{'63'},{'64','65'},{'66'}}
local p=fixture(names);local original=p.current;local result=run(p,targets)
check(result.failed==0 and result.copies==10 and #p.timelines==31,'full user mapping 21 to 31')
local seen={};for _,t in ipairs(p.timelines) do check(not seen[t.name] and t.content=='完整视频+音频+字幕','names unique and complete contents retained');seen[t.name]=true end
for n=36,66 do check(seen[tostring(n)],'target '..n) end
check(p.current==original,'original active timeline restored by identity')
check(not pcall(run,p,targets) and p.copyCalls==10,'stale repeat cannot create extra copies')

p=fixture({'35','36'});result=run(p,{{'36'},{'35'}});check(result.failed==0 and p.timelines[1].name=='36' and p.timelines[2].name=='35','swap names')
p=fixture({'35'});result=run(p,{{'35','36'}});check(result.failed==0 and p.renameCalls==0 and p.copyCalls==1,'keep original plus copy')
p=fixture({'35'});result=run(p,{{'35'}});check(result.failed==0 and p.writes==0,'unchanged source is no-op')
rejected(fixture({'35','36'}),{{'36'}})
rejected(fixture({'35','36'}),{{'37'},{'37'}})
rejected(fixture({'35'}),{{''}})
rejected(fixture({'35'}),{{'36\n'}})
rejected(fixture({'35'}),{{'36'}},function(rows) rows[1].oldName='34' end)
rejected(fixture({'35'}),{{'36'}},function(rows) rows[1].id='missing' end)
rejected(fixture({'35'}),{{'36','37'}},function(_,entries) entries[1].sourceFolderObject=nil end)
p=fixture({'35'});p.rendering=true;rejected(p,{{'36'}})
p=fixture({'35'});local many={};for n=1,1000 do many[n]=tostring(n) end;rejected(p,{many})
for _,failAt in ipairs({1,2,3,4}) do
    p=fixture({'35','36'});p.failRename=failAt;result=run(p,{{'36'},{'37','38'}})
    check(result.failed==1 and p.copyCalls==0,'rename failure stops before copies at '..failAt)
    check(p.timelines[1].name=='35' and p.timelines[2].name=='36','two phase rollback at '..failAt)
end
p=fixture({'35','36'});p.falseAfterRename=3;result=run(p,{{'36'},{'37'}})
check(result.failed==1 and p.timelines[1].name=='35' and p.timelines[2].name=='36','false response after write is restored safely')
p=fixture({'35'});p.failCopy=2;result=run(p,{{'36','37','38'}})
check(result.failed==1 and result.copies==1 and #p.timelines==2 and p.timelines[1].name=='36' and p.timelines[2].name=='37','partial copies retained and counted')
p=fixture({'35'});p.unknownCopy=1;result=run(p,{{'36','37','38'}})
check(result.failed==1 and p.copyCalls==1 and #p.timelines==2 and #result.results==2,'lost copy reply is not retried and actual new timeline reported')
p=fixture({'35','36'});p.afterRename=function() p.active=false end;result=run(p,{{'36'},{'37'}})
check(result.failed==1 and p.writes==1 and p.copyCalls==0,'project switch prevents subsequent writes including rollback')
check(result.message:find('未恢复',1,true),'failed restoration reported')
p=fixture({'35','36'});p.afterRename=function() if p.renameCalls==1 then p.timelines[2].name='用户改动' end end;result=run(p,{{'36'},{'37'}})
check(result.failed==1 and p.timelines[2].name=='用户改动' and p.copyCalls==0,'external source name change never overwritten')
p=fixture({'35'});p.afterRename=function() if p.renameCalls==1 then p.create('36') end end;result=run(p,{{'36','37'}})
check(result.failed==1 and p.timelines[1].name=='35' and p.timelines[2].name=='36' and p.copyCalls==0,'new external target blocks mutation and restores source')
p=fixture({'35'});p.failTimelineRestore=true;result=run(p,{{'36'}})
check(result.failed==1 and p.timelines[1].name=='36','restore failure preserves completed changes and reports failure')

-- Exercise the real bridge dispatcher and wire payload on a separate mock.
p=fixture({'35','36'});p.GetUniqueId=function() return 'split-project' end
local entries=p.entries();local realCatalog=M.catalog;M.catalog=function() return entries end
TEST_SPLIT_CORE=M
bmd={scriptapp=function() return {GetProjectManager=function() return {GetCurrentProject=function() return p end} end} end}
local decode=dofile('src/connectors/resolve/json.lua');local originalPrint=print;local response
print=function(value) if value:sub(1,7)=='XIAOLU:' then local message=decode(value:sub(8));if message.type=='response' then response=message end end end
local request={id='split-request',action='episode_split',projectId='split-project',args={ids={entries[1].timelineId,entries[2].timelineId},rows=p.rows({{'36','37'},{'38'}})}}
local originalLines=io.lines
io.lines=function() local emitted=false;return function() if emitted then return nil end;emitted=true;return M.json(request) end end
assert(loadfile('src/connectors/resolve/bridge.lua'))(function(path) if path:match('core.lua$') then return 'return TEST_SPLIT_CORE' else return M.read_text(path) end end)
io.lines=originalLines;print=originalPrint;M.catalog=realCatalog
check(response and response.ok and response.data.failed==0 and #p.timelines==3,'real bridge dispatch and response')
print('PASS '..checks..' episode split backend checks')
