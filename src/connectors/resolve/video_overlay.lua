-- Explicit preview/apply; the preview never imports media or changes selection.
return function(M,guard,chosen,progress)
    local previews={}
    local function number(value)
        local s=tostring(value or '')
        local a,b=s:match('^%s*(%d+)%s*/%s*(%d+)')
        if a and b and tonumber(b)>0 then return tonumber(a)/tonumber(b) end
        return tonumber(s:match('^%s*([%d%.]+)'))
    end
    local function exists(path,kind)
        assert(type(path)=='string' and path~='' and not path:find('%z'),'请选择素材文件')
        assert(path:match('^%a:[\\/]') or path:match('^\\\\'),'素材路径必须是绝对路径')
        local ext=(path:match('%.([^%.\\/]+)$') or ''):lower()
        local types=kind=='image' and {png=true,jpg=true,jpeg=true,bmp=true,tif=true,tiff=true,exr=true} or {mp4=true,mov=true,mxf=true,avi=true,mkv=true,m4v=true,webm=true,mpg=true,mpeg=true,mts=true,m2ts=true,braw=true,r3d=true}
        assert(types[ext],'不支持的素材类型：'..ext)
        local ok,isdir=M.exists(path);assert(ok and not isdir,'素材文件不存在：'..path)
    end
    -- Resolve's Lua arrays also contain non-item fields (e.g. __flags=0).
    -- Normalize numeric entries before iteration AND before checking emptiness.
    local function objects(list)
        assert(type(list)=='table','无法读取达芬奇素材列表')
        local keys,result={},{}
        for key,value in pairs(list) do if type(key)=='number' and key>=1 and key%1==0 then
            assert(type(value)=='table' or type(value)=='userdata','达芬奇素材列表包含无效片段，请刷新后重试');keys[#keys+1]=key
        end end
        table.sort(keys);for _,key in ipairs(keys) do result[#result+1]=list[key] end
        return result
    end
    local function items(t,kind,index) return objects(t:GetItemListInTrack(kind,index)) end
    -- Resolve 20 can report disabled for every inactive timeline. Read native
    -- track flags in the target timeline's context, then restore the selection.
    local function track_state(p,t,index)
        local pid=p:GetUniqueId()
        return M.read_timeline_context(p,t,function()
            local enabled=t:GetIsTrackEnabled('video',index);local locked=t:GetIsTrackLocked('video',index)
            assert(type(enabled)=='boolean' and type(locked)=='boolean','无法确认目标轨道状态')
            return {enabled=enabled,locked=locked}
        end,function() guard(pid) end)
    end

    local function audio(t)
        local result={tostring(t:GetTrackCount('audio'))}
        for i=1,t:GetTrackCount('audio') do for _,item in pairs(items(t,'audio',i)) do
            result[#result+1]=i..':'..tostring(item:GetStart())..':'..tostring(item:GetEnd())..':'..tostring(item:GetName())
        end end
        table.sort(result);return table.concat(result,'\n')
    end
    local function plan(p,mapping,mode,index,kind,entry,virtual)
        exists(mapping.path,kind)
        entry=entry or chosen(p,{mapping.id})[1];local t=entry.timeline
        local count=assert(t:GetTrackCount('video'));local start=assert(t:GetStartFrame());local finish=assert(t:GetEndFrame())
        local fps=number(t:GetSetting('timelineFrameRate'));assert(fps and fps>0,'无法读取时间线帧率')
        assert(finish>start,'空时间线不能用于铺满上轨')
        local highestContent=0
        for track=1,count do for _,item in pairs(items(t,'video',track)) do
            highestContent=track
            local source=item:GetMediaPoolItem();local path=source and source:GetClipProperty('File Path')
            assert(not (type(path)=='string' and path~='' and M.sync_key(path)==M.sync_key(mapping.path) and item:GetStart()==start and item:GetEnd()>=finish),'该素材已从起点覆盖这条时间线，请勿重复上轨')
        end end
        local actual=count;count=virtual.count or count
        local trackStates={}
        local function get_track_state(track)
            if not trackStates[track] then trackStates[track]=track_state(p,t,track) end
            return trackStates[track]
        end
        local function available(track)
            if virtual.reserved[track] then return false end
            if track>actual then return true end
            if next(items(t,'video',track)) then return false end
            local flags=get_track_state(track);return flags.enabled and not flags.locked
        end
        local target
        if mode=='first' then
            target=math.max(highestContent+1,kind=='image' and virtual.video and virtual.video+1 or 1)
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
            assert(next(items(t,'video',target))==nil,'时间线“'..entry.name..'”：目标 V'..target..' 已有内容，请选择空轨道或新建最上方轨道')
        end
        virtual.reserved[target]=true;virtual.count=math.max(count,target);if kind=='video' then virtual.video=target end
        return {id=entry.timelineId,key=entry.timelineId..'|'..kind,timelineUid=t:GetUniqueId(),name=entry.name,path=mapping.path,kind=kind,track=target,trackCount=count,start=start,finish=finish,duration=finish-start,fps=fps,newTrack=target>count,aboveContent=mode=='first'}
    end
    local function quick_target(p,t,row)
        assert(t and t:GetUniqueId()==row.timelineUid,'时间线已变更，请重新预览')
        if not p:GetCurrentTimeline() or p:GetCurrentTimeline():GetUniqueId()~=t:GetUniqueId() then assert(p:SetCurrentTimeline(t),'无法切换目标时间线') end
        assert(t:GetName()==row.name and t:GetStartFrame()==row.start and t:GetEndFrame()==row.finish and number(t:GetSetting('timelineFrameRate'))==row.fps,'时间线起止位置、名称或帧率已变化，请重新预览')
        assert(t:GetTrackCount('video')==row.trackCount,'视频轨道数量已变化，请重新预览')
        if row.aboveContent then
            for track=row.track+1,row.trackCount do
                assert(next(items(t,'video',track))==nil,'时间线“'..row.name..'”：上方 V'..track..' 已有内容，请重新预览')
            end
        end
        if not row.newTrack then
            assert(not t:GetIsTrackLocked('video',row.track),'时间线“'..row.name..'”：目标 V'..row.track..' 已锁定')
            assert(t:GetIsTrackEnabled('video',row.track),'时间线“'..row.name..'”：目标 V'..row.track..' 已禁用')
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
    function api.preview(req)
        local p=guard(req.projectId);assert(not p:IsRenderingInProgress(),'达芬奇正在渲染，请结束后再操作')
        local a=req.args;assert(type(a.mappings)=='table' and #a.mappings>0 and #a.mappings<=1000,'请选择 1–1000 项素材')
        local rows,ids,paths,targets={},{},{},{}
        local selectedIds,groups={},{};for _,mapping in ipairs(a.mappings) do
            local kind=mapping.kind or a.kind or 'video';assert(kind=='video' or kind=='image','未知上轨素材类型');exists(mapping.path,kind)
            local key=mapping.id..'|'..kind;assert(not ids[key],'同一时间线的同类素材不能重复');ids[key]=true
            if not groups[mapping.id] then groups[mapping.id]={};selectedIds[#selectedIds+1]=mapping.id end
            groups[mapping.id][kind]=mapping
        end
        local entries=chosen(p,selectedIds);local catalog={};for _,entry in ipairs(entries) do catalog[entry.timelineId]=entry end
        for _,id in ipairs(selectedIds) do local virtual={reserved={}}
          for _,kind in ipairs({'video','image'}) do local mapping=groups[id][kind];if mapping then
            guard(req.projectId)
            local key=M.sync_key(mapping.path);assert(kind=='image' or not paths[key],'同一个视频不能重复匹配多条时间线');paths[key]=true
            local entry=assert(catalog[mapping.id],'时间线已变更，请刷新')
            rows[#rows+1]=plan(p,mapping,mapping.mode or a.mode,mapping.track or a.track,kind,entry,virtual);targets[mapping.id]=entry.timeline
          end end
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
        previews[req.projectId]={token=req.id,rows=rows,targets=targets,root=folder,rootId=folderId,folderName=name,base=base,suffix=suffix,next=1,results={}}
        return {token=req.id,rows=rows,folder=folder:GetName()..' / '..name,message='预览完成；执行时在素材库主目录新建独立文件夹，图片与视频共用。'}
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
        for index=saved.next,#saved.rows do
            local row=saved.rows[index];local t=saved.targets[row.id]
            local imageClip,originalOut,originalIn,originalMarks,sourceEnd,conversion,pending
            local ok,err=pcall(function()
                guard(req.projectId);assert(not p:IsRenderingInProgress(),'达芬奇正在渲染，已停止')
                quick_target(p,t,row);exists(row.path,row.kind);ensure_folder()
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
                    end
                end
                guard(req.projectId);quick_target(p,t,row)
                local before=audio(t)
                if row.newTrack then assert(t:AddTrack('video'),'新建最上方视频轨失败') end
                assert(t:GetTrackCount('video')==row.trackCount+(row.newTrack and 1 or 0),'轨道数量异常，已停止')
                assert(next(items(t,'video',row.track))==nil and not t:GetIsTrackLocked('video',row.track) and t:GetIsTrackEnabled('video',row.track),'目标轨道发生变化，已停止')
                guard(req.projectId)
                local selected=p:GetCurrentTimeline();assert(selected and selected:GetUniqueId()==t:GetUniqueId(),'当前时间线已切换，操作已停止')
                local added=pool:AppendToTimeline({{mediaPoolItem=clip,startFrame=0,endFrame=sourceEnd,mediaType=1,trackIndex=row.track,recordFrame=row.start}})
                assert(type(added)=='table' and #added==1,'上轨结果未确认，请检查时间线，勿直接重试')
                local matched=false
                for _,item in ipairs(items(t,'video',row.track)) do
                    local source=item:GetMediaPoolItem()
                    if source and M.sync_key(source:GetClipProperty('File Path') or '')==M.sync_key(row.path) and item:GetStart()==row.start and math.abs(item:GetDuration()-row.duration)<0.01 then matched=true end
                end
                assert(matched,'位置或时长未确认，请检查时间线，勿直接重试')
                assert(audio(t)==before,'音轨状态发生变化，请检查时间线，操作已停止')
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
            progress(req,index,#saved.rows,results[#results].message,{timelineId=row.id,kind=row.kind})
            if not ok then failed=1;break end
            saved.next=index+1
        end
        restore_folder()
        return {results=results,failed=failed,completed=#results-failed,folder=saved.folderName,folderId=saved.folderId,message=failed==0 and ('完成 '..#results..' 项素材上轨；图片铺满、视频仅取画面，原音轨保留。素材目录：'..saved.folderName) or '操作中止：可能已导入素材或创建轨道，请查看逐条结果及时间线，重新预览后再继续'}
    end
    function api.cancel(req)
        local saved=previews[req.projectId]
        if saved and saved.token==req.args.token then previews[req.projectId]=nil;return {completed=#saved.results,message='已取消剩余上轨，已完成条目保留'} end
        return {completed=0,message='预览已结束或失效'}
    end
    for _,name in ipairs({'preview','apply'}) do
        local operation,operationName=api[name],name
        api[name]=function(req)
            local p=guard(req.projectId)
            local ok,result=pcall(M.read_timeline_batch,p,function() return operation(req) end,function() guard(req.projectId) end)
            if not ok then if operationName=='apply' then previews[req.projectId]=nil end;error(result,0) end
            return result
        end
    end
    return api
end
