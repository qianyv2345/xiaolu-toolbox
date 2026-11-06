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
        string FreezeConfigPath {get{return String.IsNullOrWhiteSpace(Preferences.FreezeConfigDirectory)?ResolveShortcuts.DefaultDirectory:Preferences.FreezeConfigDirectory;}}
        void InitializeFreezeHotkey(){
            if(!ImportHotkey.Valid((Keys)Preferences.FreezeShortcut))Preferences.FreezeShortcut=0;
            if(!testMode){freezeHotkey=new ImportHotkey(()=>{if(!IsDisposed)BeginInvoke(new Action(RunFreezeHotkey));});freezeHotkey.Set((Keys)Preferences.FreezeShortcut);Shown+=(s,e)=>{if(Preferences.FreezeShortcut!=0&&!freezeHotkey.Registered)Notify("片尾定格快捷键未启用","已保存的触发键被占用，请打开“当前帧接片尾”更换按键。");};}
            FormClosed+=(s,e)=>{if(freezeHotkey!=null)freezeHotkey.Dispose();};
        }
        internal static decimal FreezeSeconds(object project){decimal seconds;return Decimal.TryParse(Data.Text(project,"freezeSeconds"),NumberStyles.Number,CultureInfo.InvariantCulture,out seconds)&&seconds>=.1m&&seconds<=3600m?seconds:2m;}
        void FreezePending(string projectId,bool pending){var project=Data.Obj(Preferences.Project(projectId));project["freezePending"]=pending;Preferences.Projects[projectId]=project;Preferences.Save();}
        internal string ClearFreezePendingAfterFailure(string projectId){try{FreezePending(projectId,false);return "";}catch(Exception error){return "\r\n暂停状态保存失败："+error.Message;}}
        internal static void ValidateFreezeTrigger(Keys trigger,ResolveShortcuts bindings){
            if(!ImportHotkey.Valid(trigger))throw new InvalidOperationException("触发键请使用Ctrl或Alt组合键，或F1至F24功能键。");
            foreach(string action in ResolveShortcuts.Actions)if(trigger!=Keys.None&&ResolveShortcuts.ToKeys(bindings.Need(action))==trigger)throw new InvalidOperationException("触发键与达芬奇执行步骤的快捷键冲突，请换一个组合。");
        }
        internal void SaveFreezeConfiguration(string projectId,decimal seconds,Keys trigger,string config){
            CheckContext(projectId);if(seconds<.1m||seconds>3600m)throw new InvalidOperationException("时长须为0.1至3600秒。");var bindings=ResolveShortcuts.Read(config);ValidateFreezeTrigger(trigger,bindings);
            if(trigger!=Keys.None&&trigger==(Keys)Preferences.ImportShortcut)throw new InvalidOperationException("此按键已用于素材导入，请换一个组合。");
#if RECORDING
            if(trigger!=Keys.None&&(trigger==captureStartKey||trigger==capturePauseKey))throw new InvalidOperationException("此按键已用于录屏，请换一个组合。");
#endif
            int oldKey=Preferences.FreezeShortcut;string oldPath=Preferences.FreezeConfigDirectory;object oldProject=Preferences.Project(projectId);bool existed=Preferences.Projects.ContainsKey(projectId);
            if(freezeHotkey!=null&&!freezeHotkey.Set(trigger)){freezeHotkey.Set((Keys)oldKey);throw new InvalidOperationException("此快捷键已被占用或系统保留，请换一个组合。");}
            var project=new System.Collections.Generic.Dictionary<string,object>(Data.Obj(oldProject));project["freezeSeconds"]=seconds;Preferences.Projects[projectId]=project;Preferences.FreezeShortcut=(int)trigger;Preferences.FreezeConfigDirectory=String.Equals(Path.GetFullPath(config).TrimEnd('\\'),Path.GetFullPath(ResolveShortcuts.DefaultDirectory).TrimEnd('\\'),StringComparison.OrdinalIgnoreCase)?"":config;
            try{Preferences.Save();}catch{Preferences.FreezeShortcut=oldKey;Preferences.FreezeConfigDirectory=oldPath;if(existed)Preferences.Projects[projectId]=oldProject;else Preferences.Projects.Remove(projectId);if(freezeHotkey!=null)freezeHotkey.Set((Keys)oldKey);throw;}
            if(editingFreezeKey&&freezeHotkey!=null)freezeHotkey.Clear();
        }
        async void RunFreezeHotkey(){
            if(busy||jianyingRunning||exiting||editingFreezeKey||Preferences.FreezeShortcut==0)return;
            IntPtr foreground=ImportHotkey.GetForegroundWindow();try{using(var p=Process.GetProcessById(NativeDesktop.ProcessId(foreground)))if(!p.ProcessName.Equals("Resolve",StringComparison.OrdinalIgnoreCase))return;}catch{return;}
            busy=true;string projectId="";ResolveFreezeWorkflow workflow=null;
            try{
                var bindings=ResolveShortcuts.Read(FreezeConfigPath);ValidateFreezeTrigger((Keys)Preferences.FreezeShortcut,bindings);
                var workspace=ResolveWorkspaceWindows.Read(false,true);
                await ResolveFreezeWorkflow.WaitModifiersReleased(CancellationToken.None);await ResolveFreezeWorkflow.WaitWorkspace(workspace,bindings,SetStatus,CancellationToken.None);
                var state=await Backend.Call("freeze_context","");projectId=Data.Text(state,"projectId");if(projectId=="")throw new InvalidOperationException("请先打开达芬奇项目。");
                var settings=Preferences.Project(projectId);if(Data.Bool(settings,"freezePending"))throw new InvalidOperationException("上次定格未确认完成。请打开“当前帧接片尾”，核对片尾后解除暂停。");
                string folder=Path.Combine(Settings.Folder,"resolve-freeze",DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,8));Directory.CreateDirectory(folder);
                var plan=await Backend.Call("freeze_preview",projectId,Data.Map("path",Path.Combine(folder,"核对.otio"),"seconds",FreezeSeconds(settings)));
                string token=Data.Text(plan,"token");
                workflow=new ResolveFreezeWorkflow(bindings,stage=>Backend.Call("freeze_step",projectId,Data.Map("token",token,"step",stage)),SetStatus,folder,CancellationToken.None,Data.Text(plan,"durationTimecode"),false,()=>FreezePending(projectId,true));
                await workflow.Run();FreezePending(projectId,false);Notify("定格已完成","已按本项目时长追加片尾定格。");
            }catch(Exception error){string message=error.Message;if(workflow!=null&&!workflow.NeedsReview)message+=ClearFreezePendingAfterFailure(projectId);SetStatus(message);Notify("定格未完成",message);}
            finally{busy=false;}
            // Clip edits do not change the timeline/folder catalog. Normal
            // polling still detects a project switch and refreshes when needed.
        }
    }
}
