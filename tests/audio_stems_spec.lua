local checks=0
local function check(value,message) checks=checks+1;assert(value,message) end
local factory=dofile('src/connectors/resolve/audio_stems.lua')
local core=dofile('src/connectors/resolve/core.lua')
local function fixture(number)
    local f={current=nil,active=true,page='deliver',clock=0,pageLog={},entries={},copies={},jobs={},writes={},files={},directories={},added=0,folder={name='original'},mutations=0,existing={},indexReads=0,switches=0,sameSwitches=0}
    local sourceFolder=f.folder;sourceFolder.GetName=function() return 'original' end
    sourceFolder.GetClipList=function() local clips={};for _,entry in ipairs(f.entries) do clips[#clips+1]=entry.timeline end;for _,copy in ipairs(f.copies) do if copy.folder==sourceFolder then clips[#clips+1]=copy end end;return clips end
    local function timeline(name,source)
        local t={name=name,uid=name,enabled={},count=source and source.count or 19,start=86400,finish=86501}
        for i=1,t.count do t.enabled[i]=source and source.enabled[i] or true end
        if source then for i=1,t.count do t.enabled[i]=source.enabled[i] end end
        function t:GetUniqueId() return self.uid end
        function t:GetName() return self.name end
        function t:SetName() error('timeline copies must keep their unique names') end
        function t:GetTrackCount() assert(f.current==self);return self.count end
        function t:GetStartFrame() return self.start end
        function t:GetEndFrame() return self.finish end
        function t:GetIsTrackEnabled(_,i) assert(f.current==self);if f.badRead and self==f.entries[1].timeline then return nil end;return self.enabled[i] end
        function t:SetTrackEnable(_,i,value)
            assert(f.active and f.current==self and self.source,'only active copy may be mutated')
            assert(f.page=='edit','track manager writes must run on Edit, not Deliver')
            f.mutations=f.mutations+1;if f.failTrack then return false end
            self.enabled[i]=value
            if f.falseTrackReturn then return false end
            if f.nilTrackReturn then return nil end
            return true
        end
        function t:GetMediaPoolItem() return self end
        function t:DuplicateTimeline(copyName)
            assert(f.active and f.current==self);if f.failCopy then return nil end
            local copy=timeline(copyName,self);copy.source=self;copy.folder=f.duplicateIntoTarget and f.folder or f.unknownLocation and {} or sourceFolder;f.copies[#f.copies+1]=copy;if f.autoActivateCopy then f.current=copy end;return copy
        end
        return t
    end
    f.original=timeline('original');f.current=f.original
    for i=1,number or 1 do local t=timeline('第'..i..'集');f.entries[i]={timeline=t,name=t.name,timelineId=t.uid,sourceFolderObject=sourceFolder,sourceFolder='original'};t.enabled[2]=false end
    local root={name='root'}
    local pool={GetCurrentFolder=function() return f.folder end,GetRootFolder=function() return root end,
        SetCurrentFolder=function(_,folder) assert(f.active);f.folder=folder;return true end,
        AddSubFolder=function(_,parent,name)
            assert(f.active and (parent==root or parent==f.bin));local bin={name=name,parent=parent};bin.GetClipList=function() local clips={};for _,copy in ipairs(f.copies) do if copy.folder==bin then clips[#clips+1]=copy end end;return clips end
            if parent==root then f.bin=bin end;return bin
        end,
        MoveClips=function(_,items,folder)
            assert(f.active and items[1].source and folder.parent==f.bin);f.moveCalls=(f.moveCalls or 0)+1
            assert(f.current~=items[1],'Resolve rejects moving the currently active copy')
            if f.throwMove then error('move unsupported') end
            if f.failMove then return false end
            items[1].folder=folder;return not f.falseAfterMove
        end}
    local function timelines() local list={f.original};for _,e in ipairs(f.entries)do list[#list+1]=e.timeline end;for _,t in ipairs(f.existing)do list[#list+1]=t end;for _,t in ipairs(f.copies)do list[#list+1]=t end;return list end
    f.project={GetUniqueId=function() return 'fixture-project' end,GetTimelineCount=function() return #timelines() end,GetTimelineByIndex=function(_,i) f.indexReads=f.indexReads+1;return timelines()[i] end,
        GetMediaPool=function() return pool end,IsRenderingInProgress=function() return f.rendering or false end,
        GetCurrentTimeline=function() return f.current end,
        SetCurrentTimeline=function(_,t)
            assert(f.active);if f.failRestore and t==f.original then return false end
            f.switches=f.switches+1;if f.current==t then f.sameSwitches=f.sameSwitches+1 end
            f.current=t;if f.resetOnSwitch then f.format='mp4' end;return true
        end,
        GetRenderFormats=function() return f.noWav and {} or {Wave='wav'} end,
        GetRenderCodecs=function(_,format) assert(format=='wav','API needs format ID, not display label');return f.noPcm and {} or {['Linear PCM']='lpcm'} end,
        GetCurrentRenderFormatAndCodec=function() return {format=f.apiUnknown and 'unknown' or f.format or 'mp4',codec=f.format=='wav' and '' or 'H264'} end,
        SaveAsNewRenderPreset=function(_,name) if f.failPresetSave then return false end;f.presetFormat=f.format or 'mp4';f.savedPreset=name;f.saves=(f.saves or 0)+1;return true end,
        LoadRenderPreset=function(_,name) assert(name=='音频' and f.page=='deliver');f.loadedPreset=name;f.loads=(f.loads or 0)+1;if not f.badPreset then f.format='wav' end;if f.modifyTracksOnLoad then f.current.enabled[6]=true end;return not f.failLoad end,
        DeleteRenderPreset=function(_,name) assert(name==f.savedPreset);if f.failPresetDelete then return false end;f.savedPreset=nil;f.deletes=(f.deletes or 0)+1;return true end,
        SetCurrentRenderMode=function(_,mode) assert(mode==1);return true end,
        SetCurrentRenderFormatAndCodec=function(_,format,codec) assert(format=='wav' and codec=='lpcm');f.format='wav';return true end,
        SetRenderSettings=function(_,settings) f.settings=settings;return not f.failSettings end,
        AddRenderJob=function()
            assert(f.page=='deliver' and f.loadedPreset=='音频','named audio preset queues only on Deliver')
            f.added=f.added+1;if f.failAdd==f.added then return nil end
            local job={JobId='job'..f.added,timeline=f.current,settings=f.settings,TargetDir=f.badTarget and 'D:\\wrong' or f.settings.TargetDir,
                OutputFilename=(f.badFilename and 'wrong-prefix_' or '')..f.current:GetName()..'.wav',
                IsExportAudio=true,IsExportVideo=f.badVideo or false,AudioBitDepth=24,AudioSampleRate=48000};f.jobs[#f.jobs+1]=job
            if f.projectSwitch then f.active=false end
            return job.JobId
        end,
        GetRenderJobList=function() return f.hideJobs and {} or f.jobs end,
        StartRendering=function(_,ids)
            assert(f.active and f.current==f.original and f.folder==sourceFolder,'restore context before starting render')
            assert(type(ids)=='table' and #ids>0,'never start the whole queue')
            assert(f.writes['C:\\reports\\分轨WAV_1\\结果.json'],'save a recoverable queue manifest before rendering')
            assert(not f.startIds,'never replay a render start')
            f.startIds=ids
            if f.startThrows then error('lost render response') end
            return not f.rejectStart
        end}
    f.M={basename=function(name) return name:gsub('[<>]','_') end,json=function(value) return value end,
        render_presets=function() return f.missingPreset and {} or {'音频'} end,
        track_apply=function(...) f.sharedTrackCalls=(f.sharedTrackCalls or 0)+1;return core.track_apply(...) end,
        start_render_batch=core.start_render_batch,
        sync_milliseconds=function() return f.clock end,wait_milliseconds=function(ms) f.clock=f.clock+ms end,
        exists=function(path) return path=='D:\\output' or f.files[path]~=nil or f.directories[path]==true,path=='D:\\output' or f.directories[path]==true end,
        job=function(_,prefix) if prefix=='XiaoluWavSettings_' then return 'C:\\cache\\settings' end;f.batchCount=(f.batchCount or 0)+1;return 'C:\\reports\\'..prefix..f.batchCount end,
        read_text=function(path) return assert(f.files[path],'missing preset export') end,
        delete_temp_file=function(path) assert(f.files[path]);f.files[path]=nil;f.deletedFiles=(f.deletedFiles or 0)+1 end,
        mkdir_new=function(path) if f.failDirectory then error('directory denied') end;assert(not f.directories[path]);f.directories[path]=true;return path end,
        write_new=function(path,value)
            if f.failWrite then error('disk full') end
            if path:find('结果.json',1,true) then
                if f.failManifest then return false,'exists' end
                if f.beforeStart then f.beforeStart() end
            end
            assert(not f.writes[path]);f.writes[path]=value;return true
        end,
        write_atomic=function(path,value) assert(f.writes[path]);f.writes[path]=value end}
    f.resolve={GetCurrentPage=function() if f.pendingPage and f.clock>=f.pageDue then f.page=f.pendingPage;f.pendingPage=nil end;return f.page end,
        OpenPage=function(_,name)
            assert(f.active,'no cross-project page restore');f.pageLog[#f.pageLog+1]=name
            if f.rejectPage==name then return false end
            if f.blockAfterJobs and f.added>=f.blockAfterJobs and not f.didRetry and name=='edit' then return true end
            if f.delayPage then f.pendingPage=name;f.pageDue=f.clock+100 else f.page=name end
            if f.resetFormatOnPage then f.format='mp4' end;return true
        end,
        ExportRenderPreset=function(_,name,folder)
        assert(name=='音频');f.exports=(f.exports or 0)+1
        if f.failExport then return false end
        f.files[folder..'\\'..name..'.xml']='<SyRecordInfo><RecordFormatType>'..(f.presetFormat or 'wav')..'</RecordFormatType><RecordFormatSubType>lpcm</RecordFormatSubType><RecordAudioEnabled>true</RecordAudioEnabled><RecordAudioBitDepth>'..(f.presetBits or '24')..'</RecordAudioBitDepth><RecordAudioNumChannels>2</RecordAudioNumChannels></SyRecordInfo>'
        return true
    end}
    f.run=function()
        return factory(f.M).queue(f.project,f.entries,'D:\\output',function(entry,result,index,total)
            check(result.status=='ok' and index<=total,'confirmed progress only')
            if f.cancelAfter and index>=f.cancelAfter then f.cancelled=true end
        end,function() assert(f.active,'project changed') end,function() return f.cancelled or false end,f.resolve,'C:\\cache',nil,'C:\\reports',f.enableRetry and 'C:\\cache\\retry' or nil,f.enableRetry and function(message,waiting,index)
            if waiting then
                f.waitedAt=index;check(index==f.added,'retry preserves exact completed count')
                if f.cancelAtRetry then f.cancelled=true elseif f.switchAtRetry then f.active=false else f.didRetry=true;f.files['C:\\cache\\retry']='retry' end
            end
        end or nil,f.autoStart)
    end
    return f
end
local f=fixture(2);local r=f.run()
check(r.failed==0 and r.added==6 and #f.copies==6,'three independent jobs per selected timeline')
check(f.current==f.original and f.folder.name=='original','original selection and folder restored')
check(f.page=='deliver' and f.sharedTrackCalls==6 and f.loads==6,'every copy reuses the track manager on Edit and named preset on Deliver')
for index,job in ipairs(f.jobs) do
    local group=(index-1)%3+1;local first=({1,6,11})[group];local last=({5,10,17})[group]
    for i=1,19 do check(job.timeline.enabled[i]==(i>=first and i<=last and i~=2),'only category tracks enabled; original disabled track and A18+ excluded') end
    check(job.settings.MarkIn==86400 and job.settings.MarkOut==86500 and job.settings.SelectAllFrames==false,'identical full timeline bounds with inclusive out')
    check(job.settings.ExportVideo==false and job.settings.ExportAudio and job.settings.AudioSampleRate==48000 and job.settings.AudioBitDepth==24,'audio-only PCM parameters')
    local category=({'对白','音效','音乐'})[group]
    check(job.settings.TargetDir=='D:\\output\\'..category and f.directories[job.settings.TargetDir],'category folders are directly under selected output root')
    check(r.results[index].path==job.settings.TargetDir..'\\'..job.settings.CustomName..'.wav','reported WAV path matches queued render destination')
    check(job.settings.CustomName==r.results[index].name and not job.settings.CustomName:find('_对白',1,true),'category folder contains original episode filename without category suffix')
    check(r.results[index].renderedPath==job.TargetDir..'\\'..job.OutputFilename and r.results[index].renameAfterRender==true,'actual rendered path is recorded separately from final episode path')
    check(job.timeline~=f.entries[1].timeline and job.timeline~=f.entries[2].timeline,'jobs own copies instead of mutable source state')
end
for _,entry in ipairs(f.entries) do for i=1,19 do check(entry.timeline.enabled[i]==(i~=2),'source track states unchanged') end end
f=fixture(2);f.entries[2].timeline.count=16;r=f.run()
check(r.failed==1 and #f.copies==0 and not f.batchCount and f.current==f.original,'all tracks validated before any output or copies')
f=fixture();f.badRead=true;r=f.run();check(r.failed==1 and #f.copies==0,'unreadable track state fails closed')
f=fixture();f.entries[1].timeline.finish=86400;r=f.run();check(r.failed==1 and #f.copies==0,'empty range rejected')
f=fixture(2);f.entries[2].name=f.entries[1].name;r=f.run();check(r.failed==1 and #f.copies==0,'duplicate output names rejected')
f=fixture();f.cancelAfter=1;r=f.run();check(r.stopped and r.added==1 and #f.copies==1 and f.current==f.original,'stop retains completed jobs and restores context')
f=fixture();f.failAdd=2;r=f.run();check(r.failed==1 and r.added==1 and #f.copies==2 and f.current==f.original,'partial submission stops without removing job-owned copies')
f=fixture();f.hideJobs=true;r=f.run();check(r.added==1 and r.results[1].status=='unverified' and #f.copies==1,'unverified added ID retained; no continuation')
f=fixture();f.projectSwitch=true;r=f.run();check(r.failed==1 and r.added==1 and f.current==f.copies[1] and #f.copies==1,'project switch blocks all subsequent project writes including restoration')
f=fixture();f.failTrack=true;r=f.run();check(r.failed==1 and r.added==0 and #f.copies==1 and f.current==f.original,'copy state write failure never queues mixed audio')
check(r.results[1].audioChecks[6].wanted==false and r.results[1].audioChecks[6].before==true and r.results[1].audioChecks[6].after==true and r.results[1].audioChecks[6].setterReturned=='false','failure records exact requested state, setter result and actual readback')
f=fixture();f.falseTrackReturn=true;r=f.run();check(r.failed==0 and r.added==3,'false setter return is accepted only when independent readback confirms the requested track state')
check(r.results[1].audioChecks[6].status=='verified' and r.results[1].audioChecks[6].setterReturned=='false' and r.results[1].audioChecks[6].after==false,'successful state change with false return is auditable')
check(r.results[1].audioChecks[1].status=='unchanged' and r.results[1].audioChecks[1].setterReturned==nil,'already correct tracks do not receive redundant writes')
f=fixture();f.nilTrackReturn=true;r=f.run();check(r.failed==0 and r.added==3,'nil setter result never substitutes for state verification')
f=fixture();f.failMove=true;r=f.run();check(r.failed==0 and r.added==3 and #f.copies==3 and r.unfiledCopies==3,'unsupported timeline move retains identified source copies and still queues all audio groups')
for _,result in ipairs(r.results) do check(result.copyFolder=='original' and result.archived==false,'source placement is recorded exactly') end
f=fixture();f.autoActivateCopy=true;r=f.run();check(r.failed==0 and r.added==3 and f.moveCalls==3 and r.unfiledCopies==0,'source is reactivated before moving an automatically active duplicate')
f=fixture();f.duplicateIntoTarget=true;r=f.run();check(r.failed==0 and r.added==3 and not f.moveCalls,'already archived copies skip redundant moves')
f=fixture();f.falseAfterMove=true;r=f.run();check(r.failed==0 and r.unfiledCopies==0,'actual folder membership accepts a false return after a successful move')
f=fixture();f.throwMove=true;r=f.run();check(r.failed==0 and r.unfiledCopies==3,'unsupported move exceptions do not invalidate identified source copies')
f=fixture();f.unknownLocation=true;f.failMove=true;r=f.run();check(r.failed==1 and r.added==0 and #f.copies==1,'unconfirmed copy location still blocks further writes')
f=fixture();f.failSettings=true;r=f.run();check(r.failed==1 and #f.jobs==0,'rejected render settings block submission')
f=fixture();f.failCopy=true;r=f.run();check(r.failed==1 and r.copies==0 and #f.jobs==0,'duplication failure reported')
f=fixture();f.failWrite=true;r=f.run();check(r.failed==1 and #f.copies==0,'initial recovery report write failure blocks project mutations')
f=fixture();f.failDirectory=true;r=f.run();check(r.failed==1 and #f.copies==0 and #f.jobs==0 and f.current==f.original,'category directory failure blocks all project mutations and restores context')
f=fixture();f.failRestore=true;r=f.run();check(r.failed==1 and r.added==3 and r.message:find('恢复',1,true),'restore failure reported with retained job IDs')
f=fixture();f.missingPreset=true;r=f.run();check(r.preflight and r.added==0 and r.copies==0 and r.output=='' and #f.copies==0,'missing named preset blocks copies and jobs')
f=fixture();f.presetFormat='mp4';r=f.run();check(r.preflight and #f.copies==0,'non-WAV named preset is rejected by exported native XML')
f=fixture();f.rendering=true;r=f.run();check(r.preflight and #f.copies==0,'active rendering blocks changes with structured result')
f=fixture(2);f.noPcm=true;f.format='wav';f.resetOnSwitch=true;r=f.run()
check(r.failed==0 and r.added==6 and not f.saves and f.loads==6 and not f.deletes,'user preset loaded per job without saving or deleting presets')
for _,job in ipairs(f.jobs) do check(job.settings.AudioBitDepth==24 and job.settings.AudioSampleRate==48000,'fallback keeps required PCM bit depth and rate') end
check(f.deletedFiles==1,'temporary native preset XML is removed after readback')
f=fixture();f.noPcm=true;f.format='wav';f.apiUnknown=true;r=f.run();check(r.failed==0 and r.added==3 and f.exports==1,'named preset XML verifies Wave even when Resolve reports unknown format')
f=fixture();f.apiUnknown=true;f.presetFormat='mp4';r=f.run();check(r.preflight and r.added==0 and #f.copies==0 and not f.deletes and f.deletedFiles==1,'unknown API format never substitutes for named preset validation')
f=fixture();f.failExport=true;r=f.run();check(r.preflight and r.added==0 and not f.deletes,'unreadable named preset blocks all project changes')
f=fixture();f.failAdd=2;r=f.run();check(r.failed==1 and r.added==1 and f.deletedFiles==1 and not f.deletes,'partial queue failure cleans only exported XML and retains preset and jobs')
f=fixture();f.presetBits='16';r=f.run();check(r.preflight and #f.copies==0,'wrong bit depth is rejected before copies')
f=fixture();f.noPcm=true;f.format='wav';f.resetOnSwitch=true;f.badPreset=true;r=f.run();check(r.failed==1 and r.added==0 and #f.copies==1,'non-WAV readback blocks wrong-format jobs')
f=fixture();f.modifyTracksOnLoad=true;r=f.run();check(r.failed==1 and r.added==0 and #f.copies==1,'preset load that changes track states is detected by Edit-page recheck')
f=fixture();f.rejectPage='edit';r=f.run();check(r.failed==1 and r.added==0 and #f.copies==0 and f.page=='deliver','failed Edit activation cannot reach audio writes')
f=fixture();f.delayPage=true;r=f.run();check(r.failed==0 and r.added==3 and f.page=='deliver','page changes wait by readback without replaying OpenPage')
f=fixture();f.page='edit';r=f.run();check(r.failed==0 and r.added==3 and f.page=='edit','original Edit page is restored after job submission')
f=fixture();f.resetFormatOnPage=true;r=f.run();check(r.failed==1 and r.added==0,'WAV format lost during page switching is not queued')
f=fixture(15);f.enableRetry=true;f.blockAfterJobs=14;r=f.run()
check(r.failed==0 and r.added==45 and #f.copies==45 and f.waitedAt==14,'14/45 page interruption resumes to 45 without rebuilding completed copies')
local jobIds={};for _,job in ipairs(f.jobs) do check(not jobIds[job.JobId],'retry never duplicates a queued job ID');jobIds[job.JobId]=true end
check(f.files['C:\\cache\\retry']==nil,'retry signal is consumed once')
f=fixture(5);f.enableRetry=true;f.blockAfterJobs=14;f.cancelAtRetry=true;r=f.run()
check(r.stopped and r.added==14 and #f.copies==14,'stop during page retry wait preserves exactly fourteen completed tasks')
f=fixture(5);f.enableRetry=true;f.blockAfterJobs=14;f.switchAtRetry=true;r=f.run()
check(r.failed==1 and r.added==14 and not f.active,'project switch during retry wait stops further writes')
f=fixture();f.badFilename=true;r=f.run()
check(r.failed==1 and r.added==1 and r.results[1].status=='unverified' and r.results[1].actualFileName:find('wrong-prefix_',1,true),'actual queue filename is checked instead of trusting CustomName')
f=fixture();f.badTarget=true;r=f.run();check(r.failed==1 and r.added==1 and r.results[1].status=='unverified','actual queue directory mismatch stops batch')
f=fixture();f.badVideo=true;r=f.run();check(r.failed==1 and r.added==1,'actual video-enabled job is rejected')
f=fixture();f.failRename=true;r=f.run();check(r.failed==0 and r.added==3 and f.copies[1].name:find('分轨WAV_',1,true),'copies retain unique names even when duplicate timeline names are forbidden')
f=fixture();f.files['D:\\output\\对白\\第1集.wav']='existing';r=f.run();check(r.failed==1 and #f.copies==0 and #f.jobs==0,'existing expected WAV is not overwritten')
f=fixture();f.jobs={{JobId='existing',TargetDir='D:\\output\\对白',OutputFilename='第1集.wav'}};r=f.run();check(r.failed==1 and #f.copies==0 and #f.jobs==1,'existing same-path queued job prevents duplicate batch')
f=fixture();r=f.run();check(r.output=='D:\\output' and r.report=='C:\\reports\\分轨WAV_1','audio root and diagnostic batch root are separate')
for path in pairs(f.writes) do check(not path:find('D:\\output',1,true),'diagnostic files never enter selected audio output root') end
check(not f.startIds and r.message:find('手动',1,true),'manual and legacy callers queue only')

-- Same nine episodes as the slow second pass, plus existing project timelines.
f=fixture(9);for i=1,30 do f.existing[i]={GetUniqueId=function() return 'old'..i end} end
f.duplicateIntoTarget=true;f.autoActivateCopy=true;f.autoStart=true
f.jobs[1]={JobId='unrelated'}
r=f.run()
check(r.failed==0 and r.added==27 and r.renderStarted and #f.startIds==27,'all 27 verified jobs start')
for i,jobId in ipairs(f.startIds) do check(jobId=='job'..i,'only ordered current batch IDs start') end
check(f.indexReads==0 and f.sameSwitches==0,'active stem copies do not enumerate all project timelines or reselect themselves')
check(f.switches==37 and not f.moveCalls,'already filed active copies need only preflight, source activation and final restoration')
check(r.results[27].timingMs.applyTracks~=nil and r.results[27].timingMs.verifyPreset~=nil,'queue report includes per-stage timings')
f=fixture(2);f.autoStart=true;f.autoActivateCopy=true;r=f.run()
check(r.renderStarted and f.moveCalls==6 and f.sameSwitches==0,'active copies outside the target bin are deactivated for moving')
for _,case in ipairs({'partial','cancel','unverified','restore','manifest','gone','changedAudio','changedPath','existingFinal','cancelAtStart','switchedProject','busy','rejected','unknown'}) do
    f=fixture();f.autoStart=true
    if case=='partial' then f.failAdd=2
    elseif case=='cancel' then f.cancelAfter=1
    elseif case=='unverified' then f.badTarget=true
    elseif case=='restore' then f.failRestore=true
    elseif case=='manifest' then f.failManifest=true
    elseif case=='gone' then f.beforeStart=function() table.remove(f.jobs,1) end
    elseif case=='changedAudio' then f.beforeStart=function() f.jobs[1].IsExportVideo=true end
    elseif case=='changedPath' then f.beforeStart=function() f.jobs[1].OutputFilename='changed.wav' end
    elseif case=='existingFinal' then f.beforeStart=function() f.files['D:\\output\\对白\\第1集.wav']='existing' end
    elseif case=='cancelAtStart' then f.beforeStart=function() f.cancelled=true end
    elseif case=='switchedProject' then f.beforeStart=function() f.active=false end
    elseif case=='busy' then f.beforeStart=function() f.rendering=true end
    elseif case=='rejected' then f.rejectStart=true
    elseif case=='unknown' then f.startThrows=true end
    r=f.run()
    check(not r.renderStarted and r.failed==1,'blocked or uncertain auto-start: '..case)
    check((f.startIds~=nil)==(case=='rejected' or case=='unknown'),'only eligible batches reach the start API: '..case)
end
print('PASS '..checks..' audio stem checks')
