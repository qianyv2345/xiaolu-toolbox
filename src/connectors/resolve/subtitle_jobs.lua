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
    return function(action,p,a,guard,app)
        local function current()
            local project=guard()
            local t=assert(project:GetCurrentTimeline(),'请打开该集时间线')
            if a.timeline_id then assert(id(t)==a.timeline_id,'当前时间线与任务绑定不一致，请回到原时间线') end
            return t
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
            for _,kind in ipairs({'video','audio','subtitle'}) do
                for i=1,t:GetTrackCount(kind) do
                    if (kind~='subtitle' or i~=b.track) and #items(t:GetItemListInTrack(kind,i))>0 then
                        assert(t:GetIsTrackLocked(kind,i)==true,'请先锁定其他有内容的轨道，防止手工插入时波纹移动：'..kind..' '..i)
                    end
                end
            end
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
            return {message='播放头已定位到粗剪首帧 '..anchor..'。在媒体池右键已选 SRT → 将所选字幕插入到 → 时间线，随后核对落位。'}
        end
        assert(action=='subtitle_job_inspect' or action=='subtitle_job_import','未知字幕任务操作')
        check_binding()
        local plan={}
        for _,cue in ipairs(a.cues) do
            local function frame(ms) return b.render_start+math.floor((ms*num+500*den)/(1000*den)) end
            local first,last=frame(cue.start_ms),frame(cue.end_ms)
            assert(first>=b.render_start and last>first and last<=b.render_end,'字幕超出粗剪范围或不足一帧')
            assert(#plan==0 or first>=plan[#plan].end_frame,'字幕落帧后重叠')
            plan[#plan+1]={text=cue.text,start_frame=first,end_frame=last,start_tc=clock.at(first),end_tc=clock.at(last)}
        end
        assert(#plan>0,'SRT 没有字幕')
        local actual=items(t:GetItemListInTrack('subtitle',b.track))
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
