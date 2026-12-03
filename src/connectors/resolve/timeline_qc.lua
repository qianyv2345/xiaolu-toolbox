-- Read-only rules. Navigation is a separate, explicitly requested command.
return function(M)
    local Q={}
    local function number(value,label)
        return assert(tonumber(value),'无法读取'..label)
    end
    local function integer(value,label)
        local n=number(value,label)
        assert(n>=0 and n%1==0,'无效的'..label)
        return n
    end
    local function episode(name)
        local n=name:match('^%s*0*(%d+)%s*$') or name:match('^%s*第%s*0*(%d+)%s*集%s*$')
            or name:lower():match('^%s*ep%s*0*(%d+)%s*$')
        return n and tonumber(n)>0 and tostring(tonumber(n)) or ''
    end
    local function ranges(t,kind,tr)
        local rows={}
        for _,clip in ipairs(M.resolve_items(t:GetItemListInTrack(kind,tr))) do
            local a=integer(clip:GetStart(),'片段起点')
            local b=integer(clip:GetEnd(),'片段终点')
            rows[#rows+1]={start=a,finish=b,clip=clip}
        end
        table.sort(rows,function(a,b) return a.start<b.start or a.start==b.start and a.finish>b.finish end)
        return rows
    end
    Q.integer,Q.ranges=integer,ranges
    function Q.profile(p,guard)
        guard()
        local t=assert(p:GetCurrentTimeline(),'请先打开用作规格样本的时间线')
        local id=t:GetUniqueId();assert(type(id)=='string' and id~='','无法确认样本时间线')
        local fps=M.fps(t:GetSetting('timelineFrameRate'))
        local profile={width=integer(t:GetSetting('timelineResolutionWidth'),'画面宽度'),
            height=integer(t:GetSetting('timelineResolutionHeight'),'画面高度'),fps=tostring(math.floor(fps*1000+0.5)/1000),
            startTC=t:GetStartTimecode(),videoTracks=integer(t:GetTrackCount('video'),'视频轨数'),audioTracks=integer(t:GetTrackCount('audio'),'音频轨数')}
        assert(profile.width>0 and profile.height>0,'样本分辨率无效');M.timecode_frame(profile.startTC,fps)
        local name=t:GetName()
        guard();assert(p:GetCurrentTimeline():GetUniqueId()==id,'样本时间线已切换，请重新读取')
        return {profile=profile,id='unique:'..id,name=name,message='已读取样本规格：'..name}
    end
    function Q.scan(p,args,guard,progress)
        guard()
        local options=args.rules or {}
        local checkOverlaps=options.overlaps and not args.renderPreflight
        local entries={}
        if args.all==true then
            for i=1,integer(p:GetTimelineCount(),'时间线数量') do
                local t=assert(p:GetTimelineByIndex(i),'时间线已变化，请重新检查')
                local id=t:GetUniqueId()
                assert(type(id)=='string' and id~='','无法确认时间线身份')
                entries[#entries+1]={timeline=t,timelineId='unique:'..id,name=t:GetName()}
            end
        elseif args.current==true then
            local t=assert(p:GetCurrentTimeline(),'请先打开目标时间线')
            local id=t:GetUniqueId()
            assert(type(id)=='string' and id~='','无法确认当前时间线身份')
            entries[1]={timeline=t,timelineId='unique:'..id,name=t:GetName()}
        else entries=M.selected_timelines(p,args.ids) end
        local findings,summaries,counts,fileStates={},{},{},{}
        for _,entry in ipairs(entries) do
            entry.episode=episode(entry.name)
            counts[entry.episode]=(counts[entry.episode] or 0)+1
        end
        local executed,unknown=0,0
        for i,entry in ipairs(entries) do
            guard()
            local t=entry.timeline
            local summary={id=entry.timelineId,name=entry.name,episode=entry.episode,checked=0,unknown=0,findings=0}
            summaries[#summaries+1]=summary
            local positionRead,origin,fps,clock=false,nil,nil,nil
            local function issue(kind,level,track,frame,description,advice)
                local finding={id=entry.timelineId,name=entry.name,episode=entry.episode,track=track or '',
                    frame=frame,kind=kind,level=level,description=description,advice=advice,autoFix=false}
                if frame~=nil then
                    if not positionRead then
                        positionRead=true
                        local ok,start=pcall(function() return integer(t:GetStartFrame(),'时间线起点') end)
                        if ok then origin=start end
                        local rateOk,rate=pcall(function() return M.fps(t:GetSetting('timelineFrameRate')) end)
                        if rateOk then
                            fps=rate
                            local clockOk,value=pcall(M.timeline_clock,t,fps)
                            if clockOk then clock=value end
                        end
                    end
                    if origin and fps and frame>=origin then
                        finding.elapsedMs=math.floor((frame-origin)*1000/fps+0.5)
                    end
                    if clock then
                        local ok,value=pcall(clock.at,frame)
                        if ok then finding.timecode=value end
                    end
                end
                findings[#findings+1]=finding
                summary.findings=summary.findings+1
            end
            local function unconfirmed(kind,track,frame,description,advice)
                unknown=unknown+1;summary.unknown=summary.unknown+1
                issue(kind,'未核实',track,frame,description,advice)
            end
            local function rule(enabled,label,run)
                if not enabled then return end
                local ok,err=pcall(run)
                if ok then executed=executed+1;summary.checked=summary.checked+1
                else
                    unconfirmed(label,'',nil,tostring(err):gsub('^.-:%d+:%s*',''),'刷新连接并在达芬奇中核对该项。')
                end
            end
            rule(options.names,'集数命名',function()
                if entry.episode=='' then issue('集数命名','警告','',nil,'未识别集数。','确认是否为模板，或使用 12、第12集、EP12 形式。')
                elseif counts[entry.episode]>1 then issue('集数重复','警告','',nil,'本次检查中有 '..counts[entry.episode]..' 条时间线对应本集。','核对粗剪、副本与交付版本。') end
            end)
            local function expected(label,wanted,reader,track)
                rule(wanted and wanted~='',label,function()
                    local actual=reader()
                    if actual~=wanted then issue(label,'错误',track,nil,'期望 '..tostring(wanted)..'，实际 '..tostring(actual)..'。','核对项目质检设置及目标时间线。') end
                end)
            end
            expected('画面宽度',options.width,function() return integer(t:GetSetting('timelineResolutionWidth'),'画面宽度') end)
            expected('画面高度',options.height,function() return integer(t:GetSetting('timelineResolutionHeight'),'画面高度') end)
            rule(options.fps and options.fps~='','帧率',function()
                local actual=M.fps(t:GetSetting('timelineFrameRate'))
                if math.abs(actual-M.fps(options.fps))>0.001 then issue('帧率','错误','',nil,'期望 '..options.fps..'，实际 '..string.format('%.3f',actual)..'。','核对时间线与交付帧率。') end
            end)
            expected('起始时间码',options.startTC,function()
                local tc=t:GetStartTimecode();assert(type(tc)=='string' and tc~='','无法读取起始时间码');return tc
            end)
            local tracks={}
            local function count(kind)
                if tracks[kind]==nil then tracks[kind]=integer(t:GetTrackCount(kind),'轨道数量') end
                return tracks[kind]
            end
            expected('视频轨数',options.videoTracks,function() return count('video') end,'V')
            expected('音频轨数',options.audioTracks,function() return count('audio') end,'A')
            rule(options.dialogue,'对白轨角色',function()
                for tr=1,count('audio') do
                    if M.audio_role(t:GetTrackName('audio',tr),tr,args.audioRoles)=='对白' then return end
                end
                issue('对白轨角色','警告','A',nil,'未识别到对白轨。','在项目音轨角色中指定对白所在轨道。')
            end)
            rule(options.subtitle,'字幕轨',function()
                if count('subtitle')==0 then issue('字幕轨','警告','ST',nil,'时间线没有字幕轨。','核对该交付版本是否需要字幕。') end
            end)
            local trackSpans={}
            local function spans(kind,tr)
                local key=kind..tr
                if not trackSpans[key] then trackSpans[key]={pcall(ranges,t,kind,tr)} end
                local cached=trackSpans[key]
                if not cached[1] then error(cached[2],0) end
                return cached[2]
            end
            local function each_track(kind,label,visit)
                local complete=true
                for tr=1,count(kind) do
                    local tag=({video='V',audio='A',subtitle='ST'})[kind]..tr
                    local ok,err=pcall(function() visit(spans(kind,tr),tag) end)
                    if not ok then
                        complete=false
                        unconfirmed(label,tag,nil,tostring(err):gsub('^.-:%d+:%s*',''),'在达芬奇核对该轨道后重新检查。')
                    end
                end
                return complete
            end
            rule(options.sourceFiles,'音视频源文件',function()
                local function sources(rows,tag)
                    for _,span in ipairs(rows) do
                        local ok,path=pcall(M.source_file,span.clip)
                        if not ok or not path then
                            unconfirmed('音视频源文件',tag,span.start,'无法确认该片段的单个原文件。','在媒体池核对生成器、嵌套素材或图像序列。')
                        else
                            local key=M.sync_key(path)
                            if not fileStates[key] then
                                local readable,present,isdir=pcall(M.exists,path)
                                fileStates[key]=readable and (present and not isdir and 'present' or 'missing') or 'unknown'
                            end
                            if fileStates[key]=='missing' then
                                issue('源文件缺失','警告',tag,span.start,'找不到原文件 '..path,'核对盘符和代理媒体，再在达芬奇中确认离线状态。')
                            elseif fileStates[key]=='unknown' then
                                unconfirmed('音视频源文件',tag,span.start,'无法访问原路径 '..path,'检查存储连接和读取权限。')
                            end
                        end
                    end
                end
                each_track('video','音视频源文件',sources)
                each_track('audio','音视频源文件',sources)
            end)
            rule(options.gaps or checkOverlaps,'视频区间',function()
                local origin=integer(t:GetStartFrame(),'时间线起点')
                local finish=integer(t:GetEndFrame(),'时间线终点')
                assert(finish>=origin,'时间线起止无效')
                if count('video')==0 then issue('缺少视频轨','错误','V',origin,'时间线没有视频轨。','检查轨道配置。');return end
                local coverage={}
                local complete=each_track('video','视频区间',function(rows,tag)
                    local cursor=origin
                    for _,span in ipairs(rows) do
                        assert(span.finish>span.start and span.start>=origin and span.finish<=finish,'片段超出时间线范围')
                        if checkOverlaps and span.start<cursor then
                            issue('视频同轨重叠','警告',tag,span.start,tag..' 片段区间相交 '..(math.min(cursor,span.finish)-span.start)..' 帧。','正常转场也可能出现此记录；仅供手动排查。')
                        end
                        if options.gaps then coverage[#coverage+1]=span end
                        cursor=math.max(cursor,span.finish)
                    end
                end)
                if not options.gaps or not complete then return end
                table.sort(coverage,function(a,b) return a.start<b.start end)
                local cursor=origin
                local function gap(stop)
                    if stop>cursor then issue('全轨画面空隙','警告','全视频轨',cursor,'所有视频轨在此均无片段，共 '..(stop-cursor)..' 帧。','核对是否需要保留这段留白。') end
                end
                for _,span in ipairs(coverage) do gap(span.start);cursor=math.max(cursor,span.finish) end
                gap(finish)
            end)
            rule(options.handles,'剪辑点余帧',function()
                local tail=integer(options.tailHandleFrames or 3,'前片尾部所需余帧')
                local head=integer(options.headHandleFrames or 3,'后片头部所需余帧')
                assert(tail<=999 and head<=999,'余帧阈值超过 999')
                each_track('video','剪辑点余帧',function(rows,tag)
                    local ends,starts,leftAt={},{},{}
                    for _,span in ipairs(rows) do
                        assert(span.finish>span.start,'视频片段区间无效')
                        starts[span.start]=(starts[span.start] or 0)+1;ends[span.finish]=(ends[span.finish] or 0)+1;leftAt[span.finish]=span
                    end
                    local furthest=-1
                    for _,right in ipairs(rows) do
                        local left=leftAt[right.start]
                        if left and ends[right.start]==1 and starts[right.start]==1 and furthest<=right.start then
                            local ok,a,b=pcall(function() return integer(left.clip:GetRightOffset(),'前片尾部余帧'),integer(right.clip:GetLeftOffset(),'后片头部余帧') end)
                            if not ok then
                                unconfirmed('剪辑点余帧',tag,right.start,'达芬奇未返回该剪辑点的可延长帧数。','在剪辑页核对两侧源边界。')
                            elseif a<tail or b<head then
                                issue('剪辑点余帧','警告',tag,right.start,('前片尾部 %d / %d 帧，后片头部 %d / %d 帧。'):format(a,tail,b,head),
                                    '在剪辑页检查转场所需的源画面。')
                            end
                        end
                        furthest=math.max(furthest,right.finish)
                    end
                end)
            end)
            rule(options.subtitleTiming,'字幕时序',function()
                each_track('subtitle','字幕时序',function(rows,track)
                    local cursor=nil
                    for _,span in ipairs(rows) do
                        if span.finish<=span.start then issue('字幕时长','错误',track,span.start,'字幕结束位置早于或等于开始位置。','检查该字幕的起止帧。')
                        elseif cursor and span.start<cursor then issue('字幕重叠','警告',track,span.start,'同一字幕轨的显示区间重叠。','核对前后两条字幕的显示时序。') end
                        cursor=math.max(cursor or span.finish,span.finish)
                    end
                end)
            end)
            guard()
            if progress then progress(i,#entries,entry.name,entry) end
        end
        guard()
        return {findings=findings,timelines=summaries,checked=executed,unknown=unknown,
            message=string.format('已检查 %d 条时间线，%d 条记录（含 %d 项未核实）。',#entries,#findings,unknown)}
    end
    function Q.render_gate(report,accepted)
        local warnings,blocked={},false
        for _,issue in ipairs(report.findings) do
            if issue.level~='警告' then blocked=true end
            warnings[#warnings+1]=M.json({issue.id,issue.name,issue.kind,issue.track,issue.frame or -1,issue.description})
        end
        if #warnings==0 then return nil end
        table.sort(warnings)
        local key=M.json(warnings)
        if not blocked and accepted==key then return nil end
        return {gateStatus=blocked and 'blocked' or 'warnings',warningKey=not blocked and key or nil,findings=report.findings,
            added=0,message=blocked and '质检有错误或未核实项。请核对后重新添加。' or '渲染前质检发现警告，请核对后决定是否添加。'}
    end
    function Q.locate(p,args,guard)
        guard()
        local entry=M.selected_timelines(p,{args.id})[1]
        local t=entry.timeline
        assert(entry.name==args.name,'时间线已改名，请重新质检')
        local target
        if args.frame~=nil then
            local frame=integer(args.frame,'问题帧')
            local fps=M.fps(t:GetSetting('timelineFrameRate'))
            local clock=M.timeline_clock(t,fps)
            assert(frame>=clock.origin and frame<=t:GetEndFrame(),'问题位置已超出时间线，请重新质检')
            target=clock.at(frame)
        end
        guard()
        assert(not p:IsRenderingInProgress(),'正在渲染，请稍后定位')
        local current=p:GetCurrentTimeline()
        if not current or 'unique:'..current:GetUniqueId()~=entry.timelineId then assert(p:SetCurrentTimeline(t)==true,'无法切换目标时间线') end
        guard()
        assert('unique:'..p:GetCurrentTimeline():GetUniqueId()==entry.timelineId,'时间线已切换，请重新定位')
        if target then assert(t:SetCurrentTimecode(target)==true and t:GetCurrentTimecode()==target,'播放头位置未确认，请手动核对') end
        return {message='已定位 '..entry.name..(target and (' · '..target) or '')}
    end
    return Q
end
