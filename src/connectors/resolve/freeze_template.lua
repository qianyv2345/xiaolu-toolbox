-- Template inspection, track resolution, and lossless native-copy orchestration
-- for Resolve end-card freeze workflows.
return function(M)
    local T={}
    local function norm_id(value) return tostring(value or ''):gsub('^unique:','') end
    local function raw_id(obj) return assert(obj and obj:GetUniqueId(),'无法确认达芬奇对象身份') end
    local function items(t,kind,index) return M.resolve_items(t:GetItemListInTrack(kind,index)) end
    local tc=M.frame_timecode
    local function clean_err(err) return tostring(err or ''):gsub('^.-:%d+:%s*','') end

    function T.find_timeline(p,timelineId)
        local target=norm_id(timelineId)
        if target=='' then return nil end
        for i=1,(p:GetTimelineCount() or 0) do
            local tl=p:GetTimelineByIndex(i)
            if tl and norm_id(tl:GetUniqueId())==target then return tl end
        end
        return nil
    end

    function T.list_timelines(p)
        local out={}
        for i=1,(p:GetTimelineCount() or 0) do
            local tl=p:GetTimelineByIndex(i)
            if tl then
                local okFps,fps=pcall(M.fps,tl:GetSetting('timelineFrameRate'))
                out[#out+1]={id='unique:'..raw_id(tl),name=tostring(tl:GetName() or ''),fps=okFps and fps or 0}
            end
        end
        return out
    end

    function T.list_audio_tracks(t,overrides)
        local count=assert(tonumber(t:GetTrackCount('audio')),'无法读取音频轨道数量')
        local out={}
        for i=1,count do
            local okName,tname=pcall(function() return t:GetTrackName('audio',i) end)
            local okSub,sub=pcall(function() return t:GetTrackSubType('audio',i) end)
            local name=okName and type(tname)=='string' and tname~='' and tname or ('音频 '..i)
            local flags=M.track_flags(t,'audio',i)
            local role,source=M.audio_role(name,i,overrides)
            out[#out+1]={
                index=i,
                name=name,
                role=role,roleSource=source,
                subType=okSub and type(sub)=='string' and sub~='' and sub or 'mono',
                enabled=flags.enabled,
                locked=flags.locked,
                label='A'..i..' · '..name
            }
        end
        return out
    end

    local function track_overlaps(t,kind,index,rangeStart,rangeEnd)
        local hits={}
        for _,clip in ipairs(items(t,kind,index)) do
            local cs,ce=clip:GetStart(),clip:GetEnd()
            if cs<rangeEnd and ce>rangeStart then hits[#hits+1]=clip end
        end
        return hits
    end

    local function read_track_flags(t,kind,count)
        local flags={}
        for i=1,count do
            flags[i]=M.track_flags(t,kind,i)
        end
        return flags
    end

    local function item_info(t,kind,track,idx,clip,origin,trackName,audioSubType)
        local okMpi,mpi=pcall(function() return clip:GetMediaPoolItem() end)
        mpi=okMpi and mpi or nil
        local filePath,mediaType,mediaId='','', ''
        if mpi then
            local okId,uid=pcall(function() return mpi:GetUniqueId() end)
            if okId and type(uid)=='string' and uid~='' then mediaId=norm_id(uid) end
            local okProps,props=pcall(function() return mpi:GetClipProperty() end)
            if okProps and type(props)=='table' then
                filePath=tostring(props['File Path'] or '')
                mediaType=tostring(props['Type'] or '')
            end
        end
        local okEn,clipEnabled=pcall(function() return clip:GetClipEnabled() end)
        local fc=0
        if kind=='video' then
            local okFc,val=pcall(function() return clip:GetFusionCompCount() end)
            fc=okFc and tonumber(val) or 0
        end
        local s,e=clip:GetStart()-origin,clip:GetEnd()-origin
        return {
            key=kind..':'..track..':'..idx,
            kind=kind,
            track=track,
            index=idx,
            name=tostring(clip:GetName() or ''),
            start=s,
            finish=e,
            duration=clip:GetDuration(),
            hasMedia=mpi~=nil,
            mediaId=mediaId,
            filePath=filePath,
            mediaType=mediaType,
            clipEnabled=not okEn or clipEnabled~=false,
            fusionCount=fc,
            trackName=trackName,
            audioSubType=audioSubType,
            isAdjustment=(kind=='video' and mpi==nil)
        }
    end

    -- Read template timeline structure. Call with readFlags=true ONLY from UI
    -- template selection/refresh; runtime hotkey paths pass readFlags=false so
    -- the user's current timeline selection is never disturbed.
    function T.inspect_template(p,timelineId,opts)
        opts=opts or {}
        local tpl=assert(T.find_timeline(p,timelineId),'未找到所选模板时间线，请重新选择或刷新列表')
        local fps=M.fps(tpl:GetSetting('timelineFrameRate'))
        assert(fps==math.floor(fps),'模板时间线暂仅支持整数帧率（如24、25、30、50、60）')
        local templateClock=M.timeline_clock(tpl,fps)
        local origin=templateClock.origin
        local tplEnd=assert(tonumber(tpl:GetEndFrame()),'无法读取模板时间线结束帧')
        local vCount=tonumber(tpl:GetTrackCount('video')) or 0
        local aCount=tonumber(tpl:GetTrackCount('audio')) or 0

        local vFlags,aFlags=nil,nil
        if opts.readFlags then
            M.read_timeline_context(p,tpl,function()
                vFlags=read_track_flags(tpl,'video',vCount)
                aFlags=read_track_flags(tpl,'audio',aCount)
            end,opts.guard)
        end

        local allItems,videoItems,audioItems,issues={},{},{},{}
        local audioTracksUsed={}
        local minVideoStart,maxVideoEnd,minVideoTrack=nil,nil,nil

        for tr=1,vCount do
            local okName,tname=pcall(function() return tpl:GetTrackName('video',tr) end)
            local trackName=okName and type(tname)=='string' and tname~='' and tname or ('视频 '..tr)
            local list=items(tpl,'video',tr)
            if #list>0 and vFlags then
                if vFlags[tr].enabled==false then issues[#issues+1]='模板轨道 V'..tr..' 已禁用，请先启用' end
                if vFlags[tr].locked==true then issues[#issues+1]='模板轨道 V'..tr..' 已锁定，请先解锁' end
            end
            for idx,clip in ipairs(list) do
                local info=item_info(tpl,'video',tr,idx,clip,origin,trackName,'')
                if info.filePath~='' then
                    local okEx,exists,isdir=pcall(M.exists,info.filePath)
                    if not okEx or not exists or isdir then
                        issues[#issues+1]='模板视频素材缺失或不可访问：'..info.name..'（'..info.filePath..'）'
                    end
                end
                if not info.clipEnabled then
                    issues[#issues+1]='模板视频片段已禁用：V'..tr..' '..info.name
                end
                videoItems[#videoItems+1]=info
                allItems[#allItems+1]=info
                if not minVideoStart or info.start<minVideoStart then minVideoStart=info.start end
                if not maxVideoEnd or info.finish>maxVideoEnd then maxVideoEnd=info.finish end
                if not minVideoTrack or tr<minVideoTrack then minVideoTrack=tr end
            end
        end

        local sourceAudioTrack,sourceAudioSubType=0,'mono'
        for tr=1,aCount do
            local okName,tname=pcall(function() return tpl:GetTrackName('audio',tr) end)
            local okSub,tsub=pcall(function() return tpl:GetTrackSubType('audio',tr) end)
            local trackName=okName and type(tname)=='string' and tname~='' and tname or ('音频 '..tr)
            local audioSub=okSub and type(tsub)=='string' and tsub~='' and tsub or 'mono'
            local list=items(tpl,'audio',tr)
            if #list>0 then
                audioTracksUsed[#audioTracksUsed+1]=tr
                sourceAudioTrack=tr
                sourceAudioSubType=audioSub
                if aFlags then
                    if aFlags[tr].enabled==false then issues[#issues+1]='模板音轨 A'..tr..' 已禁用，请先启用' end
                    if aFlags[tr].locked==true then issues[#issues+1]='模板音轨 A'..tr..' 已锁定，请先解锁' end
                end
            end
            for idx,clip in ipairs(list) do
                local info=item_info(tpl,'audio',tr,idx,clip,origin,trackName,audioSub)
                if info.filePath~='' then
                    local okEx,exists,isdir=pcall(M.exists,info.filePath)
                    if not okEx or not exists or isdir then
                        issues[#issues+1]='模板音频素材缺失或不可访问：'..info.name..'（'..info.filePath..'）'
                    end
                end
                if not info.clipEnabled then
                    issues[#issues+1]='模板音频片段已禁用：A'..tr..' '..info.name
                end
                audioItems[#audioItems+1]=info
                allItems[#allItems+1]=info
            end
        end

        assert(#videoItems>0,'所选模板时间线没有视频素材，无法作为片尾模板')
        if #audioTracksUsed>1 then
            issues[#issues+1]='模板包含多条音频轨（'..#audioTracksUsed..' 条），当前仅支持单条音效轨模板'
        end

        local anchorKey=tostring(opts.anchorKey or 'auto')
        local anchorItem=nil
        if anchorKey~='' and anchorKey~='auto' then
            for _,entry in ipairs(allItems) do if entry.key==anchorKey then anchorItem=entry;break end end
            assert(anchorItem,'指定的模板参考基准点不存在，请重新读取模板')
        else
            for _,entry in ipairs(videoItems) do
                if not anchorItem or entry.start<anchorItem.start or (entry.start==anchorItem.start and entry.track<anchorItem.track) then
                    anchorItem=entry
                end
            end
            anchorKey='auto'
        end

        local anchorStart=anchorItem.start
        local videoStartOffset=minVideoStart-anchorStart
        local videoEndOffset=maxVideoEnd-anchorStart
        -- Freeze frame must cover from template start (or anchor) through the end of all template video layers.
        local videoCoverStartOffset=math.min(0,videoStartOffset)
        local videoCoverEndOffset=math.max(0,videoEndOffset)
        local videoDurationFrames=videoCoverEndOffset-videoCoverStartOffset
        assert(videoDurationFrames>0,'模板视频有效时长必须大于 0 帧')

        local minAudioStart,maxAudioEnd=nil,nil
        for _,entry in ipairs(allItems) do
            entry.offset=entry.start-anchorStart
            entry.endOffset=entry.finish-anchorStart
            if entry.kind=='audio' then
                if not minAudioStart or entry.start<minAudioStart then minAudioStart=entry.start end
                if not maxAudioEnd or entry.finish>maxAudioEnd then maxAudioEnd=entry.finish end
            end
        end
        local hasAudio=#audioItems>0
        local audioOffsetFrames=hasAudio and (minAudioStart-anchorStart) or 0
        local audioEndOffset=hasAudio and (maxAudioEnd-anchorStart) or 0
        local audioLeadFrames=hasAudio and math.max(0,-audioOffsetFrames) or 0
        local audioDurationFrames=hasAudio and (audioEndOffset-audioOffsetFrames) or 0

        local sigParts={tostring(fps),tostring(origin),tostring(tplEnd)}
        for _,entry in ipairs(allItems) do
            sigParts[#sigParts+1]=table.concat({entry.kind,entry.track,entry.start,entry.finish,entry.name,entry.mediaId},':')
        end
        local anchorLabel=anchorKey=='auto'
            and ('自动（V'..anchorItem.track..' · '..anchorItem.name..' 起点 '..templateClock.at(anchorStart)..'）')
            or ((anchorItem.kind=='video' and 'V' or 'A')..anchorItem.track..' · '..anchorItem.name..'（'..templateClock.at(anchorStart)..'）')

        return {
            id='unique:'..raw_id(tpl),
            rawId=raw_id(tpl),
            name=tostring(tpl:GetName() or ''),
            fps=fps,
            origin=origin,
            timelineEnd=tplEnd,
            videoTrackCount=vCount,
            audioTrackCount=aCount,
            minTemplateVideoTrack=minVideoTrack,
            anchorKey=anchorKey,
            anchorStart=anchorStart,
            anchorLabel=anchorLabel,
            videoStartOffset=videoStartOffset,
            videoEndOffset=videoEndOffset,
            videoCoverStartOffset=videoCoverStartOffset,
            videoCoverEndOffset=videoCoverEndOffset,
            videoDurationFrames=videoDurationFrames,
            videoDurationSeconds=videoDurationFrames/fps,
            hasAudio=hasAudio,
            sourceAudioTrack=sourceAudioTrack,
            sourceAudioSubType=sourceAudioSubType,
            audioOffsetFrames=audioOffsetFrames,
            audioEndOffset=audioEndOffset,
            audioLeadFrames=audioLeadFrames,
            audioDurationFrames=audioDurationFrames,
            items=allItems,
            videoItems=videoItems,
            audioItems=audioItems,
            issues=issues,
            signature=table.concat(sigParts,'|')
        }
    end

    function T.resolve_audio_target(t,cfg,audioStart,audioEnd)
        local mode=tostring(cfg.audioMode or 'first_free')
        local allowCreate=cfg.audioAllowCreate~=false
        local aCount=tonumber(t:GetTrackCount('audio')) or 0
        local tracks=T.list_audio_tracks(t,cfg.audioRoles)

        local function is_usable(tr)
            if tr.role=='对白' then return false,'A'..tr.index..' 为对白轨，请选择其他定帧音轨' end
            if not tr.enabled then return false,'A'..tr.index..'（'..tr.name..'）已禁用' end
            if tr.locked then return false,'A'..tr.index..'（'..tr.name..'）已锁定' end
            local hits=track_overlaps(t,'audio',tr.index,audioStart,audioEnd)
            if #hits>0 then return false,'A'..tr.index..' 目标时间范围存在素材' end
            return true,nil
        end

        local function plan_append_named(modeTag,baseName,desc)
            local usedNames={}
            for _,tr in ipairs(tracks) do usedNames[tr.name]=true end
            local newName=baseName
            if usedNames[newName] then
                local suffix=2
                while usedNames[baseName..'_'..suffix] do suffix=suffix+1 end
                newName=baseName..'_'..suffix
            end
            local newIdx=aCount+1
            assert(M.audio_role(newName,newIdx,cfg.audioRoles)~='对白','计划新建的位置属于项目对白轨，请更换定帧音轨')
            return {
                mode=modeTag,
                trackIndex=newIdx,
                trackName=newName,
                willCreate=true,
                createCount=1,
                createNames={newName},
                label='A'..newIdx..' · '..newName..desc
            }
        end

        local function resolved_base_name()
            local baseName=tostring(cfg.audioTrackName or 'END_SFX'):match('^%s*(.-)%s*$')
            return baseName=='' and 'END_SFX' or baseName
        end

        if mode=='auto' then
            local baseName=resolved_base_name()
            local matches={}
            for _,tr in ipairs(tracks) do if tr.name==baseName then matches[#matches+1]=tr end end
            local usable,reason=nil,nil
            for _,tr in ipairs(matches) do
                local ok,msg=is_usable(tr)
                if ok then usable=tr;break else reason=msg end
            end
            if usable then
                return {
                    mode='auto',
                    trackIndex=usable.index,
                    trackName=usable.name,
                    willCreate=false,
                    createCount=0,
                    createNames={},
                    label='A'..usable.index..' · '..usable.name..'（复用已有专用音轨）'
                }
            end
            assert(allowCreate,(reason or ('未找到可用的专用音轨“'..baseName..'”'))..'，且未允许自动创建音轨')
            return plan_append_named('auto',baseName,'（执行时自动新建立体声音轨）')
        elseif mode=='first_free' then
            for _,tr in ipairs(tracks) do
                local ok=is_usable(tr)
                if ok then
                    local blank=#items(t,'audio',tr.index)==0
                    local note=blank and '（从 A1 起顺位识别首个空音轨）' or '（从 A1 起顺位识别尾部空闲音轨）'
                    return {
                        mode='first_free',
                        trackIndex=tr.index,
                        trackName=tr.name,
                        willCreate=false,
                        createCount=0,
                        createNames={},
                        label='A'..tr.index..' · '..tr.name..note
                    }
                end
            end
            local emptyMsg=aCount==0 and '当前时间线没有可用音轨' or ('A1–A'..aCount..' 在目标时间范围均已占用或禁用/锁定')
            assert(allowCreate,emptyMsg..'，且未允许自动新建音轨')
            return plan_append_named('first_free',resolved_base_name(),'（现有音轨均占用，执行时自动新建立体声音轨）')
        elseif mode=='index' then
            local idx=tonumber(cfg.audioTrackIndex)
            assert(idx and idx>=1 and idx==math.floor(idx) and idx<=64,'请选择有效的目标音轨编号（1–64）')
            assert(M.audio_role(tracks[idx] and tracks[idx].name,idx,cfg.audioRoles)~='对白','A'..idx..' 为对白轨，请选择其他定帧音轨')
            if idx<=aCount then
                local tr=tracks[idx]
                assert(tr.enabled,'目标音轨 A'..idx..'（'..tr.name..'）已禁用，请启用或更换轨道')
                assert(not tr.locked,'目标音轨 A'..idx..'（'..tr.name..'）已锁定，请解锁或更换轨道')
                local hits=track_overlaps(t,'audio',idx,audioStart,audioEnd)
                assert(#hits==0,'A'..idx..' 目标时间范围存在素材，请更换轨道或启用自动专用音轨模式。')
                return {
                    mode='index',
                    trackIndex=idx,
                    trackName=tr.name,
                    willCreate=false,
                    createCount=0,
                    createNames={},
                    label='A'..idx..' · '..tr.name
                }
            else
                assert(allowCreate,'目标音轨 A'..idx..' 不存在（当前共 '..aCount..' 条），且未允许自动补建音轨')
                local names={}
                for n=aCount+1,idx do names[#names+1]='音频 '..n end
                return {
                    mode='index',
                    trackIndex=idx,
                    trackName='音频 '..idx,
                    willCreate=true,
                    createCount=idx-aCount,
                    createNames=names,
                    label='A'..idx..'（执行时自动补建 '..(idx-aCount)..' 条立体声音轨）'
                }
            end
        elseif mode=='name' then
            local targetName=tostring(cfg.audioTrackName or ''):match('^%s*(.-)%s*$')
            assert(targetName~='','请填写要匹配的片尾音轨名称')
            local matches={}
            for _,tr in ipairs(tracks) do if tr.name==targetName then matches[#matches+1]=tr end end
            assert(#matches<=1,'存在多个名为“'..targetName..'”的音轨（'..#matches..' 条），请消除重名歧义或改用指定编号')
            if #matches==1 then
                local tr=matches[1]
                assert(tr.role~='对白','A'..tr.index..' 为对白轨，请选择其他定帧音轨')
                assert(tr.enabled,'目标音轨 A'..tr.index..'（'..tr.name..'）已禁用，请启用或更换轨道')
                assert(not tr.locked,'目标音轨 A'..tr.index..'（'..tr.name..'）已锁定，请解锁或更换轨道')
                local hits=track_overlaps(t,'audio',tr.index,audioStart,audioEnd)
                assert(#hits==0,'A'..tr.index..'（'..tr.name..'）目标时间范围存在素材，请更换轨道或启用自动专用音轨模式。')
                return {
                    mode='name',
                    trackIndex=tr.index,
                    trackName=tr.name,
                    willCreate=false,
                    createCount=0,
                    createNames={},
                    label='A'..tr.index..' · '..tr.name..'（按名称匹配）'
                }
            end
            assert(allowCreate,'未找到名为“'..targetName..'”的音轨，且未允许自动补建音轨')
            local newIdx=aCount+1
            assert(M.audio_role(targetName,newIdx,cfg.audioRoles)~='对白','计划新建的位置属于项目对白轨，请更换定帧音轨')
            return {
                mode='name',
                trackIndex=newIdx,
                trackName=targetName,
                willCreate=true,
                createCount=1,
                createNames={targetName},
                label='A'..newIdx..' · '..targetName..'（未找到同名轨，执行时自动新建）'
            }
        else
            error('未知片尾音效轨道模式：'..mode)
        end
    end

    local function strip_ext(name)
        return (tostring(name or ''):gsub('%.[^%.]+$',''))
    end

    local function clip_file_path(mpi)
        if not mpi then return '' end
        local okProps,props=pcall(function() return mpi:GetClipProperty() end)
        if okProps and type(props)=='table' then return tostring(props['File Path'] or '') end
        return ''
    end

    local function match_clip(live,tplItem)
        local liveName=tostring(live:GetName() or '')
        if liveName~=tplItem.name then
            if tplItem.kind~='audio' or strip_ext(liveName)=='' or strip_ext(liveName)~=strip_ext(tplItem.name) then
                return false
            end
        end
        local duration=live:GetDuration()
        if duration~=tplItem.duration and (not tplItem.pasteDuration or duration~=tplItem.pasteDuration) then return false end
        local okMpi,mpi=pcall(function() return live:GetMediaPoolItem() end)
        mpi=okMpi and mpi or nil
        if tplItem.hasMedia then
            if not mpi then return false end
            local okId,uid=pcall(function() return mpi:GetUniqueId() end)
            if okId and norm_id(uid)==tplItem.mediaId then return true end
            local livePath=clip_file_path(mpi)
            return type(tplItem.filePath)=='string' and tplItem.filePath~='' and livePath~='' and livePath:lower()==tplItem.filePath:lower()
        else
            return mpi==nil
        end
    end

    local function placed(clip,entry,anchor)
        local first=anchor+entry.offset
        return clip:GetStart()==first and match_clip(clip,entry) and clip:GetEnd()==first+clip:GetDuration()
    end

    function T.detect_existing(t,tpl,mappedVideos,freezeVideoTrack,videoMaxEnd,durationFrames)
        if not videoMaxEnd then return {mode='full'} end
        local vCount=tonumber(t:GetTrackCount('video')) or 0
        local aCount=tonumber(t:GetTrackCount('audio')) or 0
        local trackItemsCache={video={},audio={}}
        local function cached_items(kind,tr)
            local byTrack=trackItemsCache[kind]
            if not byTrack[tr] then byTrack[tr]=items(t,kind,tr) end
            return byTrack[tr]
        end

        -- Prefer a clip backed by real MediaPoolItem as the anchor probe; fallback to first mapped video item.
        local probe=mappedVideos[1]
        for _,mv in ipairs(mappedVideos) do if mv.hasMedia then probe=mv;break end end

        local tailThreshold=videoMaxEnd-math.max(tpl.videoDurationFrames,durationFrames)-48
        local candidateAnchors,seenAnchors={},{}
        if probe.targetTrack<=vCount then
            for _,clip in ipairs(cached_items('video',probe.targetTrack)) do
                if clip:GetEnd()>=tailThreshold and match_clip(clip,probe) then
                    local anchor=clip:GetStart()-probe.offset
                    if not seenAnchors[anchor] then
                        seenAnchors[anchor]=true
                        candidateAnchors[#candidateAnchors+1]=anchor
                    end
                end
            end
        end

        if #candidateAnchors==0 then
            -- Check for partial template remnants near the very tail.
            for _,mv in ipairs(mappedVideos) do
                if mv.hasMedia and mv.targetTrack<=vCount then
                    for _,clip in ipairs(cached_items('video',mv.targetTrack)) do
                        if clip:GetEnd()>=videoMaxEnd-tpl.videoDurationFrames and match_clip(clip,mv) then
                            error('检测到片尾存在不完整的模板素材（'..mv.name..'），请核对清理后再执行。')
                        end
                    end
                end
            end
            return {mode='full'}
        end

        local completeAnchors={}
        for _,anchor in ipairs(candidateAnchors) do
            local allVideoMatch,matchedEnd=true,anchor
            for _,mv in ipairs(mappedVideos) do
                if mv.targetTrack>vCount then allVideoMatch=false;break end
                local found=false
                for _,clip in ipairs(cached_items('video',mv.targetTrack)) do
                    if placed(clip,mv,anchor) then
                        matchedEnd=math.max(matchedEnd,clip:GetEnd())
                        found=true;break
                    end
                end
                if not found then allVideoMatch=false;break end
            end
            if allVideoMatch and matchedEnd>=videoMaxEnd then
                local matchedAudioTrack=nil
                if tpl.hasAudio then
                    for tr=1,aCount do
                        local complete=true
                        for _,aTpl in ipairs(tpl.audioItems) do
                            local found=false
                            for _,clip in ipairs(cached_items('audio',tr)) do
                                if placed(clip,aTpl,anchor) then found=true;break end
                            end
                            if not found then complete=false;break end
                        end
                        if complete then matchedAudioTrack=tr;break end
                    end
                end
                if not tpl.hasAudio or matchedAudioTrack then
                    completeAnchors[#completeAnchors+1]={anchor=anchor,audioTrack=matchedAudioTrack}
                end
            end
        end

        if #completeAnchors>1 then
            error('片尾检测到多组相同模板片段，无法唯一判断，请人工核对后再执行。')
        elseif #completeAnchors==0 then
            error('检测到片尾存在不完整的模板片段（缺少部分视频层或音效），请人工核对清理后再执行。')
        end

        local hit=completeAnchors[1]
        local freezeStart=hit.anchor+tpl.videoCoverStartOffset
        local freezeEnd=freezeStart+durationFrames
        if freezeVideoTrack<=vCount then
            local existingFreeze=track_overlaps(t,'video',freezeVideoTrack,freezeStart,freezeEnd)
            if #existingFreeze>0 then
                for _,clip in ipairs(existingFreeze) do
                    if clip:GetStart()==freezeStart and clip:GetEnd()==freezeEnd then
                        error('片尾已存在完整定格画面与模板，请勿重复生成。')
                    end
                end
                error('目标冻结轨 V'..freezeVideoTrack..' 在已有模板区间内已被其他素材占用，请人工核对。')
            end
        end
        return {
            mode='fill_freeze',
            baseFrame=hit.anchor,
            matchedAudioTrack=hit.audioTrack
        }
    end

    -- Keep the original template in its own clock for checking the temporary
    -- copy. Map shared edit points once relative to the anchor, so adjacent
    -- clips cannot drift apart and the episode's timecode origin never scales.
    local function project_template(source,fps,shift)
        local function frame(n)
            local rounded=math.floor(math.abs(n)*fps/source.fps+0.5)
            return n<0 and -rounded or rounded
        end
        local tpl={
            videoItems={},audioItems={},hasAudio=source.hasAudio,
            minTemplateVideoTrack=source.minTemplateVideoTrack,
            videoStartOffset=frame(source.videoStartOffset),videoEndOffset=frame(source.videoEndOffset),
            videoCoverStartOffset=frame(source.videoCoverStartOffset),videoCoverEndOffset=frame(source.videoCoverEndOffset),
            audioOffsetFrames=source.hasAudio and frame(source.audioOffsetFrames)+shift or 0,
            audioEndOffset=source.hasAudio and frame(source.audioEndOffset)+shift or 0
        }
        tpl.videoDurationFrames=tpl.videoCoverEndOffset-tpl.videoCoverStartOffset
        tpl.videoDurationSeconds=tpl.videoDurationFrames/fps
        tpl.audioLeadFrames=math.max(0,-tpl.audioOffsetFrames)
        tpl.audioLimit=tpl.audioEndOffset
        local combined=source.hasAudio and shift==0
        for _,item in ipairs(source.items) do
            local audio=item.kind=='audio'
            local delta=audio and shift or 0
            local first,last=frame(item.offset)+delta,frame(item.endOffset)+delta
            assert(last>first,'模板片段「'..item.name..'」换算后不足一帧，请延长该片段再执行')
            -- A native paste can snap the duration or both edges relative to
            -- the clipboard start. Accept only those calculated integer lengths
            -- at the exact planned start, never a blanket +/- one frame window.
            local alternate=nil
            if source.fps~=fps then
                local groupStart=audio and source.audioOffsetFrames or source.videoStartOffset
                if combined then groupStart=math.min(source.videoStartOffset,source.audioOffsetFrames) end
                local function allow(length)
                    if length>0 and math.abs(length-(last-first))==1 then alternate=length end
                end
                allow(frame(item.duration))
                if frame(groupStart)+frame(item.offset-groupStart)+delta==first then
                    allow(frame(item.endOffset-groupStart)-frame(item.offset-groupStart))
                end
            end
            local limit=math.max(last,first+(alternate or 0))
            if audio then tpl.audioLimit=math.max(tpl.audioLimit,limit) end
            local group=audio and tpl.audioItems or tpl.videoItems
            group[#group+1]={
                key=item.key,kind=item.kind,track=item.track,name=item.name,
                offset=first,endOffset=last,duration=last-first,pasteDuration=alternate,endLimit=limit,
                hasMedia=item.hasMedia,mediaId=item.mediaId,filePath=item.filePath,isAdjustment=item.isAdjustment
            }
        end
        return tpl
    end

    function T.plan_preview(p,t,fps,baseline,cfg,manualSeconds)
        local clock=M.timeline_clock(t,fps)
        assert(type(cfg)=='table' and cfg.enabled==true,'模板配置无效')
        assert(tostring(cfg.timelineId or '')~='','请先在“当前帧接片尾”中选择一条片尾模板时间线')
        local source=T.inspect_template(p,cfg.timelineId,{anchorKey=cfg.anchorKey,readFlags=false})
        assert(norm_id(t:GetUniqueId())~=source.rawId,'不能在模板时间线自身上执行片尾定格')
        if #source.issues>0 then error(source.issues[1]) end
        local shift=tonumber(cfg.audioShiftFrames or 0)
        assert(shift and shift%1==0 and math.abs(shift)<=9999,'音效微调须为 -9999 至 9999 的整数帧')
        local tpl=project_template(source,fps,shift)

        local freezeVideoTrack=tonumber(cfg.freezeVideoTrack or 1)
        assert(freezeVideoTrack and freezeVideoTrack>=1 and freezeVideoTrack==math.floor(freezeVideoTrack) and freezeVideoTrack<=32,'目标冻结视频轨须为 1–32 的整数')
        local vCount=tonumber(t:GetTrackCount('video')) or 0
        assert(freezeVideoTrack<=vCount,'当前时间线仅有 '..vCount..' 条视频轨，不存在目标轨道 V'..freezeVideoTrack)
        M.require_writable_track(t,'video',freezeVideoTrack)

        local durationMode=tostring(cfg.durationMode or 'template')
        local durationFrames
        if durationMode=='manual' then
            local seconds=tonumber(manualSeconds or 2)
            assert(seconds and seconds==seconds and seconds>=0.1 and seconds<=3600,'定格时长须为 0.1 至 3600 秒')
            durationFrames=math.max(1,math.floor(seconds*fps+0.5))
        else
            durationMode='template'
            durationFrames=tpl.videoDurationFrames
        end

        local videoTrackShift=0
        if tpl.minTemplateVideoTrack<=freezeVideoTrack then
            videoTrackShift=freezeVideoTrack-tpl.minTemplateVideoTrack+1
        end
        local mappedVideos=tpl.videoItems
        for _,v in ipairs(mappedVideos) do
            v.sourceTrack=v.track
            v.targetTrack=v.track+videoTrackShift
        end

        local videoMaxEnd=nil
        for _,entry in pairs(baseline) do
            if entry.kind=='video' and (not videoMaxEnd or entry.finish>videoMaxEnd) then
                videoMaxEnd=entry.finish
            end
        end
        assert(videoMaxEnd,'当前时间线没有视频片段，无法定位片尾基准位置')

        local detection=T.detect_existing(t,tpl,mappedVideos,freezeVideoTrack,videoMaxEnd,durationFrames)
        local mode=detection.mode
        local baseFrame=mode=='fill_freeze' and detection.baseFrame or videoMaxEnd
        local freezeStart=baseFrame+tpl.videoCoverStartOffset
        local freezeEnd=freezeStart+durationFrames
        assert(freezeStart>=t:GetStartFrame(),'冻结画面起始位置早于时间线起点')

        local videoTracksToCreate=0
        local audioPlan=nil
        local audioStart,audioEnd=nil,nil
        local expectedNewClips=1

        if mode=='full' then
            local freezeHits=track_overlaps(t,'video',freezeVideoTrack,freezeStart,freezeEnd)
            assert(#freezeHits==0,'目标冻结轨 V'..freezeVideoTrack..' 在 '..clock.at(freezeStart)..' 位置已有素材，无法插入')

            local maxNeededVTrack=freezeVideoTrack
            for _,mv in ipairs(mappedVideos) do
                if mv.targetTrack>maxNeededVTrack then maxNeededVTrack=mv.targetTrack end
                if mv.targetTrack<=vCount then
                    M.require_writable_track(t,'video',mv.targetTrack)
                    local hits=track_overlaps(t,'video',mv.targetTrack,baseFrame+mv.offset,baseFrame+mv.endLimit)
                    assert(#hits==0,'模板目标视频轨 V'..mv.targetTrack..' 在目标区间存在已有素材，请检查时间线')
                end
            end
            if maxNeededVTrack>vCount then videoTracksToCreate=maxNeededVTrack-vCount end
            expectedNewClips=expectedNewClips+#mappedVideos

            if tpl.hasAudio then
                audioStart=baseFrame+tpl.audioOffsetFrames
                audioEnd=baseFrame+tpl.audioEndOffset
                assert(audioStart>=t:GetStartFrame(),'片尾音效提前进入位置（'..audioStart..'）早于时间线起点（'..t:GetStartFrame()..'），无法插入')
                audioPlan=T.resolve_audio_target(t,cfg,audioStart,baseFrame+tpl.audioLimit)
                expectedNewClips=expectedNewClips+#tpl.audioItems
            end
        else
            -- Mode B: existing template remains untouched; keep track info for preview.
            if tpl.hasAudio and detection.matchedAudioTrack then
                audioStart=baseFrame+tpl.audioOffsetFrames
                audioEnd=baseFrame+tpl.audioEndOffset
                audioPlan={
                    mode='existing',
                    trackIndex=detection.matchedAudioTrack,
                    trackName=tostring(t:GetTrackName('audio',detection.matchedAudioTrack) or ('音频 '..detection.matchedAudioTrack)),
                    willCreate=false,createCount=0,createNames={},
                    label='A'..detection.matchedAudioTrack..'（已有模板音效，不重复插入）'
                }
            end
        end

        local expectedEnd=math.max(tonumber(t:GetEndFrame()) or 0,freezeEnd)
        if mode=='full' then
            expectedEnd=math.max(expectedEnd,baseFrame+tpl.videoEndOffset)
            if audioEnd then expectedEnd=math.max(expectedEnd,audioEnd) end
        end

        return {
            mode=mode,
            modeLabel=mode=='fill_freeze' and '已有模板，仅补冻结画面' or '全自动生成片尾（定格 + 模板）',
            template=tpl,sourceTemplate=source,targetFps=fps,
            templateId=source.id,
            templateRawId=source.rawId,
            templateName=source.name,
            freezeVideoTrack=freezeVideoTrack,
            videoTrackShift=videoTrackShift,
            combined=mode=='full' and tpl.hasAudio and shift==0,
            videoTracksToCreate=videoTracksToCreate,
            mappedVideos=mappedVideos,
            durationMode=durationMode,
            durationFrames=durationFrames,
            baseFrame=baseFrame,
            origin=clock.origin,displayOffset=clock.offset,baseTimecode=clock.at(baseFrame),
            freezeStart=freezeStart,
            freezeEnd=freezeEnd,
            freezeStartTimecode=clock.at(freezeStart),
            audioStart=audioStart,
            audioEnd=audioEnd,
            audioStartTimecode=audioStart and clock.at(audioStart) or '',
            audioPlan=audioPlan,
            audioRoles=cfg.audioRoles,originalAudioTracks=t:GetTrackCount('audio'),
            expectedNewClips=expectedNewClips,
            expectedEnd=expectedEnd,
            expectedEndTimecode=clock.at(expectedEnd),
            minVideoOffset=tpl.videoStartOffset,
            audioOffsetFrames=tpl.audioOffsetFrames
        }
    end

    -- Ensure target timeline is active and return fresh handle.
    local function activate_timeline(p,targetRawId,label)
        local cur=p:GetCurrentTimeline()
        if cur and norm_id(cur:GetUniqueId())==targetRawId then return cur end
        local target=assert(T.find_timeline(p,targetRawId),'时间线已不存在：'..tostring(label or targetRawId))
        assert(p:SetCurrentTimeline(target)==true,'无法切换到时间线：'..tostring(label or targetRawId))
        cur=p:GetCurrentTimeline()
        assert(cur and norm_id(cur:GetUniqueId())==targetRawId,'时间线切换未确认：'..tostring(label or targetRawId))
        return cur
    end

    local function create_temp_duplicate(p,tplRawId,suffix)
        local tpl=assert(T.find_timeline(p,tplRawId),'原模板时间线已不存在，无法复制模板')
        local origFolder=p:GetMediaPool():GetCurrentFolder()
        local name='__xiaolu_tpl_tmp_'..suffix..'_'..tostring(os.time())
        assert(p:SetCurrentTimeline(tpl)==true,'无法切换到模板时间线以生成临时副本')
        local dup=assert(tpl:DuplicateTimeline(name),'无法复制模板时间线临时副本')
        if origFolder then pcall(function() p:GetMediaPool():SetCurrentFolder(origFolder) end) end
        return dup,raw_id(dup)
    end

    function T.cleanup_temp(p,tempIds,restoreRawId,tempFiles)
        if restoreRawId then pcall(function() activate_timeline(p,restoreRawId,'原时间线') end) end
        if type(tempIds)=='table' and #tempIds>0 then
            local pool=p:GetMediaPool()
            local toDelete={}
            for _,tid in ipairs(tempIds) do
                local tl=T.find_timeline(p,tid)
                if tl then toDelete[#toDelete+1]=tl end
            end
            if #toDelete>0 then pcall(function() pool:DeleteTimelines(toDelete) end) end
        end
        if type(tempFiles)=='table' then
            for _,fp in ipairs(tempFiles) do pcall(os.remove,fp) end
        end
    end

    local function check_target_clock(t,plan)
        assert(M.fps(t:GetSetting('timelineFrameRate'))==plan.targetFps,'目标时间线帧率已变化，请重新预览')
        local clock=M.timeline_clock(t,plan.targetFps)
        assert(clock.origin==plan.origin and clock.offset==plan.displayOffset,'目标时间线起点或时间码已变化，请重新预览')
        return clock
    end
    local function check_audio_destination(t,plan)
        check_target_clock(t,plan)
        local index=plan.audioPlan.trackIndex
        M.require_writable_track(t,'audio',index)
        local name=t:GetTrackName('audio',index)
        assert(name==plan.audioPlan.trackName,'目标音轨已改名或移动，请重新预览')
        assert(M.audio_role(name,index,plan.audioRoles)~='对白','目标音轨为对白轨，请重新预览')
        assert(#track_overlaps(t,'audio',index,plan.audioStart,plan.baseFrame+plan.template.audioLimit)==0,'A'..index..' 目标时间范围存在素材')
    end
    local function ensure_audio_destination(t,plan)
        -- Create target audio track(s) on target timeline if planned.
        local aPlan=plan.audioPlan
        assert(t:GetTrackCount('audio')==plan.originalAudioTracks,'音轨数量已变化，请重新预览')
        if aPlan.willCreate then
            for _,newName in ipairs(aPlan.createNames) do
                assert(t:AddTrack('audio','stereo')==true,'无法新建片尾专用音轨：'..newName)
                local idx=tonumber(t:GetTrackCount('audio'))
                assert(t:SetTrackName('audio',idx,newName)==true,'无法命名新建音轨：'..newName)
                assert(t:GetTrackName('audio',idx)==newName,'新建音轨名称回读不一致：'..newName)
                M.require_writable_track(t,'audio',idx)
            end
        end
        -- Re-verify audio target is enabled, unlocked, and conflict-free right before copy.
        assert(aPlan.trackIndex<=t:GetTrackCount('audio'),'目标音轨数量未到位')
        check_audio_destination(t,plan)
    end

    local function align_audio_track(dup,tpl,dstTr)
        local srcTr=tpl.sourceAudioTrack
        if dstTr>srcTr then
            for _=1,(dstTr-srcTr) do
                assert(dup:AddTrack('audio',{index=1,audioType=tpl.sourceAudioSubType})==true,'无法在临时副本对齐目标音轨')
            end
        elseif dstTr<srcTr then
            for _=1,(srcTr-dstTr) do
                assert(dup:DeleteTrack('audio',1)==true,'无法在临时副本上移目标音轨')
            end
        end
        assert(#items(dup,'audio',dstTr)==#tpl.audioItems,'临时副本音频轨道对齐失败')
        M.require_writable_track(dup,'audio',dstTr)
    end

    -- Select All operates on the live duplicate. Its clips are still in
    -- source frames even when the destination uses a different frame rate.
    local function verify_copy_source(dup,plan,video,audio)
        local source=plan.sourceTemplate
        assert(M.fps(dup:GetSetting('timelineFrameRate'))==source.fps,'模板时间线帧率已变化，请重新预览')
        local expected={video={},audio={},subtitle={}}
        for _,clip in ipairs(source.items) do
            if (clip.kind=='video' and video) or (clip.kind=='audio' and audio) then
                local tr=clip.kind=='audio' and plan.audioPlan.trackIndex or clip.track+plan.videoTrackShift
                local byTrack=expected[clip.kind]
                byTrack[tr]=byTrack[tr] or {}
                byTrack[tr][clip.index]=clip
            end
        end
        local origin=dup:GetStartFrame()
        for _,kind in ipairs({'video','audio','subtitle'}) do
            for tr=1,dup:GetTrackCount(kind) do
                local live=items(dup,kind,tr)
                local planned=expected[kind][tr] or {}
                assert(#live==#planned,'临时模板内容与预览不一致，请核对模板后重试')
                for i,clip in ipairs(live) do
                    local entry=planned[i]
                    assert(clip:GetStart()-origin==entry.start and match_clip(clip,entry),'临时模板素材或位置已变化，请重新预览')
                end
                expected[kind][tr]=nil
            end
            assert(not next(expected[kind]),'临时模板轨道缺失，请重新预览')
        end
    end

    local function combined_targets(plan)
        local targets={video={},audio={[plan.audioPlan.trackIndex]=true}}
        for _,v in ipairs(plan.mappedVideos) do targets.video[v.targetTrack]=true end
        return targets
    end
    local function protect_combined_tracks(t,s)
        local targets=combined_targets(s.templatePlan)
        s.combinedLocks={}
        for _,kind in ipairs({'audio','video'}) do
            for tr=1,t:GetTrackCount(kind) do
                if not targets[kind][tr] and not M.track_flags(t,kind,tr).locked then
                    s.combinedLocks[#s.combinedLocks+1]={kind=kind,track=tr}
                    assert(t:SetTrackLock(kind,tr,true) and t:GetIsTrackLocked(kind,tr)==true,'无法保护片尾以外的轨道，已停止粘贴')
                end
            end
        end
    end
    local function check_video_destination(t,plan)
        for _,mv in ipairs(plan.mappedVideos) do
            M.require_writable_track(t,'video',mv.targetTrack)
            assert(#track_overlaps(t,'video',mv.targetTrack,plan.baseFrame+mv.offset,plan.baseFrame+mv.endLimit)==0,'模板目标视频轨 V'..mv.targetTrack..' 出现占用')
        end
    end
    function T.check_combined_destination(t,s)
        local plan=s.templatePlan
        check_video_destination(t,plan)
        check_audio_destination(t,plan)
        local targets=combined_targets(plan)
        for _,kind in ipairs({'audio','video'}) do
            for tr=1,t:GetTrackCount(kind) do
                assert(targets[kind][tr] or t:GetIsTrackLocked(kind,tr)==true,'轨道锁定状态已变化，请重新预览')
            end
        end
        assert(t:GetCurrentTimecode()==s.templatePasteTimecode,'模板粘贴前播放头已移动，请重新预览')
    end

    function T.restore_combined_tracks(t,s)
        for i=#(s.combinedLocks or {}),1,-1 do
            local lock=s.combinedLocks[i]
            if t:GetIsTrackLocked(lock.kind,lock.track) then
                assert(t:SetTrackLock(lock.kind,lock.track,false) and t:GetIsTrackLocked(lock.kind,lock.track)==false,'模板粘贴后无法恢复轨道锁定状态')
            end
            table.remove(s.combinedLocks,i)
        end
    end

    function T.prepare_video_copy(p,s)
        local plan=s.templatePlan
        local t=activate_timeline(p,s.timelineId,'原时间线')
        -- Ensure target timeline has enough video tracks before copy/paste.
        if plan.videoTracksToCreate>0 then
            for _=1,plan.videoTracksToCreate do
                assert(t:AddTrack('video')==true,'无法补建模板所需视频轨')
            end
        end
        if plan.combined then ensure_audio_destination(t,plan) end
        local dup,dupId=create_temp_duplicate(p,plan.templateRawId,'v')
        s.tempTimelines[#s.tempTimelines+1]=dupId
        activate_timeline(p,dupId,'临时模板视频副本')

        if plan.combined then
            align_audio_track(dup,plan.sourceTemplate,plan.audioPlan.trackIndex)
        else
            local audioClips={}
            for tr=1,dup:GetTrackCount('audio') do
                for _,clip in ipairs(items(dup,'audio',tr)) do audioClips[#audioClips+1]=clip end
            end
            if #audioClips>0 then assert(dup:DeleteClips(audioClips,false)==true,'无法清理临时副本音轨') end
        end

        for _=1,plan.videoTrackShift do
            assert(dup:AddTrack('video',{index=1})==true,'无法对齐模板视频轨层')
        end
        for tr=1,(dup:GetTrackCount('video') or 0) do
            if #items(dup,'video',tr)>0 then
                M.require_writable_track(dup,'video',tr)
            end
        end
        -- Verify live template items match planned signature before copying.
        assert(dup:GetTrackCount('video')>=plan.freezeVideoTrack,'临时模板轨道数不足')
        verify_copy_source(dup,plan,true,plan.combined)
        local pasteAt=plan.baseFrame+plan.minVideoOffset
        if plan.combined then
            pasteAt=math.min(pasteAt,plan.audioStart)
        end
        s.expectedTimelineId=dupId
        return {
            combined=plan.combined,
            pastePlayhead=pasteAt,
            pasteTimecode=tc(pasteAt+plan.displayOffset,s.fps),
            expectedCount=#plan.mappedVideos+(plan.combined and #plan.template.audioItems or 0)
        }
    end

    function T.before_paste_video(p,s)
        local plan=s.templatePlan
        local t=activate_timeline(p,s.timelineId,'目标时间线')
        s.expectedTimelineId=s.timelineId
        local clock=check_target_clock(t,plan)
        check_video_destination(t,plan)
        local pasteAt=plan.baseFrame+plan.minVideoOffset
        if plan.combined then
            check_audio_destination(t,plan)
            pasteAt=math.min(pasteAt,plan.audioStart)
            protect_combined_tracks(t,s)
        end
        local timecode=clock.at(pasteAt)
        assert(t:SetCurrentTimecode(timecode)==true and t:GetCurrentTimecode()==timecode,'无法定位模板视频粘贴位置')
        s.templatePasteTimecode=timecode
        return {pasteTimecode=timecode}
    end

    function T.check_video_pasted(t,s,strict)
        local plan=s.templatePlan
        local foundMap={}
        local matchedCount=0
        for _,mv in ipairs(plan.mappedVideos) do
            local hit=nil
            for _,clip in ipairs(items(t,'video',mv.targetTrack)) do
                local cid=raw_id(clip)
                if not s.baseline[cid] and cid~=raw_id(s.copy.clip) then
                    if placed(clip,mv,plan.baseFrame) then
                        hit=clip;break
                    end
                end
            end
            if hit then matchedCount=matchedCount+1;foundMap[raw_id(hit)]=hit:GetEnd() end
            if strict then assert(hit,'模板视频层未在 V'..mv.targetTrack..' 到位：'..mv.name) end
        end
        if not strict then return matchedCount==#plan.mappedVideos end
        -- Ensure no stray video clips appeared outside baseline, frozen copy, and template videos.
        for tr=1,(t:GetTrackCount('video') or 0) do
            for _,clip in ipairs(items(t,'video',tr)) do
                local cid=raw_id(clip)
                if not s.baseline[cid] and cid~=raw_id(s.copy.clip) and not foundMap[cid] then
                    error('粘贴模板视频后出现非预期片段：V'..tr..' '..tostring(clip:GetName()))
                end
            end
        end
        if s.templateVideoIds then
            for key,last in pairs(s.templateVideoIds) do assert(foundMap[key]==last,'模板视频复核时发生变化') end
        end
        s.templateVideoIds=foundMap
        return true
    end

    local function collect_source_folders(pool,preferredIds,allIdsKnown)
        local okRoot,root=pcall(function() return pool and pool:GetRootFolder() end)
        if not okRoot or not root then return {} end
        local preferred,rest,seen={},{},{}
        local remaining=0
        for _ in pairs(preferredIds) do remaining=remaining+1 end
        local function complete() return allIdsKnown and remaining==0 end
        local function scan(folder)
            if not folder or seen[folder] then return end
            seen[folder]=true
            local matched=false
            local okClips,clips=pcall(function() return folder:GetClipList() end)
            if okClips and type(clips)=='table' then
                for _,clip in ipairs(clips) do
                    local okId,uid=pcall(function() return clip:GetUniqueId() end)
                    local key=okId and norm_id(uid)
                    if preferredIds[key] then
                        matched=true
                        preferredIds[key]=nil
                        remaining=remaining-1
                        if complete() then break end
                    end
                end
            end
            if matched then preferred[#preferred+1]=folder else rest[#rest+1]=folder end
            if complete() then return end
            local okSub,subs=pcall(function() return folder:GetSubFolderList() end)
            if okSub and type(subs)=='table' then
                for _,sub in ipairs(subs) do
                    scan(sub)
                    if complete() then break end
                end
            end
        end
        scan(root)
        if not complete() then
            for _,folder in ipairs(rest) do preferred[#preferred+1]=folder end
        end
        return preferred
    end

    local function delete_trailing_tracks(tl,kind,keepCount)
        if type(tl.DeleteTrack)~='function' then return end
        local total=tonumber(tl:GetTrackCount(kind)) or 0
        for tr=total,keepCount+1,-1 do
            assert(tl:DeleteTrack(kind,tr)==true,'无法清理临时副本多余轨道')
        end
    end

    local function parent_dir(path)
        local clean=tostring(path or ''):gsub('[/\\]+$','')
        return clean:match('^(.*)[/\\][^/\\]+$') or ''
    end

    local function temp_aaf_path(s)
        local base=tostring(s.path or '')
        if base~='' then return (base:gsub('%.otio$','-audio.aaf')) end
        local tmp=os.getenv('TEMP') or os.getenv('TMP') or '.'
        return tmp..'\\xiaolu_tpl_audio_'..tostring(os.time())..'.aaf'
    end

    function T.prepare_audio_copy(p,s,getResolve)
        local timings={}
        local last=M.sync_milliseconds()
        local function mark(name)
            local now=M.sync_milliseconds()
            timings[name]=now-last
            last=now
        end
        local plan=s.templatePlan
        local tpl=plan.sourceTemplate
        assert(tpl.hasAudio and plan.audioPlan,'当前模板无需复制音频')
        local t=activate_timeline(p,s.timelineId,'目标时间线')
        s.expectedTimelineId=s.timelineId
        local dstOrigin=check_target_clock(t,plan).origin

        local aPlan=plan.audioPlan
        ensure_audio_destination(t,plan)
        local targetAudioCount=tonumber(t:GetTrackCount('audio')) or 0
        mark('destinationMs')

        local dup,dupId=create_temp_duplicate(p,plan.templateRawId,'a')
        s.tempTimelines[#s.tempTimelines+1]=dupId
        activate_timeline(p,dupId,'临时模板音频副本')
        mark('duplicateMs')

        -- Remove all video clips and trailing empty tracks so the audio payload targets dstTr cleanly.
        -- Delete surplus video tracks together with their clips on this private
        -- duplicate. Older hosts may require the track to be empty first.
        if type(dup.DeleteTrack)=='function' then
            for tr=dup:GetTrackCount('video'),2,-1 do
                if not dup:DeleteTrack('video',tr) then
                    assert(dup:GetTrackCount('video')==tr,'临时副本视频轨数量异常')
                    local clips=items(dup,'video',tr)
                    assert(#clips>0 and dup:DeleteClips(clips,false)==true and dup:DeleteTrack('video',tr)==true,'无法清理临时副本多余视频轨')
                end
            end
        end
        local videoClips={}
        for tr=1,dup:GetTrackCount('video') do
            for _,clip in ipairs(items(dup,'video',tr)) do videoClips[#videoClips+1]=clip end
        end
        if #videoClips>0 then assert(dup:DeleteClips(videoClips,false)==true,'无法清理临时副本视频轨') end

        local srcTr=tpl.sourceAudioTrack
        local dstTr=aPlan.trackIndex
        delete_trailing_tracks(dup,'audio',srcTr)
        align_audio_track(dup,tpl,dstTr)
        verify_copy_source(dup,plan,false,true)
        mark('alignTracksMs')

        local minTplAudioStart=nil
        local preferredIds={}
        local allIdsKnown=true
        for _,entry in ipairs(tpl.audioItems) do
            if not minTplAudioStart or entry.start<minTplAudioStart then minTplAudioStart=entry.start end
            if entry.mediaId~='' then preferredIds[entry.mediaId]=true else allIdsKnown=false end
        end
        local insertOffset=(plan.audioStart-dstOrigin)-(minTplAudioStart or 0)
        local resolve=type(getResolve)=='function' and getResolve() or nil
        -- AAF insertWithOffset mixes source and target frame numbers. Use the
        -- existing timecode-positioned clipboard path across different rates.
        local canNativeAaf=tpl.fps==plan.targetFps and resolve and resolve.EXPORT_AAF~=nil and resolve.EXPORT_AAF_NEW~=nil
            and type(dup.Export)=='function' and type(t.ImportIntoTimeline)=='function' and insertOffset>=0

        if canNativeAaf then
            local aafPath=temp_aaf_path(s)
            s.tempFiles=s.tempFiles or {}
            s.tempFiles[#s.tempFiles+1]=aafPath
            local okExp=dup:Export(aafPath,resolve.EXPORT_AAF,resolve.EXPORT_AAF_NEW)
            mark('exportAafMs')
            if okExp==true then
                T.cleanup_temp(p,s.tempTimelines,s.timelineId)
                s.tempTimelines={}
                t=activate_timeline(p,s.timelineId,'目标时间线')
                s.expectedTimelineId=s.timelineId
                mark('restoreMs')
                local folders=collect_source_folders(p:GetMediaPool(),preferredIds,allIdsKnown)
                mark('sourceFoldersMs')
                local opts={
                    insertAdditionalTracks=false,
                    insertWithOffset=tc(insertOffset,s.fps),
                    autoImportSourceClipsIntoMediaPool=false,
                    sourceClipsFolders=folders
                }
                check_audio_destination(t,plan)
                t:ImportIntoTimeline(aafPath,opts)
                mark('importAafMs')
                if not T.check_audio_pasted(t,s,false) then
                    local hasExtra=false
                    for tr=1,(t:GetTrackCount('audio') or 0) do
                        for _,clip in ipairs(items(t,'audio',tr)) do
                            if not s.baseline[raw_id(clip)] then hasExtra=true;break end
                        end
                        if hasExtra then break end
                    end
                    local fallbackDir=parent_dir(tpl.audioItems[1] and tpl.audioItems[1].filePath)
                    if not hasExtra and fallbackDir~='' then
                        check_audio_destination(t,plan)
                        t:ImportIntoTimeline(aafPath,{
                            insertAdditionalTracks=false,
                            insertWithOffset=tc(insertOffset,s.fps),
                            autoImportSourceClipsIntoMediaPool=true,
                            sourceClipsPath=fallbackDir
                        })
                    end
                end
                T.cleanup_temp(p,nil,nil,s.tempFiles)
                s.tempFiles={}
                assert(tonumber(t:GetTrackCount('audio'))==targetAudioCount,'导入片尾音效后音轨数量发生非预期变化')
                T.check_audio_pasted(t,s,true)
                mark('verifyAndCleanupMs')
                return {
                    timings=timings,
                    applied=true,
                    method='native_aaf',
                    pastePlayhead=plan.audioStart,
                    pasteTimecode=tc(plan.audioStart+plan.displayOffset,s.fps),
                    targetTrack=dstTr,
                    targetTrackName=aPlan.trackName
                }
            end
            T.cleanup_temp(p,nil,nil,s.tempFiles)
            s.tempFiles={}
        end

        s.expectedTimelineId=dupId
        return {
            timings=timings,
            applied=false,
            method='clipboard',
            pastePlayhead=plan.audioStart,
            pasteTimecode=tc(plan.audioStart+plan.displayOffset,s.fps),
            targetTrack=dstTr,
            targetTrackName=aPlan.trackName
        }
    end

    function T.before_paste_audio(p,s)
        local plan=s.templatePlan
        local t=activate_timeline(p,s.timelineId,'目标时间线')
        s.expectedTimelineId=s.timelineId
        local aPlan=plan.audioPlan
        check_audio_destination(t,plan)
        local timecode=tc(plan.audioStart+plan.displayOffset,s.fps)
        assert(t:SetCurrentTimecode(timecode)==true and t:GetCurrentTimecode()==timecode,'无法定位片尾音效粘贴位置')
        return {pasteTimecode=timecode}
    end

    local function audio_transition_edge(clip,matched)
        local name=tostring(clip:GetName() or ''):lower():gsub('[%s()]','')
        local level=name:match('^crossfade([+-]?%d+)db$') or name:match('^交叉淡变([+-]?%d+)db$')
        if level~='0' and level~='+3' and level~='-3' then return nil end
        local ok,media=pcall(function() return clip:GetMediaPoolItem() end)
        if not ok or media then return nil end
        local first,last=tonumber(clip:GetStart()),tonumber(clip:GetEnd())
        if not first or not last or first>=last then return nil end
        for _,range in ipairs(matched) do
            if first>=range.first and last<=range.last then
                if first==range.first then return first end
                if last==range.last then return last end
            end
        end
        for i=1,#matched-1 do
            local left,right=matched[i],matched[i+1]
            if left.last==right.first and left.first<=first and first<left.last and
                right.first<last and last<=right.last then return left.last end
        end
        return nil
    end

    function T.check_audio_pasted(t,s,strict)
        local plan=s.templatePlan
        local aPlan=plan.audioPlan
        local foundMap,matched={},{}
        local targetItems=items(t,'audio',aPlan.trackIndex)
        local matchedCount=0
        for _,aTpl in ipairs(plan.template.audioItems) do
            local targetStart=plan.baseFrame+aTpl.offset
            local hit=nil
            for _,clip in ipairs(targetItems) do
                local cid=raw_id(clip)
                if not s.baseline[cid] and not foundMap[cid] then
                    if placed(clip,aTpl,plan.baseFrame) then
                        hit=clip;break
                    end
                end
            end
            if hit then
                matchedCount=matchedCount+1
                foundMap[raw_id(hit)]=hit:GetEnd()
                matched[#matched+1]={first=targetStart,last=hit:GetEnd()}
                if not s.templateAudioId then s.templateAudioId=raw_id(hit) end
            end
            if strict then assert(hit,'片尾音效未在 A'..aPlan.trackIndex..'（'..aPlan.trackName..'）准确到位：'..aTpl.name) end
        end
        if not strict then return matchedCount==#plan.template.audioItems end
        table.sort(matched,function(a,b) return a.first<b.first end)
        local transitionIds,transitionEdges={},{}
        for tr=1,(t:GetTrackCount('audio') or 0) do
            for _,clip in ipairs(tr==aPlan.trackIndex and targetItems or items(t,'audio',tr)) do
                local cid=raw_id(clip)
                if not s.baseline[cid] and not foundMap[cid] then
                    local edge=tr==aPlan.trackIndex and audio_transition_edge(clip,matched)
                    if not edge or transitionEdges[edge] then
                        error('粘贴片尾音效后出现非预期音频片段：A'..tr..' '..tostring(clip:GetName()))
                    end
                    transitionIds[cid]=true
                    transitionEdges[edge]=true
                end
            end
        end
        if s.templateAudioIds then
            for key,last in pairs(s.templateAudioIds) do assert(foundMap[key]==last,'模板音效复核时发生变化') end
        end
        s.templateAudioIds=foundMap
        s.templateAudioTransitionIds=transitionIds
        return true
    end

    T.match_clip=match_clip
    T.track_overlaps=track_overlaps
    T.norm_id=norm_id
    T.raw_id=raw_id
    return T
end
