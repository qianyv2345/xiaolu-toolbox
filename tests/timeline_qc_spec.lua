local M=dofile('src/connectors/resolve/core.lua')
local Q=dofile('src/connectors/resolve/timeline_qc.lua')(M)
local count=0
local function check(ok,label) count=count+1;assert(ok,label) end
local function fails(fn) return not pcall(fn) end
for _,test in ipairs({
    {'23.976','01:00:00:00',86400},{24,'01:00:00:00',86400},{25,'01:00:00:00',90000},
    {'30000/1001','00:01:00;02',1800},{29.97,'00:10:00;00',17982},{29.97,'01:00:00;00',107892},
    {29.97,'01:00:00:00',108000},{30,'00:01:00:00',1800},{50,'01:00:00:00',180000},
    {59.94,'00:01:00;04',3600},{59.94,'00:10:00;00',35964},{60,'00:01:00:00',3600}}) do
    local fps=M.fps(test[1]);local tc=test[2];local df=tc:find(';',1,true)~=nil
    check(M.timecode_frame(tc,fps)==test[3],tc)
    check(M.frame_timecode(test[3],fps,df)==tc,'inverse '..tc)
    for _,offset in ipairs({-1,0,1,19,500,1798}) do local frame=test[3]+offset
        check(M.timecode_frame(M.frame_timecode(frame,fps,df),fps)==frame,'boundary round trip')
    end
