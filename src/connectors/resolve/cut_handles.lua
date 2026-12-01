-- One preview is owned by this bridge instance. A disconnect invalidates its write token.
return function(M,Q)
    local session
    local function uid(o)
        local value=o and o:GetUniqueId()
        assert(type(value)=='string' and value~='','无法确认对象身份')
        return value
    end
    local function packed(v)
        if type(v)~='table' then return M.json(v) end
        local keys,parts={},{}
        for k in pairs(v) do if k~='__flags' then keys[#keys+1]=k end end
        table.sort(keys,function(a,b) return tostring(a)<tostring(b) end)
        for _,k in ipairs(keys) do parts[#parts+1]=M.json(tostring(k))..':'..packed(v[k]) end
        return '{'..table.concat(parts,',')..'}'
    end
    local function snapshot(t,withIds,skip)
        local tracks={}
        for _,kind in ipairs({'video','audio','subtitle'}) do
            for i=1,Q.integer(t:GetTrackCount(kind),'轨道数') do
                local flags=M.track_flags(t,kind,i)
                local rows={}
                for _,v in ipairs(Q.ranges(t,kind,i)) do
                    local c=v.clip
                    if not skip or not skip[uid(c)] then
                        local m=c:GetMediaPoolItem()
                        rows[#rows+1]={withIds and uid(c) or '',v.start,v.finish,c:GetName(),m and uid(m) or '',
                            c:GetStart(true),c:GetEnd(true),c:GetSourceStartFrame(),c:GetSourceEndFrame(),c:GetClipEnabled()}
                    end
                end
                tracks[#tracks+1]={kind,i,t:GetTrackName(kind,i),flags.enabled,flags.locked,
                    kind=='audio' and t:GetTrackSubType(kind,i) or '',rows}
            end
        end
        return packed({t:GetStartFrame(),t:GetEndFrame(),t:GetStartTimecode(),t:GetSetting('timelineFrameRate'),t:GetMarkers(),tracks})
    end
    local function side(c,t,pad,percent)
        local m=c:GetMediaPoolItem()
        local path=assert(M.source_file(c),'仅支持可确认原文件的普通视频')
        assert(M.exists(path),'原文件无法读取')
        local props=m:GetClipProperty()
        local fps=M.fps(t:GetSetting('timelineFrameRate'))
        assert((fps==24 or fps==25) and M.fps(props.FPS)==fps,'首版仅支持素材与时间线同为 24 或 25 fps')
        assert(c:GetFusionCompCount()==0 and c:GetClipEnabled()==true and not c:GetColorGroup(),'含合成、调色组或停用状态')
        local src=Q.integer(c:GetSourceStartFrame(),'源入点')
        local len=Q.integer(c:GetEnd()-c:GetStart(),'可见帧数')
        local total=Q.integer(props.Frames,'源总帧数')
        local last=c:GetSourceEndFrame()
        assert(c:GetStart(true)==c:GetStart() and c:GetEnd(true)==c:GetEnd() and
            (last==src+len-1 or last==math.min(src+len,total-1)) and c:GetLeftOffset()==src and c:GetRightOffset()==total-src-len,
            '源区间与时间线区间不等长或非整帧')
        local w,h=tostring(props.Resolution):match('^(%d+)%s*[xX]%s*(%d+)$')
        local first=M.timecode_frame(props['Start TC'],fps)
        assert(w and tonumber(w)>0 and tonumber(h)>0 and src+len<=total,'源尺寸或帧范围不明')
        assert(pad>=1 and pad<len and percent>=1 and percent<100,'源帧数须小于片长，速度为 1–99%')
        local extra=math.floor(pad*100/percent)-pad
        assert(extra>=1,'当前源帧数和速度不足以留出一个完整余帧，请增加源帧数或降低速度')
        return {id=uid(c),media=uid(m),path=path,name=c:GetName(),width=tonumber(w),height=tonumber(h),
            first=first,source=src,length=len,total=total,start=c:GetStart(),pad=pad,speed=percent,extra=extra}
    end
    local function verify_group(group,linked)
        local members={}
        for _,item in ipairs(group) do local id=uid(item);assert(not members[id],'关联项身份重复');members[id]=true end
        for _,item in ipairs(group) do
            local peers=M.resolve_items(item:GetLinkedItems())
            assert(#peers==(linked and #group-1 or 0),'关联关系与预期不符，已停止试剪')
            local seen={}
            for _,peer in ipairs(peers) do
                local id=uid(peer)
                assert(id~=uid(item) and members[id] and not seen[id],'关联组包含额外片段，无法完整核对')
                seen[id]=true
            end
        end
    end
    local function audio_group(video)
        local group,ids,shape={video},{},{}
        for _,audio in ipairs(M.resolve_items(video:GetLinkedItems())) do
            local route=audio:GetTrackTypeAndIndex()
            assert(type(route)=='table' and route[1]=='audio','此关联组含其他画面或字幕；请在副本中保留单段画面与其原声的关联后再预览')
            group[#group+1]=audio;ids[#ids+1]=uid(audio)
            shape[#shape+1]=packed({route[2],audio:GetStart(true),audio:GetEnd(true),audio:GetSourceStartFrame(),
                audio:GetSourceEndFrame(),uid(audio:GetMediaPoolItem()),audio:GetName(),audio:GetClipEnabled(),audio:GetSourceAudioChannelMapping()})
        end
        if #group>1 then verify_group(group,true) end
        table.sort(ids);table.sort(shape)
        return group,ids,shape
    end
    local function pair_at(spans,cut)
        local left,right
        for _,v in ipairs(spans) do
            if v.finish==cut then if left then return nil,'切点左侧不唯一' end;left=v end
            if v.start==cut then if right then return nil,'切点右侧不唯一' end;right=v end
            if v.start<cut and v.finish>cut then return nil,'播放头位于片段内部或重叠区' end
        end
        if not left or not right then return nil,'播放头两侧没有相邻的视频片段' end
        for _,v in ipairs(spans) do
            if v.finish>left.start and v.start<right.finish and v~=left and v~=right then return nil,'目标两段含重叠' end
        end
        return {left.clip,right.clip}
    end
    local function read_pair(t,s)
        M.require_writable_track(t,'video',s.track)
        local pair,reason=pair_at(Q.ranges(t,'video',s.track),s.cut)
        assert(pair,'V'..s.track..' · '..(reason or '无法确认切点'))
        local rows={side(pair[1],t,s.lp,s.ls),side(pair[2],t,s.rp,s.rs)}
        local groups={}
        for i,video in ipairs(pair) do groups[i],rows[i].audioIds,rows[i].audioShape=audio_group(video) end
        return pair,rows,groups
    end
    local function verify_copy_links(expected,actual)
        for i=1,2 do assert(packed(expected[i].audioShape)==packed(actual[i].audioShape),'副本没有完整保留目标画面的原声关联') end
    end
    local function detect(t,cut)
        local candidates,blocked={},{}
        for i=1,Q.integer(t:GetTrackCount('video'),'视频轨数') do
            local pair=pair_at(Q.ranges(t,'video',i),cut)
            if pair then
                local flags=M.track_flags(t,'video',i)
                if flags.enabled and not flags.locked then
                    candidates[#candidates+1]={track=i,name=t:GetTrackName('video',i),left=pair[1]:GetName(),right=pair[2]:GetName()}
                else blocked[#blocked+1]='V'..i..(flags.locked and ' 已锁定' or ' 已禁用') end
            end
        end
        assert(#candidates>0,#blocked>0 and table.concat(blocked,'、') or '当前播放头没有可用的直切点，请停在同一视频轨两个相邻片段的交界处。')
        return candidates
    end
    local function check_project(p,guard)
        guard();assert(p:IsRenderingInProgress()==false,'渲染中或渲染状态未知，已停止')
    end
    local function current(p,guard,t,s)
        check_project(p,guard)
        assert(uid(p:GetCurrentTimeline())==uid(t),'当前时间线已切换，已停止')
        if s then assert(not M.exists(s.dir..'\\cancel'),'已取消，可切回操作前副本') end
    end
    local function set_audio_links(p,guard,s,group,linked)
        -- Resolve can report success while ignoring a link change on a locked audio track.
        -- Restore the trial copy's locks before returning, including on failure or cancellation.
        current(p,guard,s.work,s)
        local unlocked={}
        local ok,err=pcall(function()
            for i=2,#group do
                local tr=group[i]:GetTrackTypeAndIndex()[2]
                if not unlocked[tr] and M.track_flags(s.work,'audio',tr).locked then
                    current(p,guard,s.work,s);unlocked[tr]=true
                    assert(s.work:SetTrackLock('audio',tr,false)==true and not M.track_flags(s.work,'audio',tr).locked,
                        '试剪副本无法临时解除 A'..tr..' 的轨道锁定')
                end
            end
            current(p,guard,s.work,s)
            assert(s.work:SetClipsLinked(group,linked)==true,'达芬奇未确认原声关联操作')
            verify_group(group,linked)
        end)
        local failures={}
        for tr in pairs(unlocked) do
            local restored=pcall(function()
                check_project(p,guard)
                assert(s.work:SetTrackLock('audio',tr,true)==true)
                if uid(p:GetCurrentTimeline())==uid(s.work) then assert(M.track_flags(s.work,'audio',tr).locked) end
            end)
            if not restored then failures[#failures+1]='A'..tr end
        end
        assert(#failures==0,'试剪副本未能确认恢复轨道锁定 '..table.concat(failures,'、')..'，请回到操作前副本')
        assert(ok,err)
    end
    local function select_after(p,guard,old,new,s)
        check_project(p,guard)
        local actual=uid(p:GetCurrentTimeline())
        assert(actual==uid(old) or actual==uid(new),'用户已切换时间线，已停止')
        if actual~=uid(new) then current(p,guard,old,s);assert(p:SetCurrentTimeline(new)==true,'副本切换失败') end
        current(p,guard,new,s)
    end
    local function proof(t,dir,phase,resolve)
        assert(t:Export(dir..'\\'..phase..'.drt',resolve.EXPORT_DRT)==true,'无法导出片段效果核对文件')
        assert(t:Export(dir..'\\'..phase..'.otio',resolve.EXPORT_OTIO)==true,'无法读取关键帧和速度曲线')
    end
    local function find_folder(p,id)
        local found
        for _,entry in ipairs(M.media_folders(p)) do
            for _,m in ipairs(M.resolve_items(entry.folder:GetClipList())) do
                if uid(m)==id then assert(not found,'素材箱归属不唯一');found=entry.folder end
            end
        end
        return assert(found,'找不到原媒体所属素材箱')
    end
    return function(action,p,a,guard,r)
        if action=='cut_preview' then
            session=nil
            check_project(p,guard)
            local t=assert(p:GetCurrentTimeline(),'请打开时间线')
            local fps=M.fps(t:GetSetting('timelineFrameRate'))
            local s={source=t,project=uid(p),token=a.token,dir=a.dir,track=Q.integer(a.track or 0,'轨道'),
                lp=Q.integer(a.lp,'前片源帧'),rp=Q.integer(a.rp,'后片源帧'),ls=Q.integer(a.ls,'前片速度'),rs=Q.integer(a.rs,'后片速度')}
            assert(type(s.token)=='string' and #s.token==32 and s.token:match('^%x+$'),'预览标识无效')
            current(p,guard,t,s)
            local tc=t:GetCurrentTimecode()
            s.cut=M.timeline_clock(t,fps).position(tc)
            if a.choiceTimeline then
                assert(a.choiceTimeline==uid(t) and a.choiceCut==s.cut,'时间线或播放头已变化，请重新自动识别切点。')
            end
            if s.track==0 then
                local candidates=detect(t,s.cut)
                current(p,guard,t,s);assert(t:GetCurrentTimecode()==tc,'播放头已变化，请重新预览')
                if #candidates>1 then
                    return {chooseTrack=true,candidates=candidates,timeline=uid(t),name=t:GetName(),cut=s.cut,tc=tc}
                end
                s.track=candidates[1].track
            end
            local _,rows=read_pair(t,s);s.rows=rows
            s.before=snapshot(t,true);s.shape=snapshot(t,false)
            proof(t,s.dir,'preview',r);current(p,guard,t,s)
            assert(s.before==snapshot(t,true) and t:GetCurrentTimecode()==tc,'预览期间时间线已变化')
            s.phase='preview';session=s
            return {timeline=uid(t),name=t:GetName(),origin=t:GetStartFrame(),cut=s.cut,tc=tc,track=s.track,rows=rows,fps=fps,
                width=Q.integer(t:GetSetting('timelineResolutionWidth'),'时间线宽'),height=Q.integer(t:GetSetting('timelineResolutionHeight'),'时间线高')}
        end
        check_project(p,guard)
        local s=session
        assert(s and s.token==a.token and s.project==uid(p),'预览已过期或连接已中断，请重新预览')
        local pool=p:GetMediaPool()
        if action=='cut_recover' then
            check_project(p,guard)
            local t=p:GetCurrentTimeline()
            assert(s.backup and (uid(t)==uid(s.source) or uid(t)==uid(s.backup) or (s.work and uid(t)==uid(s.work)) or (s.lastAux and uid(t)==uid(s.lastAux))),'请在本次副本中执行恢复')
            select_after(p,guard,t,s.backup,nil)
            return {message='已回到操作前副本 '..s.backup:GetName()}
        end
        if action=='cut_copy' then
            assert(s.phase=='preview','此预览已经使用');current(p,guard,s.source,s)
            local _,latest=read_pair(s.source,s)
            assert(packed(latest)==packed(s.rows) and s.before==snapshot(s.source,true)
                and M.timeline_clock(s.source,M.fps(s.source:GetSetting('timelineFrameRate'))).position(s.source:GetCurrentTimecode())==s.cut,'预览后时间线或播放头已变化')
            s.phase='copying'
            local suffix=s.token:sub(1,10)
            current(p,guard,s.source,s);s.backup=assert(s.source:DuplicateTimeline('余帧_操作前_'..suffix),'无法创建操作前副本')
            select_after(p,guard,s.source,s.backup,s);assert(s.shape==snapshot(s.backup,false),'操作前副本与源时间线不一致')
            local _,backupRows=read_pair(s.backup,s);verify_copy_links(s.rows,backupRows)
            current(p,guard,s.backup,s);s.work=assert(s.backup:DuplicateTimeline('余帧_试剪_'..suffix),'无法创建工作副本')
            select_after(p,guard,s.backup,s.work,s);assert(s.shape==snapshot(s.work,false),'工作副本与源时间线不一致')
            s.clips,s.targets=read_pair(s.work,s);s.workBefore=snapshot(s.work,true)
            verify_copy_links(s.rows,s.targets)
            s.rest=snapshot(s.work,true,{[uid(s.clips[1])]=true,[uid(s.clips[2])]=true})
            proof(s.work,s.dir,'copy',r);current(p,guard,s.work,s);s.phase='copy'
            return {backup=s.backup:GetName(),work=s.work:GetName(),backupId=uid(s.backup),workId=uid(s.work),rows=s.targets}
        end
        if action=='cut_helpers' then
            assert(s.phase=='copy','请重新预览');current(p,guard,s.work,s);s.phase='building';s.helpers={}
            local previous=assert(pool:GetCurrentFolder())
            local auxBin=assert(pool:AddSubFolder(pool:GetRootFolder(),'余帧辅助_'..s.token:sub(1,10)),'无法创建辅助素材箱')
            current(p,guard,s.work,s);assert(pool:SetCurrentFolder(auxBin)==true,'无法进入隔离辅助素材箱')
            for i=1,2 do
                local expected=i==1 and s.work or s.lastAux
                current(p,guard,expected,s)
                assert(M.exists(s.dir..'\\side'..i..'.fcpxml'),'辅助视频描述缺失，请回到操作前副本')
                local folder=find_folder(p,s.rows[i].media)
                current(p,guard,expected,s)
                assert(uid(pool:GetCurrentFolder())==uid(auxBin),'当前素材箱已切换')
                local aux=assert(pool:ImportTimelineFromFile(s.dir..'\\side'..i..'.fcpxml',
                    {timelineName='余帧_素材_'..s.token:sub(1,10)..'_'..i,importSourceClips=false,sourceClipsFolders={folder}}),'辅助视频导入失败')
                s.lastAux=aux;select_after(p,guard,expected,aux,s)
                local row=s.rows[i]
                assert(aux:GetStartFrame()==0 and aux:GetEndFrame()==row.length+row.extra and
                    M.fps(aux:GetSetting('timelineFrameRate'))==M.fps(s.work:GetSetting('timelineFrameRate')),'辅助时间线时基或长度不符')
                local clips=Q.ranges(aux,'video',1)
                assert(#clips==1 and clips[1].start==0 and clips[1].finish==aux:GetEndFrame(),'辅助视频区间不符')
                assert(aux:Export(s.dir..'\\read'..i..'.fcpxml',r.EXPORT_FCPXML_1_9)==true,'无法回读辅助视频')
                s.helpers[i]=assert(aux:GetMediaPoolItem(),'无法读取辅助视频池条目')
            end
            select_after(p,guard,s.lastAux,s.work,s)
            if uid(pool:GetCurrentFolder())==uid(auxBin) then current(p,guard,s.work,s);assert(pool:SetCurrentFolder(previous)) end
            proof(s.work,s.dir,'before',r);current(p,guard,s.work,s)
            s.phase='ready';return {message='辅助视频已生成，正在核对源文件和时间映射'}
        end
        assert(action=='cut_install' and s.phase=='ready','本次写入已结束，请重新预览')
        current(p,guard,s.work,s)
        local clips,rows,groups=read_pair(s.work,s)
        assert(s.workBefore==snapshot(s.work,true) and packed(rows)==packed(s.targets),'应用前工作副本已变化')
        s.phase='installing'
        for _,group in ipairs(groups) do
            if #group>1 then
                set_audio_links(p,guard,s,group,false)
            end
        end
        current(p,guard,s.work,s)
        M.require_writable_track(s.work,'video',s.track)
        assert(s.work:DeleteClips(clips,false)==true,'工作副本的非波纹移除未确认')
        local replaced={}
        for i,row in ipairs(s.rows) do
            current(p,guard,s.work,s);M.require_writable_track(s.work,'video',s.track)
            local first=i==1 and 0 or row.extra
            local items=M.resolve_items(pool:AppendToTimeline({{mediaPoolItem=s.helpers[i],mediaType=1,trackIndex=s.track,
                recordFrame=row.start,startFrame=first,endFrame=first+row.length}}))
            assert(#items==1,'替换视频返回条数异常')
            local item=items[1];local route=item:GetTrackTypeAndIndex()
            assert(route[1]=='video' and route[2]==s.track and uid(item:GetMediaPoolItem())==uid(s.helpers[i]) and
                item:GetStart()==row.start and item:GetEnd()==row.start+row.length and item:GetSourceStartFrame()==first and
                (item:GetSourceEndFrame()==first+row.length-1 or item:GetSourceEndFrame()==math.min(first+row.length,row.length+row.extra-1)),'工作副本的目标位置、源裁剪或时长不符')
            local handle=i==1 and item:GetRightOffset() or item:GetLeftOffset()
            assert(handle==row.extra,'转场可用余帧回读不符')
            replaced[uid(item)]=true
            local group=groups[i]
            if #group>1 then
                group[1]=item;set_audio_links(p,guard,s,group,true)
                local _,ids,shape=audio_group(item)
                assert(packed(ids)==packed(rows[i].audioIds) and packed(shape)==packed(rows[i].audioShape),'回读未能确认原音频身份、位置及关联')
            end
        end
        current(p,guard,s.work,s)
        local after=snapshot(s.work,true,replaced)
        -- Resolve 21 reports false for both track flags on an inactive timeline.
        select_after(p,guard,s.work,s.source,s)
        local original=snapshot(s.source,true)
        local _,sourceRows=read_pair(s.source,s);assert(packed(sourceRows)==packed(s.rows),'原时间线的画面或原声关联已变化')
        select_after(p,guard,s.source,s.work,s)
        for _,pair in ipairs({{s.rest,after,'副本其他轨道或下游位置'},{s.before,original,'原时间线'}}) do
            if pair[1]~=pair[2] then
                M.write_new(s.dir..'\\mismatch-before.json',pair[1]);M.write_new(s.dir..'\\mismatch-after.json',pair[2])
                error(pair[3]..'回读不一致，已停止，请查看本次核对文件')
            end
        end
        s.phase='done'
        assert(M.write_new(s.dir..'\\protected-tracks.json',after),'保存轨道回读失败')
        local audioCount=#s.targets[1].audioIds+#s.targets[2].audioIds
        local sound=audioCount>0 and ('，已核对 '..audioCount..' 段原声的位置与关联') or ''
        return {message='回读通过 · '..s.work:GetName()..' · 原切点与总长一致，前侧 '..s.rows[1].extra..' 帧、后侧 '..s.rows[2].extra..' 帧'..sound,
            work=uid(s.work),backup=uid(s.backup),cut=s.cut,audioCount=audioCount}
    end
end
