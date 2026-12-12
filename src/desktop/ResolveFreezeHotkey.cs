using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xiaolu.Jianying;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        ImportHotkey freezeHotkey;bool editingFreezeKey;
        LocalOcr idleFreezeOcr;
        readonly System.Windows.Forms.Timer freezeOcrExpiry=new System.Windows.Forms.Timer{Interval=10*60*1000};
        void ReleaseIdleFreezeOcr(){
            freezeOcrExpiry.Stop();
            if(idleFreezeOcr!=null){idleFreezeOcr.Dispose();idleFreezeOcr=null;}
        }
        LocalOcr TakeFreezeOcr(string folder){
            freezeOcrExpiry.Stop();
            var worker=idleFreezeOcr;idleFreezeOcr=null;
            if(worker==null)return new LocalOcr(LocalOcr.FindRuntime(),folder);
            worker.ResetCapture(folder);
            return worker;
        }
        void KeepFreezeOcr(LocalOcr worker){
            if(exiting||IsDisposed){worker.Dispose();return;}
            ReleaseIdleFreezeOcr();
            worker.ResetCapture(null);
            idleFreezeOcr=worker;freezeOcrExpiry.Start();
        }
        string FreezeConfigPath {get{return String.IsNullOrWhiteSpace(Preferences.FreezeConfigDirectory)?ResolveShortcuts.DefaultDirectory:Preferences.FreezeConfigDirectory;}}
        void InitializeFreezeHotkey(){
            if(!ImportHotkey.Valid((Keys)Preferences.FreezeShortcut))Preferences.FreezeShortcut=0;
            if(!testMode){freezeHotkey=new ImportHotkey(()=>{if(!IsDisposed)BeginInvoke(new Action(RunFreezeHotkey));});freezeHotkey.Set((Keys)Preferences.FreezeShortcut);Shown+=(s,e)=>{if(Preferences.FreezeShortcut!=0&&!freezeHotkey.Registered)Notify("片尾定格快捷键未启用","已保存的触发键被占用，请打开“当前帧接片尾”更换按键。");};}
            freezeOcrExpiry.Tick+=(s,e)=>ReleaseIdleFreezeOcr();
            FormClosed+=(s,e)=>{ReleaseIdleFreezeOcr();freezeOcrExpiry.Dispose();if(freezeHotkey!=null)freezeHotkey.Dispose();};
        }
        internal static decimal FreezeSeconds(object project){decimal seconds;return Decimal.TryParse(Data.Text(project,"freezeSeconds"),NumberStyles.Number,CultureInfo.InvariantCulture,out seconds)&&seconds>=.1m&&seconds<=3600m?seconds:2m;}
        void FreezePending(string projectId,bool pending){
            object old=Preferences.Project(projectId);bool existed=Preferences.Projects.ContainsKey(projectId);
            var project=new System.Collections.Generic.Dictionary<string,object>(Data.Obj(old));project["freezePending"]=pending;project["freezePendingToken"]=pending?Guid.NewGuid().ToString("N"):"";Preferences.Projects[projectId]=project;
            try{Preferences.Save();}catch{if(existed)Preferences.Projects[projectId]=old;else Preferences.Projects.Remove(projectId);throw;}
        }
        internal async Task AcknowledgeFreezePending(string projectId,string pendingToken,Func<Task<object>> readContext){
            if(busy||jianyingRunning||exiting||editingFreezeKey)throw new InvalidOperationException("请等待当前任务结束，再解除暂停。");
            busy=true;
            try{
                var state=await readContext();
                if(String.IsNullOrEmpty(projectId)||Data.Text(state,"projectId")!=projectId)throw new InvalidOperationException("达芬奇项目已切换，请返回发生定格问题的项目后再解除暂停。");
                var saved=Preferences.Project(projectId);
                if(!Data.Bool(saved,"freezePending")||Data.Text(saved,"freezePendingToken")!=pendingToken)throw new InvalidOperationException("暂停状态已变化，请查看最新定格通知。");
                FreezePending(projectId,false);
            }finally{busy=false;}
        }
        void NotifyFreezeFailure(string projectId,string message,bool freezeCompleted=false){
            var saved=Preferences.Project(projectId);
            if(String.IsNullOrEmpty(projectId)||!Data.Bool(saved,"freezePending")){Notify("定格未完成",message);return;}
            string pendingToken=Data.Text(saved,"freezePendingToken");
            string title=freezeCompleted?"定格成功、模板未完成":"定格已暂停";
            Notify(title,message+"\r\n核对片尾后，可直接点下方按钮解除暂停。",15000,"已核对片尾，解除暂停",async()=>{
                try{
                    await AcknowledgeFreezePending(projectId,pendingToken,()=>Backend.Call("freeze_context",""));
                    string result="暂停已解除。请重新选中源视频并定位播放头，再按定格快捷键。";SetStatus(result);Notify("暂停已解除",result);
                }catch(Exception error){SetStatus(error.Message);NotifyFreezeFailure(projectId,error.Message,freezeCompleted);}
            });
        }
        internal string ClearFreezePendingAfterFailure(string projectId){try{FreezePending(projectId,false);return "";}catch(Exception error){return "\r\n暂停状态保存失败："+error.Message;}}
        internal static void ValidateFreezeTrigger(Keys trigger,ResolveShortcuts bindings){
            if(!ImportHotkey.Valid(trigger))throw new InvalidOperationException("触发键请使用Ctrl或Alt组合键，或F1至F24功能键。");
            foreach(string action in ResolveShortcuts.Actions)if(trigger!=Keys.None&&ResolveShortcuts.ToKeys(bindings.Need(action))==trigger)throw new InvalidOperationException("触发键与达芬奇执行步骤的快捷键冲突，请换一个组合。");
            foreach(string action in ResolveShortcuts.TemplateActions)if(trigger!=Keys.None&&bindings.HasBinding(action)&&ResolveShortcuts.ToKeys(bindings.Need(action))==trigger)throw new InvalidOperationException("触发键与达芬奇模板复制/移轨快捷键冲突，请换一个组合。");
        }
        internal void SaveFreezeConfiguration(string projectId,decimal seconds,Keys trigger,string config,FreezeTemplateConfig template=null,bool saveAsGlobalDefaults=false){
            CheckContext(projectId);if(seconds<.1m||seconds>3600m)throw new InvalidOperationException("时长须为0.1至3600秒。");var bindings=ResolveShortcuts.Read(config);ValidateFreezeTrigger(trigger,bindings);
            if(template!=null&&template.Enabled)bindings.Need("editSelectAll");
            if(trigger!=Keys.None&&trigger==(Keys)Preferences.ImportShortcut)throw new InvalidOperationException("此按键已用于素材导入，请换一个组合。");
#if RECORDING
            if(trigger!=Keys.None&&(trigger==captureStartKey||trigger==capturePauseKey))throw new InvalidOperationException("此按键已用于录屏，请换一个组合。");
#endif
            int oldKey=Preferences.FreezeShortcut;string oldPath=Preferences.FreezeConfigDirectory;object oldProject=Preferences.Project(projectId);bool existed=Preferences.Projects.ContainsKey(projectId);
            var oldDefaults=FreezeTemplateConfig.FromProject(Preferences,"");
            if(freezeHotkey!=null&&!freezeHotkey.Set(trigger)){freezeHotkey.Set((Keys)oldKey);throw new InvalidOperationException("此快捷键已被占用或系统保留，请换一个组合。");}
            var project=new System.Collections.Generic.Dictionary<string,object>(Data.Obj(oldProject));
            project["freezeSeconds"]=seconds;
            if(template!=null){template.WriteToProject(project);if(saveAsGlobalDefaults)template.WriteDefaults(Preferences);}
            Preferences.Projects[projectId]=project;Preferences.FreezeShortcut=(int)trigger;Preferences.FreezeConfigDirectory=String.Equals(Path.GetFullPath(config).TrimEnd('\\'),Path.GetFullPath(ResolveShortcuts.DefaultDirectory).TrimEnd('\\'),StringComparison.OrdinalIgnoreCase)?"":config;
            try{Preferences.Save();}catch{
                Preferences.FreezeShortcut=oldKey;Preferences.FreezeConfigDirectory=oldPath;
                oldDefaults.WriteDefaults(Preferences);
                if(existed)Preferences.Projects[projectId]=oldProject;else Preferences.Projects.Remove(projectId);
                if(freezeHotkey!=null)freezeHotkey.Set((Keys)oldKey);
                throw;
            }
            if(editingFreezeKey&&freezeHotkey!=null)freezeHotkey.Clear();
        }
        async void RunFreezeHotkey(){
            if(busy||jianyingRunning||exiting||upgradeExitRequested||editingFreezeKey||Preferences.FreezeShortcut==0)return;
            IntPtr foreground=ImportHotkey.GetForegroundWindow();try{using(var p=Process.GetProcessById(NativeDesktop.ProcessId(foreground)))if(!p.ProcessName.Equals("Resolve",StringComparison.OrdinalIgnoreCase))return;}catch{return;}
            busy=true;string projectId="";ResolveFreezeWorkflow workflow=null;LocalOcr prepared=null;
            try{
                SetStatus("已收到定格快捷键，正在核对当前片段…");Notify("正在准备片尾定格","已收到快捷键，正在核对当前片段，请保持达芬奇前台。",2500);
                var bindings=ResolveShortcuts.Read(FreezeConfigPath);ValidateFreezeTrigger((Keys)Preferences.FreezeShortcut,bindings);
                var workspace=ResolveWorkspaceWindows.Read(false,true);
                await ResolveFreezeWorkflow.WaitModifiersReleased(CancellationToken.None);await ResolveFreezeWorkflow.WaitWorkspace(workspace,bindings,SetStatus,CancellationToken.None);
                var state=await Backend.Call("freeze_context","");projectId=Data.Text(state,"projectId");if(projectId=="")throw new InvalidOperationException("请先打开达芬奇项目。");
                var settings=Preferences.Project(projectId);if(Data.Bool(settings,"freezePending"))throw new InvalidOperationException("上次定格未确认完成，请先核对片尾副本。");
                var tplConfig=FreezeTemplateConfig.FromProject(Preferences,projectId);
                if(tplConfig.Enabled)bindings.Need("editSelectAll");
                string folder=Path.Combine(Settings.Folder,"resolve-freeze",DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,8));Directory.CreateDirectory(folder);
                prepared=TakeFreezeOcr(folder);var preparation=ResolveFreezeWorkflow.WarmOcr(prepared,CancellationToken.None);
                var previewArgs=Data.Map("path",Path.Combine(folder,"核对.otio"),"seconds",FreezeSeconds(settings));
                if(tplConfig.Enabled)((System.Collections.Generic.Dictionary<string,object>)previewArgs)["template"]=tplConfig.ToBackendMap();
                var plan=await Backend.Call("freeze_preview",projectId,previewArgs);
                string token=Data.Text(plan,"token");
                string mode=Data.Text(plan,"mode");
                bool hasAudio=Data.Number(plan,"targetAudioTrack",0)>0;
                workflow=new ResolveFreezeWorkflow(bindings,stage=>Backend.Call("freeze_step",projectId,Data.Map("token",token,"step",stage)),SetStatus,folder,CancellationToken.None,Data.Text(plan,"durationTimecode"),false,()=>FreezePending(projectId,true),mode,hasAudio);
                await workflow.Run(prepared,preparation);
                KeepFreezeOcr(prepared);prepared=null;
                FreezePending(projectId,false);
                Notify("片尾已就绪",Data.Text(plan,"mode")=="plain"?"已按本项目时长追加片尾定格。":"已完成片尾定格与模板套用。");
            }catch(Exception error){
                string message=error.Message;
                if(workflow!=null&&!workflow.NeedsReview)message+=ClearFreezePendingAfterFailure(projectId);
                SetStatus(message);
                NotifyFreezeFailure(projectId,message,workflow!=null&&workflow.FreezeCompleted&&!workflow.TemplateCompleted);
            }finally{if(prepared!=null)prepared.Dispose();busy=false;}
            // Clip edits do not change the timeline/folder catalog. Normal
            // polling still detects a project switch and refreshes when needed.
        }
    }
}