end
check(fails(function() M.timecode_frame('00:01:00;00',M.fps(29.97)) end),'nonexistent label')
check(fails(function() M.timecode_frame('00:00:00;00',24) end),'unsupported DF')
check(fails(function() M.timecode_frame('00:59:60:00',25) end),'invalid seconds')
check(M.fps(' 29.97 DF ')==M.fps('30000/1001') and M.fps('24 fps')==24,'native rate suffixes and rational fps')
for _,invalid in ipairs({'-24','30000/0','24/-1','没有24帧率'}) do check(fails(function() M.fps(invalid) end),'invalid frame rate '..invalid) end
check(fails(function() M.require_writable_track({GetIsTrackEnabled=function() return true end,GetIsTrackLocked=function() end},'video',1) end),'unknown lock blocks write')
check(fails(function() M.resolve_items(nil) end),'unknown clip list blocks write')
check(#M.resolve_items({__flags=0})==0 and #M.resolve_items({[3]={},__flags=0})==1,'sparse/empty SDK tables')
local reads={clips=0,timelines=0,names=0,folders=0,switches=0}
local root={GetName=function() return 'Master' end,GetUniqueId=function() return 'root' end,GetSubFolderList=function() return {} end}
local pool={GetRootFolder=function() return root end}
local clips={}
local function clip(a,b) return {GetStart=function() return a end,GetEnd=function() return b end} end
local timelines={}
for i=1,120 do
    local uid='T'..i
    local t={name=tostring(i),start=86400,finish=86500}
    t.GetUniqueId=function() return uid end
    t.GetName=function() reads.names=reads.names+1;return t.name end
    t.GetStartFrame=function() return t.start end;t.GetEndFrame=function() return t.finish end
    t.GetStartTimecode=function() return '01:00:00:00' end
    t.GetSetting=function(_,k) return ({timelineFrameRate='24',timelineResolutionWidth='1920',timelineResolutionHeight='1080'})[k] end
    t.GetTrackCount=function(_,kind) return kind=='video' and 1 or kind=='audio' and 2 or 1 end
    t.GetItemListInTrack=function(_,kind)
        if kind=='subtitle' then return {clip(86401,86405),clip(86404,86408)} end
        return {__flags=0,[1]=clip(86400,86410),[3]=clip(86411,86450),[7]=clip(86420,86430),[9]=clip(86450,86500)}
    end
    t.GetMediaPoolItem=function() return nil end
    timelines[i]=t
end
for i=1,5000 do clips[i]={GetUniqueId=function() reads.clips=reads.clips+1;return 'C'..i end} end
root.GetClipList=function() reads.folders=reads.folders+1;return clips end
local current=timelines[1]
local p={GetTimelineCount=function() return #timelines end,GetMediaPool=function() return pool end,
    GetTimelineByIndex=function(_,i) reads.timelines=reads.timelines+1;return timelines[i] end,
    GetCurrentTimeline=function() return current end,IsRenderingInProgress=function() return false end,
    SetCurrentTimeline=function(_,t) current=t;reads.switches=reads.switches+1;return true end}
local ids={'unique:T120','unique:T2'}
M.catalog(p) -- Previous bridge selection always called catalog().
local previousClips,previousNames,previousFolders=reads.clips,reads.names,reads.folders
reads.clips,reads.names,reads.folders=0,0,0
local selected=M.selected_timelines(p,ids)
check(selected[1].index==120 and selected[2].index==2,'preserve checked order')
check(previousClips==5000 and reads.clips==0 and previousNames==120 and reads.names==2 and reads.folders==0,'no bin scan for two selected timelines')
print(string.format('SELECTION 120 timelines/5000 media/2 selected: media IDs %d -> %d, timeline names %d -> %d, bin lists %d -> %d',previousClips,reads.clips,previousNames,reads.names,previousFolders,reads.folders))
check(fails(function() M.selected_timelines(p,{'unique:T2','unique:T2'}) end),'duplicate selection')
timelines[2].name='第120集'
local rules={names=true,gaps=true,overlaps=true,subtitle=true,subtitleTiming=true,width=1080,height=1080,fps='24',videoTracks=1,audioTracks=2,startTC='01:00:00:00'}
local report=Q.scan(p,{ids=ids,rules=rules},function() end)
check(#report.timelines==2 and report.unknown==0 and #report.findings==10,'batch report covers two episodes')
local found={}
for _,issue in ipairs(report.findings) do found[issue.kind]=issue;check(issue.autoFix==false and issue.id~='' and issue.advice~='','issue schema') end
check(found['全轨画面空隙'].frame==86410 and found['全轨画面空隙'].description:find('1 帧',1,true),'half-open single frame gap')
check(found['视频同轨重叠'].frame==86420 and found['字幕重叠'].frame==86404,'nested overlap does not create a false gap')
check(found['视频同轨重叠'].elapsedMs==833 and found['视频同轨重叠'].timecode=='01:00:00:20','location uses elapsed time and Resolve timecode from a nonzero start')
check(found['集数重复'].elapsedMs==nil and found['集数重复'].timecode==nil,'timeline-wide issues have no invented location')
check(found['集数重复'] and found['画面宽度'] and not found['画面高度'],'project template comparison')
check(Q.render_gate(report).gateStatus=='blocked','spec errors block render')
local preflight=Q.scan(p,{ids=ids,rules=rules,renderPreflight=true},function() end)
local preflightKinds={}
for _,finding in ipairs(preflight.findings) do preflightKinds[finding.kind]=true end
check(not preflightKinds['视频同轨重叠'] and preflightKinds['全轨画面空隙'] and preflightKinds['字幕重叠'] and rules.overlaps,'render preflight skips saved manual overlap setting but retains other checks')
local overlapOnly=Q.scan(p,{ids=ids,rules={overlaps=true},renderPreflight=true},function() end)
check(overlapOnly.checked==0 and Q.render_gate(overlapOnly)==nil,'manual overlap alone never opens a render review')
local onlyWarnings=Q.scan(p,{ids=ids,rules={gaps=true}},function() end)
local decision=Q.render_gate(onlyWarnings)
check(decision.gateStatus=='warnings' and Q.render_gate(onlyWarnings,decision.warningKey)==nil,'reviewed warnings can proceed')
check(decision.findings[1].elapsedMs==417 and decision.findings[1].timecode=='01:00:00:10','render review receives location')
onlyWarnings.findings[1].frame=86422
check(Q.render_gate(onlyWarnings,decision.warningKey)~=nil,'new or moved warning needs fresh confirmation')
check(Q.render_gate({findings={}})==nil,'clean report passes')
for _,case in ipairs({{'对白A','对白'},{'Dialog 2','对白'},{'SFX','普通音效'},{'环境 1','环境音'},{'BGM','背景音乐'},
    {'END_SFX','定帧音效'},{'音频 2','未知'},{'对白+音乐','未知'},{'自定义', '旁白',{['2']='旁白'}}}) do
    check(M.audio_role(case[1],2,case[3])==case[2],'audio role '..case[1])
end
check(reads.switches==0,'check never switches timeline')
local empty=Q.scan(p,{current=true,rules={names=true}},function() end)
check(#empty.timelines==1 and #empty.findings==0 and empty.checked==1,'current only')
local profile=Q.profile(p,function() end)
check(profile.id=='unique:T1' and profile.profile.width==1920 and profile.profile.fps=='24' and profile.profile.audioTracks==2 and profile.profile.startTC=='01:00:00:00','capture read-only delivery profile')
local originalTimecode,originalSetting=current.GetStartTimecode,current.GetSetting
current.GetStartTimecode=function() error('unavailable') end
local noTimecode=Q.scan(p,{current=true,rules={gaps=true}},function() end)
check(noTimecode.unknown==0 and noTimecode.findings[1].elapsedMs==417 and noTimecode.findings[1].timecode==nil,'unavailable timecode preserves elapsed position and severity')
current.GetSetting=function() error('unavailable') end
local noRate=Q.scan(p,{current=true,rules={gaps=true}},function() end)
check(noRate.unknown==0 and noRate.findings[1].frame==86410 and noRate.findings[1].elapsedMs==nil,'unavailable rate preserves frame and severity')
current.GetStartTimecode,current.GetSetting=originalTimecode,originalSetting
local originalVideo=current.GetItemListInTrack
local spanReads=0
local function shot(a,b,head,tail)
    local item=clip(a,b);item.GetLeftOffset=function() return head end;item.GetRightOffset=function() return tail end;return item
end
current.GetItemListInTrack=function()
    spanReads=spanReads+1
    return {shot(86400,86412,0,1),shot(86403,86406,0,0),shot(86412,86423,4,8),shot(86423,86445,3,nil),shot(86445,86460,3,8),shot(86461,86500,0,0)}
end
local handles=Q.scan(p,{current=true,rules={gaps=true,handles=true,tailHandleFrames=3,headHandleFrames=4}},function() end)
local cutFindings={};for _,row in ipairs(handles.findings) do if row.kind=='剪辑点余帧' then cutFindings[row.frame]=row end end
check(spanReads==1 and cutFindings[86412].description:find('1 / 3',1,true),'shared V1 read and exact preceding clip despite earlier nested item')
check(cutFindings[86423].description:find('3 / 4',1,true) and not cutFindings[86461],'both handle thresholds; gaps excluded')
check(handles.unknown==1 and cutFindings[86445].level=='未核实' and Q.render_gate(handles).gateStatus=='blocked','unavailable native handles reported at correct cut')
local function sourceSpan(n,path)
    local item=clip(86400+n*5,86405+n*5)
    item.GetMediaPoolItem=function() if path then return {GetClipProperty=function() return {['File Path']=path} end} end end
    return item
end
current.GetItemListInTrack=function(_,kind) if kind~='video' then return {} end;return {sourceSpan(0,'D:/fixture/a.mp4'),sourceSpan(1,'D:/fixture/a.mp4'),sourceSpan(2,'D:/fixture/nonexistent.mp4'),
    sourceSpan(3,'D:/fixture/img[1-20].png'),sourceSpan(4,nil),sourceSpan(5,'D:/fixture/unavailable.mp4')} end
local nativeExists=M.exists;local fileReads=0
M.exists=function(path) fileReads=fileReads+1;if path:find('unavailable') then error('storage disconnected') end;return path:find('/a.mp4')~=nil,false end
local sources=Q.scan(p,{current=true,rules={sourceFiles=true}},function() end);M.exists=nativeExists
check(fileReads==3 and sources.unknown==3 and #sources.findings==4,'query only distinct exact files; sequence, generator and storage errors are unconfirmed')
check(sources.findings[1].level=='警告' and sources.findings[1].frame==86410,'source absence reported at correct clip even if proxy may play')
local normalCount=current.GetTrackCount
current.GetTrackCount=function() return 3 end
local fixture={
    video={{shot(86400,86408,5,5),shot(86432,86500,5,5)},
        {shot(86406,86416,0,0),shot(86416,86426,0,0),shot(86422,86428,0,0)},{}},
    audio={{},{sourceSpan(2,'D:/fixture/offline.wav')},{}},
    subtitle={{},{},{clip(86407,86411),clip(86410,86414)}}}
local videosRead={}
current.GetItemListInTrack=function(_,kind,index)
    if kind=='video' then videosRead[index]=(videosRead[index] or 0)+1 end
    return fixture[kind][index]
end
local wide=Q.scan(p,{current=true,rules={gaps=true,overlaps=true,handles=true,subtitleTiming=true}},function()end)
local byKind={};for _,row in ipairs(wide.findings)do check(not byKind[row.kind],'one finding per kind');byKind[row.kind]=row end
check(#wide.findings==4 and wide.unknown==0,'full timeline has four structural findings')
check(byKind['全轨画面空隙'].frame==86428 and byKind['全轨画面空隙'].description:find('4 帧',1,true),'layer covers V1 gap, empty upper tracks ignored')
check(byKind['视频同轨重叠'].track=='V2' and byKind['视频同轨重叠'].frame==86422,'overlap only within a video track')
check(byKind['剪辑点余帧'].track=='V2' and byKind['剪辑点余帧'].frame==86416 and byKind['字幕重叠'].track=='ST3','higher track handles and subtitles')
check(videosRead[1]==1 and videosRead[2]==1 and videosRead[3]==1,'one clip-list read per video track')
fixture.video[3]=nil
local partial=Q.scan(p,{current=true,rules={gaps=true,overlaps=true}},function()end)
check(partial.unknown==1 and #partial.findings==2 and partial.findings[2].track=='V3','unreadable track blocks definitive coverage, sibling overlap survives')
fixture.video={{},{sourceSpan(2,'D:/fixture/offline.wav')},{}}
M.exists=function() return false,false end
local avFiles=Q.scan(p,{current=true,rules={sourceFiles=true}},function()end);M.exists=nativeExists
check(#avFiles.findings==2 and avFiles.findings[1].track=='V2' and avFiles.findings[2].track=='A2','source checks include higher audio and video tracks')
current.GetTrackCount=normalCount
current.GetItemListInTrack=originalVideo
local all=Q.scan(p,{all=true,rules={subtitle=true}},function() end)
check(#all.timelines==120 and #all.findings==0 and reads.switches==0,'whole project read without switching')
timelines[2].GetItemListInTrack=function() return nil end
local bad=Q.scan(p,{ids=ids,rules={gaps=true}},function() end)
check(bad.unknown==1 and bad.timelines[2].unknown==1,'unavailable list reported per timeline')
local changed=0
check(fails(function() Q.scan(p,{ids=ids,rules={names=true}},function() changed=changed+1;assert(changed<3,'project changed') end) end),'project change invalidates batch')
local tc
timelines[2].SetCurrentTimecode=function(_,value) tc=value;return true end;timelines[2].GetCurrentTimecode=function() return tc end
Q.locate(p,{id=ids[2],name='第120集',frame=86410},function() end)
check(tc=='01:00:00:10' and reads.switches==1,'locate nonzero start and verify playhead')
check(fails(function() Q.locate(p,{id=ids[2],name='第120集',frame=86501},function() end) end),'stale frame rejected')
check(fails(function() Q.locate(p,{id=ids[2],name='旧名称'},function() end) end),'renamed timeline rejected')
table.remove(timelines,120)
check(fails(function() M.selected_timelines(p,ids) end),'deleted timeline invalidated')
print('PASS '..count..' timecode, selection, safety and QC checks')
