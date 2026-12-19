local M = dofile('src/connectors/resolve/core.lua')

local checks = 0
local function check(ok, msg)
    assert(ok, 'FAIL: ' .. tostring(msg))
    checks = checks + 1
end

local tmpBase = os.getenv('TEMP') or 'C:\\Windows\\Temp'
local work = M.job(tmpBase, 'XiaoluMergeSpec_')

local function make_dir(name)
    local p = work .. '\\' .. name
    M.mkdir_new(p)
    return p
end

local function make_timeline(name, withSubtitles)
    return {
        GetName = function() return name end,
        GetSetting = function(_, k)
            if k == 'timelineFrameRate' then return '24' end
            return ''
        end,
        GetStartFrame = function() return 0 end,
        GetEndFrame = function() return 240 end,
        GetTrackCount = function(_, kind)
            if kind == 'subtitle' then return withSubtitles and 1 or 0 end
            return 0
        end,
        GetItemListInTrack = function(_, kind, idx)
            if kind == 'subtitle' and idx == 1 and withSubtitles then
                return {
                    {
                        GetStart = function() return 0 end,
                        GetEnd = function() return 48 end,
                        GetName = function() return '测试字幕' end,
                    }
                }
            end
            return {}
        end,
        Export = function(_, path, kind)
            assert(kind == 'EXPORT_DRT', 'expected EXPORT_DRT')
            M.write_atomic(path, 'DRT-CONTENT-' .. name)
            return true
        end,
    }
end

local resolve = { EXPORT_DRT = 'EXPORT_DRT' }
local job = make_dir('job')

-- 1. DRT + Media merged into same directory (5-工程打包\7\7.drt + folder 5-工程打包\7)
do
    local pack = make_dir('5-工程打包')
    local tl = make_timeline('7', true)
    local plan = M.prepare(tl, {
        drt = true, drtDir = pack, drtInFolder = true,
        media = true, mediaDir = pack,
    }, resolve, job, 1)
    check(plan.outputName == '7', 'drt+media stem is 7')
    check(plan.folder == pack .. '\\7', 'drt+media folder is pack\\7')
    check(plan.exports.drt.status == 'ok', 'drt exported ok inside merged folder')
    check(plan.exports.drt.path == pack .. '\\7\\7.drt', 'drt path is pack\\7\\7.drt')
    check(M.exists(pack .. '\\7\\7.drt'), 'drt file exists on disk')
end

-- 2. DRT + SRT merged into same directory without media
do
    local pack = make_dir('工程字幕合并')
    local tl = make_timeline('8', true)
    local plan = M.prepare(tl, {
        drt = true, drtDir = pack, drtInFolder = true,
        srt = true, srtDir = pack, srtInFolder = true,
        track = 1, keepBlank = false,
    }, resolve, job, 2)
    check(plan.outputName == '8', 'drt+srt stem is 8')
    check(plan.exports.drt.status == 'ok' and plan.exports.drt.path == pack .. '\\8\\8.drt', 'drt in pack\\8\\8.drt')
    check(plan.exports.srt.status == 'ok' and plan.exports.srt.path == pack .. '\\8\\8.srt', 'srt in pack\\8\\8.srt')
    check(M.exists(pack .. '\\8\\8.drt') and M.exists(pack .. '\\8\\8.srt'), 'both drt and srt exist inside pack\\8')
end

-- 3. DRT + Media merged into 5-工程打包, while SRT stays flat in 3-srt
do
    local pack = make_dir('混合工程包')
    local srtDir = make_dir('3-srt')
    local tl = make_timeline('9', true)
    local plan = M.prepare(tl, {
        drt = true, drtDir = pack, drtInFolder = true,
        media = true, mediaDir = pack,
        srt = true, srtDir = srtDir, srtInFolder = false,
        track = 1, keepBlank = false,
    }, resolve, job, 3)
    check(plan.folder == pack .. '\\9', 'mixed media folder is pack\\9')
    check(plan.exports.drt.path == pack .. '\\9\\9.drt', 'mixed drt inside pack\\9')
    check(plan.exports.srt.path == srtDir .. '\\9.srt', 'mixed srt stays flat in 3-srt')
    check(M.exists(pack .. '\\9\\9.drt') and M.exists(srtDir .. '\\9.srt'), 'mixed files exist at expected locations')

    -- 4. Collision on existing pack\9 steps ALL outputs together to 9__2
    local plan2 = M.prepare(tl, {
        drt = true, drtDir = pack, drtInFolder = true,
        media = true, mediaDir = pack,
        srt = true, srtDir = srtDir, srtInFolder = false,
        track = 1, keepBlank = false,
    }, resolve, job, 4)
    check(plan2.outputName == '9__2', 'collision steps stem to 9__2')
    check(plan2.folder == pack .. '\\9__2', 'collision media folder is 9__2')
    check(plan2.exports.drt.path == pack .. '\\9__2\\9__2.drt', 'collision drt is 9__2.drt')
    check(plan2.exports.srt.path == srtDir .. '\\9__2.srt', 'collision flat srt also steps to 9__2.srt')
end

-- 5. SRT-only with srtInFolder=true when timeline has no subtitles removes empty orphan folder
do
    local pack = make_dir('仅字幕空轨')
    local tl = make_timeline('10', false)
    local plan = M.prepare(tl, {
        srt = true, srtDir = pack, srtInFolder = true,
        track = 1, keepBlank = false,
    }, resolve, job, 5)
    check(plan.exports.srt.status == 'skipped', 'empty subtitle track skipped')
    check(not M.exists(pack .. '\\10'), 'empty orphan folder cleaned up when srt-only skipped')
end

print('PASS ' .. checks .. ' export merge mode checks')
