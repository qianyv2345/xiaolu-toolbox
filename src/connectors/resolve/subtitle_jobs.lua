-- Episode renders and subtitle receipts. Resolve 21 can ignore recordFrame for
-- an SRT on a populated timeline. Only ImportMedia writes on the return path.
return function(M)
    local function id(obj)
        local value=obj and obj:GetUniqueId()
        assert(type(value)=='string' and value~='','无法确认 Resolve 对象身份')
        return value
    end
    local function rate(value)
        local fps=M.fps(value)
        if fps==math.floor(fps) then return tostring(fps),fps,1 end
        for _,n in ipairs({24000,30000,48000,60000,96000,120000}) do
            if math.abs(fps-n/1001)<0.00001 then return n..'/1001',n,1001 end
        end
        error('暂不支持该精确帧率：'..tostring(value))
    end
    local function items(container)
        assert(type(container)=='table','无法读取 Resolve 条目')
        return M.resolve_items(container)
    end
    local function signature(t)
        local rows={}
        for _,kind in ipairs({'video','audio'}) do
            local n=assert(tonumber(t:GetTrackCount(kind)))
            for i=1,n do
                local enabled=t:GetIsTrackEnabled(kind,i)
                assert(type(enabled)=='boolean','无法确认粗剪轨道状态')
                rows[#rows+1]=kind..i..tostring(enabled)
                for _,item in ipairs(items(t:GetItemListInTrack(kind,i))) do
                    local media=item:GetMediaPoolItem()
                    rows[#rows+1]=table.concat({kind,i,id(item),item:GetStart(),item:GetEnd(),
                        tostring(item:GetSourceStartFrame()),tostring(item:GetSourceEndFrame()),media and id(media) or ''},'|')
                end
            end
        end
        table.sort(rows)
        return table.concat(rows,'\n')
    end
    local function native_job(p,jobId)
        for _,job in ipairs(items(p:GetRenderJobList())) do
            if job.JobId==jobId then return job end
        end
        error('原渲染任务已不在队列中')
    end
    local function verify_range(job,b,rateText)
        local first,last=tonumber(job.MarkIn),tonumber(job.MarkOut)
        assert(first and last and (first==0 or first==b.origin) and
            last-first+1==b.render_end-b.render_start and rate(job.FrameRate)==rateText,
            'Resolve 队列回读的范围或帧率与整条时间线不一致')
        assert(job.IsExportVideo==true and job.IsExportAudio==true,'粗剪需要同时导出画面和声音')
    end
    local function cue_plan(cues,b,num,den,clock)
        local plan={}
        for _,cue in ipairs(cues) do
            local function frame(ms) return b.render_start+math.floor((ms*num+500*den)/(1000*den)) end
            local first,last=frame(cue.start_ms),frame(cue.end_ms)
            assert(first>=b.render_start and last>first and last<=b.render_end,'字幕超出粗剪范围或不足一帧')
            assert(#plan==0 or first>=plan[#plan].end_frame,'字幕落帧后重叠')
            plan[#plan+1]={text=cue.text,start_frame=first,end_frame=last,start_tc=clock.at(first),end_tc=clock.at(last)}
        end
        assert(#plan>0,'SRT 没有字幕')
        return plan
    end
    local function verify_captions(actual,plan,clock)
        table.sort(actual,function(x,y) return x:GetStart()<y:GetStart() end)
        if #actual>0 then
            assert(#actual==#plan,'目标字幕轨已有人工内容，条数与本任务不同')
            for i,v in ipairs(actual) do
                local row=plan[i]
                local caption=v:GetName():gsub('\r\n','\n'):gsub('\r','\n'):gsub('\226\128\168','\n')
                assert(v:GetStart()==row.start_frame and v:GetEnd()==row.end_frame,
                    '第 '..i..' 条字幕时间已变化，预期 '..row.start_tc..' 至 '..row.end_tc..'，实际 '..clock.at(v:GetStart())..' 至 '..clock.at(v:GetEnd()))
                assert(caption==row.text,'第 '..i..' 条字幕文字已修改（'..row.start_tc..'），已保留轨上的文字，请人工核对')
            end
        end
    end

    local function subtitle_track(t,index)
        local clips=items(t:GetItemListInTrack('subtitle',index))
        local rows={}
        for _,clip in ipairs(clips) do
            rows[#rows+1]=table.concat({id(clip),clip:GetStart(),clip:GetEnd(),clip:GetName()},'|')
        end
        table.sort(rows)
        return clips,table.concat(rows,'\n')
    end
    local function batch_episode(action,p,t,a,guard,app)
        local pool=p:GetMediaPool()
        local folder=pool:GetCurrentFolder()
        local fps,num,den=rate(t:GetSetting('timelineFrameRate'))
        local clock=M.timeline_clock(t,num/den)
        local finish=t:GetEndFrame()
        local plan=cue_plan(a.cues,{render_start=clock.origin,render_end=finish},num,den,clock)
        local count=t:GetTrackCount('subtitle')
        local before,first={},{}
        for i=1,count do
            local clips,state=subtitle_track(t,i)
            before[i]=state
            if i==1 then first=clips end
        end
        local aligned=#first>0 and pcall(verify_captions,first,plan,clock)
        if #first==#plan and not aligned then
            local pictureEnd=clock.origin
            for _,kind in ipairs({'video','audio'}) do
                for i=1,t:GetTrackCount(kind) do
                    for _,item in ipairs(items(t:GetItemListInTrack(kind,i))) do
                        pictureEnd=math.max(pictureEnd,item:GetEnd())
                    end
                end
            end
            assert(pictureEnd==clock.origin or first[1]:GetStart()~=pictureEnd+plan[1].start_frame-clock.origin,
                'ST1 疑似保留了上次追加到片尾的字幕，请核对并清理错位字幕后重新选择目录')
        end
        local insert=count==0 or #first>0 and not aligned
        if not insert and not aligned then M.require_writable_track(t,'subtitle',1) end
        local state={count=count,origin=clock.origin,finish=finish,fps=fps,bin=id(folder),tracks=before,
            native=app~=nil and tonumber(app:GetVersion()[1])==21,
            method=aligned and 'skip' or insert and 'insert' or 'empty'}
        if action=='subtitle_job_batch_preview' then return state end
        local expected=a.expected
        assert(expected and expected.count==count and expected.origin==clock.origin and expected.finish==finish
            and expected.fps==fps and expected.bin==id(folder) and expected.method==state.method,'预览后时间线或素材箱已变化，请重新匹配')
        for i=1,count do assert(before[i]==expected.tracks[i],'已有字幕发生变化，请重新匹配') end
        if aligned then return {message='ST1 已有相同字幕，已核对并跳过'} end
        local function current()
            guard()
            assert(id(p:GetCurrentTimeline())==id(t) and id(pool:GetCurrentFolder())==state.bin,'项目、时间线或素材箱已切换')
            assert(not p:IsRenderingInProgress(),'请等待渲染完成')
        end
        current()
        local picture=signature(t)
        local clip
        for _,entry in ipairs(items(folder:GetClipList())) do
            local path=entry:GetClipProperty('File Path')
            if type(path)=='string' and path~='' and M.sync_key(path)==M.sync_key(a.path) then
                assert(not clip,'素材箱中有多个相同路径的 SRT');clip=entry
            end
        end
        if not clip then
            local imported=items(pool:ImportMedia({a.path}))
            assert(#imported==1,'未确认 SRT 已导入素材箱');clip=imported[1]
        end
        assert(M.sync_key(clip:GetClipProperty('File Path'))==M.sync_key(a.path),'媒体池字幕路径不匹配')
        local function check_tracks(shift)
            assert(t:GetTrackCount('subtitle')==count+shift,'字幕轨数量不符合预期')
            for i=1,count do
                if i>1 or shift==1 then
                    local _,stateNow=subtitle_track(t,i+shift)
                    assert(stateNow==before[i],'原 ST'..i..' 的字幕位置或内容发生变化')
                end
            end
        end
        local shift=insert and 1 or 0
        current()
        if insert then
            local ok
            if count==0 then ok=t:AddTrack('subtitle') else ok=t:AddTrack('subtitle',{index=1}) end
            assert(ok,'无法在 ST1 插入空轨道，已停止')
        end
        check_tracks(shift)
        current()
        assert(#subtitle_track(t,1)==0,'ST1 仍有内容，已停止')
        if insert and not t:GetIsTrackEnabled('subtitle',1) then
            assert(t:SetTrackEnable('subtitle',1,true),'新 ST1 无法启用')
        end
        M.require_writable_track(t,'subtitle',1)
        if state.native then
            local upper={}
            for i=2,count+shift do upper[#upper+1]=before[i-shift] end
            return {native=true,clip_id=id(clip),timeline_id=id(t),timeline_start=t:GetStartTimecode(),frame_rate=fps,
                render_binding={origin=clock.origin,timeline_end=finish,render_start=clock.origin,render_end=finish,
                    bin_id=state.bin,track=1,track_name=t:GetTrackName('subtitle',1),picture_signature=picture,upper_tracks=upper}}
        end
        local appended=pool:AppendToTimeline({{mediaPoolItem=clip,trackIndex=1,recordFrame=clock.origin}})
        current()
        local actual=subtitle_track(t,1)
        local ok,err=pcall(function()
            assert(#actual>0,'达芬奇未在 ST1 返回字幕')
            verify_captions(actual,plan,clock)
            check_tracks(shift)
            assert(t:GetEndFrame()==finish and signature(t)==picture,'原时间线长度或音画发生变化')
        end)
        if not ok then
            -- Undo only clips returned by this append and still present on the previously empty ST1.
            local added={}
            if type(appended)=='table' then for _,v in ipairs(items(appended)) do added[id(v)]=true end end
            local remove={}
            for _,v in ipairs(actual) do if added[id(v)] then remove[#remove+1]=v end end
            if #remove>0 then current();assert(t:DeleteClips(remove,false),'无法撤回错位字幕，请检查 ST1') end
            error(tostring(err)..'；批次已停止，请检查本集字幕轨')
        end
        return {message='ST1 已逐条核对 '..#plan..' 条字幕'}
    end
    local function restore_locks(t,locks,guard)
        local remaining,errors={},{}
        for _,lock in ipairs(locks) do
            local ok,err=pcall(function()
                local project=guard()
                assert(id(project:GetCurrentTimeline())==id(t),'当前时间线已切换')
                local found=false
                for _,item in ipairs(items(t:GetItemListInTrack(lock.kind,lock.index))) do
                    if id(item)==lock.item then found=true;break end
                end
                assert(found,'无法确认原轨道身份')
                local state=t:GetIsTrackLocked(lock.kind,lock.index)
                assert(type(state)=='boolean','无法读取锁定状态')
                if state then
                    t:SetTrackLock(lock.kind,lock.index,false)
                    assert(t:GetIsTrackLocked(lock.kind,lock.index)==false,'解锁失败')
                end
            end)
            if not ok then
                remaining[#remaining+1]=lock
                errors[#errors+1]=lock.kind..' '..lock.index..'：'..tostring(err)
            end
        end
        return {locks=remaining,lock_error=table.concat(errors,'；')}
    end
    return function(action,p,a,guard,app)
        if action=='subtitle_job_batch_preview_all' then
            return M.read_timeline_batch(p,function()
                local rows={}
                for _,row in ipairs(a.rows) do
                    guard()
                    local ok,value=pcall(function()
                        local target=M.selected_timelines(p,{row.selected_id})[1].timeline
                        return M.read_timeline_context(p,target,function()
                            return batch_episode('subtitle_job_batch_preview',p,target,row,guard,app)
                        end,guard)
                    end)
                    rows[#rows+1]=ok and {selected_id=row.selected_id,plan=value} or {selected_id=row.selected_id,error=tostring(value)}
                end
                return {rows=rows}
            end,guard)
        end
        if action=='subtitle_job_batch_unlock' then
            local target=M.selected_timelines(p,{a.selected_id})[1].timeline
            assert(id(target)==a.timeline_id,'时间线身份已变化')
            return M.read_timeline_context(p,target,function()return restore_locks(target,a.locks,guard)end,guard)
        end
        if action=='subtitle_job_batch_preview' or action=='subtitle_job_batch_apply' then
            local target=M.selected_timelines(p,{a.selected_id})[1].timeline
            return M.read_timeline_context(p,target,function()
                return batch_episode(action,p,target,a,guard,app)
            end,guard)
        end
        local function current()
            local project=guard()
            local t=assert(project:GetCurrentTimeline(),'请打开该集时间线')
            if a.timeline_id then assert(id(t)==a.timeline_id,'当前时间线与任务绑定不一致，请回到原时间线') end
            return t
        end
        local batchLocate=action=='subtitle_job_batch_locate'
        if batchLocate then
            local target=M.selected_timelines(p,{a.selected_id})[1].timeline
            assert(id(target)==a.timeline_id,'字幕任务绑定的时间线已变化')
            guard()
            if not p:GetCurrentTimeline() or id(p:GetCurrentTimeline())~=a.timeline_id then
                assert(p:SetCurrentTimeline(target),'无法切换到本集时间线')
            end
            action='subtitle_job_locate'
        end
        if action=='subtitle_job_overlay_bind' then
            local target=M.selected_timelines(p,{a.selected_id})[1].timeline
            a.timeline_id=id(target)
            guard()
            if not p:GetCurrentTimeline() or id(p:GetCurrentTimeline())~=a.timeline_id then
                assert(p:SetCurrentTimeline(target),'无法切换到所选时间线')
            end
        end
        local t=current()
        local pool=assert(p:GetMediaPool())
        local folder=assert(pool:GetCurrentFolder())
        local rateText,num,den=rate(t:GetSetting('timelineFrameRate'))
        local clock=M.timeline_clock(t,num/den)
        if action=='subtitle_job_context' then
            return {project_id=id(p),project_name=p:GetName(),timeline_id=id(t),timeline_name=t:GetName(),
                bin_id=id(folder),bin_name=folder:GetName(),frame_rate=rateText,tracks=t:GetTrackCount('subtitle')}
        end
        if action=='subtitle_job_overlay_bind' then
            assert(a.track>=1 and a.track<=t:GetTrackCount('subtitle'),'请在该时间线创建或选择一条字幕轨')
            M.require_writable_track(t,'subtitle',a.track)
            local finish=t:GetEndFrame()
            assert(finish>clock.origin,'时间线没有可对齐的画面')
            return {timeline_id=id(t),timeline_start=t:GetStartTimecode(),frame_rate=rateText,
                render_binding={origin=clock.origin,timeline_end=finish,render_start=clock.origin,render_end=finish,
                    bin_id=id(folder),track=a.track,track_name=t:GetTrackName('subtitle',a.track),picture_signature=signature(t)}}
        end
        local b=a.render_binding
        local function check_binding()
            t=current()
            assert(id(pool:GetCurrentFolder())==b.bin_id,'请在媒体池选择任务绑定的素材箱')
            assert(rate(t:GetSetting('timelineFrameRate'))==a.frame_rate and t:GetStartFrame()==b.origin
                and t:GetEndFrame()==b.timeline_end and t:GetStartTimecode()==a.timeline_start,'时间线起点、帧率或长度已变化')
            assert(b.track<=t:GetTrackCount('subtitle') and t:GetTrackName('subtitle',b.track)==b.track_name,
                '绑定的字幕轨缺失或已改名')
            M.require_writable_track(t,'subtitle',b.track)
            assert(signature(t)==b.picture_signature,'粗剪的视频或音频剪辑已改动，请重新导出')
            if b.upper_tracks then
                assert(t:GetTrackCount('subtitle')==1+#b.upper_tracks,'字幕轨数量已变化，请重新匹配')
                for index,expected in ipairs(b.upper_tracks) do
                    local _,actual=subtitle_track(t,index+1)
                    assert(actual==expected,'原有字幕位置或内容已变化，请检查 ST'..(index+1))
                end
            end
        end
        if action=='subtitle_job_queue' then
            assert(type(a.timeline_id)=='string' and type(a.track)=='number' and a.track>=1 and a.track==math.floor(a.track))
            assert(id(folder)==a.bin_id and a.track<=t:GetTrackCount('subtitle'),'目标素材箱或字幕轨已变化')
            M.require_writable_track(t,'subtitle',a.track)
            assert(#items(t:GetItemListInTrack('subtitle',a.track))==0,'请指定一条空字幕轨，以保护人工字幕')
            b={origin=clock.origin,timeline_end=t:GetEndFrame(),render_start=clock.origin,render_end=t:GetEndFrame(),
                bin_id=id(folder),bin_name=folder:GetName(),track=a.track,track_name=t:GetTrackName('subtitle',a.track),picture_signature=signature(t)}
            assert(b.render_end>b.origin and type(b.track_name)=='string' and b.track_name~='','时间线为空或字幕轨无名称')
            local entry={timeline=t,name=a.name,timelineId=id(t)}
            local row=M.queue_render(p,{entry},'H.264 Master',a.target,nil,{currentOnly=true,deferRestore=true,check=current})[1]
            assert(row.status=='ok',row.message)
            local job=native_job(p,row.jobId)
            verify_range(job,b,rateText)
            assert(job.TimelineName==t:GetName() and job.TimelineStartTimecode==t:GetStartTimecode(),'队列中的时间线不匹配')
            b.render_job_id=row.jobId
            current()
            return {render_binding=b,project_id=id(p),project_name=p:GetName(),timeline_id=id(t),timeline_name=t:GetName(),
                frame_rate=rateText,timeline_start=t:GetStartTimecode(),video=job.TargetDir..'\\'..job.OutputFilename}
        end
        assert(type(b)=='table' and type(a.timeline_id)=='string' and type(a.frame_rate)=='string','缺少渲染绑定')
        if action=='subtitle_job_start' or action=='subtitle_job_status' then
            local job=native_job(p,b.render_job_id)
            verify_range(job,b,a.frame_rate)
            assert(M.sync_key(job.TargetDir..'\\'..job.OutputFilename)==M.sync_key(a.video),'粗剪输出路径已变')
            local status=assert(p:GetRenderJobStatus(b.render_job_id))
            if action=='subtitle_job_start' then
                check_binding()
                M.start_render_batch(p,{{status='ok',jobId=b.render_job_id}},1,current)
            end
            return {state=status.JobStatus,percent=status.CompletionPercentage}
        end
        if action=='subtitle_job_locate' then
            check_binding()
            assert(#items(t:GetItemListInTrack('subtitle',b.track))==0,'目标字幕轨已有内容，请先核对落位')
            local clip
            for _,item in ipairs(items(folder:GetClipList())) do
                if id(item)==a.clip_id then clip=item;break end
            end
            assert(clip and M.sync_key(clip:GetClipProperty('File Path'))==M.sync_key(a.path),'无法定位回执绑定的 SRT')
            current()
            if app:GetCurrentPage()~='edit' then
                assert(app:OpenPage('edit')==true,'请先打开达芬奇剪辑页')
                check_binding()
            end
            assert(pool:SetSelectedClip(clip)==true,'无法在素材池选中 SRT')
            local selected=items(pool:GetSelectedClips())
            assert(#selected==1 and id(selected[1])==a.clip_id,'素材池选中项与回执不符')
            local anchor=clock.at(b.render_start)
            assert(t:SetCurrentTimecode(anchor)==true and t:GetCurrentTimecode()==anchor,'无法核实播放头定位')
            local acquired={}
            local ok,err=pcall(function()
                for _,kind in ipairs({'video','audio','subtitle'}) do
                    for i=1,t:GetTrackCount(kind) do
                        local clips=items(t:GetItemListInTrack(kind,i))
                        if (kind~='subtitle' or i~=b.track) and #clips>0 then
                            local locked=t:GetIsTrackLocked(kind,i)
                            assert(type(locked)=='boolean','无法读取轨道锁定状态')
                            if not locked then
                                assert(batchLocate,'请先锁定其他有内容的轨道，防止手工插入时波纹移动：'..kind..' '..i)
                                current()
                                acquired[#acquired+1]={kind=kind,index=i,item=id(clips[1])}
                                t:SetTrackLock(kind,i,true)
                                assert(t:GetIsTrackLocked(kind,i)==true,'未能锁定 '..kind..' '..i)
                            end
                        end
                    end
                end
            end)
            if not ok then
                if not batchLocate then error(err,0) end
                local result=restore_locks(t,acquired,guard)
                result.lock_error=tostring(err)..(result.lock_error~='' and '；'..result.lock_error or '')
                return result
            end
            if batchLocate then return {locks=acquired} end
            return {message='播放头已定位到粗剪首帧 '..anchor..'。在媒体池右键已选 SRT → 将所选字幕插入到 → 时间线，随后核对落位。'}
        end
        if action=='subtitle_job_before_insert' then
            if id(pool:GetCurrentFolder())~=b.bin_id then return {matches=false} end
            check_binding()
            assert(not p:IsRenderingInProgress() and app:GetCurrentPage()=='edit','达芬奇未处于可编辑状态')
            assert(t:GetCurrentTimecode()==clock.at(b.render_start),'播放头已离开本集首帧')
            assert(#items(t:GetItemListInTrack('subtitle',b.track))==0,'ST1 已有字幕，已停止重复插入')
            for _,kind in ipairs({'video','audio','subtitle'}) do
                for i=1,t:GetTrackCount(kind) do
                    if (kind~='subtitle' or i~=b.track) and #items(t:GetItemListInTrack(kind,i))>0 then
                        assert(t:GetIsTrackLocked(kind,i)==true,'其他有内容的轨道已解锁')
                    end
                end
            end
            local selected=items(pool:GetSelectedClips())
            return {matches=#selected==1 and id(selected[1])==a.clip_id and
                M.sync_key(selected[1]:GetClipProperty('File Path'))==M.sync_key(a.path)}
        end
        assert(action=='subtitle_job_inspect' or action=='subtitle_job_import','未知字幕任务操作')
        check_binding()
        local plan=cue_plan(a.cues,b,num,den,clock)
        local actual=items(t:GetItemListInTrack('subtitle',b.track))
        verify_captions(actual,plan,clock)
        local function lookup()
            local match
            for _,clip in ipairs(items(folder:GetClipList())) do
                local path=clip:GetClipProperty('File Path')
                if type(path)=='string' and path~='' and M.sync_key(path)==M.sync_key(a.path) then
                    assert(not match,'素材箱已有多个同路径字幕，需人工核对')
                    match=id(clip)
                end
            end
            return match
        end
        local clipId=lookup()
        if a.clip_id and a.clip_id~='' then assert(clipId==a.clip_id,'此前确认的素材池字幕已移动、替换或删除') end
        if action=='subtitle_job_import' and not clipId then
            assert(#actual==0,'已有字幕时不能新导入')
            check_binding()
            assert(#items(t:GetItemListInTrack('subtitle',b.track))==0,'素材导入前字幕轨已变化')
            current()
            assert(id(pool:GetCurrentFolder())==b.bin_id,'素材导入前当前素材箱已变化')
            local imported=items(pool:ImportMedia({a.path}))
            current()
            assert(id(pool:GetCurrentFolder())==b.bin_id,'导入过程中素材箱已变化，请核对回执')
            assert(#imported==1,'Resolve 未确认导入 SRT，请核对媒体池')
            clipId=lookup()
            assert(clipId==id(imported[1]),'媒体池未回读到刚导入的字幕文件')
        end
        current()
        return {clip_id=clipId or '',aligned=#actual>0,plan=plan,anchor=clock.at(b.render_start),first=plan[1].start_tc}
    end
end
