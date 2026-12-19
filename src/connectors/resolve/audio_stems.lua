-- One-off grouped WAV jobs. Each job owns a separate timeline: Resolve jobs
-- must never depend on a mute/enable state that a later job changes again.
return function(M)
    local S={}
    local groups={{name='对白',first=1,last=5},{name='音效',first=6,last=10},{name='音乐',first=11,last=17}}
    local function id(t) return assert(t and t:GetUniqueId(),'无法读取时间线身份') end
    local function contains(folder,mediaId)
        if not folder then return false end
        local clips=folder:GetClipList();assert(type(clips)=='table','无法读取副本所在文件夹')
        for key,clip in pairs(clips) do
            if type(key)=='number' and (type(clip)=='table' or type(clip)=='userdata') and clip:GetUniqueId()==mediaId then return true end
        end
        return false
    end
    local function activate(p,t,guard)
        guard()
        local wanted=id(t)
        local current=p:GetCurrentTimeline()
        if current and current:GetUniqueId()==wanted then return end
        assert(p:SetCurrentTimeline(t)==true,'无法切换时间线')
        assert(id(p:GetCurrentTimeline())==wanted,'当前时间线未正确切换')
    end
    local function clean(reason) return tostring(reason):gsub('^.-:%d+: ','') end
    local function path_key(path) return tostring(path):gsub('/','\\'):gsub('\\+$',''):lower() end
    local function verify_job(job,jobId,directory,fileName,alternate)
        assert(type(job.OutputFilename)=='string' and (job.OutputFilename==fileName or job.OutputFilename==alternate),'队列实际文件名不符：'..tostring(job.OutputFilename)..'，任务 ID '..jobId)
        assert(path_key(job.TargetDir)==path_key(directory),'队列实际输出目录不符，任务 ID '..jobId)
        assert(job.IsExportVideo==false and job.IsExportAudio==true and tonumber(job.AudioBitDepth)==24 and tonumber(job.AudioSampleRate)==48000,'队列实际音频参数不符，任务 ID '..jobId)
    end
    function S.verify_wave_preset(xml)
        local function scalar(name)
            local value,count=nil,0
            for text in tostring(xml):gmatch('<'..name..'>%s*(.-)%s*</'..name..'>') do value=text;count=count+1 end
            return count==1 and value or nil
        end
        return scalar('RecordFormatType')=='wav' and scalar('RecordFormatSubType')=='lpcm' and scalar('RecordAudioEnabled')=='true'
            and scalar('RecordAudioBitDepth')=='24' and scalar('RecordAudioNumChannels')=='2'
    end
    function S.queue(p,entries,target,onResult,guard,cancelled,resolve,tempRoot,presetName,reportRoot,retryFile,onStatus,autoStart)
        guard=guard or function() end;cancelled=cancelled or function() return false end
        presetName=presetName or '音频';local tempFile,tempDir,check;local stopped=false;local completedJobs=0
        local function page(name,restoring)
            local function pageCheck() if restoring then guard() else check() end end
            while true do
                pageCheck();if resolve:GetCurrentPage()==name then return end
                local accepted=resolve:OpenPage(name);local started=M.sync_milliseconds()
                while resolve:GetCurrentPage()~=name and M.sync_milliseconds()-started<10000 do pageCheck();M.wait_milliseconds(100) end
                pageCheck();if resolve:GetCurrentPage()==name then return end
                local message='切换到'..(name=='edit' and '剪辑页' or name=='deliver' and '交付页' or '原页面')..'尚未完成；接口返回 '..tostring(accepted)
                assert(not restoring and retryFile and onStatus,message)
                onStatus(message..'。请处理达芬奇弹窗或等待自动保存结束，然后点击“重试切页”；已添加任务保留。',true,completedJobs)
                while not M.exists(retryFile) do pageCheck();M.wait_milliseconds(100) end
                pageCheck();M.delete_temp_file(retryFile)
                onStatus('已收到重试请求，继续当前切页步骤；不会重复添加已完成任务。',false,completedJobs)
            end
        end
        local function cleanup()
            local errors={}
            if tempFile then local removed,reason=pcall(function() if M.exists(tempFile) then M.delete_temp_file(tempFile) end end);if not removed then errors[#errors+1]=clean(reason) end end
            if tempDir and M.delete_temp_dir then pcall(M.delete_temp_dir,tempDir) end
            return errors
        end
        local ready,setup=pcall(function()
            guard();assert(not p:IsRenderingInProgress(),'达芬奇正在渲染，请完成后再添加分轨任务')
            assert(#entries>0,'请至少勾选一条时间线')
            assert(type(presetName)=='string' and presetName~='' and M.basename(presetName)==presetName,'音频预设名称无效')
            local exists,isdir=M.exists(target);assert(exists and isdir,'请选择已存在的输出目录')
            assert(resolve,'无法读取达芬奇页面，请重新连接达芬奇')
            local originalPage=resolve:GetCurrentPage();assert(type(originalPage)=='string' and originalPage~='','无法确认原页面，已停止')
            local found=false;for _,name in ipairs(M.render_presets(p)) do if name==presetName then found=true end end
            assert(found,'未找到音频预设“'..presetName..'”，请在达芬奇保存对应预设后重试')
            local pool=assert(p:GetMediaPool(),'无法读取媒体池')
            local cache=M.job(tempRoot or assert(os.getenv('TEMP')),'XiaoluWavSettings_');tempDir=cache;tempFile=cache..'\\'..presetName..'.xml'
            assert(resolve:ExportRenderPreset(presetName,cache)==true,'无法导出音频预设以核对格式')
            assert(S.verify_wave_preset(M.read_text(tempFile)),'预设“'..presetName..'”须为 Wave / Linear PCM、24 bit、2声道，且启用音频；请核对后重试')
            return {projectId=p:GetUniqueId(),pool=pool,original=p:GetCurrentTimeline(),page=originalPage,oldFolder=assert(pool:GetCurrentFolder(),'无法读取原媒体池位置')}
        end)
        if not ready then local errors=cleanup();return {failed=1,added=0,copies=0,output='',preflight=true,results={},message=clean(setup)..'\n本次未创建副本、未添加渲染任务；调整后可直接重试。'..(#errors>0 and ('\n'..table.concat(errors,'；')) or '')} end
        local pool,original,oldFolder=setup.pool,setup.original,setup.oldFolder
        local results,warnings,plans={},{},{};local batch,binName;local directories={};local copies,unfiled=0,0
        local function check_stop()
            if cancelled() then stopped=true;error('已停止添加，已加入队列的任务保留') end
        end
        check=function()
            guard();assert(not p:IsRenderingInProgress(),'达芬奇已开始渲染，停止添加任务')
            check_stop()
        end
        local ok,err=pcall(function()
            check();page('edit')
            -- Validate the whole selection before creating anything. Read track
            -- state while its owning timeline is active (Resolve API requirement).
            local names,ids,queued={},{},{}
            for _,job in pairs(p:GetRenderJobList() or {}) do if type(job)=='table' and type(job.TargetDir)=='string' and type(job.OutputFilename)=='string' then queued[path_key(job.TargetDir..'\\'..job.OutputFilename)]=true end end
            for _,entry in ipairs(entries) do
                check();assert(not ids[id(entry.timeline)],'时间线重复');ids[id(entry.timeline)]=true
                assert(entry.sourceFolderObject,'无法确认源时间线所在文件夹，请刷新列表：'..entry.name)
                local name=M.basename(entry.name);assert(not names[name:lower()],'时间线文件名重复：'..name);names[name:lower()]=true
                for _,group in ipairs(groups) do
                    local destination=target..'\\'..group.name..'\\'..name..'.wav'
                    assert(not M.exists(destination),'输出文件已存在，未覆盖：'..destination)
                    assert(not queued[path_key(destination)],'队列已有同路径任务，请先核对：'..destination)
                end
                activate(p,entry.timeline,guard)
                assert(entry.timeline:GetName()==entry.name,'时间线名称已变更，请刷新后重试')
                local count=tonumber(entry.timeline:GetTrackCount('audio'))
                assert(count and count>=17,'时间线“'..entry.name..'”不足17条音频轨，请先核对轨道分组')
                local start=tonumber(entry.timeline:GetStartFrame());local finish=tonumber(entry.timeline:GetEndFrame())
                assert(start and finish and finish>start,'时间线为空或范围读取失败：'..entry.name)
                local enabled={}
                for i=1,count do
                    local value=entry.timeline:GetIsTrackEnabled('audio',i)
                    assert(type(value)=='boolean','无法读取音轨状态：'..entry.name..' A'..i);enabled[i]=value
                end
                plans[#plans+1]={entry=entry,name=name,count=count,enabled=enabled,start=start,finish=finish}
            end
            check();batch=M.job(reportRoot or tempRoot or target,'分轨WAV_');binName=batch:match('[^\\/]+$')
            for _,group in ipairs(groups) do
                check();local path=target..'\\'..group.name;local exists,isdir=M.exists(path)
                if exists then assert(isdir,'分类路径不是文件夹：'..path);directories[group.name]=path else directories[group.name]=M.mkdir_new(path) end
            end
            assert(M.write_new(batch..'\\任务说明.json',M.json({groups=groups,preset=presetName,fileName='时间线名.wav',sampleRate=48000,bitDepth=24,mediaFolder=binName,
                message='每项使用独立副本。原禁用轨道保持禁用，音频输出总线及声道布局沿用预设。渲染后先整理文件名，再移除对应队列任务，最后按批次记录清理副本。'})),'批次说明文件已存在')
            check();local folder=assert(pool:AddSubFolder(pool:GetRootFolder(),binName),'无法创建分轨副本文件夹');local mediaGroups={}
            for _,group in ipairs(groups) do mediaGroups[group.name]=assert(pool:AddSubFolder(folder,group.name),'无法创建副本分类文件夹') end
            for _,plan in ipairs(plans) do for _,group in ipairs(groups) do
                local started=M.sync_milliseconds()
                local function stage(label)
                    if onStatus then onStatus(plan.name..' · '..group.name..' · '..label,false,completedJobs) end
                end
                stage('准备分轨副本')
                check();page('edit');local entry=plan.entry
                local result={id=entry.timelineId,name=entry.name,group=group.name,preset=presetName,status='failed',path=directories[group.name]..'\\'..plan.name..'.wav'}
                results[#results+1]=result
                activate(p,entry.timeline,guard)
                assert(entry.timeline:GetName()==entry.name and entry.timeline:GetTrackCount('audio')==plan.count and
                    entry.timeline:GetStartFrame()==plan.start and entry.timeline:GetEndFrame()==plan.finish,'时间线已变化，请重新核对：'..entry.name)
                for i=1,plan.count do assert(entry.timeline:GetIsTrackEnabled('audio',i)==plan.enabled[i],'音轨状态已变化：'..entry.name..' A'..i) end
                local copyFolder=mediaGroups[group.name]
                check();assert(pool:SetCurrentFolder(copyFolder)==true,'无法选择分轨副本文件夹')
                local copy=assert(entry.timeline:DuplicateTimeline(binName..'_'..plan.name..'_'..group.name),'无法创建分轨副本')
                result.copyId=id(copy);assert(result.copyId~=id(entry.timeline),'副本身份异常，已停止');copies=copies+1
                result.copyName=copy:GetName()
                -- Record before further writes so a failed operation leaves a
                -- concrete recovery record, rather than suggesting a safe retry.
                assert(M.write_new(batch..'\\副本_'..#results..'.json',M.json(result)),'副本记录已存在')
                check()
                local media=assert(copy:GetMediaPoolItem(),'无法读取副本素材');local mediaId=id(media)
                assert(mediaId~=id(entry.timeline:GetMediaPoolItem()),'副本媒体身份与源时间线相同，已停止')
                local archived=contains(copyFolder,mediaId)
                if not archived then
                    -- MoveClips can refuse an active timeline or return False
                    -- for an item already in the folder. Read actual membership;
                    -- optional organization must not invalidate an audio job.
                    activate(p,entry.timeline,guard)
                    check();pcall(function() pool:MoveClips({media},copyFolder) end)
                    archived=contains(copyFolder,mediaId)
                end
                assert(archived or contains(entry.sourceFolderObject,mediaId),'无法确认副本实际位置，已停止添加')
                result.archived=archived;result.copyFolder=archived and (binName..' / '..group.name) or (entry.sourceFolder or entry.sourceFolderObject:GetName())
                if not archived then unfiled=unfiled+1 end
                check();activate(p,copy,guard)
                local copyReady=M.sync_milliseconds()
                stage('设置并核对音轨')
                -- Resolve requires timeline names to be project-unique. Keep
                -- this copy name and rename only the completed WAV on disk.
                assert(copy:GetTrackCount('audio')==plan.count and copy:GetStartFrame()==plan.start and copy:GetEndFrame()==plan.finish,'副本范围或轨道与原时间线不一致')
                -- Use exactly the track manager's batch implementation, on the
                -- Edit page, with a fresh active timeline proxy after duplicate.
                check();assert(resolve:GetCurrentPage()=='edit','音轨开关只在剪辑页执行')
                copy=p:GetCurrentTimeline();assert(id(copy)==result.copyId,'当前副本已切换')
                local indices,targets={},{}
                for i=1,plan.count do indices[#indices+1]=i;targets[i]=i>=group.first and i<=group.last and plan.enabled[i] end
                local applied,totals,trackWarning=M.track_apply(p,{{timeline=copy,timelineId='unique:'..result.copyId}},'audio',indices,targets,nil,check)
                result.audioChecks=applied[1].states;result.trackPage='edit';result.trackImplementation='track_apply'
                assert(not trackWarning,trackWarning)
                for _,state in ipairs(result.audioChecks) do
                    assert(state.status=='verified' or state.status=='unchanged','剪辑页副本音轨 A'..state.track..' 状态未确认：目标'..(state.wanted and '开启' or '关闭')..'，回读'..(state.after==true and '开启' or state.after==false and '关闭' or '不可读')..'；详细记录见结果.json')
                end
                assert(totals.failed==0 and totals.missing==0,'副本轨道处理未全部通过')
                local tracksReady=M.sync_milliseconds()
                stage('载入预设并复核音轨')
                check();page('deliver');assert(id(p:GetCurrentTimeline())==result.copyId,'切换交付页后当前副本已变化')
                assert(p:LoadRenderPreset(presetName)==true,'无法载入音频预设“'..presetName..'”')
                -- Verify on the same page used by the working track manager;
                -- do not assume Deliver-page track getters share that context.
                page('edit');copy=p:GetCurrentTimeline();assert(id(copy)==result.copyId,'载入预设后当前副本已变化')
                result.presetTrackChecks={}
                for i=1,plan.count do
                    check_stop();local actual=copy:GetIsTrackEnabled('audio',i)
                    result.presetTrackChecks[#result.presetTrackChecks+1]={track=i,wanted=targets[i],after=actual}
                    assert(actual==targets[i],'载入预设后剪辑页音轨 A'..i..' 状态发生变化，已停止添加')
                end
                check();assert(resolve:GetCurrentPage()=='edit' and id(p:GetCurrentTimeline())==result.copyId,'复核音轨期间页面或当前副本已变化')
                local presetReady=M.sync_milliseconds()
                stage('加入并核对渲染队列')
                page('deliver');assert(id(p:GetCurrentTimeline())==result.copyId,'复核后当前副本已变化')
                assert(p:SetCurrentRenderMode(1)==true,'无法设置整集渲染')
                local current=p:GetCurrentRenderFormatAndCodec() or {}
                local actual=tostring(current.format or ''):lower()
                assert(actual=='wav' or actual=='unknown','切换页面后不是 WAV 输出，已停止添加')
                assert(p:SetRenderSettings({ExportVideo=false,ExportAudio=true,AudioBitDepth=24,AudioSampleRate=48000,
                    SelectAllFrames=false,MarkIn=plan.start,MarkOut=plan.finish-1,TargetDir=directories[group.name],CustomName=plan.name})==true,'无法设置 WAV 导出参数')
                check();assert(resolve:GetCurrentPage()=='deliver' and id(p:GetCurrentTimeline())==result.copyId,'当前页面或副本已切换，停止添加任务')
                assert(copy:GetStartFrame()==plan.start and copy:GetEndFrame()==plan.finish,'等待期间副本范围发生变化，已停止')
                result.jobId=p:AddRenderJob()
                assert(type(result.jobId)=='string' and result.jobId~='','添加分轨渲染任务失败，请核对达芬奇音频输出设置')
                result.status='unverified'
                local found=false
                for _,job in pairs(p:GetRenderJobList() or {}) do
                    if type(job)=='table' and (job.JobId==result.jobId or job.JobID==result.jobId or job.jobId==result.jobId) then
                        result.actualFileName=job.OutputFilename;result.actualTargetDir=job.TargetDir
                        verify_job(job,result.jobId,directories[group.name],plan.name..'.wav',result.copyName..'.wav')
                        found=true;break
                    end
                end
                assert(found,'任务已添加但未在队列确认，请核对后再继续')
                result.renderedPath=directories[group.name]..'\\'..result.actualFileName;result.renameAfterRender=result.renderedPath~=result.path
                result.status='ok';result.message='已加入队列：'..group.name..'\\'..plan.name..'.wav'..(result.renameAfterRender and '（渲染后整理文件名）' or '')
                result.timingMs={prepareCopy=copyReady-started,applyTracks=tracksReady-copyReady,
                    verifyPreset=presetReady-tracksReady,addToQueue=M.sync_milliseconds()-presetReady}
                completedJobs=completedJobs+1
                assert(M.write_new(batch..'\\任务_'..#results..'.json',M.json(result)),'任务记录已存在')
                if onResult then onResult(entry,result,#results,#plans*3) end
            end end
        end)
        -- Restoration ignores cancellation but always checks the current project.
        -- Never delete duplicates here: queued jobs continue to reference them.
        local restored,restoreError=pcall(function()
            if original then activate(p,original,guard) end
            guard();assert(pool:SetCurrentFolder(oldFolder)==true,'原媒体池位置未恢复')
            page(setup.page,true)
        end)
        if not restored then warnings[#warnings+1]='原工作位置未恢复：'..tostring(restoreError) end
        for _,reason in ipairs(cleanup()) do warnings[#warnings+1]=reason end
        if not ok then
            warnings[#warnings+1]=clean(err)
            local last=results[#results];if last and last.status~='ok' then last.message=clean(err) end
        end
        local added=0;for _,result in ipairs(results) do if result.jobId then added=added+1 end end
        local complete=ok and restored and #warnings==0 and #results==#entries*3
        local message=(complete and '分轨任务已添加' or stopped and '已停止添加' or '分轨任务未全部添加')..'：'..added..' / '..(#entries*3)..' 个。'
        if not complete then message=message..' 本批未启动自动渲染。'
        elseif autoStart~=true then message=message..' 可在达芬奇交付页手动开始渲染。' end
        if batch then message=message..'\n输出：'..target..'\n批次记录：'..batch..'\n副本文件夹：'..binName..'（渲染完成并移除对应队列任务后可清理）' end
        if unfiled>0 then message=message..'\n'..unfiled..' 个副本保留在原时间线文件夹，请按结果.json中的副本ID核对，勿按同名删除。' end
        if #warnings>0 then message=message..'\n'..table.concat(warnings,'；') end
        if added>0 then message=message..'\n渲染完成后点击“整理文件名”；整理完成前请保留队列任务。' end
        local response={schema=2,projectId=setup.projectId,message=message,preset=presetName,results=results,added=added,copies=copies,unfiledCopies=unfiled,failed=complete and 0 or 1,stopped=stopped,output=batch and target or '',report=batch or '',folder=binName or '',autoStart=autoStart==true}
        if batch then
            local file=batch..'\\结果.json'
            local saved,written,reason=pcall(M.write_new,file,M.json(response))
            if not saved or not written then
                response.failed=1;response.message=response.message..'\n结果清单保存失败，本批未启动自动渲染。'..tostring(reason or written)
            elseif complete and autoStart==true then
                -- The queue manifest must survive even if Resolve or the bridge
                -- exits during startup. Never replay an uncertain start request.
                local accepted,startError=pcall(function()
                    check()
                    M.start_render_batch(p,results,#entries*3,check,function(result,job)
                        verify_job(job,result.jobId,result.actualTargetDir,result.actualFileName)
                        if result.renameAfterRender then assert(not M.exists(result.path),'同名交付文件已存在：'..result.path) end
                    end)
                end)
                response.renderStarted=accepted
                if accepted then response.message='已启动本批 '..added..' 个分轨任务的渲染。\n'..message
                else
                    response.failed=1;response.stopped=stopped
                    response.message='本批渲染未确认启动，请查看达芬奇队列。'..clean(startError)..'\n'..message
                end
                local updated,err=pcall(M.write_atomic,file,M.json(response))
                if not updated then response.failed=1;response.message=response.message..'\n批次清单已保存，启动结果写入失败：'..clean(err) end
            end
        end
        return response
    end
    return S
end
