return function(M,decode,guard,getResolve)
    local api,sessions={},{};local exportSerial=0
    local function id(value) return assert(value and value:GetUniqueId(),'无法确认片段身份') end
    local function items(t,kind,index) return t:GetItemListInTrack(kind,index) or {} end
    local function frame(tc,fps)
        local h,m,s,f=tc:match('^(%d+):(%d+):(%d+):(%d+)$')
        assert(h and tonumber(m)<60 and tonumber(s)<60 and tonumber(f)<fps,'此版定格暂不支持丢帧时间码')
        return ((tonumber(h)*60+tonumber(m))*60+tonumber(s))*fps+tonumber(f)
    end
    local function tc(value,fps) return string.format('%02d:%02d:%02d:%02d',math.floor(value/fps/3600),math.floor(value/fps/60)%60,math.floor(value/fps)%60,value%fps) end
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
    local function otio_clip(document,track,start,duration,fps)
        local origin=rational(document.global_start_time,fps);local index=0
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
    local function freeze_state(clip)
        local frozen=false
        for _,effect in ipairs(clip.effects or {}) do
            local schema=effect.OTIO_SCHEMA or ''
            if schema:match('^FreezeFrame%.') and effect.time_scalar==0 then frozen=true
            elseif schema:match('^LinearTimeWarp%.') then assert(effect.time_scalar==1,'变速片段暂不支持自动取帧，请先手动处理') end
        end
        return frozen
    end
    local function export(t,path)
        exportSerial=exportSerial+1;path=path:gsub('%.otio$','-'..exportSerial..'.otio')
        local resolve=getResolve();assert(t:Export(path,resolve.EXPORT_OTIO),'无法导出定格核对文件，尚未确认完成')
        return decode(M.read_text(path))
    end
    local function current(req)
        local p=guard(req.projectId);local s=assert(sessions[req.projectId],'定格预览已失效，请重新读取')
        assert(s.token==req.args.token,'定格预览已变化，请重新读取')
        local t=p:GetCurrentTimeline();assert(t and id(t)==s.timelineId,'当前时间线已切换，操作已停止')
        assert(not p:IsRenderingInProgress(),'正在渲染，操作已停止');assert(getResolve():GetCurrentPage()=='edit','请保持达芬奇剪辑页面，操作已停止')
        assert(M.fps(t:GetSetting('timelineFrameRate'))==s.fps,'时间线帧率已变化')
        return p,t,s
    end
    function api.preview(req)
        local p=guard(req.projectId);assert(not p:IsRenderingInProgress(),'请等待渲染结束');assert(getResolve():GetCurrentPage()=='edit','请在达芬奇剪辑页面定位播放头')
        local t=assert(p:GetCurrentTimeline(),'没有当前时间线');local fps=M.fps(t:GetSetting('timelineFrameRate'))
        assert(fps==math.floor(fps),'此版定格暂仅支持整数帧率时间线（如24、25、30、50、60）')
        local seconds=tonumber(req.args.seconds or 2);assert(seconds and seconds==seconds and seconds>=0.1 and seconds<=3600,'定格时长须为0.1至3600秒');local duration=math.max(1,math.floor(seconds*fps+0.5))
        local position=frame(t:GetCurrentTimecode(),fps);local all=snapshot(t);local candidates={}
        for _,entry in pairs(all) do if entry.kind=='video' and position>=entry.start and position<entry.finish then candidates[#candidates+1]='V'..entry.track..' / '..entry.name end end
        assert(#candidates>0,'播放头下没有视频片段，请在选中的片段内定位播放头');table.sort(candidates)
        local path=req.args.path;assert(type(path)=='string' and path:lower():match('%.otio$'),'请选择有效的定格核对文件路径')
        local document=export(t,path)
        -- Re-read after export, since the user can still edit during preview.
        guard(req.projectId);assert(id(p:GetCurrentTimeline())==id(t) and frame(t:GetCurrentTimecode(),fps)==position,'播放头已移动，请重新读取')
        unchanged(all,snapshot(t))
        local s={token=req.id,timelineId=id(t),fps=fps,position=position,baseline=all,finish=t:GetEndFrame(),path=path,phase='preview',document=document,duration=duration}
        sessions[req.projectId]=s
        return {token=s.token,timeline=t:GetName(),candidates=candidates,timecode=t:GetCurrentTimecode(),endTimecode=tc(s.finish,fps),fps=fps,duration=duration/fps,durationFrames=duration,durationTimecode=tc(duration,fps),message='预览完成：以你手动选中的单个视频片段为准，不自动改选上层视频。'}
    end
    function api.step(req)
        local p,t,s=current(req);local step=req.args.step
        if step=='resume_check' then
            -- A backup may temporarily own the foreground. Resume is read-only:
            -- retain the exact phase/token and never repeat an editing command.
            local all=snapshot(t);unchanged(s.baseline,all);local added=0
            for key,value in pairs(all) do if not s.baseline[key] then
                added=added+1
                if s.copy then assert(key==id(s.copy.clip),'等待期间出现额外片段，操作已停止') end
            end end
            if s.phase=='preview' or s.phase=='copy' then
                assert(added==0 and t:GetEndFrame()==s.finish and frame(t:GetCurrentTimecode(),s.fps)==s.position,'等待期间播放头或片尾已变化')
            elseif s.phase=='paste' then
                if added==0 then assert(t:GetEndFrame()==s.finish and frame(t:GetCurrentTimecode(),s.fps)==s.finish,'等待期间粘贴位置已变化') end
            else
                assert(s.copy and (s.phase=='freeze' or s.phase=='duration'),'当前阶段不能恢复')
                local c=assert(all[id(s.copy.clip)],'等待期间副本被移除')
                assert(c.start==s.copy.start and c.kind==s.copy.kind and c.track==s.copy.track and c.media==s.copy.media and c.name==s.copy.name,'等待期间副本身份或位置已变化')
                local length=c.finish-c.start
                assert(length==s.copy.finish-s.copy.start or (s.phase=='duration' and length==s.duration),'等待期间副本长度发生非预期变化')
                if s.phase=='freeze' or length~=s.duration then assert(frame(t:GetCurrentTimecode(),s.fps)==s.copyPosition,'等待期间副本取帧位置已变化') end
            end
            return {ready=true,phase=s.phase}
        elseif step=='before_copy' then
            assert(s.phase=='preview','本预览已执行，不能重试');unchanged(s.baseline,snapshot(t));assert(t:GetEndFrame()==s.finish and frame(t:GetCurrentTimecode(),s.fps)==s.position,'播放头或片尾已变化，请重新读取')
            s.phase='copy';return {message='可以复制手动选中的片段'}
        elseif step=='before_paste' then
            assert(s.phase=='copy','执行阶段不匹配');unchanged(s.baseline,snapshot(t));assert(t:GetEndFrame()==s.finish,'片尾已变化')
            assert(frame(t:GetCurrentTimecode(),s.fps)==s.position,'复制时播放头已移动');guard(req.projectId)
            assert(t:SetCurrentTimecode(tc(s.finish,s.fps)),'无法定位片尾');assert(frame(t:GetCurrentTimecode(),s.fps)==s.finish,'片尾位置未确认');s.phase='paste';return {message='已定位片尾'}
        elseif step=='after_paste' then
            assert(s.phase=='paste','执行阶段不匹配');s.phase='inspect';local all=snapshot(t);unchanged(s.baseline,all);local videos,audios={},{}
            for key,value in pairs(all) do if not s.baseline[key] then if value.kind=='video' then videos[#videos+1]=value elseif value.kind=='audio' then audios[#audios+1]=value.clip else error('粘贴包含字幕，已停止，请撤销本次粘贴后重新预览') end end end
            assert(#videos==1,'粘贴未得到唯一视频片段，已停止，请核对结果')
            local copy=videos[1];local matches={}
            -- GetCurrentVideoItem is the visible upper item, NOT UI selection.
            -- Preserve native selection and identify the copied clip against the
            -- baseline at the original playhead. Identical clips elsewhere are
            -- irrelevant; overlapping matches remain ambiguous.
            for _,entry in pairs(s.baseline) do if entry.kind=='video' and s.position>=entry.start and s.position<entry.finish and entry.media~='' and copy.media==entry.media and copy.name==entry.name and copy.sourceStart==entry.sourceStart and copy.sourceEnd==entry.sourceEnd and copy.finish-copy.start==entry.finish-entry.start then matches[#matches+1]=entry end end
            assert(#matches==1,'复制内容无法唯一对应原片段（存在相同片段或不是单个视频），已停止，请核对片尾副本')
            local old=matches[1];assert(s.position>=old.start and s.position<old.finish,'你选中的视频片段没有覆盖播放头，已停止，请核对副本')
            assert(copy.start==s.finish,'副本没有粘贴到原片尾，已停止')
            assert(old.clip:GetFusionCompCount()==0,'选中的Fusion片段暂不支持自动定格，请核对已复制的副本')
            assert(t:GetIsTrackEnabled('video',old.track) and not t:GetIsTrackLocked('video',old.track),'选中片段所在视频轨已禁用或锁定')
            local node=otio_clip(s.document,old.track,old.start,old.finish-old.start,s.fps);s.frozen=freeze_state(node)
            s.sourceRate=node.source_range.start_time.rate;s.sourceFrame=node.source_range.start_time.value+(s.frozen and 0 or (s.position-old.start)*s.sourceRate/s.fps);s.original=old
            s.copy=copy
            -- Only newly pasted audio may be removed, with ripple explicitly off.
            if #audios>0 then guard(req.projectId);assert(t:DeleteClips(audios,false),'新增音频未能清除，操作已停止') end
            local after=snapshot(t);unchanged(s.baseline,after)
            for key,value in pairs(after) do assert(s.baseline[key] or key==id(copy.clip),'复制后出现额外片段，操作已停止') end
            local at=copy.start+s.position-old.start;guard(req.projectId);assert(t:SetCurrentTimecode(tc(at,s.fps)),'无法定位副本取帧位置');assert(id(t:GetCurrentVideoItem())==id(copy.clip),'副本未在监看器中激活')
            s.copyPosition=at;s.phase='freeze';return {message='已核对完整视频副本，准备冻结',frozen=s.frozen}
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
            assert(s.phase=='duration','执行阶段不匹配');unchanged(s.baseline,snapshot(t));assert(frame(t:GetCurrentTimecode(),s.fps)==s.copyPosition and id(t:GetCurrentVideoItem())==id(s.copy.clip),'副本位置已变化，尚未修改时长');return {message='副本位置已确认'}
        elseif step=='before_freeze' then
            assert(s.phase=='freeze','执行阶段不匹配');unchanged(s.baseline,snapshot(t));assert(frame(t:GetCurrentTimecode(),s.fps)==s.copyPosition and id(t:GetCurrentVideoItem())==id(s.copy.clip),'取帧位置已变化，操作已停止')
            s.phase='duration';return {message='取帧位置已确认'}
        elseif step=='after_freeze' or step=='freeze_ready' then
            assert(s.phase=='duration','执行阶段不匹配');unchanged(s.baseline,snapshot(t));local copy=s.copy.clip
            local node=otio_clip(export(t,s.path),s.copy.track,copy:GetStart(),copy:GetDuration(),s.fps)
            local frozen=freeze_state(node)
            if step=='freeze_ready' and not frozen then return {ready=false} end
            assert(frozen,'未检测到原生冻结状态，已停止；请核对副本，不要重复按冻结键')
            assert(math.abs(node.source_range.start_time.value-s.sourceFrame)<0.51 and node.source_range.start_time.rate==s.sourceRate,'冻结帧与原播放头不一致，已停止')
            return {message='已核对原生冻结帧',ready=true}
        elseif step=='finish' then
            assert(s.phase=='duration','执行阶段不匹配');s.phase='done';local all=snapshot(t);unchanged(s.baseline,all);local copy=s.copy.clip
            assert(copy:GetStart()==s.finish and copy:GetDuration()==s.duration and copy:GetEnd()==s.finish+s.duration,'定格片段位置或目标时长未确认，请核对副本')
            assert(t:GetEndFrame()==s.finish+s.duration,'时间线结尾存在额外变化，请核对')
            for key in pairs(all) do assert(s.baseline[key] or key==id(copy),'时间线出现额外片段') end
            local node=otio_clip(export(t,s.path),s.copy.track,s.finish,s.duration,s.fps)
            assert(freeze_state(node) and math.abs(node.source_range.start_time.value-s.sourceFrame)<0.51 and node.source_range.start_time.rate==s.sourceRate,'最终冻结状态或取帧位置未确认')
            guard(req.projectId);assert(t:SetCurrentTimecode(tc(s.finish,s.fps)),'定格已完成，但无法定位片尾预览')
            sessions[req.projectId]=nil;return {message='已将所选视频画面冻结为'..string.format('%.3g',s.duration/s.fps)..'秒并接到片尾；原片段、原音频和字幕保留。',verified=true}
        end
        error('未知定格步骤')
    end
    api.test={frame=frame,timecode=tc,otioClip=otio_clip,freezeState=freeze_state,snapshot=snapshot,unchanged=unchanged}
    return api
end
