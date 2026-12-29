using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal static class ScriptTextInput {
        internal static ScriptOcrStatus Match(string text,IList<ScriptLine> lines,int anchor,bool native) {
            var status=new ScriptOcrStatus { Native=native,OcrText=text,State=ScriptWatchState.WaitingSubtitle,
                Message=native?"当前时间没有字幕":"监听中 · 等待画面字幕…" };
            if(lines.Count==0){status.State=ScriptWatchState.MissingScript;status.Message="请导入当前项目的剧本";return status;}
            if(String.IsNullOrWhiteSpace(text))return status;
            string normalized=CaptionLayout.Normalize(text);
            status.Match=ScriptFuzzyMatcher.Match(normalized,lines,"全部集数",anchor);
            status.Match.OcrText=text;
            if(native && normalized.IndexOfAny(new[]{'\r','\n'})>=0 && ScriptParser.ContainsHanzi(text)) {
                // A bilingual caption is one clip. Retain the raw payload and locate by
                // either language, without scoring the translation as extra words.
                var zh=ScriptFuzzyMatcher.Match(SubtitleAudit.Channel(text,true),lines,"全部集数",anchor);
                var en=ScriptFuzzyMatcher.Match(SubtitleAudit.Channel(text,false),lines,"全部集数",anchor);
                status.Match=zh.Score>=en.Score?zh:en;
                status.Match.OcrText=text;
            }
            if(status.Match.Line!=null){status.State=ScriptWatchState.Matched;status.Message="";}
            else {status.State=ScriptWatchState.Unmatched;status.Message="未匹配台词："+normalized.Replace("\n"," / ");}
            return status;
        }
    }

    internal sealed partial class ScriptOverlayForm {
        readonly Timer sourceTimer=new Timer { Interval=150 };
        readonly RoundedTrayMenu sourceMenu=new RoundedTrayMenu();
        ResolveBackend subtitleBackend;
        Func<string> projectId,timelineId;
        string sourceHint="",context="",lastCue;
        int sourceVersion,emptyReads,manualLine=-1;
        bool reading,usingOcr;
        DateTime nextSnapshot;
        object[] tracks=new object[0];
        SubtitleCue[] cues=new SubtitleCue[0];
        bool PreviewExists { get { return previewForm!=null&&!previewForm.IsDisposed; } }
        int Track { get { return preferences.SubtitleMode==1?preferences.SubtitleTrack:0; } }
        string Context { get { return projectId()+"|"+timelineId()+"|"+Track; } }

        internal void AttachSubtitles(ResolveBackend backend,Func<string> project,Func<string> timeline) {
            subtitleBackend=backend;projectId=project;timelineId=timeline;
            sourceTimer.Tick+=async(s,e)=>await PollSubtitles(subtitleBackend.TrySubtitleRead);
            ResetSource();
        }
        void RefreshSourceMenu() {
            while (sourceMenu.Items.Count > 0) sourceMenu.Items[0].Dispose();
            var labels = new[] { "自动（优先字幕轨）", "达芬奇字幕轨", "OCR（烧录字幕）" };
            for (int i = 0; i < labels.Length; i++) {
                int mode = i;
                Command(sourceMenu, labels[i], (s, e) => {
                    preferences.SubtitleMode = mode;
                    SavePreferencesQuietly();
                    ResetSource();
                }).Checked = preferences.SubtitleMode == mode;
            }
            sourceMenu.Items.Add(new ToolStripSeparator());
            string source = projectId == null ? null : Context;
            for (int i = 0; i <= tracks.Length; i++) {
                int track = i;
                string label = i == 0 ? "首条已启用且有内容的轨道" :
                    "ST" + i + (Data.Bool(tracks[i-1], "enabled") ? " · 已启用" : " · 已停用");
                Command(sourceMenu, label, (s, e) => {
                    if (IsDisposed || Disposing || (source != null && source != Context)) return;
                    preferences.SubtitleTrack = track;
                    preferences.SubtitleMode = 1;
                    SavePreferencesQuietly();
                    ResetSource();
                }).Checked = preferences.SubtitleMode != 2 && Track == track;
            }
        }
        void ResetSource() {
            sourceTimer.Stop();sourceTimer.Interval=150;sourceVersion++;emptyReads=0;manualLine=-1;
            lastCue=null;nextSnapshot=DateTime.MinValue;
            cues=new SubtitleCue[0];playback=null;
            if(offlineLayout)return;
            if(subtitleBackend==null) {
                if(WatchingScript && preferences.SubtitleMode==2)monitor.Start();
                else monitor.Stop();
                return;
            }
            if(context!=Context)tracks=new object[0];
            context=Context;
            usingOcr=false;monitor.Stop();
            if(!WatchingScript||pickingRegion)return;
            if(preferences.SubtitleMode==2){
                sourceHint="OCR v"+ocrModel;usingOcr=true;
                ApplyMonitorStatus(new ScriptOcrStatus{State=ScriptWatchState.WaitingSubtitle,Message="正在启动 OCR…"});
                monitor.Start();return;
            }
            if (paused) {
                sourceHint = Track > 0 ? "ST" + Track : "字幕轨";
                ApplyMonitorStatus(new ScriptOcrStatus { Native=true, State=ScriptWatchState.Paused, Message="已暂停识别" });
                return;
            }
            if (String.IsNullOrEmpty(projectId()) || String.IsNullOrEmpty(timelineId())) {
                ShowTrackUnavailable(!String.IsNullOrEmpty(projectId()));
            } else {
                sourceHint = "ST · 连接中";
                ApplyMonitorStatus(new ScriptOcrStatus { Native=true, State=ScriptWatchState.WaitingSubtitle,
                    Message="正在读取字幕轨…" });
            }
            sourceTimer.Start();
        }

        void ShowTrackUnavailable(bool noTimeline) {
            string hint = noTimeline ? "ST · 无时间线" : "ST · 未连接";
            string message = noTimeline ? "请在达芬奇中打开时间线" : "请先连接达芬奇";
            if (sourceHint == hint && currentStatus.Native && currentStatus.State == ScriptWatchState.Idle &&
                currentStatus.Message == message) return;
            if (usingOcr) { monitor.Stop(); usingOcr = false; }
            lastCue = null;
            playback = null;
            emptyReads = 0;
            nextSnapshot = DateTime.MinValue;
            sourceTimer.Interval = 600;
            sourceHint = hint;
            ApplyMonitorStatus(new ScriptOcrStatus { Native=true, State=ScriptWatchState.Idle, Message=message });
        }
        ScriptLine[] EpisodeLines(string episode) {
            return scriptDoc==null?new ScriptLine[0]:scriptDoc.Lines.Where(l=>episode=="全部集数"||l.Ep==episode).ToArray();
        }
        void SetSourceHint(string hint) {
            if(sourceHint==hint)return;
            sourceHint=hint;
            UpdateWindowSizeAndPosition(true);
            bodyPanel.Invalidate();
        }
        async Task PollSubtitles(Func<string,string,int,bool,Task<object>> read) {
            if(reading||IsDisposed||!WatchingScript)return;
            if(context!=Context){tracks=new object[0];ResetSource();return;}
            if (String.IsNullOrEmpty(projectId()) || String.IsNullOrEmpty(timelineId())) {
                ShowTrackUnavailable(!String.IsNullOrEmpty(projectId()));
                return;
            }
            bool full=DateTime.UtcNow>=nextSnapshot;
            bool clockOnly = ReaderVisible && playback != null && playback.DurationOnly && emptyReads >= 2;
            if((usingOcr||emptyReads>0)&&!full&&!clockOnly)return;
            int version=sourceVersion;
            reading=true;
            try {
                var elapsed=System.Diagnostics.Stopwatch.StartNew();
                var data=await read(projectId(),timelineId(),Track,full);
                if(version!=sourceVersion||context!=Context||IsDisposed)return;
                if(data==null){
                    if (subtitleBackend == null || !subtitleBackend.IsRunning) ShowTrackUnavailable(false);
                    return;
                }
                if(Data.Text(data,"projectId")!=projectId()||Data.Text(data,"timelineId")!=timelineId())return;
                if (!full && clockOnly) { UpdateReaderFrame(data, null); return; }
                if(full) {
                    tracks=Data.Items(Data.Get(data,"tracks"));
                    var fresh=SubtitleCue.Read(data);
                    int start=Data.Number(data,"startFrame"),end=Data.Number(data,"endFrame",start);
                    int fps;
                    if(!Int32.TryParse(Data.Text(data,"timelineFrameRate").Split('.')[0],out fps))fps=25;
                    nextSnapshot=DateTime.UtcNow.AddMilliseconds(Math.Max(1800,elapsed.ElapsedMilliseconds*6));
                    if(fresh.Length==0) {
                        if(++emptyReads<2){
                            nextSnapshot=DateTime.UtcNow.AddMilliseconds(350);
                            lastCue=null;playback=null;
                            ApplyMonitorStatus(new ScriptOcrStatus{Native=true,Message="正在确认字幕轨…"});
                            return;
                        }
                        if(emptyReads==2 && PreviewExists)previewForm.ReconcileNativeProofs(SelectedEpisode,fresh);
                        cues=fresh;
                        if(preferences.SubtitleMode==0) {
                            SetSourceHint("无可用轨 · OCR v"+ocrModel);
                            if(!usingOcr){
                                usingOcr=true;lastCue=null;
                                ApplyMonitorStatus(new ScriptOcrStatus{State=ScriptWatchState.WaitingSubtitle,Message="正在启动 OCR…"});
                                monitor.Start();
                            }
                        } else if(lastCue!="empty") {
                            SetSourceHint("ST · 空轨道");lastCue="empty";
                            ApplyMonitorStatus(new ScriptOcrStatus{Native=true,Message="所选字幕轨为空或不存在，请检查字幕来源"});
                        }
                        // Prefer OCR when a usable region is configured. Only the reader
                        // may fall back to relative duration, after two confirmed empty snapshots.
                        if (ReaderVisible && (!usingOcr || savedRegion.Width < 16 || savedRegion.Height < 16 ||
                            currentStatus.State == ScriptWatchState.MissingRuntime || currentStatus.State == ScriptWatchState.MissingScript)) {
                            if (playback == null || playback.Start != start || playback.End != end)
                                playback = new ScriptPlayback(scriptDoc, SelectedEpisode, fresh, new SubtitleFinding[0], start, end, fps);
                            UpdateReaderFrame(data, null);
                        } else playback = null;
                        return;
                    }
                    emptyReads=0;
                    if(usingOcr){monitor.Stop();usingOcr=false;}
                    int number=Data.Number(data,"track");
                    bool enabled = number > 0 && number <= tracks.Length && Data.Bool(tracks[number-1], "enabled");
                    SetSourceHint(number > 0 && number <= tracks.Length
                        ? "ST" + number + (enabled ? " · 已连接" : " · 已停用") : "字幕轨");
                    if(playback==null||playback.Start!=start||playback.End!=end||!fresh.Select(x=>x.Key).SequenceEqual(cues.Select(x=>x.Key))) {
                        var doc=scriptDoc;
                        string episode=SelectedEpisode;
                        var lines=EpisodeLines(SelectedEpisode);
                        var aligned=await Task.Run(()=>new ScriptPlayback(doc,episode,fresh,SubtitleAudit.LiveRows(lines,fresh),start,end,fps));
                        if(version!=sourceVersion||context!=Context||IsDisposed)return;
                        playback=aligned;cues=fresh;lastCue=null;
                        if(PreviewExists)previewForm.ReconcileNativeProofs(SelectedEpisode,fresh);
                    }
                }
                int frame=Data.Number(data,"frame");
                var cue=cues.FirstOrDefault(c=>c.First<=frame&&frame<c.Last);
                string key=cue==null?"":cue.Key;
                if(key==lastCue){UpdateReaderFrame(data,cue);return;}
                int anchor;
                if(playback==null||!playback.Anchors.TryGetValue(key,out anchor))anchor=-1;
                if(manualLine>=0&&cue!=null){anchor=manualLine;manualLine=-1;}
                var input=EpisodeLines(SelectedEpisode);
                var status=await Task.Run(()=>ScriptTextInput.Match(cue==null?"":cue.Text,input,anchor,true));
                if(version!=sourceVersion||context!=Context||IsDisposed)return;
                status.Cue=cue;
                lastCue=key;
                ApplyMonitorStatus(status, fromPlayhead:true);
                UpdateReaderFrame(data,cue);
            } catch(Exception error) {
                if(version!=sourceVersion||IsDisposed)return;
                if(usingOcr){monitor.Stop();usingOcr=false;}
                lastCue=null;emptyReads=0;nextSnapshot=DateTime.MinValue;playback=null;
                SetSourceHint("ST · 重连中");
                ApplyMonitorStatus(new ScriptOcrStatus{Native=true,State=ScriptWatchState.Error,Message=error.Message});
                sourceTimer.Interval=950;
            } finally {reading=false;if(!IsDisposed&&lastCue!=null)sourceTimer.Interval=150;}
        }
    }
}
