-- DetectSceneCuts is a timeline-wide edit. Only an independently identified,
-- activated duplicate may receive it. A partial copy is kept for inspection.
return function(M,project,args,guard)
    local original=assert(project:GetCurrentTimeline(),'请先打开要探测的时间线。')
    local sourceId=original:GetUniqueId()
    assert(type(sourceId)=='string' and sourceId~='' and sourceId==args.timelineId,'时间线已切换，请先刷新预览。')
    assert(original.DetectSceneCuts,'此达芬奇版本没有提供时间线场景切点探测接口。')
    local track=tonumber(args.classTrack)
    assert(track and track%1==0 and track>=1 and track<=original:GetTrackCount('video'),'请选择要人工分类的视频轨。')
    assert(original:GetIsTrackEnabled('video',track)==true,'分类轨 V'..track..' 已停用，请选择有画面的轨道。')
    local function pictureClips(t)
        local clips={}
        for _,c in ipairs(M.resolve_items(t:GetItemListInTrack('video',track))) do
            local enabled=c:GetClipEnabled()
            assert(type(enabled)=='boolean','无法确认分类轨上的片段状态。')
            if enabled then clips[#clips+1]=c end
        end
        return clips
    end
    assert(#pictureClips(original)>0,'分类轨 V'..track..' 没有启用的画面，请改选轨道。')
    local token=args.token
    assert(type(token)=='string' and #token==8 and token:match('^%x+$'),'缺少本次探测标识，请重新打开窗口。')
    local name=original:GetName()..'_场景分类_'..os.date('%H%M%S')..'_'..token
    local function currentId()
        local current=guard():GetCurrentTimeline()
        return current and current:GetUniqueId()
    end
    assert(currentId()==sourceId,'时间线已切换，请先刷新预览。')
    local copy=assert(original:DuplicateTimeline(name),'达芬奇未返回分类副本，请先在媒体池检查「'..name..'」。')
    local ok,result=pcall(function()
        local copyId=copy:GetUniqueId()
        assert(type(copyId)=='string' and copyId~='' and copyId~=sourceId,'无法确认独立副本的身份。')
        local active=currentId()
        assert(active==sourceId or active==copyId,'当前时间线已切换。')
        if active~=copyId then assert(project:SetCurrentTimeline(copy)==true,'无法打开新建的副本。') end
        local function checkCopy() assert(currentId()==copyId,'当前时间线已切换。') end
        checkCopy()
        local function assigned(color)
            color=tostring(color):lower()
            return color=='green' or color=='orange' or color=='绿色' or color=='綠色' or color=='橙色' or color=='桔色'
        end
        local function resetClassColors(clips)
            for _,c in ipairs(clips) do
                local color=c:GetClipColor()
                assert(color==nil or type(color)=='string','无法读取副本中的片段颜色。')
                if assigned(color) then
                    checkCopy()
                    assert(c:SetClipColor('Beige')==true and not assigned(c:GetClipColor()),'无法将副本的原有分类色重置为待分类。')
                end
            end
        end
        -- Neutralize an inherited class once on the whole clip, then verify the
        -- actual cut items before handing the copy to the editor.
        local before=pictureClips(copy)
        assert(#before>0,'副本分类轨缺少画面。')
        resetClassColors(before)
        checkCopy()
        assert(copy:DetectSceneCuts()==true,'达芬奇未确认探测完成，请检查 Studio 版本、画面素材及探测窗口。')
        checkCopy()
        local after=pictureClips(copy)
        assert(#after>0,'探测后未读到分类轨上的画面。')
        resetClassColors(after)
        checkCopy()
        return {timelineId=copyId,timeline=copy:GetName(),classTrack=track,before=#before,after=#after,
            message='副本「'..copy:GetName()..'」的 V'..track..' 从 '..#before..' 段变为 '..#after..' 段。'}
    end)
    if not ok then error('已创建分类副本「'..name..'」。'..tostring(result):gsub('^.-:%d+:%s*','')..' 请在达芬奇核对副本后点刷新。',0) end
    return result
end
