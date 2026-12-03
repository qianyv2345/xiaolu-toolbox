-- Read only the two picture tracks used for this report. All frames are
-- timeline frames and GetEnd() is exclusive, including on retimed clips.
return function(M, project, args, guard)
    local timeline=assert(project:GetCurrentTimeline(),'请先在达芬奇中打开要统计的时间线。')
    local id=timeline:GetUniqueId()
    assert(type(id)=='string' and id~='','无法确认当前时间线，请重新打开后刷新。')
    local bound=args.timelineId and args.timelineId~=''
    assert(not bound or args.timelineId==id,'当前时间线已切换，请点「刷新时间线」重新统计。')
    local count=tonumber(timeline:GetTrackCount('video'))
    assert(count and count>=0 and count%1==0,'无法读取视频轨道数量。')
    local byColor=args.mode=='color'
    local live,ai=tonumber(args.live) or 1,tonumber(args.ai) or 2
    local classTrack=tonumber(args.classTrack) or 1
    local function valid(k) return k>=1 and k<=count and k%1==0 end
    if byColor then
        if not bound and not valid(classTrack) then classTrack=1 end
        assert((not bound and count==0) or valid(classTrack),'分类轨道已变化，请刷新时间线。')
    else
        if not bound and (not valid(live) or not valid(ai)) then live,ai=1,2 end
        assert((not bound and count<2) or (valid(live) and valid(ai) and live~=ai),
            '真人和 AI 需要两条不同的视频轨，请刷新后重新选择。')
    end
    local tracks,sources,bySource={},{},{}
    local raw=tostring(timeline:GetSetting('timelineFrameRate') or '')
    local fps=M.fps(raw)
    local nominal=math.floor(fps+0.5)
    -- Match the original report's ties-to-even rounding for custom half rates.
    if fps%2==0.5 then nominal=math.floor(fps) end
    assert(nominal>0,'无法读取时间线的标称帧率。')
    local numerator,denominator=raw:match('^%s*(%d+)%s*/%s*(%d+)%s*$')
    if math.abs(fps-nominal*1000/1001)<0.001 then
        numerator,denominator=nominal*1000,1001
    elseif not numerator then
        numerator,denominator=raw:match('^%s*(%d+%.?%d*)'),1
    end
    for k=1,count do
        local enabled=timeline:GetIsTrackEnabled('video',k)
        assert(type(enabled)=='boolean','无法确认 V'..k..' 的启用状态，请刷新重试。')
        tracks[k]={name=timeline:GetTrackName('video',k) or '',enabled=enabled}
    end
    local clipCount=0
    local paths={}
    local clock
    if byColor then
        local ok,value=pcall(M.timeline_clock,timeline,fps)
        if ok then clock=value end
    end
    local function collect(k)
        if not tracks[k].enabled then return end
        local items=M.resolve_items(timeline:GetItemListInTrack('video',k))
        for _,clip in ipairs(items) do
            local enabled=clip:GetClipEnabled()
            assert(type(enabled)=='boolean','无法确认 V'..k..' 上片段的启用状态。')
            if enabled then
                local first,last=tonumber(clip:GetStart()),tonumber(clip:GetEnd())
                assert(first and last and first%1==0 and last%1==0 and last>first,'V'..k..' 存在无法确认起止帧的片段。')
                local media=clip:GetMediaPoolItem()
                local path=''
                if media then
                    path=paths[media]
                    if path==nil then
                        local value=media:GetClipProperty('File Path')
                        path=type(value)=='string' and value or ''
                        paths[media]=path
                    end
                end
                local name=path~='' and path or clip:GetName()
                assert(type(name)=='string' and name~='','V'..k..' 上有片段缺少文件路径和名称，无法分集。')
                local key='file:'..path:gsub('/','\\'):lower()
                if path=='' then
                    local ok,uid=pcall(function() return media and media:GetUniqueId() end)
                    key='clip:'..(ok and type(uid)=='string' and uid or '')..'\0'..name
                end
                local source=bySource[key]
                if not source then
                    source={name=name,clips={}}
                    bySource[key]=source;sources[#sources+1]=source
                end
                local item={k,first,last}
                if byColor then
                    local color=clip:GetClipColor()
                    assert(color==nil or type(color)=='string','无法读取 V'..k..' 的片段颜色，请刷新重试。')
                    item[4]=color or ''
                    if clock then
                        local ok,text=pcall(clock.at,first)
                        if ok then item[5]=text end
                    end
                end
                source.clips[#source.clips+1]=item
                clipCount=clipCount+1
            end
        end
    end
    local readError
    if (byColor and count>0) or (not byColor and count>=2) then
        local ok,err=pcall(function()
            if byColor then collect(classTrack) else collect(live);collect(ai) end
        end)
        if not ok then
            -- Keep the track picker available when one track cannot be read.
            -- Never return a partial set of clips as a valid result.
            sources={};clipCount=0
            readError=tostring(err):gsub('^.-:%d+:%s*','')
        end
    end
    local current=guard():GetCurrentTimeline()
    assert(current and current:GetUniqueId()==id,'读取期间时间线已切换，请刷新后重试。')
    return {timelineId=id,timeline=timeline:GetName(),project=project:GetName(),fps=raw,
        numerator=tostring(numerator),denominator=tostring(denominator),nominal=nominal,
        mode=byColor and 'color' or 'tracks',classTrack=classTrack,
        tracks=tracks,live=live,ai=ai,sources=sources,clipCount=clipCount,readError=readError}
end
