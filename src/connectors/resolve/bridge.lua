io.stdout:setvbuf('no')
local XIAOLU_READ=...
local dir=assert(os.getenv('XIAOLU_PAYLOAD'))
BATCH_SRT_TEST=true
local M=assert(loadstring(XIAOLU_READ(dir..'\\core.lua'),'@'..dir..'\\core.lua'))()
local decode=assert(loadstring(XIAOLU_READ(dir..'\\json.lua'),'@json.lua'))()
local sessions,activeId,resolve={},false,nil
local encodedRoot=os.getenv('XIAOLU_OVERWRITES_UTF8') or ''
local replacementRoot=encodedRoot~='' and encodedRoot:gsub('%x%x',function(v) return string.char(tonumber(v,16)) end) or nil
local exportJob=nil
local function clean(e) return tostring(e):gsub('^.-:%d+: ','') end
local function export_active()
    if not exportJob then return false end
    local state=M.export_worker_state(exportJob)
    if state=='finished' or state=='interrupted' then
        local message=state=='interrupted' and ('上一批素材复制进程已结束，但没有完成标记，请检查报告及已复制文件：'..exportJob) or nil
        if state=='finished' then local ok,text=pcall(M.read_progress,exportJob);if ok then message=text end end
        exportJob=nil;return false,message
    end
    return true
end
local function emit(value) print('XIAOLU:'..M.json(value)) end
-- Keep diagnostic events outside the response protocol; the desktop log records them.
local auditRequest=nil
local inventories={}
local function audit_emit(event,data)
    print('XIAOLU_SYNC '..M.json({event=event,data=data,session=os.getenv('XIAOLU_SESSION_ID') or '',version=os.getenv('XIAOLU_APP_VERSION') or '',requestId=auditRequest and auditRequest.id or '',action=auditRequest and auditRequest.action or '',projectId=(auditRequest and auditRequest.projectId and auditRequest.projectId~='' and auditRequest.projectId) or activeId or ''}))
