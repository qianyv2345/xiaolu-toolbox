using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Drawing;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        ScriptOverlayForm scriptOverlayForm;
        SoftButton scriptOverlayBtn;
        ToolStripMenuItem scriptOverlayTrayToggle, scriptOverlayTrayLock, scriptOverlayTrayPreview, scriptReaderTray;
        volatile int scriptAutoMatchGen;
        string lastScriptAutoMatchKey = "", scriptProjectId = "";
        internal Task ScriptMatchTask = Task.FromResult(0);

        internal ScriptOverlayForm EnsureScriptOverlay(bool excludeCapture=true){
            if(scriptOverlayForm==null||scriptOverlayForm.IsDisposed){
                scriptOverlayForm=new ScriptOverlayForm(
                    Preferences,
                    CurrentPalette,
                    Icon,
                    excludeCapture&&!testMode,
                    SyncScriptOverlayState,
                    ()=>Restore(),
                    ()=>AutoMatchScriptForCurrentProjectAsync(true),
                    ()=>CurrentName,
                    RecordScriptSelection,
                    ()=>CurrentTimelineName,
                    String.IsNullOrEmpty(CurrentId), offlineLayout:testMode);
                if(!testMode)scriptOverlayForm.AttachSubtitles(Backend,()=>CurrentId,()=>CurrentTimelineId);
                lastScriptAutoMatchKey="";
                OnResolveProjectChangedForScriptOverlay();
            }
            return scriptOverlayForm;
        }
        // Search and context commands are idempotent; repeat them to bring a
        // viewer back into view. The toolbar and tray still toggle visibility.
        void ShowScriptOverlay() {
            var hud = EnsureScriptOverlay();
            if (!hud.Visible) ToggleScriptOverlay();
            else hud.BringToFront();
        }

        void ShowEpisodePreview() {
            var hud = EnsureScriptOverlay();
            if (!hud.PreviewVisible) hud.TogglePreviewWindow();
            else hud.PreviewWindow.Activate();
        }

        void ShowScriptReader() { EnsureScriptOverlay().ShowReader(); }

        async void ReviewCurrentScriptEpisode() {
            ShowScriptOverlay();
            var hud = scriptOverlayForm;
            var match = ScriptMatchTask;
            string project = CurrentId, timeline = CurrentTimelineId;
            if (!match.IsCompleted) {
                try { await match; }
                catch (Exception error) { if (!IsDisposed && !exiting) SetStatus(error.Message); return; }
            }
            if (IsDisposed || exiting || hud != scriptOverlayForm || hud.IsDisposed || !hud.Visible ||
                match != ScriptMatchTask || project != CurrentId || timeline != CurrentTimelineId) return;
            hud.ReviewSelectedEpisode();
        }

        internal void ToggleScriptOverlay(){
            var form=EnsureScriptOverlay();
            if(form.Visible){
                form.HideOverlay();
            }else{
                form.ShowOverlay();
                if(!testMode&&!String.IsNullOrWhiteSpace(CurrentTimelineName)){
                    form.SyncEpisodeFromTimeline(CurrentTimelineName);
                }
                if(!testMode&&ScriptMatchTask.IsCompleted&&!String.IsNullOrWhiteSpace(CurrentName)&&(form.Document==null||form.Document.Paragraphs.Count==0)){
                    ScriptMatchTask=AutoMatchScriptForCurrentProjectAsync(false);
                }
            }
            SyncScriptOverlayState();
        }
        void UpdateCurrentTimelineFromState(object state,bool projectChanged=false){
            string nextId=Data.Text(state,"currentTimelineId");
            string nextName=Data.Text(state,"currentTimelineName");
            bool changed=!String.Equals(nextId,CurrentTimelineId,StringComparison.Ordinal)||!String.Equals(nextName,CurrentTimelineName,StringComparison.Ordinal);
            CurrentTimelineId=nextId;CurrentTimelineName=nextName;
            if(changed&&!projectChanged&&scriptProjectId==CurrentId&&scriptOverlayForm!=null&&!scriptOverlayForm.IsDisposed){
                scriptOverlayForm.SyncEpisodeFromTimeline(CurrentTimelineName);
            }
        }
        void OnResolveProjectChangedForScriptOverlay(){
            if(scriptOverlayForm==null||scriptOverlayForm.IsDisposed)return;
            string key=(CurrentId??"")+"|"+(CurrentName??"");
            if(key==lastScriptAutoMatchKey)return;
            lastScriptAutoMatchKey=key;
            scriptAutoMatchGen++;
            if(String.IsNullOrEmpty(CurrentId))return;
            if(scriptProjectId!=CurrentId){
                scriptProjectId=CurrentId;
                scriptOverlayForm.ClearProjectScript();
            }
            if(String.IsNullOrWhiteSpace(CurrentName))return;
            ScriptMatchTask=AutoMatchScriptForCurrentProjectAsync(false);
        }
        void RecordScriptSelection(string path,string episode,bool manual){
            if(manual)scriptAutoMatchGen++;
            if(String.IsNullOrEmpty(CurrentId)||scriptProjectId!=CurrentId)return;
            if(!manual&&!String.Equals(Data.Text(Preferences.Project(CurrentId),"scriptFile"),path,StringComparison.OrdinalIgnoreCase))return;
            BindProjectScript(CurrentId,path,episode);
        }
        void BindProjectScript(string projectId,string filePath,string episode){
            if(String.IsNullOrWhiteSpace(projectId)||String.IsNullOrWhiteSpace(filePath))return;
            var proj=Data.Obj(Preferences.Project(projectId));
            proj["scriptFile"]=filePath;
            proj["scriptEpisode"]=episode??"";
            Preferences.Projects[projectId]=proj;
        }
        async Task AutoMatchScriptForCurrentProjectAsync(bool userInitiated){
            string targetId=CurrentId??"";
            string targetName=(CurrentName??"").Trim();
            int gen=++scriptAutoMatchGen;
            if(String.IsNullOrWhiteSpace(targetName)){
                if(userInitiated&&scriptOverlayForm!=null&&!scriptOverlayForm.IsDisposed){
                    scriptOverlayForm.ApplyMonitorStatus(new ScriptOcrStatus{State=ScriptWatchState.MissingScript,Message="请先在达芬奇打开项目，或直接拖入 .docx 剧本"});
                }
                return;
            }
            if(!userInitiated&&!String.IsNullOrEmpty(targetId)){
                var saved=Data.Obj(Preferences.Project(targetId));
                string boundFile=Data.Text(saved,"scriptFile");
                string boundEp=Data.Text(saved,"scriptEpisode");
                if(!String.IsNullOrWhiteSpace(boundFile)){
                    if(scriptOverlayForm!=null&&!scriptOverlayForm.IsDisposed&&scriptOverlayForm.Document!=null&&String.Equals(scriptOverlayForm.Document.FilePath,boundFile,StringComparison.OrdinalIgnoreCase)){
                        scriptOverlayForm.SyncEpisodeFromTimeline(CurrentTimelineName,true);
                        return;
                    }
                    try{
                        var boundDoc=await Task.Run(()=>ScriptParser.ParseFile(boundFile));
                        if(IsDisposed||exiting||gen!=scriptAutoMatchGen||CurrentId!=targetId)return;
                        if(boundDoc!=null&&boundDoc.Paragraphs.Count>0){
                            ApplyAutoMatchedDocument(boundDoc,boundEp);
                            return;
                        }
                    }catch(IOException){}catch(UnauthorizedAccessException){}catch(Exception error){
                        if(gen==scriptAutoMatchGen&&CurrentId==targetId)SetStatus("已绑定剧本读取失败："+error.Message);
                    }
                }
            }
            if(testMode||IsDisposed||exiting||gen!=scriptAutoMatchGen||CurrentId!=targetId)return;
            if(userInitiated&&scriptOverlayForm!=null&&!scriptOverlayForm.IsDisposed){
                scriptOverlayForm.ApplyMonitorStatus(new ScriptOcrStatus{State=ScriptWatchState.WaitingSubtitle,Message="正在本地扫描匹配「"+targetName+"」剧本…"});
            }
            var search=new Settings{ScriptSearchDirs=Preferences.ScriptSearchDirs,XingJiangProjectsRoot=Preferences.XingJiangProjectsRoot,ScriptOverlayFile=Preferences.ScriptOverlayFile};
            ScriptAutoMatchResult matched=null;
            try{
                matched=await Task.Run(()=>ScriptAutoMatcher.FindAndParseBest(targetName,ScriptAutoMatcher.BuildSearchRoots(search),()=>gen!=scriptAutoMatchGen));
            }catch{}
            if(IsDisposed||exiting||gen!=scriptAutoMatchGen||CurrentId!=targetId)return;
            if(matched!=null&&matched.Document!=null){
                string loadedPath=scriptOverlayForm!=null&&!scriptOverlayForm.IsDisposed&&scriptOverlayForm.Document!=null?scriptOverlayForm.Document.FilePath:"";
                if(!userInitiated&&!String.IsNullOrEmpty(loadedPath)&&String.Equals(loadedPath,matched.FilePath,StringComparison.OrdinalIgnoreCase)){
                    return;
                }
                BindProjectScript(targetId,matched.FilePath,"");
                ApplyAutoMatchedDocument(matched.Document,"");
                if(userInitiated)SetStatus("已自动匹配剧本："+Path.GetFileName(matched.FilePath));
            }else if(userInitiated||scriptOverlayForm.Document==null||scriptOverlayForm.Document.Lines.Count==0){
                if(scriptOverlayForm!=null&&!scriptOverlayForm.IsDisposed){
                    scriptOverlayForm.ApplyMonitorStatus(new ScriptOcrStatus{State=ScriptWatchState.MissingScript,Message="未在扫描目录找到「"+targetName+"」剧本，可在设置中添加目录或直接拖入"});
                }
                if(userInitiated)SetStatus("未找到与「"+targetName+"」匹配的本地剧本");
            }
        }
        void ApplyAutoMatchedDocument(ScriptDocument doc,string episode){
            if(doc==null||doc.Paragraphs.Count==0)return;
            if(scriptOverlayForm!=null&&!scriptOverlayForm.IsDisposed){
                scriptOverlayForm.LoadParsedDocument(doc,episode??"",true,false);
            }else{
                Preferences.ScriptOverlayFile=doc.FilePath;
                Preferences.ScriptOverlayEpisode=episode??"";
                try{Preferences.Save();}catch{}
            }
        }
        void ConfigureScriptOverlayTray(){
            if(trayMenu==null)return;
            scriptOverlayTrayToggle=new ToolStripMenuItem("打开剧本对照悬浮窗",null,(s,e)=>ToggleScriptOverlay());
            scriptOverlayTrayPreview=new ToolStripMenuItem("打开全集台词预览",null,(s,e)=>EnsureScriptOverlay().TogglePreviewWindow());
            scriptReaderTray=new ToolStripMenuItem("打开剧本预览",null,(s,e)=>EnsureScriptOverlay().ToggleReader());
            scriptOverlayTrayLock=new ToolStripMenuItem("切换悬浮窗鼠标穿透",null,(s,e)=>{
                if(scriptOverlayForm!=null&&!scriptOverlayForm.IsDisposed&&scriptOverlayForm.Visible){
                    scriptOverlayForm.SetClickThrough(!scriptOverlayForm.ClickThrough);
                }
            }){Enabled=false};
            trayMenu.Items.Insert(2,scriptOverlayTrayLock);
            trayMenu.Items.Insert(2,scriptReaderTray);
            trayMenu.Items.Insert(2,scriptOverlayTrayPreview);
            trayMenu.Items.Insert(2,scriptOverlayTrayToggle);
            trayMenu.Opening+=(s,e)=>SyncScriptOverlayState();
        }
        void SyncScriptOverlayState(){
            bool visible=scriptOverlayForm!=null&&!scriptOverlayForm.IsDisposed&&scriptOverlayForm.Visible;
            bool pvVisible=scriptOverlayForm!=null&&!scriptOverlayForm.IsDisposed&&scriptOverlayForm.PreviewVisible;
            if(scriptOverlayBtn!=null){
                scriptOverlayBtn.Active=visible;
                scriptOverlayBtn.Text=visible?"关闭对照":"剧本对照";
                scriptOverlayBtn.Invalidate();
            }
            if(scriptOverlayTrayToggle!=null)scriptOverlayTrayToggle.Text=visible?"关闭剧本对照悬浮窗":"打开剧本对照悬浮窗";
            if(scriptOverlayTrayPreview!=null)scriptOverlayTrayPreview.Text=pvVisible?"关闭全集台词预览":"打开全集台词预览";
            if(scriptReaderTray!=null)scriptReaderTray.Text=scriptOverlayForm!=null&&!scriptOverlayForm.IsDisposed&&scriptOverlayForm.ReaderVisible?"关闭剧本预览":"打开剧本预览";
            if(scriptOverlayTrayLock!=null){
                scriptOverlayTrayLock.Enabled=visible;
                scriptOverlayTrayLock.Text=visible&&scriptOverlayForm.ClickThrough?"取消悬浮窗穿透":"开启悬浮窗鼠标穿透";
            }
        }
    }
}
