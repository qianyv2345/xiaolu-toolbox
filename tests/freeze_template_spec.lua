local core_exists_override = nil
local fake_missing_paths = {}
local M = {
    fps = tonumber,
    read_text = nil,
    exists = function(path)
        if fake_missing_paths[path] then return false, false end
        return true, false
    end,
    read_timeline_context = function(p, target, fn)
        local old = p:GetCurrentTimeline()
        p:SetCurrentTimeline(target)
        local res = fn()
        p:SetCurrentTimeline(old)
        return res
    end
}
local core=dofile('src/connectors/resolve/core.lua')
setmetatable(M,{__index=core})
local tpl_factory = dofile('src/connectors/resolve/freeze_template.lua')
local freeze_factory = dofile('src/connectors/resolve/freeze_frame.lua')

local checks = 0
local function check(cond, msg)
    checks = checks + 1
    assert(cond, msg or ('check #' .. checks .. ' failed'))
end
local function reject(fn, expectedSub, msg)
    local ok, err = pcall(fn)
    checks = checks + 1
    assert(not ok, msg or 'expected failure but succeeded')
    if expectedSub then
        assert(tostring(err):find(expectedSub, 1, true), 'expected "' .. expectedSub .. '" in error: ' .. tostring(err))
    end
end

local function make_env(opts)
    opts = opts or {}
    local fps = opts.fps or 24
    local origin = opts.origin or 0
    local p = { active = true, rendering = false, page = 'edit', timelines = {}, current = nil, deletedTimelines = 0 }
    local serial = 0
    local document = nil

    local function new_timeline(id, name, vCount, aCount, tlOrigin)
        tlOrigin = tlOrigin ~= nil and tlOrigin or origin
        local tl = {
            id = id, name = name, fps = fps, origin = tlOrigin,
            position = tlOrigin, clips = {},
            tracks = { video = {}, audio = {}, subtitle = {} }
        }
        for i = 1, (vCount or 4) do tl.tracks.video[i] = { name = '视频 ' .. i, enabled = true, locked = false } end
        for i = 1, (aCount or 4) do tl.tracks.audio[i] = { name = '音频 ' .. i, subType = 'mono', enabled = true, locked = false } end

        function tl:GetUniqueId() return self.id end
        function tl:GetName() return self.name end
        function tl:GetSetting(k) if k == 'timelineFrameRate' then return tostring(self.fps) end end
        function tl:GetStartFrame() return self.origin end
        function tl:GetStartTimecode() return core.frame_timecode(self.origin+(opts.displayOffset or 0),self.fps) end
        function tl:GetEndFrame()
            local m = self.origin
            for _, c in ipairs(self.clips) do if c.finish > m then m = c.finish end end
            return m
        end
        function tl:GetTrackCount(kind) return #self.tracks[kind] end
        function tl:GetTrackName(kind, idx) return self.tracks[kind][idx] and self.tracks[kind][idx].name or '' end
        function tl:SetTrackName(kind, idx, val)
            if not self.tracks[kind][idx] then return false end
            self.tracks[kind][idx].name = val
            return true
        end
        function tl:GetTrackSubType(kind, idx) return kind == 'audio' and self.tracks.audio[idx] and self.tracks.audio[idx].subType or '' end
        function tl:GetIsTrackEnabled(kind, idx) return self.tracks[kind][idx] and self.tracks[kind][idx].enabled end
        function tl:SetTrackEnable(kind, idx, val)
            if not self.tracks[kind][idx] then return false end
            self.tracks[kind][idx].enabled = val; return true
        end
        function tl:GetIsTrackLocked(kind, idx) return self.tracks[kind][idx] and self.tracks[kind][idx].locked end
        function tl:SetTrackLock(kind, idx, val)
            if not self.tracks[kind][idx] then return false end
            self.tracks[kind][idx].locked = val; return true
        end
        function tl:GetItemListInTrack(kind, idx)
            local out = {}
            for _, c in ipairs(self.clips) do if c.kind == kind and c.track == idx then out[#out + 1] = c end end
            table.sort(out, function(a, b) return a.start < b.start end)
            return out
        end
        function tl:AddTrack(kind, opt)
            local sub = 'mono'
            local idx = #self.tracks[kind] + 1
            if type(opt) == 'string' then
                sub = opt
            elseif type(opt) == 'table' then
                if opt.audioType then sub = opt.audioType end
                if opt.index then idx = opt.index end
            end
            table.insert(self.tracks[kind], idx, { name = (kind == 'audio' and '音频 ' or '视频 ') .. idx, subType = sub, enabled = true, locked = false })
            for _, c in ipairs(self.clips) do
                if c.kind == kind and c.track >= idx then c.track = c.track + 1 end
            end
            return true
        end
        function tl:DeleteTrack(kind, idx)
            if idx < 1 or idx > #self.tracks[kind] then return false end
            if opts.requireEmptyVideo and kind=='video' and #self:GetItemListInTrack(kind,idx)>0 then
                p.refusedPopulatedTrack=true
                return false
            end
            for i = #self.clips, 1, -1 do
                local c = self.clips[i]
                if c.kind == kind and c.track == idx then table.remove(self.clips, i)
                elseif c.kind == kind and c.track > idx then c.track = c.track - 1 end
            end
            table.remove(self.tracks[kind], idx)
            return true
        end
        function tl:DeleteClips(list, ripple)
            assert(ripple == false)
            local del = {}
            for _, c in ipairs(list) do del[c] = true end
            for i = #self.clips, 1, -1 do if del[self.clips[i]] then table.remove(self.clips, i) end end
            return true
        end
        function tl:SetCurrentTimecode(tc)
            local h, m, s, f = tc:match('(%d+):(%d+):(%d+):(%d+)')
            self.position = ((tonumber(h) * 60 + tonumber(m)) * 60 + tonumber(s)) * self.fps + tonumber(f) - (opts.displayOffset or 0)
            return true
        end
        function tl:GetCurrentTimecode()
            local v = self.position+(opts.displayOffset or 0)
            return string.format('%02d:%02d:%02d:%02d', math.floor(v / self.fps / 3600), math.floor(v / self.fps / 60) % 60, math.floor(v / self.fps) % 60, v % self.fps)
        end
        function tl:GetCurrentVideoItem()
            local best
            for _, c in ipairs(self.clips) do
                if c.kind == 'video' and self.tracks.video[c.track].enabled and self.position >= c.start and self.position < c.finish then
                    if not best or c.track >= best.track then best = c end
                end
            end
            return best
        end
        function tl:DuplicateTimeline(newName)
            serial = serial + 1
            local dup = new_timeline('tl-dup-' .. serial, newName, #self.tracks.video, #self.tracks.audio, self.origin)
            dup.fps = self.fps
            for k, v in pairs(self.tracks.video) do dup.tracks.video[k] = { name = v.name, enabled = v.enabled, locked = v.locked } end
            for k, v in pairs(self.tracks.audio) do dup.tracks.audio[k] = { name = v.name, subType = v.subType, enabled = v.enabled, locked = v.locked } end
            for _, c in ipairs(self.clips) do
                serial = serial + 1
                dup:add_clip(c.kind, c.track, c.start, c.finish - c.start, c.media, c.source, c.name, {
                    filePath = c.filePath, frozen = c.frozen, retime = c.retime,
                    hasAdjustmentKeyframes = c.hasAdjustmentKeyframes, volumeDb = c.volumeDb
                })
            end
            return dup
        end
        function tl:add_clip(kind, track, start, dur, media, source, name, extra)
            extra = extra or {}
            serial = serial + 1
            local c = {
                id = 'c-' .. serial, kind = kind, track = track, start = start, finish = start + dur,
                media = media, source = source or 0, name = name or media or 'clip',
                filePath = extra.filePath or '', frozen = extra.frozen or false, retime = extra.retime,
                hasAdjustmentKeyframes = extra.hasAdjustmentKeyframes or false, volumeDb = extra.volumeDb,
                clipEnabled = extra.clipEnabled ~= false, fusion = extra.fusion or false
            }
            function c:GetUniqueId() return self.id end
            function c:GetName() return self.name end
            function c:GetStart() return self.start end
            function c:GetEnd() return self.finish end
            function c:GetDuration() return self.finish - self.start end
            function c:GetSourceStartFrame() return self.source end
            function c:GetSourceEndFrame() return self.source + (self.finish - self.start) - 1 end
            function c:GetFusionCompCount() return self.fusion and 1 or 0 end
            function c:GetClipEnabled() return self.clipEnabled end
            function c:GetMediaPoolItem()
                if self.media == nil or self.media == '' then return nil end
                local mId, fPath = self.media, self.filePath
                return {
                    GetUniqueId = function() return mId end,
                    GetClipProperty = function(_, prop)
                        if prop == 'File Path' then return fPath end
                        return { ['File Path'] = fPath, ['Type'] = self.kind == 'audio' and '音频' or '视频' }
                    end
                }
            end
            self.clips[#self.clips + 1] = c
            return c
        end
        function tl:Export(path, exportType, exportSubtype)
            if opts.nativeAaf and exportType == 2 and exportSubtype == 3 then
                assert(#self.tracks.video==1 and #self:GetItemListInTrack('video',1)==0,'AAF must contain no video clips')
                local aafData = { origin = self.origin, audioTracks = #self.tracks.audio, clips = {} }
                for tr = 1, #self.tracks.audio do
                    for _, c in ipairs(self:GetItemListInTrack('audio', tr)) do
                        aafData.clips[#aafData.clips + 1] = {
                            track = tr, relStart = c.start - self.origin, dur = c:GetDuration(),
                            stem = c.name:gsub('%.[^%.]+$', ''), media = c.media, filePath = c.filePath, volumeDb = c.volumeDb
                        }
                    end
                end
                p.aafExports = p.aafExports or {}
                p.aafExports[path] = aafData
                return true
            end
            local function rate(v) return { value = v, rate = self.fps } end
            document = { global_start_time = rate(self.origin), tracks = { children = {} } }
            for index = 1, #self.tracks.video do
                local lane = { kind = 'Video', children = {} }
                document.tracks.children[#document.tracks.children + 1] = lane
                local cursor = self.origin
                for _, c in ipairs(self:GetItemListInTrack('video', index)) do
                    if c.start > cursor then
                        lane.children[#lane.children + 1] = { OTIO_SCHEMA = 'Gap.1', source_range = { start_time = rate(0), duration = rate(c.start - cursor) } }
                    end
                    local effects = {}
                    if c.frozen then effects = { { OTIO_SCHEMA = 'FreezeFrame.1', time_scalar = 0 } }
                    elseif c.retime then effects = { { OTIO_SCHEMA = 'LinearTimeWarp.1', time_scalar = c.retime } } end
                    lane.children[#lane.children + 1] = { OTIO_SCHEMA = 'Clip.2', source_range = { start_time = rate(c.source), duration = rate(c:GetDuration()) }, effects = effects }
                    cursor = c.finish
                end
            end
            return true
        end
        function tl:ImportIntoTimeline(path, impOpts)
            local aafData = p.aafExports and p.aafExports[path]
            if not aafData then return false end
            assert(impOpts and impOpts.insertAdditionalTracks == false, 'mock requires insertAdditionalTracks=false')
            assert(aafData.audioTracks <= #self.tracks.audio, 'AAF trailing tracks must be cleaned before import')
            local h, m, s, f = tostring(impOpts.insertWithOffset or '00:00:00:00'):match('(%d+):(%d+):(%d+):(%d+)')
            local offsetFrames = ((tonumber(h) * 60 + tonumber(m)) * 60 + tonumber(s)) * self.fps + tonumber(f)
            local matchedFolderMedia = nil
            if type(impOpts.sourceClipsFolders) == 'table' then
                local firstFolder = impOpts.sourceClipsFolders[1]
                for _, item in ipairs(firstFolder and firstFolder:GetClipList() or {}) do
                    matchedFolderMedia = item:GetUniqueId(); break
                end
            end
            for _, ac in ipairs(aafData.clips) do
                local mediaId = (impOpts.autoImportSourceClipsIntoMediaPool == false and matchedFolderMedia) or 'm-reimported'
                local startPos = self.origin + offsetFrames + ac.relStart
                self:add_clip('audio', ac.track, startPos, ac.dur, mediaId, 0, ac.stem, {
                    filePath = ac.filePath, volumeDb = ac.volumeDb
                })
                if opts.nativeFadeFrames then
                    self:add_clip('audio', ac.track, startPos + ac.dur - opts.nativeFadeFrames, opts.nativeFadeFrames, nil, 0, '交叉淡变 0dB')
                end
            end
            return true
        end
        p.timelines[#p.timelines + 1] = tl
        return tl
    end

    local pool = {}
    function pool:GetRootFolder()
        return {
            GetClipList = function() return { { GetUniqueId = function() return 'm-root-other' end } } end,
            GetSubFolderList = function()
                return {
                    {
                        GetClipList = function() return { { GetUniqueId = function() return 'm-sfx' end } } end,
                        GetSubFolderList = function() return {} end
                    },{
                        GetClipList = function() p.scannedUnrelatedBin=true;return {} end,
                        GetSubFolderList = function() return {} end
                    }
                }
            end
        }
    end
    function pool:GetCurrentFolder() return { name = 'Root' } end
    function pool:SetCurrentFolder() return true end
    function pool:DeleteTimelines(list)
        local del = {}
        for _, t in ipairs(list) do del[t.id] = true end
        for i = #p.timelines, 1, -1 do
            if del[p.timelines[i].id] then table.remove(p.timelines, i); p.deletedTimelines = p.deletedTimelines + 1 end
        end
        return true
    end
    function p:GetMediaPool() return pool end
    function p:GetUniqueId() return 'proj-1' end
    function p:GetTimelineCount() return #self.timelines end
    function p:GetTimelineByIndex(i) return self.timelines[i] end
    function p:GetCurrentTimeline() return self.current end
    function p:SetCurrentTimeline(t) self.current = t; return true end
    function p:IsRenderingInProgress() return self.rendering end

    -- Build standard 定帧模板 (origin=0, V2 adjustment+keyframes, V3 定帧-.mp4, V4 文字003.mov, A1 定帧.mp3 at -8f)
    local tpl = new_timeline('tpl-id', '定帧模板', 4, 5, 0)
    tpl.fps = opts.templateFps or fps
    tpl:add_clip('video', 2, 8, 76, '', 0, '调整片段', { hasAdjustmentKeyframes = true })
    tpl:add_clip('video', 3, 8, 76, 'm-effect', 0, '定帧-.mp4', { filePath = 'C:\\tpl\\定帧-.mp4', retime = 0.6316 })
    tpl:add_clip('video', 4, 8, 76, 'm-text', 0, '文字003.mov', { filePath = 'C:\\tpl\\文字003.mov' })
    tpl:add_clip('audio', 1, 0, 84, 'm-sfx', 0, '定帧.mp3', { filePath = 'C:\\tpl\\定帧.mp3', volumeDb = -6.0 })

    local ep = new_timeline('ep-id', '第36集', 10, 4, origin)
    p.current = ep

    local M_local = {
        fps = M.fps,
        read_text = function() return document end,
        exists = M.exists,
        read_timeline_context = M.read_timeline_context
    }
    setmetatable(M_local,{__index=core})
    local tplHelper = tpl_factory(M_local)
    local resolveObj = { GetCurrentPage = function() return p.page end, EXPORT_OTIO = 1 }
    if opts.nativeAaf then resolveObj.EXPORT_AAF = 2; resolveObj.EXPORT_AAF_NEW = 3 end
    local api = freeze_factory(M_local, function(v) return v end, function() assert(p.active, '项目已切换'); return p end, function() return resolveObj end, tplHelper)

    -- Clipboard simulator matching Resolve native SelectAll+Copy / Copy / Paste / MoveDown
    local clipboard = nil
    local function sim_copy_single(clip, withAudio)
        clipboard = { kind = 'single', clip = clip, withAudio = withAudio }
    end
    local function sim_select_all_and_copy()
        local cur = p.current
        local minS = nil
        local copied = {}
        for _, c in ipairs(cur.clips) do
            if not cur.tracks[c.kind][c.track].locked then
                if not minS or c.start < minS then minS = c.start end
                copied[#copied + 1] = c
            end
        end
        clipboard = { kind = 'multi', minStart = minS, clips = copied, fps = cur.fps }
    end
    local function sim_paste()
        local cur = p.current
        local pos = cur.position
        if clipboard.kind == 'single' then
            local src = clipboard.clip
            if cur.tracks.video[src.track].locked then return nil end
            local newV = cur:add_clip('video', src.track, pos, src:GetDuration(), src.media, src.source, src.name, { frozen = src.frozen })
            local newA = nil
            if clipboard.withAudio then
                newA = cur:add_clip('audio', 1, pos, src:GetDuration(), src.media, 0, src.name)
            end
            return newV, newA
        else
            -- Snap either the shared edit points (relative to video anchor 8),
            -- the copied group (relative to its first clip), or a clip duration.
            local function converted(frame)
                local pivot=opts.pasteClock=='group' and clipboard.minStart or 8
                local value=(frame-pivot)*cur.fps/clipboard.fps
                return value<0 and math.ceil(value-0.5) or math.floor(value+0.5)
            end
            local delta = pos - converted(clipboard.minStart)
            local created = {}
            for _, src in ipairs(clipboard.clips) do
                if not cur.tracks[src.kind][src.track].locked then
                    local duration=converted(src.finish)-converted(src.start)
                    if opts.pasteClock=='duration' then duration=math.floor(src:GetDuration()*cur.fps/clipboard.fps+0.5) end
                    created[#created + 1] = cur:add_clip(src.kind, src.track, converted(src.start) + delta, duration, src.media, src.source, src.name, {
                        filePath = src.filePath, frozen = src.frozen, retime = src.retime,
                        hasAdjustmentKeyframes = src.hasAdjustmentKeyframes, volumeDb = src.volumeDb
                    })
                end
            end
            return created
        end
    end
    local function sim_move_clip(clip, dir)
        local cur = p.current
        clip.track = clip.track + dir
    end

    return {
        p = p, ep = ep, tpl = tpl, api = api, tplHelper = tplHelper,
        sim_copy_single = sim_copy_single, sim_select_all_and_copy = sim_select_all_and_copy,
        sim_paste = sim_paste, sim_move_clip = sim_move_clip
    }
end

-- 1. Inspect template: adjustment clip, video duration (76f), audio lead (8f), custom anchor
do
    local e = make_env()
    local info = e.tplHelper.inspect_template(e.p, 'tpl-id', { readFlags = true })
    check(info.videoDurationFrames == 76, 'template duration ignores -8f audio lead')
    check(info.audioLeadFrames == 8 and info.audioOffsetFrames == -8, 'template audio lead read as -8f')
    check(info.items[1].isAdjustment == true and info.items[1].track == 2, 'adjustment clip recognized')
    local infoAnchored = e.tplHelper.inspect_template(e.p, 'tpl-id', { anchorKey = 'video:3:1', readFlags = true })
    check(infoAnchored.videoDurationFrames == 76 and infoAnchored.audioLeadFrames == 8, 'explicit anchor on 定帧-.mp4 works')
    check(e.p:GetCurrentTimeline() == e.ep, 'inspect_template restores active timeline')
end

-- 2. Full Mode A on messy V3 + A2-occupied episode (mirrors Image 3/4 -> Image 2), non-zero start timecode 01:00:00:00!
do
    local origin = 86400 -- 01:00:00:00 @ 24fps
    local e = make_env({ fps = 24, origin = origin })
    e.ep:add_clip('video', 1, origin, 400, 'm-v1', 0, '36-2.mp4')
    local srcV3 = e.ep:add_clip('video', 3, origin + 400, 500, 'm-v3', 100, '36-4.mp4')
    e.ep:add_clip('audio', 1, origin, 350, 'm-v1', 0, '对白1')
    local dlgA2 = e.ep:add_clip('audio', 2, origin + 350, 550, 'm-a2', 0, '对白2')
    e.ep.position = origin + 720 -- user picks arbitrary middle frame (offset 320 into srcV3)

    local preview = e.api.preview({
        id = 'tok-1', projectId = 'proj-1',
        args = {
            path = 'C:/test.otio', seconds = 2,
            template = {
                enabled = true, timelineId = 'tpl-id', anchorKey = 'auto',
                freezeVideoTrack = 1, audioMode = 'auto', audioTrackName = 'END_SFX',
                audioAllowCreate = true, durationMode = 'template'
            }
        }
    })
    check(preview.mode == 'full', 'Mode A detected')
    check(preview.durationFrames == 76, 'duration matches template 76f instead of manual 48f')
    check(preview.insertStartTimecode == '01:00:37:12', 'baseFrame uses V3 max end (origin+900), not V1 end (origin+400)')
    check(preview.targetAudioTrack == 5 and preview.willCreateAudioTrack == true, 'plans creating END_SFX on A5')
    check(preview.audioOffsetFrames == -8 and preview.expectedNewClips == 5, 'preview counts 1 freeze + 3 tpl video + 1 tpl audio')

    local step = function(name) return e.api.step({ projectId = 'proj-1', args = { token = 'tok-1', step = name } }) end
    step('before_copy')
    e.sim_copy_single(srcV3, true)
    step('before_paste')
    local copyV, copyA = e.sim_paste()
    check(copyV.track == 3 and copyV.start == origin + 900, 'pasted clip lands on source V3 at baseFrame')
    check(step('paste_ready').ready, 'paste ready observed')
    step('after_paste')
    step('before_freeze')
    copyV.frozen = true; copyV.source = 100 + 320
    check(step('freeze_ready').ready, 'freeze verified at chosen middle frame, not last frame')
    step('before_duration')
    copyV.finish = copyV.start + 76
    check(step('duration_ready').ready, 'duration 76f verified')
    local verify = step('verify_freeze')
    check(verify.needsMove and verify.delta == -2, 'detects V3 -> V1 move needed')

    step('before_move_track')
    e.sim_move_clip(copyV, -1); e.sim_move_clip(copyV, -1)
    check(step('move_track_ready').ready, 'V1 placement ready')
    step('after_move_track')
    check(copyV.track == 1, 'frozen copy moved to V1')

    -- One native template paste includes the leading audio and all video layers.
    e.ep:SetTrackLock('audio',3,true)
    local vPrep = step('template_prepare_video')
    check(vPrep.combined and vPrep.pastePlayhead == origin + 892, 'combined group starts at the earliest audio frame')
    e.sim_select_all_and_copy()
    step('template_before_paste_video')
    check(e.ep:GetIsTrackLocked('audio',2) and e.ep:GetIsTrackLocked('video',1),'dialogue and frozen frame protected during combined paste')
    check(step('template_check_paste').ready,'live targets and playhead checked before paste')
    local clips=e.sim_paste()
    check(#clips==4 and step('template_combined_ready').ready,'three video layers and one audio clip confirmed after a single paste')
    local audio=e.ep:GetItemListInTrack('audio',5)[1]
    check(audio.start==origin+892 and audio.volumeDb==-6,'audio lead and volume preserved in combined paste')
    step('template_after_paste_video')
    check(not e.ep:GetIsTrackLocked('audio',2) and e.ep:GetIsTrackLocked('audio',3) and not e.ep:GetIsTrackLocked('video',1),'original track locks restored')
    reject(function() step('template_prepare_audio') end,'无需再次写入','combined template cannot insert its sound twice')
    check(e.ep:GetTrackName('audio', 5) == 'END_SFX' and e.ep:GetTrackSubType('audio', 5) == 'stereo', 'END_SFX created as stereo')

    local fin = step('finish')
    check(fin.verified, 'full workflow verified')
    check(#e.p.timelines == 2, 'all temp duplicate timelines cleaned up')
    check(dlgA2.start == origin + 350 and dlgA2.finish == origin + 900, 'original A2 dialogue completely untouched even though END_SFX overlapped in time')
    local v2Items = e.ep:GetItemListInTrack('video', 2)
    check(#v2Items == 1 and v2Items[1].hasAdjustmentKeyframes == true, 'adjustment clip & keyframes preserved on V2')
end

-- 3. Mode B (existing template -> fill_freeze only, does NOT duplicate template!) + duplicate trigger block
do
    local e = make_env({ fps = 25 })
    local srcV1 = e.ep:add_clip('video', 1, 0, 200, 'm-v1', 0, '35-3.mp4')
    e.ep:add_clip('audio', 1, 0, 200, 'm-v1', 0, '35-3.mp4')
    -- User already placed template at 200..276 and audio at 192..276 on A3
    e.ep:add_clip('video', 2, 200, 76, '', 0, '调整片段', { hasAdjustmentKeyframes = true })
    e.ep:add_clip('video', 3, 200, 76, 'm-effect', 0, '定帧-.mp4')
    e.ep:add_clip('video', 4, 200, 76, 'm-text', 0, '文字003.mov')
    e.ep:add_clip('audio', 3, 192, 84, 'm-sfx', 0, '定帧.mp3')
    e.ep.position = 120

    local preview = e.api.preview({
        id = 'tok-b', projectId = 'proj-1',
        args = {
            path = 'C:/test.otio', seconds = 2,
            template = { enabled = true, timelineId = 'tpl-id', freezeVideoTrack = 1, audioMode = 'auto', durationMode = 'template' }
        }
    })
    check(preview.mode == 'fill_freeze' and preview.expectedNewClips == 1, 'Mode B detected, only 1 clip planned')
    local step = function(name) return e.api.step({ projectId = 'proj-1', args = { token = 'tok-b', step = name } }) end
    step('before_copy')
    e.sim_copy_single(srcV1, false)
    step('before_paste')
    check(e.ep:GetIsTrackLocked('video', 2) and e.ep:GetIsTrackLocked('video', 3) and e.ep:GetIsTrackLocked('video', 4), 'Mode B locks upper template tracks before paste')
    local copyV = e.sim_paste()
    step('after_paste')
    check(not e.ep:GetIsTrackEnabled('video', 4) and e.ep:GetCurrentVideoItem() == copyV, 'Mode B hides upper tracks during freeze so viewer targets V1')
    step('before_freeze'); copyV.frozen = true; copyV.source = 120; step('after_freeze')
    step('before_duration'); copyV.finish = 276; check(step('duration_ready').ready, 'Mode B duration ready')
    step('verify_freeze')
    check(e.ep:GetIsTrackEnabled('video', 4) and not e.ep:GetIsTrackLocked('video', 4), 'Mode B restores upper track lock/enable flags')
    local fin = step('finish')
    check(fin.verified and e.ep:GetEndFrame() == 276, 'Mode B verified without duplicating template')

    -- Duplicate trigger now must be blocked!
    reject(function()
        e.api.preview({
            id = 'tok-dup', projectId = 'proj-1',
            args = { path = 'C:/test.otio', seconds = 2, template = { enabled = true, timelineId = 'tpl-id', freezeVideoTrack = 1, audioMode = 'auto', durationMode = 'template' } }
        })
    end, '请勿重复生成', 'duplicate trigger blocked when full template + freeze already exist')
end

-- 4. Audio track rules: A1/A2 occupied, index stop, lock/disable, name match & ambiguity, END_SFX_2 fallback, manual duration
do
    local e = make_env({ fps = 30 })
    e.ep:add_clip('video', 1, 0, 150, 'm-v1', 0, 'ep.mp4')
    e.ep:add_clip('audio', 1, 0, 150, 'm-a1', 0, '对白1')
    e.ep:add_clip('audio', 2, 0, 150, 'm-a2', 0, '对白2')
    e.ep.position = 50

    -- Index 2 occupied -> exact error message
    reject(function()
        e.api.preview({ id = 't1', projectId = 'proj-1', args = { path = 'C:/t.otio', template = { enabled = true, timelineId = 'tpl-id', audioMode = 'index', audioTrackIndex = 2 } } })
    end, 'A2 目标时间范围存在素材', 'occupied A2 blocked')

    -- Index 3 free -> succeeds
    local p3 = e.api.preview({ id = 't2', projectId = 'proj-1', args = { path = 'C:/t.otio', template = { enabled = true, timelineId = 'tpl-id', audioMode = 'index', audioTrackIndex = 3 } } })
    check(p3.targetAudioTrack == 3 and not p3.willCreateAudioTrack, 'A3 free accepted')

    -- Index 6 missing with allowCreate=false -> blocked; allowCreate=true -> allowed
    reject(function()
        e.api.preview({ id = 't3', projectId = 'proj-1', args = { path = 'C:/t.otio', template = { enabled = true, timelineId = 'tpl-id', audioMode = 'index', audioTrackIndex = 6, audioAllowCreate = false } } })
    end, '未允许自动补建', 'missing track blocked when allowCreate=false')

    local p6 = e.api.preview({ id = 't4', projectId = 'proj-1', args = { path = 'C:/t.otio', template = { enabled = true, timelineId = 'tpl-id', audioMode = 'index', audioTrackIndex = 6, audioAllowCreate = true } } })
    check(p6.targetAudioTrack == 6 and p6.willCreateAudioTrack, 'missing A6 allowed when allowCreate=true')

    -- Locked & disabled track checks
    e.ep:SetTrackLock('audio', 3, true)
    reject(function()
        e.api.preview({ id = 't5', projectId = 'proj-1', args = { path = 'C:/t.otio', template = { enabled = true, timelineId = 'tpl-id', audioMode = 'index', audioTrackIndex = 3 } } })
    end, '已锁定', 'locked audio track blocked')
    e.ep:SetTrackLock('audio', 3, false); e.ep:SetTrackEnable('audio', 3, false)
    reject(function()
        e.api.preview({ id = 't6', projectId = 'proj-1', args = { path = 'C:/t.otio', template = { enabled = true, timelineId = 'tpl-id', audioMode = 'index', audioTrackIndex = 3 } } })
    end, '已禁用', 'disabled audio track blocked')
    e.ep:SetTrackEnable('audio', 3, true)

    -- Name match & duplicate ambiguity
    e.ep:SetTrackName('audio', 3, '片尾音效')
    local pn = e.api.preview({ id = 't7', projectId = 'proj-1', args = { path = 'C:/t.otio', template = { enabled = true, timelineId = 'tpl-id', audioMode = 'name', audioTrackName = '片尾音效' } } })
    check(pn.targetAudioTrack == 3, 'name mode matched A3')
    e.ep:SetTrackName('audio', 4, '片尾音效')
    reject(function()
        e.api.preview({ id = 't8', projectId = 'proj-1', args = { path = 'C:/t.otio', template = { enabled = true, timelineId = 'tpl-id', audioMode = 'name', audioTrackName = '片尾音效' } } })
    end, '存在多个名为“片尾音效”', 'ambiguous track names rejected')

    -- Auto END_SFX occupied -> END_SFX_2 created
    e.ep:SetTrackName('audio', 2, 'END_SFX')
    local pAuto2 = e.api.preview({ id = 't9', projectId = 'proj-1', args = { path = 'C:/t.otio', template = { enabled = true, timelineId = 'tpl-id', audioMode = 'auto', audioTrackName = 'END_SFX', audioAllowCreate = true } } })
    check(pAuto2.targetAudioTrack == 5 and pAuto2.targetAudioTrackLabel:find('END_SFX_2', 1, true), 'occupied END_SFX falls back to END_SFX_2')

    -- Manual duration mode overrides template duration
    local pMan = e.api.preview({ id = 't10', projectId = 'proj-1', args = { path = 'C:/t.otio', seconds = 4, template = { enabled = true, timelineId = 'tpl-id', audioMode = 'index', audioTrackIndex = 3, durationMode = 'manual' } } })
    check(pMan.durationFrames == 120, 'manual duration mode overrides template 76f to 120f @ 30fps')
end

-- 5. Missing template media, abort_cleanup of temp timelines, and resume_check during template phase
do
    local e = make_env()
    local src = e.ep:add_clip('video', 1, 0, 100, 'm-v1', 0, 'ep.mp4')
    e.ep.position = 40

    fake_missing_paths['C:\\tpl\\定帧-.mp4'] = true
    reject(function()
        e.api.preview({ id = 't-miss', projectId = 'proj-1', args = { path = 'C:/t.otio', template = { enabled = true, timelineId = 'tpl-id' } } })
    end, '缺失', 'missing template media blocked before execution')
    fake_missing_paths['C:\\tpl\\定帧-.mp4'] = nil

    -- Abort cleanup removes temporary duplicate timeline & restores original active timeline
    e.api.preview({ id = 'tok-abort', projectId = 'proj-1', args = { path = 'C:/t.otio', template = { enabled = true, timelineId = 'tpl-id', audioMode = 'index', audioTrackIndex = 3 } } })
    local step = function(name) return e.api.step({ projectId = 'proj-1', args = { token = 'tok-abort', step = name } }) end
    step('before_copy'); e.sim_copy_single(src, false); step('before_paste')
    local copyV = e.sim_paste(); step('after_paste'); step('before_freeze')
    copyV.frozen = true; copyV.source = 40; step('after_freeze')
    step('before_duration'); copyV.finish = copyV.start + 76; step('verify_freeze')
    step('template_prepare_video')
    check(#e.p.timelines == 3, 'temp duplicate exists during copy')
    check(step('resume_check').phase == 'tpl_copy_video', 'resume_check handles autosave during template copy')
    step('template_before_paste_video')
    e.ep.position=e.ep.position+1
    reject(function() step('template_check_paste') end,'播放头','moved playhead blocks mixed paste')
    e.api.step({ projectId = 'proj-1', args = { step = 'abort_cleanup' } })
    check(#e.p.timelines == 2 and e.p:GetCurrentTimeline() == e.ep, 'abort_cleanup removes temp duplicate and restores episode timeline')
    check(not e.ep:GetIsTrackLocked('video',1) and not e.ep:GetIsTrackLocked('audio',1),'abort also releases paste protection')
end

-- 6. A2 dialogue / A1 free, video-only template (no audio), multi-audio template rejection, V2 freeze track shift, and unexpected clip guard
do
    local e = make_env({ fps = 24 })
    local src = e.ep:add_clip('video', 1, 0, 100, 'm-v1', 0, 'ep.mp4')
    e.ep:add_clip('audio', 2, 0, 100, 'm-a2', 0, '对白在A2')
    e.ep.position = 40
    local p1 = e.api.preview({ id = 'a1-free', projectId = 'proj-1', args = { path = 'C:/t.otio', template = { enabled = true, timelineId = 'tpl-id', audioMode = 'index', audioTrackIndex = 1 } } })
    check(p1.targetAudioTrack == 1, 'A1 free accepted even when A2 is occupied')

    -- freezeVideoTrack = 2 shifts template V2..V4 up to V3..V5
    local pShift = e.api.preview({ id = 'v2-shift', projectId = 'proj-1', args = { path = 'C:/t.otio', template = { enabled = true, timelineId = 'tpl-id', freezeVideoTrack = 2, audioMode = 'index', audioTrackIndex = 3 } } })
    check(pShift.targetVideoTrack == 2, 'target video track V2 accepted')

    -- Multi-audio track template rejected explicitly
    e.tpl:add_clip('audio', 2, 0, 84, 'm-sfx2', 0, '额外音效.mp3', { filePath = 'C:\\tpl\\extra.mp3' })
    reject(function()
        e.api.preview({ id = 'multi-a', projectId = 'proj-1', args = { path = 'C:/t.otio', template = { enabled = true, timelineId = 'tpl-id' } } })
    end, '多条音频轨', 'multi-audio template explicitly unsupported')

    -- Video-only template (0 audio clips) succeeds without audio pass
    local tplVOnly = e.tpl:DuplicateTimeline('纯视频模板')
    tplVOnly.id = 'tpl-v-only'
    local aDel = {}
    for tr = 1, 2 do for _, c in ipairs(tplVOnly:GetItemListInTrack('audio', tr)) do aDel[#aDel + 1] = c end end
    tplVOnly:DeleteClips(aDel, false)
    local pVo = e.api.preview({ id = 'vo-ok', projectId = 'proj-1', args = { path = 'C:/t.otio', template = { enabled = true, timelineId = 'tpl-v-only' } } })
    check(pVo.targetAudioTrack == 0 and pVo.expectedNewClips == 4, 'video-only template skips audio cleanly')
    local step = function(name) return e.api.step({ projectId = 'proj-1', args = { token = 'vo-ok', step = name } }) end
    step('before_copy'); e.sim_copy_single(src, false); step('before_paste')
    local copyV = e.sim_paste(); step('after_paste'); step('before_freeze')
    copyV.frozen = true; copyV.source = 40; step('after_freeze')
    step('before_duration'); copyV.finish = 176; step('verify_freeze')
    step('template_prepare_video'); e.sim_select_all_and_copy()
    step('template_before_paste_video'); e.sim_paste()
    -- Inject unexpected foreign clip on V5 -> must reject!
    e.ep:add_clip('video', 5, 100, 30, 'foreign', 0, '意外片段')
    reject(function() step('template_after_paste_video') end, '非预期片段', 'extra unexpected clip after paste rejected')
    e.api.step({ projectId = 'proj-1', args = { step = 'abort_cleanup' } })
end

-- 7. Native AAF audio path: non-zero origin (01:00:00:00 = 86400), END_SFX stereo creation, stem name ('定帧' vs '定帧.mp3'), subfolder MPI match, and -6dB preserved
do
    local origin = 86400
    local e = make_env({ fps = 24, origin = origin, nativeAaf = true, nativeFadeFrames = 20, requireEmptyVideo = true })
    local srcV3 = e.ep:add_clip('video', 3, origin + 200, 300, 'm-ep', 50, '36-4.mp4')
    local dlgA2 = e.ep:add_clip('audio', 2, origin + 200, 300, 'm-dlg', 0, '36-4.mp4')
    e.ep.position = origin + 350

    local preview = e.api.preview({
        id = 'tok-aaf', projectId = 'proj-1',
        args = {
            path = 'C:/tmp/核对.otio', seconds = 2,
            template = { enabled = true, timelineId = 'tpl-id', freezeVideoTrack = 1, audioMode = 'auto', audioTrackName = 'END_SFX', audioAllowCreate = true, audioShiftFrames = 1, durationMode = 'template' }
        }
    })
    check(preview.mode == 'full' and preview.targetAudioTrack == 5 and preview.willCreateAudioTrack, 'native AAF plans END_SFX on A5')
    local step = function(name) return e.api.step({ projectId = 'proj-1', args = { token = 'tok-aaf', step = name } }) end
    step('before_copy'); e.sim_copy_single(srcV3, true); step('before_paste')
    local copyV = e.sim_paste(); step('after_paste'); step('before_freeze')
    copyV.frozen = true; copyV.source = 200; step('freeze_ready')
    step('before_duration'); copyV.finish = copyV.start + 76; step('duration_ready')
    step('verify_freeze'); step('before_move_track')
    e.sim_move_clip(copyV, -1); e.sim_move_clip(copyV, -1)
    step('move_track_ready'); step('after_move_track')
    step('template_prepare_video'); e.sim_select_all_and_copy(); step('template_before_paste_video')
    e.sim_paste(); step('template_video_ready'); step('template_after_paste_video')

    local aPrep = step('template_prepare_audio')
    check(aPrep.applied == true and aPrep.method == 'native_aaf' and aPrep.targetTrack == 5, 'native AAF audio applied cleanly onto A5 END_SFX')
    check(e.p.refusedPopulatedTrack and not e.p.scannedUnrelatedBin, 'empty-only track deletion recovers and media lookup stops after finding the source')
    check(type(aPrep.timings.exportAafMs)=='number' and type(aPrep.timings.importAafMs)=='number','AAF export and import measured independently')
    check(e.ep:GetTrackCount('audio') == 5 and e.ep:GetTrackName('audio', 5) == 'END_SFX', 'no trailing extra tracks added')
    local a5 = e.ep:GetItemListInTrack('audio', 5)
    check(#a5 == 2 and a5[1]:GetName() == '定帧' and a5[1]:GetStart() == origin + 500 - 7 and a5[1]:GetEnd() == origin + 500 + 77, 'AAF audio stem, adjusted -7f offset, and non-zero origin exact')
    check(a5[2]:GetName() == '交叉淡变 0dB' and a5[2]:GetDuration() == 20 and a5[2]:GetEnd() == a5[1]:GetEnd(), 'native AAF retains the 20-frame tail transition without counting it as a second audio clip')
    check(a5[1]:GetMediaPoolItem():GetUniqueId() == 'm-sfx' and a5[1].volumeDb == -6.0, 'AAF preserves subfolder MPI and -6.0dB volume')
    step('template_after_paste_audio')
    local fin = step('finish')
    check(fin.verified and #e.p.timelines == 2 and dlgA2.start == origin + 200, 'native AAF full workflow verified and clean')
end

-- Episode 42 layout: V2/V3, A2 in template, sound seven frames ahead on A1.
for _,partial in ipairs({false,true}) do
    local e=make_env({nativeAaf=true,displayOffset=86400})
    e.tpl:DeleteTrack('video',4)
    e.tpl:AddTrack('audio',{index=1})
    for _,c in ipairs(e.tpl.clips) do
        if c.kind=='video' then c.start=c.start-1;c.finish=c.finish-1 end
    end
    local source=e.ep:add_clip('video',1,0,100,'story',0,'剧情')
    e.ep:add_clip('audio',2,40,60,'dialogue',0,'对白')
    e.ep.position=35
    local plan=e.api.preview({id='combined',projectId='proj-1',args={path='C:/tmp/t.otio',
        template={enabled=true,timelineId='tpl-id',audioMode='first_free'}}})
    check(plan.audioOffsetFrames==-7 and plan.targetAudioTrack==1,'first free A1 with template lead of seven frames')
    local function step(name) return e.api.step({projectId='proj-1',args={token='combined',step=name}}) end
    step('before_copy');e.sim_copy_single(source,false);step('before_paste')
    local freeze=e.sim_paste();step('after_paste');step('before_freeze')
    freeze.frozen=true;freeze.source=35;step('freeze_ready')
    step('before_duration');freeze.finish=176;step('verify_freeze')
    local prep=step('template_prepare_video')
    check(prep.combined and prep.pastePlayhead==93,'combined copy starts at the audio lead')
    e.sim_select_all_and_copy();step('template_before_paste_video');step('template_check_paste')
    local pasted=e.sim_paste()
    check(#pasted==3 and e.ep:GetItemListInTrack('audio',1)[1]:GetStart()==93
        and e.ep:GetItemListInTrack('video',2)[1]:GetStart()==100,'mixed native paste remaps A2 to A1 and aligns both video layers')
    if partial then
        e.ep:DeleteClips(e.ep:GetItemListInTrack('audio',1),false)
        check(not step('template_combined_ready').ready,'video alone cannot complete mixed paste')
        reject(function() step('template_after_paste_video') end,'音效未','partial paste fails strict verification')
        step('abort_cleanup')
    else
        check(step('template_combined_ready').ready,'all three items observed')
        step('template_after_paste_video')
        check(step('finish').verified and not e.p.aafExports and e.p.deletedTimelines==1,'one duplicate and no AAF export')
    end
    check(not e.ep:GetIsTrackLocked('audio',2) and e.tpl:GetItemListInTrack('audio',2)[1]~=nil,'episode locks and original template intact')
end

-- Recognized transitions must belong to the new template audio. The name alone is insufficient.
do
    local e = make_env()
    local t = e.ep
    t:add_clip('audio', 2, 100, 55, 'sfx', 0, '定帧.mp3')
    t:add_clip('audio', 2, 155, 40, 'logo', 0, '标志.mp3')
    local session = {
        baseline = {},
        templatePlan = {
            baseFrame = 100,
            audioPlan = {trackIndex = 2, trackName = '片尾音效'},
            template = {audioItems = {
                {kind = 'audio', name = '定帧.mp3', hasMedia = true, mediaId = 'sfx', duration = 55, offset = 0, endOffset = 55},
                {kind = 'audio', name = '标志.mp3', hasMedia = true, mediaId = 'logo', duration = 40, offset = 55, endOffset = 95}
            }}
        }
    }
    local function validate() return e.tplHelper.check_audio_pasted(t, session, true) end
    local fade = t:add_clip('audio', 2, 145, 20, nil, 0, 'Cross Fade (+3 dB)')
    check(validate() and session.templateAudioTransitionIds[fade.id], 'crossfade at the edit between matched template clips is accepted')
    local function reject_extra(track, start, duration, media, name, label)
        local extra = t:add_clip('audio', track, start, duration, media, 0, name)
        reject(validate, '非预期音频片段', label)
        t:DeleteClips({extra}, false)
    end
    reject_extra(1, 175, 20, nil, '交叉淡变 0dB', 'reject a fade on another audio track')
    reject_extra(2, 175, 20, 'extra-sfx', '交叉淡变 0dB', 'reject a media-backed clip even if named like a transition')
    reject_extra(2, 110, 20, nil, '交叉淡变 0dB', 'reject a transition that touches no matched clip edge')
    reject_extra(2, 175, 25, nil, '交叉淡变 0dB', 'reject a transition extending past the matched template audio')
    reject_extra(2, 145, 20, nil, '交叉淡变 0dB', 'reject a second transition on the same edit')
    reject_extra(2, 175, 20, nil, '其他效果', 'reject an unknown item at the end of the template audio')
end

-- 8. Sequential first_free audio mode: scans from A1 down, picks first usable track (tail free or blank), falls back cleanly when all occupied
do
    local e = make_env({ fps = 24, nativeAaf = true, displayOffset = 86400 })
    local src = e.ep:add_clip('video', 1, 0, 100, 'm-ep', 0, 'ep36.mp4')
    -- A1 has early dialogue [0..50] (free at tail 92..176); A2 has overlap [80..100]
    e.ep:add_clip('audio', 1, 0, 50, 'm-dlg1', 0, 'a1_early.mp4')
    e.ep:add_clip('audio', 2, 80, 20, 'm-dlg2', 0, 'a2_tail.mp4')
    e.ep.position = 40
    local p36 = e.api.preview({ id = 'ff-a1', projectId = 'proj-1', args = { path = 'C:/tmp/t.otio', template = { enabled = true, timelineId = 'tpl-id', audioAllowCreate = true } } })
    check(p36.targetAudioTrack == 1 and not p36.willCreateAudioTrack, 'first_free picks A1 when A1 tail [92..176] is unoccupied')

    -- Now occupy A1 tail [90..100], lock A2 (even if A2 tail free), disable A3 -> must skip A1,A2,A3 and pick A4!
    e.ep:add_clip('audio', 1, 90, 10, 'm-dlg1b', 0, 'a1_tail.mp4')
    e.ep:SetTrackLock('audio', 2, true)
    e.ep:SetTrackEnable('audio', 3, false)
    local pA4 = e.api.preview({ id = 'ff-a4', projectId = 'proj-1', args = { path = 'C:/tmp/t.otio', template = { enabled = true, timelineId = 'tpl-id', audioMode = 'first_free', audioTrackName = 'END_SFX', audioAllowCreate = true, audioShiftFrames=2 } } })
    check(pA4.targetAudioTrack == 4 and not pA4.willCreateAudioTrack, 'first_free skips A1(occupied), A2(locked), A3(disabled) and picks blank A4')

    -- Execute full flow onto A4 via native_aaf (verifies A1..A3 preserved untouched, A4 filled without creating A5)
    local step = function(name) return e.api.step({ projectId = 'proj-1', args = { token = 'ff-a4', step = name } }) end
    step('before_copy'); e.sim_copy_single(src, false); step('before_paste')
    local copyV = e.sim_paste(); step('after_paste'); step('before_freeze')
    copyV.frozen = true; copyV.source = 40; step('freeze_ready')
    step('before_duration'); copyV.finish = 176; step('verify_freeze')
    step('template_prepare_video'); e.sim_select_all_and_copy(); step('template_before_paste_video')
    e.sim_paste(); step('template_video_ready'); step('template_after_paste_video')
    local aPrep = step('template_prepare_audio')
    check(aPrep.applied and aPrep.targetTrack == 4 and e.ep:GetTrackCount('audio') == 4, 'first_free writes audio cleanly to A4 without adding A5')
    step('template_after_paste_audio')
    local fin = step('finish')
    check(fin.verified and #e.ep:GetItemListInTrack('audio', 1) == 2 and #e.ep:GetItemListInTrack('audio', 4) == 1, 'first_free preserves A1..A3 and places audio on A4')
    check(e.ep:GetItemListInTrack('audio',4)[1]:GetStart()==94 and pA4.insertStartTimecode=='01:00:04:04','AAF uses relative offset, positive trim adjustment and distinct nonzero display origin')

    -- Next trigger with A1..A4 all occupied: disallow create rejects; allow create appends A5
    local eAll = make_env({ fps = 24, nativeAaf = true })
    eAll.ep:add_clip('video', 1, 0, 100, 'm-ep', 0, 'ep_full.mp4')
    for tr = 1, 4 do eAll.ep:add_clip('audio', tr, 92, 12, 'm-d' .. tr, 0, 'a' .. tr .. '_tail.mp4') end
    eAll.ep.position = 40
    reject(function()
        eAll.api.preview({ id = 'ff-deny', projectId = 'proj-1', args = { path = 'C:/tmp/t.otio', template = { enabled = true, timelineId = 'tpl-id', audioMode = 'first_free', audioAllowCreate = false } } })
    end, '均已占用', 'first_free stops cleanly when all tracks occupied and allowCreate=false')
    local pFallback = eAll.api.preview({ id = 'ff-fb', projectId = 'proj-1', args = { path = 'C:/tmp/t.otio', template = { enabled = true, timelineId = 'tpl-id', audioMode = 'first_free', audioTrackName = 'END_SFX', audioAllowCreate = true } } })
    check(pFallback.targetAudioTrack == 5 and pFallback.willCreateAudioTrack, 'first_free only creates A5 at bottom when A1..A4 all occupied')
end

do
    local e=make_env({fps=24,nativeAaf=true})
    e.ep:add_clip('video',1,0,100,'m-ep',0,'story.mp4');e.ep.position=40
    local cfg={enabled=true,timelineId='tpl-id',audioMode='first_free',audioShiftFrames=-3,audioRoles={['1']='对白',['2']='对白'}}
    local function preview()
        return e.api.preview({id='shift',projectId='proj-1',args={path='C:/tmp/t.otio',template=cfg}})
    end
    local plan=preview()
    check(plan.targetAudioTrack==3 and plan.audioOffsetFrames==-11,'skip multiple dialogue overrides and apply signed shift')
    cfg.audioMode='index';cfg.audioTrackIndex=2
    reject(preview,'对白','explicit index cannot replace dialogue')
    cfg.audioRoles=nil;e.ep:SetTrackName('audio',2,'对白 A')
    reject(preview,'对白','auto-recognized dialogue protected on explicit index')
    cfg.audioMode='first_free';e.ep.GetIsTrackLocked=function() return nil end
    reject(preview,'锁定状态','unknown lock cannot authorize template write')
end
-- Cross-rate workflow, including real-world 24 fps template timing (8..84)
-- on a 25 fps destination. Source and episode have independent clock origins.
for _,case in ipairs({
    {src=24,dst=25,frames=79,lead=8,shift=0},
    {src=24,dst=25,frames=79,lead=8,shift=0,pasteClock='group',videoEnd=80,audioEnd=80},
    {src=24,dst=25,frames=79,lead=8,shift=0,pasteClock='duration',audioEnd=80},
    {src=25,dst=24,frames=73,lead=8,shift=0},
    {src=24,dst=30,frames=95,lead=10,shift=3,manual=true},
    {src=30,dst=25,frames=63,lead=7,shift=-2},
    {src=24,dst=60,frames=190,lead=20,shift=0}
}) do
    local origin=400
    local e=make_env({fps=case.dst,templateFps=case.src,origin=origin,displayOffset=case.dst*3600-origin,nativeAaf=true,pasteClock=case.pasteClock})
    local source=e.ep:add_clip('video',1,origin,200,'story',0,'剧情')
    e.ep:add_clip('audio',1,origin,200,'dialogue',0,'对白')
    e.ep.position=origin+45
    local cfg={enabled=true,timelineId='tpl-id',audioMode='first_free',audioShiftFrames=case.shift,
        durationMode=case.manual and 'manual' or 'template'}
    local function preview()
        return e.api.preview({id='rate',projectId='proj-1',args={path='C:/tmp/t.otio',template=cfg,seconds=2}})
    end
    local function step(name) return e.api.step({projectId='proj-1',args={token='rate',step=name}}) end
    local plan=preview()
    local duration=case.manual and 2*case.dst or case.frames
    check(plan.templateFps==case.src and plan.fps==case.dst and plan.templateSourceFrames==76 and plan.templateDurationFrames==case.frames,'both time bases kept')
    check(plan.durationFrames==duration and plan.durationTimecode==core.frame_timecode(duration,case.dst),'duration in destination frames')
    check(plan.audioOffsetFrames==case.shift-case.lead and plan.targetAudioTrack==2,'convert lead before applying target-frame shift')
    check(plan.insertStartTimecode==core.frame_timecode(case.dst*3600+200,case.dst),'display origin is never scaled')
    step('before_copy');e.sim_copy_single(source,false);step('before_paste')
    local freeze=e.sim_paste();step('after_paste');step('before_freeze')
    freeze.frozen=true;freeze.source=45;step('freeze_ready')
    step('before_duration');freeze.finish=freeze.start+duration;step('verify_freeze')
    local prep=step('template_prepare_video')
    check(prep.combined==(case.shift==0) and e.p.current.fps==case.src,'duplicate retains original clock')
    e.sim_select_all_and_copy();step('template_before_paste_video')
    if prep.combined then step('template_check_paste') end
    local clips=e.sim_paste()
    check(clips[1].start==origin+200 and clips[1]:GetDuration()==(case.videoEnd or case.frames),'all pasted layers aligned with the freeze')
    check(step('template_video_ready').ready,'exact converted video matches')
    clips[1].start=clips[1].start+1
    check(not step('template_video_ready').ready,'a misplaced layer is still rejected')
    clips[1].start=clips[1].start-1
    if case.src==24 and case.dst==25 then
        local last=clips[1].finish;clips[1].finish=clips[1].start+78
        check(not step('template_video_ready').ready,'78 frames is not a calculated 24 to 25 fps duration')
        clips[1].finish=last
    end
    step('template_after_paste_video')
    if not prep.combined then
        local ap=step('template_prepare_audio')
        check(ap.method=='clipboard' and not e.p.aafExports,'different time bases never mixed in AAF offset')
        e.sim_select_all_and_copy();step('template_before_paste_audio');e.sim_paste()
        check(step('template_audio_ready').ready,'separate audio correctly located')
        step('template_after_paste_audio')
    end
    local sound=e.ep:GetItemListInTrack('audio',2)[1]
    check(sound.start==origin+200-case.lead+case.shift and sound.finish==origin+200+(case.audioEnd or case.frames)+case.shift,'calculated sound endpoints before and after trim')
    check(step('finish').verified and e.ep.fps==case.dst and e.tpl.fps==case.src and #e.p.timelines==2,'verified without changing rates or retaining temp timelines')
    check(e.tpl.clips[1]:GetDuration()==76 and e.tpl.clips[4]:GetDuration()==84,'original source untouched')
    reject(preview,'请勿重复生成','existing converted template not duplicated')
    e.ep:DeleteClips({freeze},false)
    check(preview().mode=='fill_freeze','existing converted template can be filled')
end

do
    local e=make_env({fps=25,templateFps=24})
    local src=e.ep:add_clip('video',1,0,200,'story',0,'剧情')
    local function preview()
        return e.api.preview({id='rate-guard',projectId='proj-1',args={path='C:/tmp/t.otio',
            template={enabled=true,timelineId='tpl-id',audioMode='first_free'}}})
    end
    local function step(name) return e.api.step({projectId='proj-1',args={token='rate-guard',step=name}}) end
    e.ep.position=45;preview()
    e.ep.fps=30
    reject(function() step('before_copy') end,'帧率已变化','rate changes after preview still stop')
    e.ep.fps=25
    step('before_copy');e.sim_copy_single(src,false);step('before_paste')
    local freeze=e.sim_paste();step('after_paste');step('before_freeze')
    freeze.frozen=true;freeze.source=45;step('freeze_ready')
    step('before_duration');freeze.finish=279;step('verify_freeze')
    e.tpl.fps=25
    reject(function() step('template_prepare_video') end,'模板时间线帧率已变化','re-check source in its own clock')
    step('abort_cleanup')
    check(e.p.current==e.ep and #e.p.timelines==2,'unexpected template change cleans up the private copy')
end

do
    local e=make_env({fps=24,templateFps=60})
    e.ep:add_clip('video',1,0,200,'story',0,'剧情')
    e.tpl:add_clip('video',3,8,1,'tiny',0,'一帧')
    reject(function() e.api.preview({id='tiny',projectId='proj-1',args={path='C:/tmp/t.otio',
        template={enabled=true,timelineId='tpl-id'}}}) end,'不足一帧','a source layer may not disappear silently')
end
print('PASS ' .. checks .. ' freeze template and audio track checks')
