return function(M,decode,guard,getResolve,tplHelper)
    local api,sessions={},{};local exportSerial=0
    local function id(value) return assert(value and value:GetUniqueId(),'无法确认片段身份') end
    local function items(t,kind,index) return M.resolve_items(t:GetItemListInTrack(kind,index)) end
    local frame,tc=M.timecode_frame,M.frame_timecode
    local function snapshot(t)
        local map={}
        for _,kind in ipairs({'video','audio','subtitle'}) do for track=1,t:GetTrackCount(kind) do for _,c in ipairs(items(t,kind,track)) do
            local media=c:GetMediaPoolItem()
            map[id(c)]={clip=c,kind=kind,track=track,start=c:GetStart(),finish=c:GetEnd(),media=media and id(media) or '',name=c:GetName(),sourceStart=kind=='video' and c:GetSourceStartFrame() or 0,sourceEnd=kind=='video' and c:GetSourceEndFrame() or 0}
        end end end
        return map
    end
    local function unchanged(saved,live)
        for key,old in pairs(saved) do local now=live[key];assert(now,'原有片段被移除，操作已停止')
            for _,field in ipairs({'kind','track','start','finish','media','name','sourceStart','sourceEnd'}) do assert(now[field]==old[field],'原有片段发生变化，操作已停止') end
        end
    end
    local function rational(value,fps) assert(type(value)=='table' and tonumber(value.rate) and value.rate>0,'无法读取定格核对文件的帧率');return value.value*fps/value.rate end
    local function otio_clip(document,track,start,duration,fps,originFrame)
        local displayOrigin=rational(document.global_start_time,fps);local index=0
        local origin=originFrame or displayOrigin
        for _,lane in ipairs(document.tracks.children or {}) do if lane.kind=='Video' then index=index+1;if index==track then
            local cursor=origin
            for _,child in ipairs(lane.children or {}) do
                local schema=child.OTIO_SCHEMA or ''
                -- Transitions overlap adjacent clips; they do not advance the
                -- track cursor. An unrelated transition must not block a clip.
                if not schema:match('^Transition%.') then
                assert(schema:match('^Clip%.') or schema:match('^Gap%.'),'该视频轨含嵌套结构，暂不支持自动定格')
                local range=assert(child.source_range,'无法读取片段范围');local length=rational(range.duration,fps)
                if math.abs(cursor-start)<0.01 and math.abs(length-duration)<0.01 and schema:match('^Clip%.') then return child end
                cursor=cursor+length
                end
            end
        end end end
        error('导出核对文件与当前片段位置不一致，请重新预览')
    end
    local function is_retimed_time_effect(effect)
        if effect.time_scalar~=nil then return math.abs(effect.time_scalar-1)>1e-6 end
        local meta=type(effect.metadata)=='table' and effect.metadata.Resolve_OTIO or nil
        if type(meta)~='table' then return true end
        local ratio=meta['Speed Ratio']
        if type(ratio)=='number' and math.abs(ratio-1)>1e-6 then return true end
        local kfs=meta['Key Frames']
        if type(kfs)=='table' and #kfs>=2 then
            for i=2,#kfs do
                local a,b=kfs[i-1],kfs[i]
                if type(a)=='table' and type(b)=='table' and type(a[1])=='number' and type(a[2])=='number' and type(b[1])=='number' and type(b[2])=='number' then
                    if math.abs((b[1]-a[1])-(b[2]-a[2]))>1e-6 then return true end
                end
            end
            return false
        end
        return type(ratio)~='number'
    end
    local function freeze_state(clip)
        local frozen=false
        for _,effect in ipairs(clip.effects or {}) do
            local schema=effect.OTIO_SCHEMA or ''
            if schema:match('^FreezeFrame%.') and effect.time_scalar==0 then frozen=true
            elseif schema:match('^LinearTimeWarp%.') then assert(effect.time_scalar==1,'变速片段暂不支持自动取帧，请先手动处理')
            elseif schema:match('^TimeEffect%.') then assert(not is_retimed_time_effect(effect),'变速片段暂不支持自动取帧，请先手动处理') end
        end
        return frozen
    end
    local function export(t,path)
        exportSerial=exportSerial+1;path=path:gsub('%.otio$','-'..exportSerial..'.otio')
        local resolve=getResolve();assert(t:Export(path,resolve.EXPORT_OTIO),'无法导出定格核对文件，尚未确认完成')
        local okRead,text=pcall(M.read_text,path)
        if M.delete_temp_file then pcall(M.delete_temp_file,path) end
        assert(okRead,text)
        return decode(text)
    end
    local function restore_mode_b_tracks(t,s)
        if not t then return end
        if s.savedVideoEnables then
            for tr,enabled in pairs(s.savedVideoEnables) do pcall(function() t:SetTrackEnable('video',tr,enabled) end) end
            s.savedVideoEnables=nil
        end
        if s.savedVideoLocks then
            for tr,locked in pairs(s.savedVideoLocks) do pcall(function() t:SetTrackLock('video',tr,locked) end) end
            s.savedVideoLocks=nil
        end
    end
    local function current(req)
        local p=guard(req.projectId);local s=assert(sessions[req.projectId],'定格预览已失效，请重新读取')
        assert(s.token==req.args.token,'定格预览已变化，请重新读取')
        local t=p:GetCurrentTimeline();local expectedId=s.expectedTimelineId or s.timelineId
        assert(t and id(t)==expectedId,'当前时间线已切换，操作已停止')
        assert(not p:IsRenderingInProgress(),'正在渲染，操作已停止');assert(getResolve():GetCurrentPage()=='edit','请保持达芬奇剪辑页面，操作已停止')
        local expectedFps=expectedId==s.timelineId and s.fps or s.templatePlan.sourceTemplate.fps
        assert(M.fps(t:GetSetting('timelineFrameRate'))==expectedFps,'时间线帧率已变化')
        if expectedId==s.timelineId then
            local live=M.timeline_clock(t,s.fps)
            assert(live.origin==s.clock.origin and live.offset==s.clock.offset,'时间线起始帧或起始时间码已变化')
        end
        return p,t,s
    end
    local function allowed_new_clip(s,key)
        if s.copy and key==id(s.copy.clip) then return true end
        if s.templateVideoIds and s.templateVideoIds[key] then return true end
        if s.templateAudioIds and s.templateAudioIds[key] then return true end
        if s.templateAudioId and key==s.templateAudioId then return true end
        return false
    end
    function api.preview(req)
        local p=guard(req.projectId);assert(not p:IsRenderingInProgress(),'请等待渲染结束');assert(getResolve():GetCurrentPage()=='edit','请在达芬奇剪辑页面定位播放头')
        local t=assert(p:GetCurrentTimeline(),'没有当前时间线');local fps=M.fps(t:GetSetting('timelineFrameRate'))
        assert(fps==math.floor(fps),'此版定格暂仅支持整数帧率时间线（如24、25、30、50、60）')
        local seconds=tonumber(req.args.seconds or 2);assert(seconds and seconds==seconds and seconds>=0.1 and seconds<=3600,'定格时长须为0.1至3600秒');local duration=math.max(1,math.floor(seconds*fps+0.5))
        local clock=M.timeline_clock(t,fps)
        local position=clock.position(t:GetCurrentTimecode());local all=snapshot(t);local candidates={};local candidateEntries={}
        for _,entry in pairs(all) do
            if entry.kind=='video' and position>=entry.start and position<entry.finish then
                candidates[#candidates+1]='V'..entry.track..' / '..entry.name
                candidateEntries[#candidateEntries+1]=entry
            end
        end
        assert(#candidates>0,'播放头下没有视频片段，请在选中的片段内定位播放头');table.sort(candidates)
        local path=req.args.path;assert(type(path)=='string' and path:lower():match('%.otio$'),'请选择有效的定格核对文件路径')

        local tplCfg=req.args.template
        local tplPlan=nil
        local mode='plain'
        local insertStart=t:GetEndFrame()
        local targetVideoTrack=nil
        if type(tplCfg)=='table' and tplCfg.enabled==true then
            assert(tplHelper,'片尾模板模块未加载，无法启用模板')
            tplPlan=tplHelper.plan_preview(p,t,fps,all,tplCfg,seconds)
            mode=tplPlan.mode
            insertStart=tplPlan.freezeStart
            duration=tplPlan.durationFrames
            targetVideoTrack=tplPlan.freezeVideoTrack
        end

        local document=export(t,path)
        -- Re-read after export, since the user can still edit during preview.
        guard(req.projectId);assert(id(p:GetCurrentTimeline())==id(t) and clock.position(t:GetCurrentTimecode())==position,'播放头已移动，请重新读取')
        unchanged(all,snapshot(t))
        if #candidateEntries==1 then
            local only=candidateEntries[1]
            freeze_state(otio_clip(document,only.track,only.start,only.finish-only.start,fps,clock.origin))
        end
        local s={
            token=req.id,timelineId=id(t),expectedTimelineId=id(t),fps=fps,position=position,clock=clock,
            baseline=all,finish=t:GetEndFrame(),insertStart=insertStart,path=path,
            phase='preview',document=document,duration=duration,
            mode=mode,targetVideoTrack=targetVideoTrack,templatePlan=tplPlan,
            tempTimelines={},freezeConfirmed=false
        }
        sessions[req.projectId]=s
        local result={
            token=s.token,timeline=t:GetName(),candidates=candidates,timecode=t:GetCurrentTimecode(),
            endTimecode=clock.at(s.finish),fps=fps,duration=duration/fps,durationFrames=duration,durationTimecode=tc(duration,fps),
            mode=mode,insertStartTimecode=clock.at(insertStart),
            message='预览完成：以你手动选中的单个视频片段为准，不自动改选上层视频。'
        }
        if tplPlan then
            result.modeLabel=tplPlan.modeLabel
            result.templateName=tplPlan.templateName
            result.templateFps=tplPlan.sourceTemplate.fps
            result.templateSourceFrames=tplPlan.sourceTemplate.videoDurationFrames
            result.templateDurationFrames=tplPlan.template.videoDurationFrames
            result.templateDurationSeconds=tplPlan.template.videoDurationSeconds
            result.templateAudioLeadFrames=tplPlan.template.audioLeadFrames
            result.audioOffsetFrames=tplPlan.audioOffsetFrames
            result.anchorLabel=tplPlan.sourceTemplate.anchorLabel
            result.targetVideoTrack=tplPlan.freezeVideoTrack
            result.expectedNewClips=tplPlan.expectedNewClips
            result.expectedEndTimecode=tplPlan.expectedEndTimecode
            if tplPlan.audioPlan then
                result.targetAudioTrack=tplPlan.audioPlan.trackIndex
                result.targetAudioTrackLabel=tplPlan.audioPlan.label
                result.willCreateAudioTrack=tplPlan.audioPlan.willCreate
            else
                result.targetAudioTrack=0
                result.targetAudioTrackLabel='当前模板不含音效轨'
                result.willCreateAudioTrack=false
            end
        end
        return result
    end
    function api.step(req)
        local step=req.args.step
        if step=='abort_cleanup' then
            local p=guard(req.projectId)
            local s=sessions[req.projectId]
            if s then
                assert(not req.args.token or req.args.token==s.token,'定格预览已变化，不能清理另一轮操作')
                local orig=tplHelper and tplHelper.find_timeline(p,s.timelineId) or nil
                if orig then pcall(function() p:SetCurrentTimeline(orig) end) end
                if s.combinedLocks and #s.combinedLocks>0 then
                    assert(orig and id(p:GetCurrentTimeline())==s.timelineId,'请返回原时间线核对轨道锁定状态')
                end
                restore_mode_b_tracks(orig,s)
                if orig and s.combinedLocks then tplHelper.restore_combined_tracks(orig,s) end
                if tplHelper and (#s.tempTimelines>0 or (s.tempFiles and #s.tempFiles>0)) then
                    tplHelper.cleanup_temp(p,s.tempTimelines,s.timelineId,s.tempFiles)
                    s.tempTimelines={};s.tempFiles={}
                end
                sessions[req.projectId]=nil
            end
            return {cleaned=true}
        end
        local p,t,s=current(req)
        if step=='resume_check' then
            -- A backup may temporarily own the foreground. Resume is read-only:
            -- retain the exact phase/token and never repeat an editing command.
            if s.phase=='tpl_copy_video' or s.phase=='tpl_copy_audio' then
                local orig=assert(tplHelper.find_timeline(p,s.timelineId),'等待期间原时间线丢失')
                local all=snapshot(orig);unchanged(s.baseline,all)
                assert(s.copy and all[id(s.copy.clip)],'等待期间定格副本被移除')
                return {ready=true,phase=s.phase}
            end
            local all=snapshot(t);unchanged(s.baseline,all);local added=0
            for key,value in pairs(all) do if not s.baseline[key] then
                added=added+1
                if not allowed_new_clip(s,key) and s.copy then
                    assert(s.phase=='tpl_paste_video' or s.phase=='tpl_paste_audio','等待期间出现额外片段，操作已停止')
                end
            end end
            if s.phase=='preview' or s.phase=='copy' then
                assert(added==0 and t:GetEndFrame()==s.finish and s.clock.position(t:GetCurrentTimecode())==s.position,'等待期间播放头或片尾已变化')
            elseif s.phase=='paste' then
                if added==0 then assert(t:GetEndFrame()==s.finish and s.clock.position(t:GetCurrentTimecode())==s.insertStart,'等待期间粘贴位置已变化') end
            elseif s.phase=='freeze' or s.phase=='duration' then
                assert(s.copy,'当前阶段不能恢复')
                local c=assert(all[id(s.copy.clip)],'等待期间副本被移除')
                assert(c.start==s.copy.start and c.kind==s.copy.kind and c.track==s.copy.track and c.media==s.copy.media and c.name==s.copy.name,'等待期间副本身份或位置已变化')
                local length=c.finish-c.start
                assert(length==s.copy.finish-s.copy.start or (s.phase=='duration' and length==s.duration),'等待期间副本长度发生非预期变化')
                if s.phase=='freeze' or length~=s.duration then assert(s.clock.position(t:GetCurrentTimecode())==s.copyPosition,'等待期间副本取帧位置已变化') end
            elseif s.phase=='move_track' then
                assert(s.copy,'当前阶段不能恢复')
                local c=assert(all[id(s.copy.clip)],'等待期间副本被移除')
                assert(c.start==s.insertStart and c.finish==s.insertStart+s.duration,'等待期间副本起止位置发生变化')
                assert(c.track==s.copy.track or c.track==s.targetVideoTrack,'等待期间副本落在了非预期轨道')
            elseif s.phase=='tpl_paste_video' or s.phase=='tpl_paste_audio' then
                assert(s.copy and all[id(s.copy.clip)],'等待期间定格副本被移除')
            else
                error('当前阶段不能恢复')
            end
            return {ready=true,phase=s.phase}
        elseif step=='before_copy' then
            assert(s.phase=='preview','本预览已执行，不能重试');unchanged(s.baseline,snapshot(t));assert(t:GetEndFrame()==s.finish and s.clock.position(t:GetCurrentTimecode())==s.position,'播放头或片尾已变化，请重新读取')
            s.phase='copy';return {message='可以复制手动选中的片段'}
        elseif step=='before_paste' then
            assert(s.phase=='copy','执行阶段不匹配');unchanged(s.baseline,snapshot(t));assert(t:GetEndFrame()==s.finish,'片尾已变化')
            assert(s.clock.position(t:GetCurrentTimecode())==s.position,'复制时播放头已移动');guard(req.projectId)
            local okPaste,errPaste=pcall(function()
                if s.mode=='fill_freeze' then
                    s.savedVideoLocks={}
                    for tr=1,t:GetTrackCount('video') do
                        if tr~=s.targetVideoTrack then
                            local locked=M.track_flags(t,'video',tr).locked
                            s.savedVideoLocks[tr]=locked
                            if not locked then
                                assert(t:SetTrackLock('video',tr,true)==true,'无法锁定已有模板轨道 V'..tr..'，已停止')
                            end
                        end
                    end
                end
                assert(t:SetCurrentTimecode(s.clock.at(s.insertStart)),'无法定位目标插入位置');assert(s.clock.position(t:GetCurrentTimecode())==s.insertStart,'目标插入位置未确认')
            end)
            if not okPaste then restore_mode_b_tracks(t,s); error(errPaste,0) end
            s.phase='paste';return {message='已定位片尾插入点'}
        elseif step=='after_paste' then
            assert(s.phase=='paste','执行阶段不匹配')
            local okAfter,resultAfter=pcall(function()
                s.phase='inspect';local all=snapshot(t);unchanged(s.baseline,all);local videos,audios={},{}
                for key,value in pairs(all) do if not s.baseline[key] then if value.kind=='video' then videos[#videos+1]=value elseif value.kind=='audio' then M.require_writable_track(t,'audio',value.track);audios[#audios+1]=value.clip else error('粘贴包含字幕，已停止，请撤销本次粘贴后重新预览') end end end
                assert(#videos==1,'粘贴未得到唯一视频片段，已停止，请核对结果')
                local copy=videos[1];local matches={}
                -- GetCurrentVideoItem is the visible upper item, NOT UI selection.
                -- Preserve native selection and identify the copied clip against the
                -- baseline at the original playhead. Identical clips elsewhere are
                -- irrelevant; overlapping matches remain ambiguous.
                for _,entry in pairs(s.baseline) do if entry.kind=='video' and s.position>=entry.start and s.position<entry.finish and entry.media~='' and copy.media==entry.media and copy.name==entry.name and copy.sourceStart==entry.sourceStart and copy.sourceEnd==entry.sourceEnd and copy.finish-copy.start==entry.finish-entry.start then matches[#matches+1]=entry end end
                assert(#matches==1,'复制内容无法唯一对应原片段（存在相同片段或不是单个视频），已停止，请核对片尾副本')
                local old=matches[1];assert(s.position>=old.start and s.position<old.finish,'你选中的视频片段没有覆盖播放头，已停止，请核对副本')
                assert(copy.start==s.insertStart,'副本没有粘贴到目标起点（'..s.clock.at(s.insertStart)..'），已停止')
                if s.mode=='fill_freeze' and copy.track~=s.targetVideoTrack then
                    error('已有模板模式下，副本落在了 V'..copy.track..' 而非目标轨 V'..s.targetVideoTrack..'；请清理模板后用全自动模式或选择 V'..s.targetVideoTrack..' 上的源片段')
                end
                assert(old.clip:GetFusionCompCount()==0,'选中的Fusion片段暂不支持自动定格，请核对已复制的副本')
                local sourceFlags=M.track_flags(t,'video',old.track)
                local oldWasLocked=sourceFlags.locked
                if s.savedVideoLocks and s.savedVideoLocks[old.track]~=nil then oldWasLocked=s.savedVideoLocks[old.track] end
                assert(sourceFlags.enabled and not oldWasLocked,'选中片段所在视频轨已禁用或锁定')
                local node=otio_clip(s.document,old.track,old.start,old.finish-old.start,s.fps,s.clock.origin);s.frozen=freeze_state(node)
                s.sourceRate=node.source_range.start_time.rate;s.sourceFrame=node.source_range.start_time.value+(s.frozen and 0 or (s.position-old.start)*s.sourceRate/s.fps);s.original=old
                s.copy=copy
                if s.mode=='plain' then s.targetVideoTrack=copy.track end
                -- Only newly pasted audio may be removed, with ripple explicitly off.
                if #audios>0 then guard(req.projectId);assert(t:DeleteClips(audios,false),'新增音频未能清除，操作已停止') end
                local after=snapshot(t);unchanged(s.baseline,after)
                for key,value in pairs(after) do assert(s.baseline[key] or key==id(copy.clip),'复制后出现额外片段，操作已停止') end
                -- In Mode B, disable non-target video tracks temporarily so GetCurrentVideoItem
                -- and editSelectItemAtPlayhead target ONLY the newly pasted clip on V{targetVideoTrack}.
                if s.mode=='fill_freeze' then
                    s.savedVideoEnables={}
                    for tr=1,t:GetTrackCount('video') do
                        if tr~=s.targetVideoTrack then
                            s.savedVideoEnables[tr]=M.track_flags(t,'video',tr).enabled
                            if s.savedVideoEnables[tr] then
                                assert(t:SetTrackEnable('video',tr,false)==true,'无法临时隐藏已有模板轨 V'..tr)
                            end
                        end
                    end
                end
                local at=copy.start+s.position-old.start;guard(req.projectId);assert(t:SetCurrentTimecode(s.clock.at(at)),'无法定位副本取帧位置');assert(id(t:GetCurrentVideoItem())==id(copy.clip),'副本未在监看器中激活')
                s.copyPosition=at;s.phase='freeze';return {message='已核对完整视频副本，准备冻结',frozen=s.frozen,copyTrack=copy.track,targetTrack=s.targetVideoTrack,needsMove=copy.track~=s.targetVideoTrack}
            end)
            if not okAfter then restore_mode_b_tracks(t,s); error(resultAfter,0) end
            return resultAfter
        elseif step=='paste_ready' then
            assert(s.phase=='paste','执行阶段不匹配')
            -- Readiness is not acceptance. after_paste immediately performs the
            -- full baseline/source check before any cleanup or further edit.
            for track=1,t:GetTrackCount('video') do for _,c in ipairs(items(t,'video',track)) do if not s.baseline[id(c)] then return {ready=true} end end end
            return {ready=false}
        elseif step=='duration_ready' then
            -- finish verifies the full baseline, membership, position, source
            -- frame and OTIO freeze state before reporting completion.
            assert(s.phase=='duration','执行阶段不匹配');return {ready=s.copy.clip:GetDuration()==s.duration}
        elseif step=='before_duration' then
            assert(s.phase=='duration','执行阶段不匹配');unchanged(s.baseline,snapshot(t));assert(s.clock.position(t:GetCurrentTimecode())==s.copyPosition and id(t:GetCurrentVideoItem())==id(s.copy.clip),'副本位置已变化，尚未修改时长');return {message='副本位置已确认'}
        elseif step=='before_freeze' then
            assert(s.phase=='freeze','执行阶段不匹配');unchanged(s.baseline,snapshot(t));assert(s.clock.position(t:GetCurrentTimecode())==s.copyPosition and id(t:GetCurrentVideoItem())==id(s.copy.clip),'取帧位置已变化，操作已停止')
            s.phase='duration';return {message='取帧位置已确认'}
        elseif step=='after_freeze' or step=='freeze_ready' then
            assert(s.phase=='duration','执行阶段不匹配');unchanged(s.baseline,snapshot(t));local copy=s.copy.clip
            local node=otio_clip(export(t,s.path),s.copy.track,copy:GetStart(),copy:GetDuration(),s.fps,s.clock.origin)
            local frozen=freeze_state(node)
            if step=='freeze_ready' and not frozen then return {ready=false} end
            assert(frozen,'未检测到原生冻结状态，已停止；请核对副本，不要重复按冻结键')
            assert(math.abs(node.source_range.start_time.value-s.sourceFrame)<0.51 and node.source_range.start_time.rate==s.sourceRate,'冻结帧与原播放头不一致，已停止')
            return {message='已核对原生冻结帧',ready=true}
        elseif step=='verify_freeze' then
            assert(s.phase=='duration','执行阶段不匹配')
            restore_mode_b_tracks(t,s)
            local all=snapshot(t);unchanged(s.baseline,all);local copy=s.copy.clip
            assert(copy:GetStart()==s.insertStart and copy:GetDuration()==s.duration and copy:GetEnd()==s.insertStart+s.duration,'定格片段位置或目标时长未确认，请核对副本')
            for key in pairs(all) do assert(s.baseline[key] or key==id(copy),'定格后出现额外片段') end
            local node=otio_clip(export(t,s.path),s.copy.track,s.insertStart,s.duration,s.fps,s.clock.origin)
            assert(freeze_state(node) and math.abs(node.source_range.start_time.value-s.sourceFrame)<0.51 and node.source_range.start_time.rate==s.sourceRate,'定格状态或取帧位置未确认')
            local delta=s.targetVideoTrack-s.copy.track
            if delta==0 then s.freezeConfirmed=true end
            return {verified=true,needsMove=delta~=0,delta=delta,copyTrack=s.copy.track,targetTrack=s.targetVideoTrack}
        elseif step=='before_move_track' then
            assert(s.phase=='duration','执行阶段不匹配')
            unchanged(s.baseline,snapshot(t))
            local fromTr,toTr=s.copy.track,s.targetVideoTrack
            local dir=toTr<fromTr and -1 or 1
            for tr=fromTr+dir,toTr,dir do
                M.require_writable_track(t,'video',tr)
                assert(#tplHelper.track_overlaps(t,'video',tr,s.insertStart,s.insertStart+s.duration)==0,'视频轨 V'..tr..' 在目标区间已有素材，无法下移定格片段')
            end
            assert(t:SetCurrentTimecode(s.clock.at(s.insertStart)),'无法将播放头定位到定格副本以移动轨道')
            s.phase='move_track'
            return {delta=toTr-fromTr,fromTrack=fromTr,toTrack=toTr}
        elseif step=='move_track_ready' then
            assert(s.phase=='move_track','执行阶段不匹配')
            local copyId=id(s.copy.clip)
            for _,clip in ipairs(items(t,'video',s.targetVideoTrack)) do
                if id(clip)==copyId and clip:GetStart()==s.insertStart and clip:GetEnd()==s.insertStart+s.duration then
                    return {ready=true}
                end
            end
            return {ready=false}
        elseif step=='after_move_track' then
            assert(s.phase=='move_track','执行阶段不匹配')
            local all=snapshot(t);unchanged(s.baseline,all)
            local copyId=id(s.copy.clip)
            local entry=assert(all[copyId],'移动轨道后未找到定格副本')
            assert(entry.track==s.targetVideoTrack and entry.start==s.insertStart and entry.finish==s.insertStart+s.duration,'定格副本未落在目标轨 V'..s.targetVideoTrack)
            for key in pairs(all) do assert(s.baseline[key] or key==copyId,'移动轨道后出现额外片段') end
            s.copy.track=s.targetVideoTrack
            s.freezeConfirmed=true
            return {message='已将定格片段移动至 V'..s.targetVideoTrack,track=s.targetVideoTrack}
        elseif step=='template_prepare_video' then
            assert(s.templatePlan and s.mode=='full','当前流程无需插入模板视频')
            assert(s.freezeConfirmed,'定格尚未确认完成，不能套用模板')
            assert(not s.templateVideoConfirmed and #s.tempTimelines==0,'模板已进入复制阶段，请核对片尾')
            local res=tplHelper.prepare_video_copy(p,s)
            s.phase='tpl_copy_video'
            return res
        elseif step=='template_before_paste_video' then
            assert(s.phase=='tpl_copy_video','模板视频阶段不匹配')
            local res=tplHelper.before_paste_video(p,s)
            s.phase='tpl_paste_video'
            return res
        elseif step=='template_check_paste' then
            assert(s.phase=='tpl_paste_video' and s.templatePlan.combined,'模板粘贴阶段不匹配')
            tplHelper.check_combined_destination(t,s)
            return {ready=true}
        elseif step=='template_video_ready' or step=='template_combined_ready' then
            assert(s.phase=='tpl_paste_video','模板视频粘贴阶段不匹配')
            return {ready=tplHelper.check_video_pasted(t,s,false) and (not s.templatePlan.combined or tplHelper.check_audio_pasted(t,s,false))}
        elseif step=='template_after_paste_video' then
            assert(s.phase=='tpl_paste_video','模板视频粘贴阶段不匹配')
            if s.templatePlan.combined then tplHelper.restore_combined_tracks(t,s) end
            tplHelper.cleanup_temp(p,s.tempTimelines,s.timelineId)
            s.tempTimelines={}
            local all=snapshot(t);unchanged(s.baseline,all)
            tplHelper.check_video_pasted(t,s,true)
            if s.templatePlan.combined then
                tplHelper.check_audio_pasted(t,s,true)
                s.templateAudioConfirmed=true
            end
            local c=assert(all[id(s.copy.clip)],'粘贴模板视频后定格副本丢失')
            assert(c.track==s.targetVideoTrack and c.start==s.insertStart and c.finish==s.insertStart+s.duration,'粘贴模板视频后定格副本发生变化')
            s.templateVideoConfirmed=true
            return {message=s.templateAudioConfirmed and '片尾模板画面与音效已一并核对' or '已套用片尾模板视频层'}
        elseif step=='template_prepare_audio' then
            assert(s.templatePlan and s.mode=='full','当前流程无需插入模板音效')
            assert(s.templateVideoConfirmed,'模板视频层尚未确认，不能继续音效步骤')
            assert(not s.templatePlan.combined,'片尾音效已随视频粘贴，无需再次写入')
            local res=tplHelper.prepare_audio_copy(p,s,getResolve)
            s.phase=res.applied and 'tpl_paste_audio' or 'tpl_copy_audio'
            return res
        elseif step=='template_before_paste_audio' then
            assert(s.phase=='tpl_copy_audio','模板音效阶段不匹配')
            local res=tplHelper.before_paste_audio(p,s)
            s.phase='tpl_paste_audio'
            return res
        elseif step=='template_audio_ready' then
            assert(s.phase=='tpl_paste_audio','模板音效粘贴阶段不匹配')
            return {ready=tplHelper.check_audio_pasted(t,s,false)}
        elseif step=='template_after_paste_audio' then
            assert(s.phase=='tpl_paste_audio','模板音效粘贴阶段不匹配')
            tplHelper.cleanup_temp(p,s.tempTimelines,s.timelineId,s.tempFiles)
            s.tempTimelines={};s.tempFiles={}
            local all=snapshot(t);unchanged(s.baseline,all)
            tplHelper.check_audio_pasted(t,s,true)
            s.templateAudioConfirmed=true
            return {message='已将片尾音效放入 '..s.templatePlan.audioPlan.label}
        elseif step=='finish' then
            restore_mode_b_tracks(t,s)
            if s.mode=='plain' then
                assert(s.phase=='duration','执行阶段不匹配')
            elseif s.mode=='fill_freeze' then
                assert(s.freezeConfirmed,'定格阶段未确认')
            else
                assert(s.freezeConfirmed and s.templateVideoConfirmed,'片尾模板视频尚未确认完成')
                if s.templatePlan.template.hasAudio then assert(s.templateAudioConfirmed,'片尾模板音效尚未确认完成') end
            end
            s.phase='done';local all=snapshot(t);unchanged(s.baseline,all);local copy=s.copy.clip
            local checkTrack=s.targetVideoTrack or s.copy.track
            assert(copy:GetStart()==s.insertStart and copy:GetDuration()==s.duration and copy:GetEnd()==s.insertStart+s.duration,'定格片段位置或目标时长未确认，请核对副本')
            if s.mode=='full' then
                tplHelper.check_video_pasted(t,s,true)
                if s.templatePlan.template.hasAudio then tplHelper.check_audio_pasted(t,s,true) end
            end
            local addedCount=0
            for key in pairs(all) do
                if not s.baseline[key] and not (s.templateAudioTransitionIds and s.templateAudioTransitionIds[key]) then
                    addedCount=addedCount+1
                    assert(allowed_new_clip(s,key),'时间线出现额外片段')
                end
            end
            if s.templatePlan then
                local expectedClips=s.mode=='full' and s.templatePlan.expectedNewClips or 1
                assert(addedCount==expectedClips,'新增片段数量（'..addedCount..'）与预期（'..expectedClips..'）不一致')
                if s.mode=='full' then
                    local expectedEnd=s.templatePlan.expectedEnd
                    if s.templatePlan.sourceTemplate.fps~=s.fps then
                        -- Recompute only from already verified, unchanged paste endpoints.
                        expectedEnd=math.max(s.finish,s.insertStart+s.duration)
                        for _,last in pairs(s.templateVideoIds) do expectedEnd=math.max(expectedEnd,last) end
                        for _,last in pairs(s.templateAudioIds or {}) do expectedEnd=math.max(expectedEnd,last) end
                    end
                    assert(t:GetEndFrame()==expectedEnd,'时间线结尾存在额外变化，请核对')
                else
                    assert(t:GetEndFrame()==math.max(s.finish,s.insertStart+s.duration),'时间线结尾存在额外变化，请核对')
                end
            else
                assert(t:GetEndFrame()==s.finish+s.duration,'时间线结尾存在额外变化，请核对')
            end
            local node=otio_clip(export(t,s.path),checkTrack,s.insertStart,s.duration,s.fps,s.clock.origin)
            assert(freeze_state(node) and math.abs(node.source_range.start_time.value-s.sourceFrame)<0.51 and node.source_range.start_time.rate==s.sourceRate,'最终冻结状态或取帧位置未确认')
            guard(req.projectId);assert(t:SetCurrentTimecode(s.clock.at(s.insertStart)),'定格已完成，但无法定位片尾预览')
            sessions[req.projectId]=nil
            local summary
            if not s.templatePlan then
                summary='已将所选视频画面冻结为'..string.format('%.3g',s.duration/s.fps)..'秒并接到片尾；原片段、原音频和字幕保留。'
            elseif s.mode=='fill_freeze' then
                summary='已在已有模板下方 V'..checkTrack..' 补齐'..string.format('%.3g',s.duration/s.fps)..'秒（'..s.duration..'帧）定格画面；模板与原剧情素材保留。'
            else
                local audioNote=s.templatePlan.audioPlan and ('，音效写入 A'..s.templatePlan.audioPlan.trackIndex..'（'..s.templatePlan.audioPlan.trackName..'）') or ''
                summary='已完成 V'..checkTrack..' 定格（'..s.duration..'帧）并套用模板「'..s.templatePlan.templateName..'」'..audioNote..'；原对白与剧情片段完全保留。'
            end
            return {message=summary,verified=true}
        end
        error('未知定格步骤')
    end
    api.test={frame=frame,timecode=tc,otioClip=otio_clip,freezeState=freeze_state,snapshot=snapshot,unchanged=unchanged}
    return api
end