end
local function audit_chunks(event,folderId,items,phase)
    for offset=1,#items,40 do local chunk={};for index=offset,math.min(offset+39,#items) do chunk[#chunk+1]=items[index] end
        audit_emit(event,{folderId=folderId,phase=phase,offset=offset,total=#items,clips=chunk,attribution='observed_only'})
    end
end
M.sync_trace=function(event,data)
    if (event=='root_before' or event=='root_after' or event=='folder_inventory') and data.clips then
        local old=inventories[data.folderId];local current={};local added,removed={},{}
        for _,clip in ipairs(data.clips) do local key=clip.id or clip.path;current[key]=clip;if not old or not old[key] or old[key].path~=clip.path then added[#added+1]=clip end end
        if old then for key,clip in pairs(old) do if not current[key] or current[key].path~=clip.path then removed[#removed+1]=clip end end end
        audit_emit(event,{folderId=data.folderId,clipCount=#data.clips,added=#added,removed=#removed,baseline=old==nil,attribution='observed_only'})
        audit_chunks(old and 'inventory_added' or 'inventory_baseline',data.folderId,added,event);audit_chunks('inventory_removed',data.folderId,removed,event)
        inventories[data.folderId]=current
    else audit_emit(event,data) end
end
local function identity(obj)
    if not obj then return '' end
    local ok,value=pcall(function() return obj:GetUniqueId() end)
    return ok and type(value)=='string' and value~='' and 'unique:'..value or ''
end
local function project()
    local hadResolve=resolve~=nil
    local function manager()
        if not resolve then resolve=bmd.scriptapp('Resolve') end
        return resolve and resolve:GetProjectManager() or nil
    end
    local ok,pm=pcall(manager)
    if (not ok or not pm) and hadResolve then
        -- Resolve can invalidate its Lua proxy while the desktop stays open.
        -- Refresh only a previously cached read-side handle; never double-call fresh scriptapp().
        resolve=nil
        ok,pm=pcall(manager)
    end
    if not ok or (resolve and not pm) then
        resolve=nil
        error('达芬奇脚本连接暂时不可用，正在重新连接；请确认达芬奇已打开，外部脚本设为本地。',0)
    end
    if not pm then return nil end
    local read,p=pcall(function() return pm:GetCurrentProject() end)
    if not read then resolve=nil;error(p,0) end
    return p
end
local function guard(id)
    local p=project();assert(p and p:GetUniqueId()==id,'项目已切换，操作已停止，请刷新列表')
    return p
end
local function progress(req,index,total,message,entry)
    emit({type='progress',id=req.id,data={index=index,total=total,message=message,timelineId=entry and entry.timelineId or ''}})
end
local function folder_by_id(p,id)
    return (M.find_media_folder(p,id))
end
local chosen=M.selected_timelines
local function save_session(s)
    if s.file and s.lock then M.sync_save(s.file,s.binding,s.records) end
end
local function pause_one(s,message)
    s.targetRoute=nil;s.target=nil;s.bins=nil
    s.next=0;s.rescanPending=nil;s.pendingNode=nil
    if not s.desired then s.once=false end
    if s.scanClose then s.scanClose();s.scanClose=nil;s.scan=nil end
    local ok,err=pcall(save_session,s)
    if s.lock then M.sync_unlock(s.lock);s.lock=nil end
    s.state=s.desired and 'paused' or 'stopped';s.message=ok and message or ('同步记录保存失败：'..clean(err))
    if not ok then s.desired=false;s.state='error' end
end
-- A project owns a group; each source retains its original binding and journal.
local function pause(s,message)
    if not s.children then return pause_one(s,message) end
    s.scan=nil;s.next=0;if not s.desired then s.once=false end
    local failed=false
    for _,child in ipairs(s.children) do child.desired=s.desired;pause_one(child,message);if child.state=='error' then failed=true end end
    s.state=s.desired and 'paused' or 'stopped';s.message=message
    if failed then s.desired=false;s.state='error';s.message='同步记录保存失败，请检查日志后重试' end
end
local function sync_status(s,omitRows)
    if not s then return {state='stopped',message='未启动',source='',targetId='',interval=5,rows={}} end
    if not s.children then return {state=s.state,checking=s.state=='running' and s.scan~=nil,message=s.message,source=s.source,sources={s.source},targetId=s.targetId,interval=s.interval,rows=not omitRows and (s.rows or {}) or nil,rowsOmitted=omitRows,counts=s.counts or {}} end
    local rows,sources,counts={},{},{imported=0,existing=0,updated=0,waiting=0,failed=0,removed=0}
    for _,child in ipairs(s.children) do
        sources[#sources+1]=child.source
        for key,value in pairs(child.counts or {}) do counts[key]=(counts[key] or 0)+value end
        if not omitRows and #rows<2000 then
            for index,row in ipairs(child.rows or {}) do
                if #rows>=2000 then break end
                rows[#rows+1]={kind=row.kind,path=index==1 and row.kind=='文件夹' and row.path==child.rootName and child.rootName or child.rootName..' / '..row.path,target=row.target,status=row.status}
            end
        end
    end
    return {state=s.state,checking=s.state=='running' and s.scan~=nil,message=s.message,source=sources[1] or '',sources=sources,mappings=s.mappings or {},targetId=s.targetId,interval=s.interval,rows=not omitRows and rows or nil,rowsOmitted=omitRows,counts=counts}
end
local function sync_step(p,s,immediate)
    guard(s.projectId)
    if export_active() then s.message='等待导出任务完成';return end
    if p:IsRenderingInProgress()~=false then s.message='正在渲染或无法确认渲染状态，等待下一次检查';return end
    local now=os.time()
    if not s.scan then
        if not immediate and s.next and now<s.next then return end
        local started=M.sync_milliseconds()
        local target,hit=M.find_media_folder(p,s.targetId,s.targetRoute)
        s.target=target;s.targetRoute=target.route
        M.sync_trace('scan_start',{projectId=s.projectId,source=s.source,targetId=s.targetId,target=target.path,routeHit=hit,lookupMs=M.sync_milliseconds()-started})
        if not s.lock then s.lock=M.sync_lock(s.file) end
        s.scan,s.scanClose=M.sync_scan(s.source)
        s.startedAt=M.sync_milliseconds();s.batches=0;s.nodes=0
        s.bins={};s.seen={};s.indexes={};s.rows={};s.counts={imported=0,existing=0,updated=0,waiting=0,failed=0,removed=0}
    end
    s.state='running';s.message='正在检查文件夹'
    -- Bound work by wall time as well as count: existing files can run quickly,
    -- while slow Resolve API calls yield before another large batch is attempted.
    local batchStart=M.sync_milliseconds();local imported=0;s.batches=s.batches+1
    local pending={};local pendingFolder
    local function flush()
        if #pending==0 then return end
        local results=M.sync_import_batch(p:GetMediaPool(),pendingFolder,pending,{source=s.source,guard=function() guard(s.projectId) end})
        for i,result in ipairs(results) do
            s.counts[result.kind]=s.counts[result.kind]+1
            if pending[i].row then pending[i].row.status=result.message end
        end
        pending={};pendingFolder=nil
    end
    for step=1,256 do
        guard(s.projectId)
        local node=s.pendingNode;s.pendingNode=nil
        if not node then local ok;ok,node=coroutine.resume(s.scan);assert(ok,node) end
        if coroutine.status(s.scan)=='dead' then
            flush()
            local dead={}
            for path in pairs(s.records) do if not s.seen[path] and not M.exists(path) then s.counts.removed=s.counts.removed+1;dead[#dead+1]=path end end
            for _,path in ipairs(dead) do s.records[path]=nil end
            s.scanClose();s.scanClose=nil;s.scan=nil;s.retry=false;save_session(s);s.next=s.rescanPending and 0 or now+(s.counts.waiting>0 and math.min(2,s.interval) or s.interval);s.rescanPending=nil
            s.message='本轮完成：新增 '..s.counts.imported..'，已有 '..s.counts.existing..'，修改 '..s.counts.updated..'，等待 '..s.counts.waiting..'，失败 '..s.counts.failed..'，源文件移除 '..s.counts.removed
            M.sync_trace('scan_complete',{projectId=s.projectId,source=s.source,counts=s.counts,elapsedMs=M.sync_milliseconds()-s.startedAt,batches=s.batches,nodes=s.nodes})
            if s.bins[''] then M.sync_trace('root_after',{folderId=identity(s.bins['']),clips=M.sync_inventory(s.bins[''])}) end
            return
        end
        -- Flush before changing destination or handling special single imports.
        -- Keep the already-read boundary node for the next bounded slice.
        local isolatedRetry=node.kind=='file' and s.failed[M.sync_key(node.path)]~=nil
        if #pending>0 and (not M.sync_can_batch(node) or s.bins[node.parent]~=pendingFolder or isolatedRetry) then s.pendingNode=node;break end
        s.nodes=s.nodes+1
        local targetPath=s.target.path..' / '..s.rootName
        if node.kind=='folder' then
            local parent,name
            if node.relative=='' then parent=s.target.folder;name=s.rootName
            else parent=assert(s.bins[node.relative:match('^(.*)\\[^\\]+$') or '']);name=node.relative:match('([^\\]+)$') end
            local bin,created=M.sync_child(p:GetMediaPool(),parent,name);s.bins[node.relative]=bin
            if node.relative=='' then M.sync_trace('root_before',{folderId=identity(bin),clips=M.sync_inventory(bin)}) end
            if node.relative~='' then targetPath=targetPath..' / '..node.relative:gsub('\\',' / ') end
            if #s.rows<2000 then s.rows[#s.rows+1]={kind='文件夹',path=node.relative=='' and s.rootName or node.relative,target=targetPath,status=created and '已新建' or '已存在'} end
        elseif node.kind=='file' then
            if node.parent~='' then targetPath=targetPath..' / '..node.parent:gsub('\\',' / ') end
            s.seen[M.sync_key(node.path)]=true
            local folder=assert(s.bins[node.parent])
            local kind,message=M.sync_file(p:GetMediaPool(),folder,node,s.records,s.observed,s.failed,immediate or s.retry,s.indexes,{source=s.source,projectId=s.projectId,pending=pending})
            if kind=='queued' then pendingFolder=folder else s.counts[kind]=s.counts[kind]+1 end
            if kind=='imported' then imported=imported+1 end
            if #s.rows<2000 then
                local row={kind='素材',path=node.relative,target=targetPath,status=message};s.rows[#s.rows+1]=row
                if kind=='queued' then pending[#pending].row=row end
            end
            if isolatedRetry and #pending>0 then break end
        elseif node.kind=='error' then s.counts.failed=s.counts.failed+1 end
        if M.sync_milliseconds()-batchStart>=80 or imported>=4 or #pending>=16 then break end
    end
    flush()
    s.message='正在检查文件夹：新增 '..s.counts.imported..'，已有 '..s.counts.existing..'，等待 '..s.counts.waiting
end
local function sync_group_step(p,s,immediate)
    if not s.children then return sync_step(p,s,immediate) end
    guard(s.projectId)
    local index=s.cursor or 1;s.cursor=index%#s.children+1;local child=s.children[index]
    if s.desired or not child.completed then
        local ok,err=pcall(sync_step,p,child,immediate)
        if not ok then error(child.rootName..'：'..clean(err)) end
        if not child.scan and child.next and child.next>0 then child.completed=true end
    end
    s.scan=nil;for _,entry in ipairs(s.children) do if entry.scan or not entry.completed then s.scan=true end end
    s.state='running'
    if s.scan then
        local current=child;for _,entry in ipairs(s.children) do if entry.scan then current=entry;break end end
        s.message='正在检查 '..#s.children..' 个源文件夹；'..current.rootName..'：'..current.message
    else
        local counts={imported=0,existing=0,updated=0,waiting=0,failed=0,removed=0}
        for _,entry in ipairs(s.children) do for key in pairs(counts) do counts[key]=counts[key]+((entry.counts or {})[key] or 0) end end
        s.message=(s.desired and '自动监控中，等待下次检查；' or '本次同步完成；')..'检查结果：新增 '..counts.imported..'，已有 '..counts.existing..'，修改 '..counts.updated..'，等待 '..counts.waiting..'，失败 '..counts.failed..'，源文件移除 '..counts.removed
    end
end
local function validate_sources(a)
    local raw=a.sources;if type(raw)~='table' or #raw==0 then raw={a.source} end
    local paths,keys,names,mappings={},{},{},{}
    for _,mapping in ipairs(a.mappings or {}) do
        assert(type(mapping.source)=='string' and type(mapping.targetId)=='string','源文件夹目标设置无效')
        local key=M.sync_key(mapping.source);assert(not mappings[key],'源文件夹目标重复设置')
        mappings[key]=mapping.targetId
    end
    for _,value in ipairs(raw) do
        assert(type(value)=='string','请选择源文件夹')
        local source=M.sync_path(value);local key=M.sync_key(source)
        local exists,isdir=M.exists(source);assert(exists and isdir,'源文件夹不存在：'..source)
        if not keys[key] then
            local name=source:match('([^\\]+)$') or source:sub(1,1)..'盘'
            local target=mappings[key];if not target or target=='' then target=a.targetId end
            local destination=target..'\n'..name:lower()
            assert(not names[destination],'源文件夹同名，会混入同一媒体池目录：'..name)
            for _,old in ipairs(paths) do
                local left=key:gsub('\\+$','')..'\\';local right=M.sync_key(old):gsub('\\+$','')..'\\'
                assert(left:sub(1,#right)~=right and right:sub(1,#left)~=left,'源文件夹互相包含，请只选择父文件夹')
            end
            paths[#paths+1]=source;keys[key]=true;names[destination]=true
        end
    end
    for key in pairs(mappings) do assert(keys[key],'目标设置包含未选择的源文件夹') end
    assert(#paths>0,'请至少选择一个源文件夹');return paths,mappings
end
local XINGJIANG_PRESETS={['星酱横屏']=true,['星酱竖屏']=true}
local renderWatches={}
local function trim_text(value)
    return (tostring(value or ''):gsub('^%s+',''):gsub('%s+$',''))
end
local function render_job_id(job)
    return tostring(job.JobId or job.JobID or job.jobId or '')
end
local function render_job_preset(job)
    return trim_text(job.PresetName or job.presetName or job.RenderPreset or '')
end
local function is_render_job_complete(st)
    return type(st)=='table' and (st.JobStatus=='完成' or st.JobStatus=='Complete') and tonumber(st.CompletionPercentage)==100
end
local function render_watch_step(p,id,rendering,background)
    if not p or not id or id=='' then return {} end
    local watch=renderWatches[id]
    -- Never skip the baseline, an active render, its completion or staged files.
    if background and watch and watch.initialized and not rendering and not watch.wasRendering
        and #watch.pending==0 and not next(watch.replacements)
        and M.sync_milliseconds()<(watch.nextIdleCheck or 0) then return {} end
    local okJobs,jobList=pcall(function() return p:GetRenderJobList() end)
    if not okJobs or type(jobList)~='table' then return {} end
    if not watch then
        watch={initialized=false,jobs={},pending={},replacements={}}
        renderWatches[id]=watch
    end
    watch.wasRendering=rendering
    watch.nextIdleCheck=M.sync_milliseconds()+10000
    local present,staged,notices,completedFiles={},{},{},{}
    for _,job in pairs(jobList) do
        if type(job)=='table' then
            local jid=render_job_id(job)
            local preset=render_job_preset(job)
            local parent=M.render_stage_parent(job.TargetDir)
            local replacement
            if parent and jid~='' and replacementRoot then
                staged[jid]=true
                replacement=watch.replacements[jid] or {nextCheck=0}
                watch.replacements[jid]=replacement
                if not rendering and replacement.state~='done' and replacement.state~='untracked' and os.time()>=replacement.nextCheck then
                    local ok,state,message=pcall(M.finish_render_replacement,p,id,job,replacementRoot,decode,function() guard(id) end,jobList)
                    if not ok then message=clean(state);state='review' end
                    if message and message~=replacement.message then
                        if state=='done' and not message:find('附加输出',1,true) then completedFiles[#completedFiles+1]=message
                        else notices[#notices+1]=message end
                    end
                    replacement.state=state;replacement.message=message;replacement.nextCheck=os.time()+4
                end
            end
            if jid~='' and XINGJIANG_PRESETS[preset] and job.IsExportVideo~=false then
                present[jid]=true
                local rec=watch.jobs[jid]
                if not watch.initialized then
                    local okSt,st=pcall(function() return p:GetRenderJobStatus(jid) end)
                    watch.jobs[jid]={done=okSt and is_render_job_complete(st) and (not parent or replacement and replacement.state=='done') or false,preset=preset}
                else
                    if not rec then
                        rec={done=false,preset=preset}
                        watch.jobs[jid]=rec
                    elseif rec.preset~=preset then
                        rec.preset=preset
                    end
                    if not rec.done or rendering then
                        local okSt,st=pcall(function() return p:GetRenderJobStatus(jid) end)
                        if okSt and type(st)=='table' then
                        local complete=is_render_job_complete(st) and (not parent or replacement and replacement.state=='done')
                            if complete and not rec.done then
                                rec.done=true
                                watch.pending[#watch.pending+1]={
                                    jobId=jid,
                                    preset=preset,
                                    targetDir=parent or tostring(job.TargetDir or ''),
                                    outputFilename=tostring(job.OutputFilename or ''),
                                    timelineName=tostring(job.TimelineName or ''),
                                }
                            elseif not complete and rec.done then
                                rec.done=false
                            end
                        end
                    end
                end
            end
        end
    end
    for jid in pairs(watch.jobs) do
        if not present[jid] then watch.jobs[jid]=nil end
    end
    for jid in pairs(watch.replacements) do if not staged[jid] then watch.replacements[jid]=nil end end
    if #completedFiles>0 then
        notices[#notices+1]=#completedFiles==1 and completedFiles[1] or ('已覆盖成片 '..#completedFiles..' 个。')
    end
    local message=table.concat(notices,'　')
    watch.initialized=true
    if not rendering and #watch.pending>0 then
        local completed=watch.pending
        watch.pending={}
        return completed,message
    end
    return {},message
end
local function tick(omitSyncRows,background)
    local _,exportWarning=export_active()
    local p=project();local id=p and p:GetUniqueId() or false
    if id~=activeId then
        if activeId and sessions[activeId] then pause(sessions[activeId],'项目已切换，返回后自动恢复') end
        if activeId and renderWatches[activeId] then renderWatches[activeId].pending={};renderWatches[activeId].initialized=false end
        if id and renderWatches[id] then renderWatches[id].pending={};renderWatches[id].initialized=false end
        activeId=id
    end
    local s=id and sessions[id] or nil
    if s and (s.desired or s.once) then
        local ok,err=pcall(sync_group_step,p,s,false)
        if ok and s.once and not s.scan then s.once=false;pause(s,s.message) end
        if not ok then
            local current=project()
            if not current or current:GetUniqueId()~=id then pause(s,'项目已切换，返回后自动恢复')
            else s.desired=false;pause(s,clean(err));s.state='error' end
        end
    end
    local okRender,isRendering=pcall(function() return p and p:IsRenderingInProgress()==true or false end)
    local rendering=okRender and isRendering or false
    local xingJiangJobs,replacementMessage=render_watch_step(p,id,rendering,background)
    local okName,projectName=pcall(function() return p and p:GetName() or '' end)
    local okTl,curTl=pcall(function() return p and p:GetCurrentTimeline() or nil end)
    local okTlName,tlName=pcall(function() return okTl and curTl and curTl:GetName() or '' end)
    local okTlId,tlId=pcall(function() return okTl and curTl and ('unique:'..curTl:GetUniqueId()) or '' end)
    local status={connected=resolve~=nil,projectId=id or '',projectName=okName and projectName or '',currentTimelineId=okTlId and tlId or '',currentTimelineName=okTlName and tlName or '',rendering=rendering,xingJiangRenderJobs=xingJiangJobs,sync=sync_status(s,omitSyncRows),paused=0,exportJob=exportJob or '',exportProgress=exportWarning or ''}
    if replacementMessage and replacementMessage~='' then status.renderOverwriteProgress=replacementMessage;audit_emit('render_replacement',{message=replacementMessage}) end
    for _,session in pairs(sessions) do if session.desired and session.projectId~=id then status.paused=status.paused+1 end end
    if exportJob then local ok,text=pcall(M.read_progress,exportJob);if ok then status.exportProgress=text end end
    return status
end
local XINGJIANG_BUNDLED_PRESETS={
    {name='星酱横屏',file='星酱横屏.xml'},
    {name='星酱竖屏',file='星酱竖屏.xml'},
}
local presetInstallFailed={}
local PRESET_RETRY_COOLDOWN=60
local function ensure_xingjiang_presets(p,id,presetList)
    if not p or not id or id=='' then return nil end
    if not resolve or resolve.ImportRenderPreset==nil then return nil end
    local okRender,rendering=pcall(function() return p:IsRenderingInProgress()==true end)
    if okRender and rendering then return nil end
    local existing={}
    for _,name in ipairs(presetList or M.render_presets(p)) do existing[name]=true end
    local now=os.time()
    local missing={}
    for _,item in ipairs(XINGJIANG_BUNDLED_PRESETS) do
        local failKey=id..'\0'..item.name
        local failedAt=presetInstallFailed[failKey]
        if not existing[item.name] and (not failedAt or now-failedAt>=PRESET_RETRY_COOLDOWN) then
            missing[#missing+1]=item
        end
    end
    if #missing==0 then return nil end
    local installed,warnings={},{}
    local presetRoot=dir..'\\presets'
    for _,item in ipairs(missing) do
        local srcPath=presetRoot..'\\'..item.file
        local exists,isdir=M.exists(srcPath)
        if exists and not isdir then
            local okImport,imported=pcall(function() return resolve:ImportRenderPreset(srcPath)==true end)
            local nowPresent=false
            if okImport and imported then
                for _,name in ipairs(M.render_presets(p)) do
                    if name==item.name then nowPresent=true;break end
                end
            end
            if nowPresent then
                presetInstallFailed[id..'\0'..item.name]=nil
                installed[#installed+1]=item.name
            else
                presetInstallFailed[id..'\0'..item.name]=now
                warnings[#warnings+1]='预设“'..item.name..'”自动导入未成功'..(okImport and '' or ('：'..clean(imported)))
            end
        end
    end
    if #installed==0 and #warnings==0 then return nil end
    return {installed=installed,warnings=warnings}
end
local function read_catalog(p,state)
    local entries,_,catalogFolders=M.catalog(p)
    for _,entry in ipairs(entries) do
        state.timelines[#state.timelines+1]={id=entry.timelineId,index=entry.index,name=entry.name,folder=entry.sourceFolder,outputName=entry.outputName,tracks=entry.timeline:GetTrackCount('subtitle') or 0}
    end
    for _,entry in ipairs(catalogFolders or M.media_folders(p)) do state.folders[#state.folders+1]={id=entry.folderId or '',path=entry.path} end
end
local function snapshot()
    local state=tick();state.timelines={};state.folders={};state.presets={}
    if not state.projectId or state.projectId=='' then return state end
    local p=guard(state.projectId)
    local presets=M.render_presets(p)
    local presetInstall=ensure_xingjiang_presets(p,p:GetUniqueId(),presets)
    if presetInstall then state.xingJiangPresetInstall=presetInstall;presets=M.render_presets(p) end
    read_catalog(p,state)
    guard(state.projectId)
    state.presets=presets;return state
end
local overlay=assert(loadstring(XIAOLU_READ(dir..'\\video_overlay.lua'),'@video_overlay.lua'))()(M,guard,chosen,progress)
local quality
local function quality_rules()
    if not quality then quality=assert(loadstring(XIAOLU_READ(dir..'\\timeline_qc.lua'),'@timeline_qc.lua'))()(M) end
    return quality
end
local freeze,freezeTemplate
local cutHandles,binSort
local function get_freeze_template()
    if not freezeTemplate then freezeTemplate=assert(loadstring(XIAOLU_READ(dir..'\\freeze_template.lua'),'@freeze_template.lua'))()(M) end
    return freezeTemplate
end
local function render_batch(req,p,entries,a,observed,acceptedOverwrites)
    local total=#entries*#a.configs;local n=0
    local results,warnings,stopped,gate=M.queue_configs(p,entries,a.configs,function(entry,result)
        result.id=entry.timelineId;if observed then observed[#observed+1]=result end;n=n+1;progress(req,n,total,result.message,entry)
    end,function() guard(req.projectId) end,function() return type(a.cancelFile)=='string' and a.cancelFile~='' and M.exists(a.cancelFile) end,resolve,a.tempDir,acceptedOverwrites,replacementRoot,req.projectId)
    if gate then gate.message=clean(gate.message);return gate end
    local failed=0;for _,result in ipairs(results) do if result.status~='ok' then failed=failed+1 end end
    local added=0;for _,result in ipairs(results) do if result.jobId then added=added+1 end end
    local started,startError=false,nil
    if a.autoStart==true then
        if stopped then startError='已停止添加，未自动开始渲染'
        elseif #warnings>0 then startError='原时间线未恢复，本批任务已保留，未自动开始渲染'
        elseif failed==0 then
            local ok,err=pcall(function() guard(req.projectId);M.start_render_batch(p,results,total,function() guard(req.projectId) end) end)
            started=ok;if not ok then startError=clean(err) end
        else startError='新增任务存在失败或待确认项，未自动开始渲染' end
    end
    local message='已处理 '..total..' 个任务，失败或待确认 '..failed..' 个'
    if stopped then message='已停止添加，已处理 '..#results..' / '..total..' 个任务；已加入队列的任务保留' end
    if #warnings>0 then message=message..'；'..table.concat(warnings,'；') end
    if started then message=message..'；已开始渲染本次新增的 '..added..' 个任务'
    elseif startError then message=message..'；'..startError end
    if failed>0 then
        for _,r in ipairs(results) do
            if r.status~='ok' then message=message..'\n'..tostring(r.name or '')..'　'..clean(r.message);break end
        end
    end
    return {message=message,results=results,failed=failed,added=added,stopped=stopped,renderStarted=started,renderStartError=startError,restoreWarning=table.concat(warnings,'；')}
end
local function export_batch(req,entries,options,job)
    local plans={}
    local ok,err=pcall(function()
        for i,entry in ipairs(entries) do
            guard(req.projectId)
            plans[#plans+1]=M.prepare(entry.timeline,options,resolve,job,i,entry)
            progress(req,i,#entries,'已处理：'..entry.name,entry)
        end
    end)
    if #plans>0 then
        if options.delivery and options.media then
            options.deliveryPool=M.delivery_pool(guard(req.projectId),plans)
        end
        M.start_worker(plans,options,job)
        exportJob=job
    end
    return #plans>0,not ok and clean(err) or nil
end
local function deliver(req,p,entries,a)
    local options=a.options
    local exports=options.drt or options.srt or options.media or false
    assert(exports or #a.configs>0,'请至少选择一项交付内容')
    if exports then
        assert(not export_active(),'上一批导出仍在处理素材，请稍后再试')
        M.validate(options)
    end
    if #a.configs>0 then M.render_validate(p,entries,a.configs) end
    -- The desktop creates a private report directory per submission. Recovery only reads it.
    local job=a.job
    assert(M.exists(job..'\\交付计划.json'),'交付计划不存在')
    assert(M.write_new(job..'\\提交标记.txt',req.projectId),'此交付已提交，请继续原任务')
    local result={results={},failed=0,exportRequested=exports,job=job}
    if exports then
        options.delivery=true
        options.exactDeliveryNames=true
        local ok,started,err=pcall(export_batch,req,entries,options,job)
        result.exportStarted=ok and started or false
        result.exportError=ok and (err or '') or clean(started)
    end
    if #a.configs>0 then
        local observed={}
        for _,config in ipairs(a.configs) do config.delivery=true end
        local ok,batch=pcall(render_batch,req,p,entries,a,observed)
        if ok then for key,value in pairs(batch) do result[key]=value end
        else result.results=observed;result.renderStartError=clean(batch);result.failed=1 end
    end
    if result.exportError and result.exportError~='' then result.failed=result.failed+1 end
    result.message=result.message or '交付已提交，请查看各项结果'
    assert(M.write_new(job..'\\提交结果.json',M.json(result)),'已有本次交付的提交结果')
    return result
end
local function delivery_status(p,a)
    local rows={}
    if #a.jobs>0 then
        local list=assert(p:GetRenderJobList(),'无法读取渲染队列')
        local byId={}
        for _,job in pairs(list) do
            if type(job)=='table' then byId[render_job_id(job)]=job end
        end
        for _,expected in ipairs(a.jobs) do
            local job=byId[expected.jobId]
            local row={jobId=expected.jobId,state='error',message='队列中找不到本次任务'}
            if job then
                local name=tostring(job.OutputFilename or '')
                local path=tostring(job.TargetDir or ''):gsub('[\\/]+$','')..'\\'..name
                if name=='' or M.sync_key(path)~=M.sync_key(expected.outputPath) then
                    row.message='队列中的输出路径已经改变'
                else
                    local st=p:GetRenderJobStatus(expected.jobId) or {}
                    local label=tostring(st.JobStatus or '')
                    local state=label:lower()
                    row.message=label;row.percent=tonumber(st.CompletionPercentage) or 0
                    if (state=='complete' or state=='completed' or state=='完成' or state=='已完成') and row.percent==100 then row.state='done'
                    elseif state=='failed' or state=='cancelled' or state=='canceled' or state=='失败' or state=='已取消' or state=='取消' then row.state='error'
                    else row.state='waiting' end
                end
            end
            rows[#rows+1]=row
        end
    end
    return {jobs=rows,rendering=p:IsRenderingInProgress(),worker=a.checkWorker and M.export_worker_state(a.job) or ''}
end
local function execute(req)
    local a=req.args or {};local action=req.action
    if action=='freeze_context' or action=='probe' then
        -- Read identity only: no catalog traversal or folder-sync work on the
        -- hotkey path. Preview and every editing step still guard this ID.
        local p=project();return {projectId=p and p:GetUniqueId() or '',projectName=p and p:GetName() or ''}
    end
    if action=='tick' then return tick(a.omitSyncRows==true,a.background==true) end
    if action=='snapshot' then return snapshot() end
    if action=='exit' then for _,s in pairs(sessions) do s.desired=false;pause(s,'已停止') end;return {message='已退出'} end
    if action=='video_overlay_cancel' then return overlay.cancel(req) end
    if action=='sync_stop' then local s=sessions[req.projectId];if s then s.desired=false;pause(s,'已停止') end;return tick() end
    local p=guard(req.projectId)
    if action=='subtitle_head' or action=='subtitle_snapshot' or action=='subtitle_seek' then
        local t=assert(p:GetCurrentTimeline(),'请打开时间线')
        local id=identity(t)
        assert(id~='' and id==a.timelineId,'时间线已切换')
        local function verify()
            assert(identity(guard(req.projectId):GetCurrentTimeline())==id,'时间线已切换')
        end
        local rate=t:GetSetting('timelineFrameRate')
        local clock=M.timeline_clock(t,M.fps(rate))
        if action=='subtitle_seek' then
            local frame=assert(tonumber(a.frame))
            assert(frame>=clock.origin and frame<=t:GetEndFrame(),'定位超出时间线')
            verify()
            assert(t:SetCurrentTimecode(clock.at(frame)),'播放头定位失败')
        end
        local result={projectId=req.projectId,timelineId=id,startFrame=clock.origin,timelineFrameRate=rate}
        if action=='subtitle_snapshot' then
            -- Only full snapshots need the duration for the script reader's opening and closing actions.
            local ok,ending=pcall(function() return t:GetEndFrame() end)
            if ok and tonumber(ending) then result.endFrame=tonumber(ending) end
            local count=tonumber(t:GetTrackCount('subtitle'))
            assert(count and count>=0 and count%1==0,'无法读取字幕轨')
            result.tracks={};result.cues={};result.track=0
            for i=1,count do
                local enabled=t:GetIsTrackEnabled('subtitle',i)
                assert(type(enabled)=='boolean','无法确认字幕轨状态')
                result.tracks[i]={index=i,enabled=enabled}
                if a.track==i or (a.track==0 and enabled and result.track==0) then
                    local items=t:GetItemListInTrack('subtitle',i)
                    assert(type(items)=='table','无法读取字幕列表')
                    local cues={}
                    for _,item in ipairs(items) do
                        local text=item:GetName()
                        local first,last=tonumber(item:GetStart()),tonumber(item:GetEnd())
                        local key=identity(item)
                        assert(key~='' and type(text)=='string' and first and last and last>first,'字幕片段读取不完整')
                        if not M.is_blank(text) then
                            cues[#cues+1]={id=key,text=text,first=first,last=last,tc=clock.at(first),endTc=clock.at(last)}
                        end
                    end
                    if #cues>0 or a.track==i then
                        table.sort(cues,function(x,y) return x.first<y.first or (x.first==y.first and x.id<y.id) end)
                        result.track=i;result.cues=cues
                    end
                end
            end
        end
        result.timecode=assert(t:GetCurrentTimecode())
        result.frame=clock.position(result.timecode)
        verify()
        return result
    end
    if action=='episode_duration' then
        local read=assert(loadstring(XIAOLU_READ(dir..'\\episode_duration.lua'),'@episode_duration.lua'))()
        return read(M,p,a,function() return guard(req.projectId) end)
    end
    if action=='episode_scene_cuts' then
        local detect=assert(loadstring(XIAOLU_READ(dir..'\\episode_scene_cuts.lua'),'@episode_scene_cuts.lua'))()
        return detect(M,p,a,function() return guard(req.projectId) end)
    end
    if action=='delivery_status' then return delivery_status(p,a) end
    if action=='editing_qa_bins' then
        assert(p:GetName():upper():find('QA',1,true) and p:IsRenderingInProgress()==false,'请打开独立 QA 工程并等待渲染结束')
        local listing={folders={},timelines={}};read_catalog(p,listing)
        guard(req.projectId);return listing
    end
    if action:match('^cut_') then
        if not cutHandles then cutHandles=assert(loadstring(XIAOLU_READ(dir..'\\cut_handles.lua'),'@cut_handles.lua'))()(M,quality_rules()) end
        return cutHandles(action,p,a,function() return guard(req.projectId) end,resolve)
    end
    if action:match('^sort_') then
        if not binSort then binSort=assert(loadstring(XIAOLU_READ(dir..'\\bin_sort.lua'),'@bin_sort.lua'))()(M) end
        return binSort(action,p,a,function() return guard(req.projectId) end)
    end
    if action:match('^subtitle_job_') then
        local jobs=assert(loadstring(XIAOLU_READ(dir..'\\subtitle_jobs.lua'),'@subtitle_jobs.lua'))()(M)
        return jobs(action,p,a,function() return guard(req.projectId) end,resolve)
    end
    if action=='media_bin_view' or action=='media_bin_select' then
        local pool=assert(p:GetMediaPool(),'无法读取媒体池')
        local folder=a.folderId and a.folderId~='' and folder_by_id(p,a.folderId).folder or pool:GetCurrentFolder()
        assert(folder,'请先在媒体池选择素材箱');local fid=identity(folder);assert(fid~='','无法确认素材箱身份')
        local clips=M.resolve_items(folder:GetClipList())
        if action=='media_bin_select' then
            local match
            for _,clip in ipairs(clips) do if identity(clip)==a.clipId then match=clip;break end end
            assert(match,'素材已移动或移除，请刷新列表')
            guard(req.projectId)
            if identity(pool:GetCurrentFolder())~=fid then assert(pool:SetCurrentFolder(folder)==true,'无法定位素材箱') end
            assert(identity(pool:GetCurrentFolder())==fid,'当前素材箱已变化')
            local ok,selected=pcall(function() return pool:SetSelectedClip(match) end)
            if not ok or selected~=true then return {message='已定位素材箱，请按素材名称手动选择。'} end
            return {message='已选中素材：'..match:GetName()}
        end
        local rows={}
        for _,clip in ipairs(clips) do
            local ok,added=pcall(function() return clip:GetClipProperty('Date Added') end)
            rows[#rows+1]={id=identity(clip),name=clip:GetName(),added=ok and type(added)=='string' and added or ''}
        end
        guard(req.projectId)
        return {folderId=fid,folder=folder:GetName(),rows=rows,message='已读取该素材箱的 '..#rows..' 个条目'}
    end
    if action=='audio_roles' then
        local current=assert(p:GetCurrentTimeline(),'请先打开一条时间线')
        local id=current:GetUniqueId()
        local tracks=get_freeze_template().list_audio_tracks(current,a.overrides)
        guard(req.projectId)
        assert(p:GetCurrentTimeline():GetUniqueId()==id,'当前时间线已切换，请重新读取')
        return {tracks=tracks,name=current:GetName(),message='已读取 '..#tracks..' 条音轨'}
    end
    if action=='timeline_qc' or action=='timeline_qc_locate' or action=='timeline_qc_profile' then
        local qc=quality_rules()
        local check=function() guard(req.projectId) end
        if action=='timeline_qc_profile' then return qc.profile(p,check) end
        if action=='timeline_qc_locate' then return qc.locate(p,a,check) end
        return qc.scan(p,a,check,function(i,total,name) progress(req,i,total,'已检查 '..name) end)
    end
    if action=='audio_stems_rename_check' then
        assert(not p:IsRenderingInProgress(),'达芬奇仍在渲染，请等渲染结束后整理文件名')
        local jobs={};for _,job in pairs(p:GetRenderJobList() or {}) do if type(job)=='table' then jobs[job.JobId or job.JobID or job.jobId or '']=true end end
        local results={};for _,jobId in ipairs(a.jobIds or {}) do
            guard(req.projectId);local state=jobs[jobId] and p:GetRenderJobStatus(jobId) or {}
            results[#results+1]={jobId=jobId,complete=type(state)=='table' and (state.JobStatus=='Complete' or state.JobStatus=='完成') and tonumber(state.CompletionPercentage)==100 or false,status=type(state)=='table' and state.JobStatus or '未找到队列任务'}
        end
        guard(req.projectId);assert(not p:IsRenderingInProgress(),'达芬奇已开始渲染，请等渲染结束后再整理')
        return {projectId=req.projectId,rendering=false,results=results}
    end
    if action=='freeze_template_catalog' then
        local tpl=get_freeze_template();local cur=p:GetCurrentTimeline()
        return {
            timelines=tpl.list_timelines(p),
            audioTracks=cur and tpl.list_audio_tracks(cur) or {},
            currentTimelineId=cur and ('unique:'..cur:GetUniqueId()) or '',
            currentTimelineName=cur and cur:GetName() or ''
        }
    end
    if action=='freeze_template_inspect' then
        local tpl=get_freeze_template()
        return tpl.inspect_template(p,a.timelineId,{anchorKey=a.anchorKey,readFlags=true,guard=function() guard(req.projectId) end})
    end
    if action=='freeze_preview' or action=='freeze_step' then
        if not freeze then freeze=assert(loadstring(XIAOLU_READ(dir..'\\freeze_frame.lua'),'@freeze_frame.lua'))()(M,decode,guard,function() return resolve end,get_freeze_template()) end
        return action=='freeze_preview' and freeze.preview(req) or freeze.step(req)
    end
    if action=='video_overlay_preview' then return overlay.preview(req) end
    if action=='video_overlay_apply' then return overlay.apply(req) end
    if action=='fusion_overlay_sources' then return overlay.fusion_sources(req,resolve) end
    if action=='fusion_overlay_preview' then return overlay.fusion_preview(req) end
    if action=='fusion_overlay_apply' then return overlay.fusion_apply(req) end
    if action=='import_to_bin' then
        assert(not p:IsRenderingInProgress(),'达芬奇正在渲染，请等待渲染结束后再导入')
        local paths,seen,already={},{},0
        for _,path in ipairs(a.files or {}) do
            assert(type(path)=='string' and path~='','导回文件路径为空')
            local present,isdir=M.exists(path);assert(present and not isdir,'导回文件不可用：'..path)
            local key=M.sync_key(path)
            if seen[key] and not a.allowDuplicates then already=already+1
            else paths[#paths+1]=path;seen[key]=true end
        end
        assert(#paths>0,'请选择要导回的文件')
        guard(req.projectId)
        local pool=assert(p:GetMediaPool(),'无法读取媒体池')
        local root=assert(pool:GetRootFolder(),'无法读取媒体池根目录')
        local target=root
        if a.targetId and a.targetId~='' then
            target=folder_by_id(p,a.targetId).folder
        elseif a.binName and a.binName~='' then
            local sub=M.sync_child(pool,root,a.binName);if sub then target=sub end
        end
        local existing={}
        for _,clip in ipairs(M.resolve_items(target:GetClipList())) do
            local okp,cp=pcall(function() return clip:GetClipProperty('File Path') end)
            if okp and type(cp)=='string' and cp~='' then existing[M.sync_key(cp)]=true end
        end
        local toImport={}
        for _,fp in ipairs(paths) do
            if existing[M.sync_key(fp)] and not a.allowDuplicates then already=already+1 else toImport[#toImport+1]=fp end
        end
        local importedCount=0
        if #toImport>0 then
            guard(req.projectId)
            local previous=assert(pool:GetCurrentFolder(),'无法确认原素材箱')
            local prevId,targetId=identity(previous),identity(target)
            assert(prevId~='' and targetId~='','无法确认素材箱身份')
            local okImp,clips=pcall(function()
                if prevId~=targetId then assert(pool:SetCurrentFolder(target)==true,'无法切换到目标素材箱') end
                guard(req.projectId);assert(identity(pool:GetCurrentFolder())==targetId,'目标素材箱已改变')
                return pool:ImportMedia(toImport)
            end)
            guard(req.projectId)
            if prevId~=targetId and identity(pool:GetCurrentFolder())==targetId then
                assert(pool:SetCurrentFolder(previous)==true and identity(pool:GetCurrentFolder())==prevId,'原素材箱未恢复，请检查已导回结果')
            end
            assert(okImp,'导入媒体池失败，请先核对已导回文件：'..tostring(clips))
            local returned={}
            for _,clip in ipairs(M.resolve_items(clips)) do
                local path=clip:GetClipProperty('File Path')
                if type(path)=='string' and path~='' then
                    local key=M.sync_key(path);returned[key]=(returned[key] or 0)+1
                end
            end
            for _,path in ipairs(toImport) do
                local key=M.sync_key(path)
                if (returned[key] or 0)>0 then returned[key]=returned[key]-1;importedCount=importedCount+1 end
            end
            assert(importedCount==#toImport,'已确认导回 '..importedCount..' / '..#toImport..' 个文件，请核对目标素材箱后重试')
        end
        return {imported=importedCount,already=already,bin=target:GetName(),message=('已导入 '..importedCount..' 个文件到素材箱「'..target:GetName()..'」'..(already>0 and ('（跳过 '..already..' 个已存在文件）') or ''))}
    end
    if action=='import_media' then
        assert(type(a.path)=='string' and a.path~='' and not a.path:find('%z'),'请选择一个素材文件')
        local pool=assert(p:GetMediaPool(),'无法读取素材库')
        local previousFolder=pool:GetCurrentFolder()
        assert(a.category==nil or a.category=='' or a.category=='music' or a.category=='sfx','未知素材导入类型')
        if a.category and a.category~='' then assert(type(a.targetId)=='string' and a.targetId~='','请先选择音乐或音效目录') end
        local folder=a.targetId and a.targetId~='' and folder_by_id(p,a.targetId).folder or assert(previousFolder,'无法读取素材库当前文件夹')
        local key=M.sync_key(a.path)
        for _,clip in pairs(folder:GetClipList() or {}) do
            local ok,path=pcall(function() return clip:GetClipProperty('File Path') end)
            if ok and type(path)=='string' and path~='' and M.sync_key(path)==key then
                return {message='已存在：'..p:GetName()..' / '..folder:GetName()}
            end
        end
        guard(req.projectId)
        M.sync_trace('single_import_request',{path=a.path,target=folder:GetName()})
        local ok,result=pcall(function()
            if folder~=previousFolder then assert(pool:SetCurrentFolder(folder),'无法选择目标目录') end
            guard(req.projectId)
            local clips=pool:ImportMedia({a.path})
            -- Resolve also returns {__flags=0} on an unsupported file. Only
            -- numeric MediaPoolItem entries prove that anything was imported.
            local count=0
            for index,clip in pairs(type(clips)=='table' and clips or {}) do
                if type(index)=='number' and (type(clip)=='table' or type(clip)=='userdata') then count=count+1 end
            end
            M.sync_trace('single_import_result',{path=a.path,returnedCount=count})
            assert(count>0,'达芬奇未导入该文件：格式不支持、扩展名与实际格式不符，或文件不可访问；请先确认文件能在达芬奇中手动导入')
            local matched=false
            for _,clip in pairs(folder:GetClipList() or {}) do local read,path=pcall(function() return clip:GetClipProperty('File Path') end);if read and type(path)=='string' and path~='' and M.sync_key(path)==key then matched=true end end
            assert(matched,'导入结果未在目标目录中确认，请检查素材库后再重试')
        end)
        local current=project();if previousFolder and current and current:GetUniqueId()==req.projectId and folder~=previousFolder then pcall(function() pool:SetCurrentFolder(previousFolder) end) end
        if not ok then error(result,0) end
        return {message='已添加：'..p:GetName()..' / '..folder:GetName()}
    end
    if action=='sync_saved' then
        local s=sessions[req.projectId]
        if s and s.desired and type(a.path)=='string' then
            local key=M.sync_key(a.path)
            for _,child in ipairs(s.children or {s}) do
                local root=M.sync_key(child.source):gsub('\\+$','')..'\\'
                if key:sub(1,#root)==root then
                    child.failed[key]=nil;child.completed=false
                    if child.scan then child.rescanPending=true else child.next=0 end
                    s.cursor=1;for index,entry in ipairs(s.children or {s}) do if entry==child then s.cursor=index;break end end
                    M.sync_trace('recording_saved',{source=child.source,path=a.path})
                end
            end
        end
        return tick()
    end
    if action=='sync_start' or action=='sync_now' then
        local existing=sessions[req.projectId]
        if existing and existing.desired then
            if action=='sync_now' then for _,child in ipairs(existing.children or {existing}) do child.next=0;child.retry=true;child.completed=false end end;return tick()
        end
        -- Validate every source and the target before acquiring locks or touching the media pool.
        local sources,mappings=validate_sources(a)
        local routes={[a.targetId]=folder_by_id(p,a.targetId).route}
        local savedMappings={}
        for _,source in ipairs(sources) do
            local target=mappings[M.sync_key(source)]
            if target and target~='' then
                routes[target]=routes[target] or folder_by_id(p,target).route
                savedMappings[#savedMappings+1]={source=source,targetId=target}
            end
        end
        if existing then existing.desired=false;pause(existing,'已停止') end
        local s={children={},mappings=savedMappings,targetId=a.targetId,projectId=req.projectId,desired=action=='sync_start',state='running',message='正在启动',interval=math.max(2,math.min(300,tonumber(a.interval) or 5)),cursor=1}
        local ok,err=pcall(function()
            for _,source in ipairs(sources) do
                local target=mappings[M.sync_key(source)];if not target or target=='' then target=a.targetId end
                local binding=req.projectId..'\n'..target..'\n'..M.sync_key(source);local file=M.sync_storage(binding)
                local child={source=source,rootName=source:match('([^\\]+)$') or source:sub(1,1)..'盘',targetId=target,targetRoute=routes[target],projectId=req.projectId,binding=binding,file=file,
                    records=M.sync_load(file,binding),observed={},failed={},retry=true,desired=s.desired,state='running',message='等待检查',interval=s.interval,rows={}}
                s.children[#s.children+1]=child;child.lock=M.sync_lock(file)
            end
            sync_group_step(p,s,true)
        end)
        if not ok then s.desired=false;pause(s,clean(err));error(err) end
        sessions[req.projectId]=s;if not s.desired then s.once=true end
        return {sync=sync_status(s),message='同步已启动，共 '..#sources..' 个源文件夹'}
    end
    if (action=='render' or (action=='deliver' and #a.configs>0)) and type(a.qualityRules)=='table' then
        local qc=quality_rules()
        local report=qc.scan(p,{ids=a.ids,rules=a.qualityRules,audioRoles=a.audioRoles,renderPreflight=true},function() guard(req.projectId) end,
            function(i,total,name) progress(req,i,total,'渲染前质检 '..name) end)
        local gate=qc.render_gate(report,a.acceptedWarnings)
        if gate then return gate end
    end
    local needsFolders=action=='copy' or action=='episode_split' or action=='audio_stems' or action=='render' or action=='export' or action=='deliver'
    local entries=chosen(p,a.ids,needsFolders)
    if action=='episode_split' then
        local plan=M.episode_split_plan(p,entries,a.rows)
        return M.episode_split_apply(p,plan,function() guard(req.projectId) end,function(index,total,message,entry) progress(req,index,total,message,entry) end)
    elseif action=='rename' then
        local plan=M.rename_plan(entries,a.options);M.rename_validate(p,plan)
        for i,item in ipairs(plan) do assert(not a.oldNames or a.oldNames[i]==item.oldName,'原名称已变化，请重新预览');assert(not a.newNames or a.newNames[i]==item.newName,'改名预览已变化') end
        local results,failed={},0
        M.rename_apply(p,plan,function() guard(req.projectId) end,function(i,result,total)
            if not result.ok then failed=failed+1 end
            results[#results+1]={id=result.entry.timelineId,message=result.message}
            progress(req,i,total,result.message,result.entry)
        end,{validated=true})
        return {message='改名处理完成，失败 '..failed..' 条',results=results,failed=failed}
    elseif action=='copy' then
        assert(#entries==1,'请选择一条源时间线');local target=a.targetId=='' and {folder=entries[1].sourceFolderObject,path=entries[1].sourceFolder} or folder_by_id(p,a.targetId)
        local options=a.options;options.target=target
        local plan=M.copy_plan(entries[1],options);M.copy_validate(p,plan)
        local copyCtx={validated=true,target=target,pool=p:GetMediaPool()}
        local oldTimeline=p:GetCurrentTimeline();local oldFolder=p:GetMediaPool():GetCurrentFolder()
        local ok,err=pcall(function() for i,item in ipairs(plan) do M.copy_one(p,item,function() guard(req.projectId) end,copyCtx);progress(req,i,#plan,'已复制：'..item.newName,item) end end)
        local current=project();if current and current:GetUniqueId()==req.projectId then
            if oldTimeline then pcall(function() p:SetCurrentTimeline(oldTimeline) end) end
            if oldFolder then pcall(function() p:GetMediaPool():SetCurrentFolder(oldFolder) end) end
        end
        assert(ok,err);return {message='已复制 '..#plan..' 条时间线，原时间线保留'}
    elseif action=='track_state' then
        return M.read_timeline_batch(p,function()
        local results={};for _,entry in ipairs(entries) do guard(req.projectId);local status=M.track_state(entry.timeline,a.kind,M.track_indices(a.indices),p,function() guard(req.projectId) end);results[#results+1]={id=entry.timelineId,message=status} end
        return {message='轨道状态已刷新',results=results}
        end,function() guard(req.projectId) end)
    elseif action=='track_set' or action=='track_set_mixed' or action=='track_add' then
        local indices,targets
        if action=='track_set_mixed' then indices,targets=M.track_switch_plan(a.enableIndices,a.disableIndices) end
        return M.read_timeline_batch(p,function()
        if action=='track_set' or action=='track_set_mixed' then
            local results={}
            local _,totals=M.track_apply(p,entries,a.kind,indices or M.track_indices(a.indices),targets or a.enabled,function(entry,result,index,total)
                results[#results+1]={id=entry.timelineId,message=result.message};progress(req,index,total,result.message,entry)
            end,function() guard(req.projectId) end)
            return {message='轨道处理完成：已修改 '..totals.changed..'，已到位 '..totals.unchanged..'，不存在 '..totals.missing..'，失败 '..totals.failed,results=results,failed=totals.failed}
        end
        local results={}
        local _,_,warning=M.track_add(p,entries,a.kind,a.count,a.audioType,a.placement,a.anchor,function() guard(req.projectId) end,function(entry,result,i,total)
            results[#results+1]={id=entry.timelineId,message=result.message};progress(req,i,total,result.message,entry)
        end)
        if warning and #results>0 then results[#results].message=results[#results].message..'；'..warning end
        return {message='轨道处理完成',results=results}
        end,function() guard(req.projectId) end)
    elseif action=='audio_stems' then
        local stems=assert(loadstring(XIAOLU_READ(dir..'\\audio_stems.lua'),'@audio_stems.lua'))()(M)
        return stems.queue(p,entries,a.target,function(entry,result,index,total)
            progress(req,index,total,result.message,entry)
        end,function() guard(req.projectId) end,function()
            return type(a.cancelFile)=='string' and a.cancelFile~='' and M.exists(a.cancelFile)
        end,resolve,a.tempDir,a.preset,a.reportRoot,a.retryFile,function(message,waiting,index)
            emit({type='progress',id=req.id,data={index=index,total=#entries*3,message=message,waitingForPageRetry=waiting}})
        end,a.autoStart==true)
    elseif action=='render' then
        return render_batch(req,p,entries,a,nil,a.acceptedOverwrites or {})
    elseif action=='deliver' then
        return deliver(req,p,entries,a)
    elseif action=='export' then
        assert(not export_active(),'上一批素材导出尚未结束，请等待复制进程完成')
        local options=a.options;M.validate(options)
        assert(type(a.reportRoot)=='string' and a.reportRoot~='','缺少工具箱本地报告目录')
        local job=M.job(a.reportRoot)
        local started,err=export_batch(req,entries,options,job)
        if not started then M.delete_temp_dir(job) end
        assert(not err,err);return {message='导出已启动，报告：'..job,job=job}
    end
    error('未知操作')
end
print('XIAOLU_READY')
for line in io.lines() do
    local parsed,req=pcall(decode,line)
    if parsed and type(req)=='table' then
        local reqAction=req.action
        auditRequest=req
        local quiet=reqAction=='subtitle_head' or reqAction=='subtitle_snapshot' or reqAction=='tick' or reqAction=='sort_ids'
        if not quiet then audit_emit("request_begin",{args=req.args or {}}) end
        local ok,data=pcall(execute,req)
        if not quiet or not ok or (type(data)=='table' and data.xingJiangRenderJobs and #data.xingJiangRenderJobs>0) then
            local result=(ok and reqAction~="tick" and reqAction~="snapshot") and data or nil
            if result and reqAction=="timeline_qc" then result={message=data.message,checked=data.checked,unknown=data.unknown} end
            if result and reqAction=="media_bin_view" then result={message=data.message,folderId=data.folderId} end
            if result and reqAction=="episode_duration" then result={timelineId=data.timelineId,sources=#data.sources,clips=data.clipCount} end
            if result and reqAction=="sort_scan" then result={bin=data.bin,count=#data.rows} end
            audit_emit("request_end",{ok=ok,error=ok and "" or clean(data),result=result})
        end
        auditRequest=nil
        pcall(emit,{type='response',id=tostring(req.id or ''),ok=ok,data=ok and data or {},error=ok and '' or clean(data)})
        if reqAction=='exit' then break end
    else pcall(emit,{type='protocol_error',message='请求数据无效'}) end
end
for _,s in pairs(sessions) do s.desired=false;pcall(pause,s,'程序已退出') end
