-- Explicit preview/apply; the preview never imports media or changes selection.
return function(M,guard,chosen,progress)
    local previews={}
    local function number(value)
        local s=tostring(value or '')
        local a,b=s:match('^%s*(%d+)%s*/%s*(%d+)')
        if a and b and tonumber(b)>0 then return tonumber(a)/tonumber(b) end
        return tonumber(s:match('^%s*([%d%.]+)'))
    end
    local videoTypes={mp4=true,mov=true,mxf=true,avi=true,mkv=true,m4v=true,webm=true,mpg=true,mpeg=true,mts=true,m2ts=true,braw=true,r3d=true}
    local function exists(path,kind)
        assert(type(path)=='string' and path~='' and not path:find('%z'),'请选择素材文件')
        assert(path:match('^%a:[\\/]') or path:match('^\\\\'),'素材路径必须是绝对路径')
        local ext=(path:match('%.([^%.\\/]+)$') or ''):lower()
        local types=kind=='image' and {png=true,jpg=true,jpeg=true,bmp=true,tif=true,tiff=true,exr=true} or videoTypes
        assert(types[ext],'不支持的素材类型：'..ext)
        local ok,isdir=M.exists(path);assert(ok and not isdir,'素材文件不存在：'..path)
    end
    local objects=M.resolve_items
    local function items(t,kind,index) return objects(t:GetItemListInTrack(kind,index)) end
    -- Resolve can report disabled tracks for inactive timelines. Read each
    -- episode once, in context, and discard all clip/flag caches before writes.
    local function read_plan(p,projectId,entry,read)
        local t=entry.timeline
        return M.read_timeline_context(p,t,function()
            local count=assert(t:GetTrackCount('video'))
            local start,finish=assert(t:GetStartFrame()),assert(t:GetEndFrame())
            local fps=number(t:GetSetting('timelineFrameRate'))
            assert(fps and fps>0,'无法读取时间线帧率')
            assert(finish>start,'空时间线不能用于铺满上轨')
            return read({actual=count,count=count,start=start,finish=finish,fps=fps,uid=t:GetUniqueId(),
                reserved={},clips={},flags={}})
        end,function() guard(projectId) end)
    end

    local function audio(t)
        local count=t:GetTrackCount('audio')
        local result={tostring(count)}
        for i=1,count do for _,item in pairs(items(t,'audio',i)) do
            result[#result+1]=i..':'..tostring(item:GetStart())..':'..tostring(item:GetEnd())..':'..tostring(item:GetName())
        end end
        table.sort(result);return table.concat(result,'\n')
    end
    local function fusion_coverage(t,title,sourceKey,start,finish,above,readTrack)
        local intervals,highest={},0
        local carrierPattern='^(.*[/\\]ai 标记 )%d+x%d+%.png$'
        local family=sourceKey:match(carrierPattern)
        -- A verified full-length replacement hides every lower title. Only
        -- upper tracks can contribute to the visible result in a joint plan.
        for track=(above or 0)+1,t:GetTrackCount('video') do
            local clips=readTrack and readTrack(track) or items(t,'video',track)
            if #clips>0 then
                highest=track
                if t:GetIsTrackEnabled('video',track) then
                    for _,item in ipairs(clips) do
                        if item:GetClipEnabled() then
                            local src=item:GetMediaPoolItem()
                            local same
                            if src then
                                local path=src:GetClipProperty('File Path') or ''
                                local ext=(path:match('%.([%w]+)$') or ''):lower()
                                if videoTypes[ext] and item:GetStart()<=start and item:GetEnd()>=finish then
                                    -- A full-length replacement picture covers marks on lower tracks.
                                    intervals={}
                                end
                                local key=path~='' and M.sync_key(path) or ''
                                same=key==sourceKey or family and key:match(carrierPattern)==family
                            else same=item:GetName()==title end
                            local nested=src and title:match('^XL_AI_%x+$') and (src:GetName() or ''):sub(1,#title+1)==title..'_'
                            if nested or (same and (tonumber(item:GetFusionCompCount()) or 0)>0) then
                                local first=math.max(start,item:GetStart())
                                local last=math.min(finish,item:GetEnd())
                                if last>first then intervals[#intervals+1]={start=first,finish=last} end
                            end
                        end
                    end
                end
            end
        end
        table.sort(intervals,function(a,b) return a.start<b.start end)
        local gaps,cursor={},start
        for _,interval in ipairs(intervals) do
            if interval.start>cursor then gaps[#gaps+1]={start=cursor,finish=interval.start} end
            cursor=math.max(cursor,interval.finish)
        end
        if cursor<finish then gaps[#gaps+1]={start=cursor,finish=finish} end
        return {highest=highest,gaps=gaps}
    end
    local function plan(mapping,mode,index,kind,entry,virtual)
        local t=entry.timeline
        local actual,count=virtual.actual,virtual.count
        local start,finish=virtual.start,virtual.finish
        local function clips(track)
            if not virtual.clips[track] then virtual.clips[track]=items(t,'video',track) end
            return virtual.clips[track]
        end
        local coverage
        local sourceKey=M.sync_key(mapping.path)
        if kind=='fusion' then
            coverage=fusion_coverage(t,mapping.title,sourceKey,start,finish,virtual.video,clips)
            for track in pairs(virtual.reserved) do coverage.highest=math.max(coverage.highest,track) end
            if mapping.afterVideo then coverage.gaps={{start=start,finish=finish}} end
            if #coverage.gaps==0 then
                return {id=entry.timelineId,name=entry.name,covered=true,start=start,finish=finish,gaps={},message='AI 标记已铺满，跳过'}
            end
        else
            if not virtual.sources then
                virtual.sources={};virtual.highest=0
                for track=1,actual do
                    local list=clips(track)
                    if #list>0 then virtual.highest=track end
                    for _,item in ipairs(list) do
                        if item:GetStart()==start then
                            local source=item:GetMediaPoolItem()
                            local path=source and source:GetClipProperty('File Path')
                            if type(path)=='string' and path~='' then
                                local key,last=M.sync_key(path),item:GetEnd()
                                if not virtual.sources[key] or last>virtual.sources[key].finish then
                                    virtual.sources[key]={track=track,finish=last}
                                end
                            end
                        end
                    end
                end
            end
            local previous=virtual.sources[sourceKey]
            if previous then
                assert(previous.finish<finish,'该素材已从起点覆盖这条时间线，请勿重复上轨')
                assert(kind~='video' or previous.finish~=finish-1,'同一素材已在 V'..previous.track..'，片尾差 1 帧，请先检查现有片段')
            end
            coverage={highest=virtual.highest}
        end
        local function get_track_state(track)
            if not virtual.flags[track] then virtual.flags[track]=M.track_flags(t,'video',track) end
            return virtual.flags[track]
        end
        local function available(track)
            if virtual.reserved[track] then return false end
            if track>actual then return true end
            if next(clips(track)) then return false end
            local flags=get_track_state(track);return flags.enabled and not flags.locked
        end
        local target
        if mode=='first' then
            target=math.max(coverage.highest+1,kind=='image' and virtual.video and virtual.video+1 or 1)
            while target<=count and not available(target) do target=target+1 end
        elseif mode=='top' then
            target=count>0 and available(count) and count or count+1
        elseif mode=='above' then
            target=virtual.video and virtual.video+1 or count
            if target<1 then target=1 end
            while target<=count and not available(target) do target=target+1 end
        elseif mode=='new' then target=count+1
        elseif mode=='track' then target=assert(tonumber(index),'请选择目标视频轨');assert(target%1==0 and target>=1 and target<=count+1,'指定轨道必须已存在，或紧接现有最上方轨道')
        else error('未知轨道放置方式') end
        assert(not virtual.reserved[target],'图片和视频不能使用同一个目标轨道，请分别选择')
        if target<=actual then
            local state=get_track_state(target)
            assert(not state.locked,'时间线“'..entry.name..'”：目标 V'..target..' 已锁定')
            assert(state.enabled,'时间线“'..entry.name..'”：目标 V'..target..' 已禁用')
            assert(next(clips(target))==nil,'时间线“'..entry.name..'”：目标 V'..target..' 已有内容，请选择空轨道或新建最上方轨道')
        end
        virtual.reserved[target]=true;virtual.count=math.max(count,target);if kind=='video' then virtual.video=target end
        return {id=entry.timelineId,key=entry.timelineId..'|'..kind,timelineUid=virtual.uid,name=entry.name,path=mapping.path,kind=kind,track=target,trackCount=count,start=start,finish=finish,duration=finish-start,fps=virtual.fps,newTrack=target>count,aboveContent=mode=='first',gaps=coverage.gaps}
    end
    local function quick_target(p,t,row)
        assert(t and t:GetUniqueId()==row.timelineUid,'时间线已变更，请重新预览')
        local current=p:GetCurrentTimeline()
        if not current or current:GetUniqueId()~=row.timelineUid then
            assert(p:SetCurrentTimeline(t),'无法切换目标时间线')
            assert(p:GetCurrentTimeline():GetUniqueId()==row.timelineUid,'目标时间线尚未激活，请重试')
        end
        assert(t:GetName()==row.name and t:GetStartFrame()==row.start and t:GetEndFrame()==row.finish and number(t:GetSetting('timelineFrameRate'))==row.fps,'时间线起止位置、名称或帧率已变化，请重新预览')
        assert(t:GetTrackCount('video')==row.trackCount,'视频轨道数量已变化，请重新预览')
        if row.aboveContent then
            for track=row.track+1,row.trackCount do
                assert(next(items(t,'video',track))==nil,'时间线“'..row.name..'”：上方 V'..track..' 已有内容，请重新预览')
            end
        end
        if not row.newTrack then
            M.require_writable_track(t,'video',row.track)
            assert(next(items(t,'video',row.track))==nil,'时间线“'..row.name..'”：目标 V'..row.track..' 已有内容，请重新预览')
        end
        return t
    end
    local function imported(pool,path,index)
        local key=M.sync_key(path);local clip=index[key]
        if clip then assert(M.sync_key(clip:GetClipProperty('File Path') or '')==key,'缓存素材已变化，请重新预览');return clip end
        local clips=pool:ImportMedia({path});assert(type(clips)=='table' and #clips==1,'素材导入失败或返回不唯一，请检查素材库')
        clip=clips[1];assert(M.sync_key(clip:GetClipProperty('File Path') or '')==key,'导入的素材路径未确认，请检查素材库');index[key]=clip
        return clip
    end
    local function clean(value) return tostring(value):gsub('^.-:%d+:%s*','') end
    local api={}
    local fusionPreviews={}
    local transformKeys={'ZoomGang','ZoomX','ZoomY','Pan','Tilt','RotationAngle','AnchorPointX','AnchorPointY','Pitch','Yaw','FlipX','FlipY','CropLeft','CropRight','CropTop','CropBottom','CropSoftness','CropRetain','CompositeMode','Opacity'}
    local horizontalPixels={Pan=true,AnchorPointX=true,CropLeft=true,CropRight=true}
    local verticalPixels={Tilt=true,AnchorPointY=true,CropTop=true,CropBottom=true}
    local function title_orientation(name)
        local landscape=name:find('横屏',1,true)
        local portrait=name:find('竖屏',1,true)
        if landscape and not portrait then return '横屏' end
        if portrait and not landscape then return '竖屏' end
    end
    local function resolution(project,timeline)
        local function setting(key)
            local value=tonumber(timeline:GetSetting(key)) or tonumber(project:GetSetting(key))
            assert(value and value>=1 and value<=8192 and value%1==0,'无法确认时间线分辨率')
            return value
        end
        return setting('timelineResolutionWidth'),setting('timelineResolutionHeight')
    end
    local function text_title(item)
        if item:GetFusionCompCount()~=1 or item:GetMediaPoolItem() then return end
        local comp=item:GetFusionCompByIndex(1)
        if not comp then return end
        local text,output
        for _,node in pairs(comp:GetToolList(false) or {}) do
            if type(node)=='table' or type(node)=='userdata' then
                local attrs=node:GetAttrs()
                if attrs.TOOLS_RegID=='TextPlus' and not text then text=node
                elseif attrs.TOOLS_RegID=='MediaOut' and not output then output=node
                else return end
            end
        end
        if not (text and output and output.Input:GetConnectedOutput()) then return end
        for _,input in pairs(text:GetInputList() or {}) do
            if type(input)=='table' or type(input)=='userdata' then
                local expression=input:GetExpression()
                if input:GetConnectedOutput() or (type(expression)=='string' and expression~='') then return end
            end
        end
        local attrs=comp:GetAttrs()
        local value=text:GetInput('StyledText',attrs.COMPN_GlobalStart or 0)
        if type(value)=='string' and value:match('%S') then return text,value end
    end
    local function fusion_source(p,projectId,timelineId,clipId,entry,dimensionsOnly)
        entry=entry or chosen(p,{timelineId})[1]
        local timeline=entry.timeline
        return M.read_timeline_context(p,timeline,function()
            local width,height=resolution(p,timeline)
            if dimensionsOnly then return {entry=entry,width=width,height=height} end
            local candidates={}
            local clip
            for track=1,timeline:GetTrackCount('video') do
                for _,item in ipairs(items(timeline,'video',track)) do
                    if (not clipId or item:GetUniqueId()==clipId) and text_title(item) then
                        candidates[#candidates+1]={id=item:GetUniqueId(),name=item:GetName(),track=track}
                        clip=item
                    end
                end
            end
            if clipId then assert(clip,'模板已变更，或标题包含动画及不支持的节点，请重新选择') end
            return {entry=entry,clip=clip,candidates=candidates,width=width,height=height}
        end,function() guard(projectId) end)
    end
    function api.fusion_sources(req,resolve)
        local p=guard(req.projectId)
        assert(not p:IsRenderingInProgress(),'达芬奇正在渲染，请结束后再操作')
        local source=fusion_source(p,req.projectId,req.args.timelineId,nil,nil,req.args.archiveOnly)
        local exported=false
        if req.args.archive and resolve and resolve.EXPORT_DRT then
            local export=M.read_timeline_context(p,source.entry.timeline,function()
                return {pcall(function() return source.entry.timeline:Export(req.args.archive,resolve.EXPORT_DRT) end)}
            end,function() guard(req.projectId) end)
            exported=export[1] and export[2]==true
        end
        return {items=source.candidates or {},width=source.width,height=source.height,exported=exported,fps=number(source.entry.timeline:GetSetting("timelineFrameRate"))}
    end
    local function marker_plan(p,projectId,args,entry)
        assert(type(args.clipId)=='string' and args.clipId~='','请选择 Fusion 标题模板')
        exists(args.carrier,'image')
        local combo=args.clipId:match('^XL_AI_%x+$') and args.clipId or nil
        local source=fusion_source(p,projectId,args.timelineId,not combo and args.clipId or nil,entry,combo)
        assert(source.width==args.width and source.height==args.height,'模板分辨率已更改，请重新读取')
        return {source=args.timelineId,clipId=args.clipId,carrier=args.carrier,width=source.width,height=source.height,
            title=combo or source.clip:GetName(),combo=combo,rows={},targets={},ready=0,covered=0}
    end
    local function plan_marker(p,saved,entry,virtual,afterVideo)
        assert(not saved.combo or (entry.timelineId~=saved.source and not entry.name:match('^XL_AI_%x+_')),'组合模板不能铺到自身或其他标记素材上')
        local mapping={id=entry.timelineId,path=saved.carrier,title=saved.title,afterVideo=afterVideo}
        local row=plan(mapping,'first',nil,'fusion',entry,virtual)
        if row.track then
            local width,height=resolution(p,entry.timeline)
            local orientation=title_orientation(saved.title)
            local targetOrientation=width>height and '横屏' or width<height and '竖屏' or nil
            assert(not orientation or orientation==targetOrientation,'需要补标记，请选择与目标画幅一致的标题')
            local compatible=width==saved.width and height==saved.height
                or (saved.combo or orientation) and width==saved.height and height==saved.width
            assert(compatible,string.format('需要补标记；目标 %d×%d，模板 %d×%d。请选择对应尺寸的标题。',width,height,saved.width,saved.height))
            row.width=width;row.height=height
            row.adjustCanvas=width~=saved.width or height~=saved.height
            row.missingFrames=0
            for _,gap in ipairs(row.gaps) do row.missingFrames=row.missingFrames+gap.finish-gap.start end
            saved.targets[row.id]=entry.timeline
            saved.ready=saved.ready+1
        elseif row.covered then
            saved.covered=saved.covered+1
        end
        return row
    end
    function api.fusion_preview(req)
        local p=guard(req.projectId);local args=req.args
        fusionPreviews[req.projectId]=nil
        assert(not p:IsRenderingInProgress(),'达芬奇正在渲染，请结束后再操作')
        assert(type(args.ids)=='table' and #args.ids>0 and #args.ids<=1000,'请选择 1–1000 条时间线')
        local saved=marker_plan(p,req.projectId,args)
        for _,entry in ipairs(chosen(p,args.ids)) do
            guard(req.projectId)
            local ok,row=pcall(read_plan,p,req.projectId,entry,function(virtual)
                return plan_marker(p,saved,entry,virtual,args.afterVideo)
            end)
            if not ok then row={id=entry.timelineId,name=entry.name,message=clean(row)} end
            saved.rows[#saved.rows+1]=row
        end
        if saved.ready>0 and not args.afterVideo then
            saved.token=req.id
            fusionPreviews[req.projectId]=saved
        end
        return {rows=saved.rows,ready=saved.ready,covered=saved.covered,token=saved.token or ''}
    end
    local function check_coverage(timeline,saved,row)
        local coverage=fusion_coverage(timeline,saved.title,M.sync_key(saved.carrier),row.start,row.finish,row.videoTrack)
        assert(#coverage.gaps==#row.gaps,'AI 标记覆盖已更改，请重新预览')
        for i,gap in ipairs(coverage.gaps) do
            assert(gap.start==row.gaps[i].start and gap.finish==row.gaps[i].finish,'AI 标记覆盖已更改，请重新预览')
        end
    end
    local function check_picture(timeline,row)
        if not row.videoTrack then return end
        local track=row.videoTrack
        local list=items(timeline,'video',track)
        local clip=#list==1 and list[1]
        local source=clip and clip:GetMediaPoolItem()
        assert(source and timeline:GetIsTrackEnabled('video',track) and clip:GetClipEnabled()
            and clip:GetStart()==row.start and clip:GetEnd()==row.finish
            and M.sync_key(source:GetClipProperty('File Path') or '')==M.sync_key(row.videoPath),
            '无法确认 V'..track..' 上的整集视频，请检查后重新预览')
    end
    -- Standalone repairs and joint video/marker batches share the same writer.
    -- Only the template and imported carriers are shared between episodes.
    local function marker_writer(p,req,saved,args)
        local source=fusion_source(p,req.projectId,saved.source,not saved.combo and saved.clipId or nil,nil,saved.combo)
        assert(source.width==saved.width and source.height==saved.height,'模板分辨率已更改，请重新预览')
        -- A missing temporary export must fail before any joint video is placed.
        if saved.combo then
            assert(type(args.frames)=='number' and args.frames>0 and type(args.tracks)=='table' and #args.tracks>0,'组合模板信息不完整，请重新预览')
        else
            assert(type(args.compPath)=='string' and args.compPath~='','未指定标题导出路径')
        end
        local checked={}
        for _,row in ipairs(saved.rows) do
            if row.track then
                local key=row.width..'x'..row.height
                if not checked[key] then
                    if saved.combo then
                        local path=args.archives and args.archives[key]
                        assert(type(path)=='string' and path~='','缺少 '..key..' 组合模板，请重新预览')
                        local found,folder=M.exists(path)
                        assert(found and not folder,'找不到 '..key..' 组合模板，请重新预览')
                    else
                        local path=saved.carrier
                        if row.adjustCanvas then path=assert(args.carriers and args.carriers[key],'缺少目标尺寸的标记底图') end
                        exists(path,'image')
                    end
                    checked[key]=true
                end
            end
        end
        local template=not saved.combo and M.read_timeline_context(p,source.entry.timeline,function()
            assert(source.clip:GetName()==saved.title,'模板标题已更改，请重新预览')
            local _,value=text_title(source.clip);assert(value,'模板样式已变更，请重新预览')
            assert(source.clip:ExportFusionComp(args.compPath,1),'导出 Fusion 标题失败')
            return {values=source.clip:GetProperty(),text=value}
        end,function() guard(req.projectId) end)
        local pool=p:GetMediaPool()
        saved.carriers=saved.carriers or {}
        local carriers,carrierFolder=saved.carriers,nil
        local function prepare_carrier(path,row)
            if saved.combo then
                local key=row.width..'x'..row.height
                path=assert(args.archives and args.archives[key],'缺少 '..key..' 组合模板，请重新预览')
            end
            if carriers[path] then return carriers[path] end
            local root=assert(pool:GetRootFolder())
            if not carrierFolder then
                for _,folder in ipairs(objects(root:GetSubFolderList())) do
                    if folder:GetName()=='AI 标记素材' then carrierFolder=folder;break end
                end
            end
            carrierFolder=carrierFolder or assert(pool:AddSubFolder(root,'AI 标记素材'),'无法创建 AI 标记素材目录')
            if saved.combo then
                assert(pool:SetCurrentFolder(carrierFolder),'无法打开 AI 标记素材目录')
                local nested=assert(pool:ImportTimelineFromFile(path),'组合模板导入失败')
                guard(req.projectId)
                local uid=assert(nested:GetUniqueId(),'无法确认导入的组合副本')
                assert(uid~=source.entry.timeline:GetUniqueId() and nested:GetName():sub(1,#saved.combo+1)==saved.combo..'_','无法确认导入的组合副本')
                for _,target in pairs(saved.targets) do assert(uid~=target:GetUniqueId(),'组合副本与目标时间线冲突') end
                if not p:GetCurrentTimeline() or p:GetCurrentTimeline():GetUniqueId()~=uid then
                    assert(p:SetCurrentTimeline(nested),'无法激活组合副本')
                end
                if row.adjustCanvas then
                    -- Recompose the editable titles on the destination canvas.
                    -- Never resize the source timeline or the episode itself.
                    local function setting(key,value)
                        guard(req.projectId)
                        assert(p:GetCurrentTimeline():GetUniqueId()==uid,'组合副本已切换')
                        if tonumber(nested:GetSetting(key))~=value then
                            assert(nested:SetSetting(key,tostring(value)),'达芬奇未允许修改组合副本的画布，请使用同尺寸模板')
                        end
                    end
                    setting('useCustomSettings',1)
                    setting('timelineResolutionWidth',row.width)
                    setting('timelineResolutionHeight',row.height)
                end
                local w,h=resolution(p,nested)
                assert(w==row.width and h==row.height and nested:GetEndFrame()-nested:GetStartFrame()==args.frames,'组合副本尺寸或时长不符，未向目标上轨')
                local tracks={}
                for _,v in ipairs(args.tracks) do tracks[v]=true end
                for v=1,nested:GetTrackCount('video') do
                    local list=items(nested,'video',v)
                    if tracks[v] then
                        assert(#list==1 and list[1]:GetDuration()==args.frames and list[1]:GetClipEnabled() and nested:GetIsTrackEnabled('video',v),'组合模板 V'..v..' 未完整启用')
                        tracks[v]=nil
                    else assert(#list==0,'组合模板存在多余画面') end
                end
                assert(not next(tracks),'组合模板缺少文字轨道')
                for i=1,nested:GetTrackCount('audio') do assert(#items(nested,'audio',i)==0,'组合模板存在多余音频') end
                local media=assert(nested:GetMediaPoolItem(),'无法读取组合素材')
                assert(media:GetName():sub(1,#saved.combo+1)==saved.combo..'_','组合素材名称未确认')
                carriers[path]=media
                return media,true
            end
            for _,clip in ipairs(objects(carrierFolder:GetClipList())) do
                local file=clip:GetClipProperty('File Path') or ''
                if file~='' and M.sync_key(file)==M.sync_key(path) then carriers[path]=clip;return clip end
            end
            assert(pool:SetCurrentFolder(carrierFolder),'无法打开 AI 标记素材目录')
            carriers[path]=imported(pool,path,{})
            return carriers[path]
        end
        local function apply_comp(item,duration,row)
            local comp=assert(item:ImportFusionComp(args.compPath),'无法加载 Fusion 标题')
            local attrs=comp:GetAttrs()
            assert(attrs.COMPN_GlobalEnd-attrs.COMPN_GlobalStart+1==duration,'Fusion 标题长度未确认')
            local textNode
            for _,node in pairs(comp:GetToolList(false) or {}) do
                if (type(node)=='table' or type(node)=='userdata') and node:GetAttrs().TOOLS_RegID=='TextPlus' then textNode=node;break end
            end
            assert(textNode and textNode:GetInput('StyledText',attrs.COMPN_GlobalStart)==template.text,'Fusion 标题内容未确认')
            if row.adjustCanvas then
                textNode:SetInput('Width',row.width)
                textNode:SetInput('Height',row.height)
                assert(tonumber(textNode:GetInput('Width'))==row.width and tonumber(textNode:GetInput('Height'))==row.height,'无法确认 Fusion 标题已使用目标画布')
            end
            for _,key in ipairs(transformKeys) do
                local value=template.values[key]
                -- Resolve reports pixel transforms in the currently active timeline's dimensions.
                if row.adjustCanvas and type(value)=='number' then
                    if horizontalPixels[key] then value=value*row.width/saved.width
                    elseif verticalPixels[key] then value=value*row.height/saved.height end
                end
                if value~=nil and item:GetProperty(key)~=value then assert(item:SetProperty(key,value),'无法复制标题的 '..key..' 设置') end
            end
        end
        return function(timeline,row,verifiedAudio)
            local added,initMarks,carrier={},false,nil
            local ok,err=pcall(function()
                guard(req.projectId);assert(not p:IsRenderingInProgress(),'达芬奇正在渲染，已停止')
                quick_target(p,timeline,row)
                local width,height=resolution(p,timeline)
                assert(width==row.width and height==row.height,'目标时间线分辨率已更改')
                check_picture(timeline,row)
                check_coverage(timeline,saved,row)
                local carrierPath=row.adjustCanvas and args.carriers and args.carriers[row.width..'x'..row.height] or saved.carrier
                assert(saved.combo or not row.adjustCanvas or carrierPath~=saved.carrier,'缺少目标尺寸的标记底图')
                exists(carrierPath,'image')
                local switched
                carrier,switched=prepare_carrier(carrierPath,row)
                if switched then
                    quick_target(p,timeline,row)
                    check_picture(timeline,row)
                    check_coverage(timeline,saved,row)
                end
                local original=assert(carrier:GetMarkInOut(),'无法读取标记底图的原始入出点')
                local marks=original.video or {}
                assert(marks['in']==nil and marks.out==nil,'AI 标记底图已有自定义入出点')
                if row.newTrack then assert(timeline:AddTrack('video'),'无法创建目标视频轨') end
                M.require_writable_track(timeline,'video',row.track)
                assert(next(items(timeline,'video',row.track))==nil,'目标轨道已改变')
                local fps=number(carrier:GetClipProperty('FPS'));if not fps or fps<=0 then fps=row.fps end
                local before=verifiedAudio or audio(timeline)
                for _,gap in ipairs(row.gaps) do
                    guard(req.projectId)
                    assert(p:GetCurrentTimeline():GetUniqueId()==row.timelineUid,'目标时间线已切换')
                    if saved.combo then
                        -- Resolve truncates the converted duration. Some lengths
                        -- need a separate tail when the destination fps is higher.
                        local cursor,parts=gap.start,0
                        while cursor<gap.finish do
                            parts=parts+1
                            assert(parts<=8,'组合标记帧率换算异常，请检查源帧率')
                            local need=gap.finish-cursor
                            local frames=math.ceil(need*fps/row.fps-1e-7)
                            if math.floor(frames*row.fps/fps+1e-7)>need then frames=frames-1 end
                            assert(frames>0 and frames<=args.frames,'组合标记帧率无法匹配')
                            local list=pool:AppendToTimeline({{mediaPoolItem=carrier,startFrame=0,endFrame=frames,mediaType=1,trackIndex=row.track,recordFrame=cursor}})
                            assert(type(list)=='table' and #list==1,'组合标记上轨失败')
                            local item=list[1];added[#added+1]=item
                            assert(item:GetStart()==cursor and item:GetEnd()>cursor and item:GetEnd()<=gap.finish,'组合标记起止帧校验失败')
                            cursor=item:GetEnd()
                        end
                    else
                        assert(carrier:SetMarkInOut(0,0,'video'),'无法初始化标记底图时长')
                        initMarks=true
                        local duration=gap.finish-gap.start
                        local list=pool:AppendToTimeline({{mediaPoolItem=carrier,startFrame=0,endFrame=duration*fps/row.fps,mediaType=1,trackIndex=row.track,recordFrame=gap.start}})
                        assert(type(list)=='table' and #list==1,'放入标记片段后无法确认结果')
                        local item=list[1]
                        added[#added+1]=item
                        assert(carrier:ClearMarkInOut('video'),'无法恢复标记底图的入出点');initMarks=false
                        apply_comp(item,duration,row)
                        assert(item:GetStart()==gap.start and item:GetEnd()==gap.finish,'补入标记的起止帧校验失败')
                    end
                end
                check_picture(timeline,row)
                local final=fusion_coverage(timeline,saved.title,M.sync_key(carrierPath),row.start,row.finish,row.videoTrack)
                assert(#final.gaps==0 and timeline:GetEndFrame()==row.finish and audio(timeline)==before,'全段标记覆盖、片尾或音轨校验失败')
            end)
            if initMarks then pcall(function() guard(req.projectId);carrier:ClearMarkInOut('video') end) end
            if not ok and #added>0 then
                local removed=pcall(function()
                    guard(req.projectId)
                    assert(p:GetCurrentTimeline():GetUniqueId()==timeline:GetUniqueId())
                    assert(timeline:DeleteClips(added,false))
                end)
                if not removed then err=tostring(err)..'；请检查目标轨上的标记片段' end
            end
            if ok then
                row.message=row.missingFrames==row.duration and ('已铺满 V'..row.track..'，'..row.duration..' 帧')
                    or ('已补齐 '..#row.gaps..' 处，共 '..row.missingFrames..' 帧（V'..row.track..'）')
            else row.message=clean(err) end
            return ok
        end
    end
    function api.fusion_apply(req)
        local p=guard(req.projectId);local args=req.args
        local saved=fusionPreviews[req.projectId];fusionPreviews[req.projectId]=nil
        assert(saved and saved.token==args.token,'预览已失效，请重新预览')
        assert(not p:IsRenderingInProgress(),'达芬奇正在渲染，请结束后再操作')
        local pool=p:GetMediaPool()
        local originalFolder=assert(pool:GetCurrentFolder(),'无法读取原素材库目录')
        local write=marker_writer(p,req,saved,args)
        local results,completed,failed={},0,0
        for index,row in ipairs(saved.rows) do
            local timeline=saved.targets[row.id]
            if timeline then
                local ok=write(timeline,row)
                results[#results+1]=row
                progress(req,index,#saved.rows,row.message,{timelineId=row.id})
                if not ok then failed=1;break end
                completed=completed+1
            end
        end
        guard(req.projectId)
        local current=pool:GetCurrentFolder()
        if not current or current:GetUniqueId()~=originalFolder:GetUniqueId() then assert(pool:SetCurrentFolder(originalFolder),'无法恢复原素材库目录') end
        return {results=results,completed=completed,failed=failed}
    end
    function api.preview(req)
        local p=guard(req.projectId);assert(not p:IsRenderingInProgress(),'达芬奇正在渲染，请结束后再操作')
        previews[req.projectId]=nil
        local a=req.args;assert(type(a.mappings)=='table' and #a.mappings>0 and #a.mappings<=1000,'请选择 1–1000 项素材')
        local rows,ids,paths,targets={},{},{},{}
        local selectedIds,groups,checked={},{},{}
        for _,mapping in ipairs(a.mappings) do
            local kind=mapping.kind or a.kind or 'video';assert(kind=='video' or kind=='image','未知上轨素材类型')
            if checked[mapping.path]~=kind then
                exists(mapping.path,kind)
                checked[mapping.path]=kind
            end
            local key=mapping.id..'|'..kind;assert(not ids[key],'同一时间线的同类素材不能重复');ids[key]=true
            if not groups[mapping.id] then groups[mapping.id]={};selectedIds[#selectedIds+1]=mapping.id end
            groups[mapping.id][kind]=mapping
        end
        local markers,markerById=nil,{}
        local lookup={}
        for i,id in ipairs(selectedIds) do lookup[i]=id end
        if a.marker then
            assert(type(a.marker)=='table' and type(a.marker.timelineId)=='string' and a.marker.timelineId~='','请选择 AI 标记模板时间线')
            if not groups[a.marker.timelineId] then lookup[#lookup+1]=a.marker.timelineId end
        end
        local entries=chosen(p,lookup);local catalog={};for _,entry in ipairs(entries) do catalog[entry.timelineId]=entry end
        if a.marker then
            markers=marker_plan(p,req.projectId,a.marker,assert(catalog[a.marker.timelineId],'未找到标记模板时间线'))
        end
        for _,id in ipairs(selectedIds) do
            local entry=assert(catalog[id],'时间线已变更，请刷新')
            read_plan(p,req.projectId,entry,function(virtual)
                for _,kind in ipairs({'video','image'}) do
                    local mapping=groups[id][kind]
                    if mapping then
                        local key=M.sync_key(mapping.path)
                        assert(kind=='image' or not paths[key],'同一个视频不能重复匹配多条时间线')
                        paths[key]=true
                        rows[#rows+1]=plan(mapping,mapping.mode or a.mode,mapping.track or a.track,kind,entry,virtual)
                        targets[id]=entry.timeline
                    end
                end
                if markers then
                    assert(virtual.video,'同时铺 AI 标记需要为每集选择视频')
                    local ok,row=pcall(plan_marker,p,markers,entry,virtual)
                    if not ok then error('时间线“'..entry.name..'”：'..clean(row),0) end
                    row.videoTrack=virtual.video
                    row.videoPath=groups[id].video.path
                    markers.rows[#markers.rows+1]=row
                    markerById[id]=row
                end
            end)
        end
        local folder=assert(p:GetMediaPool():GetRootFolder(),'无法读取素材库主目录')
        local folderId='unique:'..assert(folder:GetUniqueId(),'无法确认素材库目录身份')
        local base=tostring(a.binBaseName or '素材'):gsub('[\\/:*?"<>|%c]','_'):gsub('[%.%s]+$','');if base=='' then base='素材' end
        local binSeq=0
        math.randomseed(os.time()+math.floor(os.clock()*1000))
        local function suffix()
            binSeq=binSeq+1
            return string.format('%04x%04x',math.random(0,65535),(math.random(0,65535)+binSeq)%65536)
        end
        local name=base..'_'..suffix()
        previews[req.projectId]={token=req.id,rows=rows,targets=targets,root=folder,rootId=folderId,folderName=name,base=base,suffix=suffix,next=1,results={},
            markers=markers,markerById=markerById}
        local marker=markers and {rows=markers.rows,ready=markers.ready,covered=markers.covered}
        return {token=req.id,rows=rows,marker=marker,folder=folder:GetName()..' / '..name,message='预览完成；执行时在素材库主目录新建独立文件夹，图片与视频共用。'}
    end
    local function check_marker_destination(p,t,markers,row,video)
        if row.track then
            local width,height=resolution(p,t)
            assert(width==row.width and height==row.height,'目标时间线分辨率已更改，请重新预览')
            if row.track<=video.trackCount then
                M.require_writable_track(t,'video',row.track)
                assert(next(items(t,'video',row.track))==nil,'AI 标记目标轨道已占用，请重新预览')
            end
        end
        -- A manually selected picture track can sit below existing titles.
        -- Such titles must still match the planned gaps before placing video.
        if not video.aboveContent then check_coverage(t,markers,row) end
    end
    function api.apply(req)
        local p=guard(req.projectId);local a=req.args;local saved=previews[req.projectId]
        assert(saved and saved.token==a.token,'预览已失效，请重新预览')
        previews[req.projectId]=nil -- Only an explicit confirmation pause may retain this token.
        if a.confirmRateMismatch==true then assert(saved.pendingConfirmation,'当前没有待确认的帧率差异');saved.rateConfirmed=true;saved.pendingConfirmation=nil end
        assert(not p:IsRenderingInProgress(),'达芬奇正在渲染，请结束后再操作')
        local pool=p:GetMediaPool();local originalFolder=pool:GetCurrentFolder();local targetFolder=saved.folder
        assert('unique:'..pool:GetRootFolder():GetUniqueId()==saved.rootId,'素材库主目录已变化，请重新预览')
        if targetFolder then assert('unique:'..targetFolder:GetUniqueId()==saved.folderId,'导入目录已失效，请重新预览') end
        local markers=saved.markers
        local writeMarker
        if markers then
            assert(originalFolder,'无法读取原素材库目录')
            if markers.ready>0 then
                assert(type(a.marker)=='table','缺少 AI 标记模板，请重新预览')
                writeMarker=marker_writer(p,req,markers,a.marker)
            end
        end
        saved.mediaIndex=saved.mediaIndex or {}
        local function ensure_folder()
            if targetFolder then return end
            local names={};for _,child in ipairs(objects(saved.root:GetSubFolderList())) do names[child:GetName()]=true end
            local attempts=0;while names[saved.folderName] do attempts=attempts+1;assert(attempts<100,'无法生成唯一的素材目录名称');saved.folderName=saved.base..'_'..saved.suffix() end
            targetFolder=assert(pool:AddSubFolder(saved.root,saved.folderName),'创建素材目录失败')
            saved.folder=targetFolder;saved.folderId='unique:'..assert(targetFolder:GetUniqueId(),'新目录身份未确认')
        end
        local function restore_folder()
            guard(req.projectId)
            if originalFolder and (not pool:GetCurrentFolder() or pool:GetCurrentFolder():GetUniqueId()~=originalFolder:GetUniqueId()) then assert(pool:SetCurrentFolder(originalFolder),'原素材库目录恢复未确认') end
        end
        local results=saved.results;local failed=0
        local total=#saved.rows+(markers and #markers.rows or 0)
        for index=saved.next,#saved.rows do
            local row=saved.rows[index];local t=saved.targets[row.id]
            local marker=saved.markerById[row.id]
            local imageClip,originalOut,originalIn,originalMarks,sourceEnd,conversion,pending,originalAudio
            local ok,err=pcall(function()
                guard(req.projectId);assert(not p:IsRenderingInProgress(),'达芬奇正在渲染，已停止')
                quick_target(p,t,row)
                if marker and row.kind=='video' then check_marker_destination(p,t,markers,marker,row) end
                exists(row.path,row.kind);ensure_folder()
                assert(pool:SetCurrentFolder(targetFolder),'无法选择素材导入目录')
                guard(req.projectId);local clip=imported(pool,row.path,saved.mediaIndex)
                if row.kind=='image' then
                    local kind=tostring(clip:GetClipProperty('Type') or ''):lower()
                    assert(kind:find('still',1,true) or kind:find('静',1,true),'素材未被识别为静态图片，请检查是否导成了图像序列')
                    originalOut=clip:GetClipProperty('Out') or '';originalIn=clip:GetClipProperty('In') or ''
                    local marks=assert(clip:GetMarkInOut(),'无法读取图片原标记，尚未上轨');originalMarks=marks.video or {}
                    imageClip=clip;guard(req.projectId)
                    assert(clip:SetMarkInOut(0,0,'video'),'当前达芬奇不支持初始化图片时长，尚未上轨')
                    local sourceFps=number(clip:GetClipProperty('FPS'));if not sourceFps or sourceFps<=0 then sourceFps=row.fps end
                    sourceEnd=row.duration*sourceFps/row.fps
                else
                    local frames=number(clip:GetClipProperty('Frames'));local fps=number(clip:GetClipProperty('FPS'))
                    assert(fps and fps>0,'无法读取源视频帧率；素材可能已导入，但未上轨')
                    sourceEnd=row.duration*fps/row.fps
                    assert(frames and frames%1==0 and frames+0.0001>=sourceEnd,'源视频实际时长不足或无法读取；素材可能已导入，但未上轨')
                    if math.abs(fps-row.fps)>=0.001 then
                        conversion=tostring(fps)..' → '..tostring(row.fps)..' fps，保持正常播放时长'
                        if not saved.rateConfirmed then
                            pending={id=row.id,name=row.name,path=row.path,sourceFps=fps,timelineFps=row.fps};return
                        end
                        -- Resolve 21 rounds the source boundary before conforming it.
                        -- For a faster source, the next whole source frame is less than one timeline frame away.
                        if fps>row.fps then sourceEnd=math.min(frames,math.ceil(sourceEnd-0.0001)) end
                    end
                end
                guard(req.projectId);quick_target(p,t,row)
                originalAudio=audio(t)
                if row.newTrack then assert(t:AddTrack('video'),'新建最上方视频轨失败') end
                assert(t:GetTrackCount('video')==row.trackCount+(row.newTrack and 1 or 0),'轨道数量异常，已停止')
                M.require_writable_track(t,'video',row.track)
                assert(next(items(t,'video',row.track))==nil,'目标轨道发生变化，已停止')
                guard(req.projectId)
                local selected=p:GetCurrentTimeline();assert(selected and selected:GetUniqueId()==t:GetUniqueId(),'当前时间线已切换，操作已停止')
                local added=pool:AppendToTimeline({{mediaPoolItem=clip,startFrame=0,endFrame=sourceEnd,mediaType=1,trackIndex=row.track,recordFrame=row.start}})
                assert(type(added)=='table' and #added==1,'上轨结果未确认，请检查时间线，勿直接重试')
                local matched=false
                for _,item in ipairs(items(t,'video',row.track)) do
                    local source=item:GetMediaPoolItem()
                    if source and M.sync_key(source:GetClipProperty('File Path') or '')==M.sync_key(row.path) and item:GetStart()==row.start and math.abs(item:GetDuration()-row.duration)<0.01 then matched=true end
                end
                if not matched then
                    local actual=added[1]
                    error('位置或时长未确认（V'..row.track..'，预期起点 '..row.start..' / '..row.duration..' 帧，实际 '..tostring(actual:GetStart())..' / '..tostring(actual:GetDuration())..' 帧），请检查时间线，勿直接重试')
                end
                assert(audio(t)==originalAudio,'音轨状态发生变化，请检查时间线，操作已停止')
            end)
            if imageClip then
                local restored,value=pcall(function()
                    guard(req.projectId);assert(imageClip:ClearMarkInOut('video'),'清理临时图片标记失败')
                    if tostring(originalIn)~='' then assert(imageClip:SetClipProperty('In',originalIn),'恢复图片入点失败') end
                    if tostring(originalOut)~='' then assert(imageClip:SetClipProperty('Out',originalOut),'恢复图片出点失败') end
                    local marks=imageClip:GetMarkInOut();assert(type(marks)=='table','恢复图片标记未确认');local video=marks.video or {}
                    assert(video['in']==originalMarks['in'] and video.out==originalMarks.out,'恢复图片原标记未确认');return true
                end)
                if not restored or value~=true then ok=false;err=tostring(err or '')..'；图片原出点恢复未确认，请检查素材属性' end
                if ok then
                    local verified,message=pcall(function()
                        guard(req.projectId);local matched=false
                        for _,item in ipairs(items(t,'video',row.track)) do local source=item:GetMediaPoolItem()
                            if source and M.sync_key(source:GetClipProperty('File Path') or '')==M.sync_key(row.path) and item:GetStart()==row.start and item:GetEnd()==row.finish then matched=true end
                        end
                        assert(matched,'恢复图片原出点后，铺满长度未确认，请检查时间线')
                    end)
                    if not verified then ok=false;err=message end
                end
            end
            if pending and ok then
                saved.pendingConfirmation=pending;saved.next=index;restore_folder();previews[req.projectId]=saved
                return {needsConfirmation=true,token=saved.token,rateMismatch=pending,completed=index-1,results=results,message='当前视频帧率不同，等待确认；当前这条尚未上轨，已完成条目保持'}
            end
            results[#results+1]={id=row.id,key=row.key,kind=row.kind,message=ok and ('已放入 V'..row.track..(row.kind=='image' and '，图片已铺满至原结尾' or '，仅视频')..(conversion and '；'..conversion or '')) or ('未确认完成：'..clean(err)..'；已停止后续操作')}
            progress(req,#results,total,results[#results].message,{timelineId=row.id,kind=row.kind})
            if not ok then failed=1;break end
            saved.next=index+1
            local following=saved.rows[index+1]
            if marker and (not following or following.id~=row.id) then
                local success
                if marker.covered then
                    local verified,err=pcall(function()
                        guard(req.projectId)
                        assert(p:GetCurrentTimeline():GetUniqueId()==row.timelineUid,'目标时间线已切换')
                        check_picture(t,marker)
                        check_coverage(t,markers,marker)
                    end)
                    success=verified
                    if not verified then marker.message=clean(err) end
                else
                    success=writeMarker(t,marker,originalAudio)
                end
                local message=success and marker.covered and '已铺满，跳过' or marker.message
                results[#results+1]={id=row.id,kind='fusion',message=message}
                progress(req,#results,total,'AI 标记：'..message,{timelineId=row.id,kind='fusion'})
                if not success then failed=1;break end
            end
        end
        restore_folder()
        local message=failed==0 and ('完成 '..#results..' 项素材上轨；图片铺满、视频仅取画面，原音轨保留。素材目录：'..saved.folderName) or '操作中止：可能已导入素材或创建轨道，请查看逐条结果及时间线，重新预览后再继续'
        if markers then
            if failed==0 then message='已完成 '..#markers.rows..' 集素材上轨和 AI 标记。'
            else message='已停止后续上轨。已放入的素材保留，请检查逐集结果。' end
        end
        return {results=results,failed=failed,completed=saved.next-1,folder=saved.folderName,folderId=saved.folderId,message=message}
    end
    function api.cancel(req)
        local saved=previews[req.projectId]
        if saved and saved.token==req.args.token then previews[req.projectId]=nil;return {completed=saved.next-1,message='已取消剩余上轨，已完成条目保留'} end
        return {completed=0,message='预览已结束或失效'}
    end
    for _,name in ipairs({'preview','apply','fusion_sources','fusion_preview','fusion_apply'}) do
        local operation,operationName=api[name],name
        api[name]=function(req,resolve)
            local p=guard(req.projectId)
            local ok,result=pcall(M.read_timeline_batch,p,function() return operation(req,resolve) end,function() guard(req.projectId) end)
            if not ok then if operationName=='apply' then previews[req.projectId]=nil end;error(result,0) end
            return result
        end
    end
    return api
end
