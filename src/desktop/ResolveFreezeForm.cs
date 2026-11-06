using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        void OpenFreezeFrame(){
            if(busy||jianyingRunning){SetStatus("请等待当前任务结束。");return;}
            editingFreezeKey=true;if(freezeHotkey!=null)freezeHotkey.Clear();if(importHotkey!=null)importHotkey.Clear();
#if RECORDING
            captureEditingHotkeys=true;UnregisterCaptureKeys();
#endif
            try{using(var form=CreateFreezeFrameDialog())form.ShowDialog(this);}finally{editingFreezeKey=false;if(freezeHotkey!=null)freezeHotkey.Set((Keys)Preferences.FreezeShortcut);if(importHotkey!=null)importHotkey.Set((Keys)Preferences.ImportShortcut);
#if RECORDING
                captureEditingHotkeys=false;RegisterCaptureKeys();
#endif
            }
        }
        internal Form CreateFreezeFrameDialog(){
            string projectId=CurrentId;var form=UI.Dialog(this,"达芬奇 · 当前帧接片尾",1000,760);form.MinimumSize=new Size(850,670);
            var layout=UI.Stack(form,46,46,46,0,90,50);
            var seconds=UI.Number(2,0,3600,110);seconds.DecimalPlaces=2;seconds.Minimum=.1m;seconds.Increment=.1m;seconds.Value=FreezeSeconds(Preferences.Project(projectId));seconds.Name="FreezeSeconds";
            var projectLabel=UI.Label("项目："+(CurrentName==""?"请先连接达芬奇":CurrentName),470);projectLabel.UseMnemonic=false;projectLabel.AutoEllipsis=true;
            layout.Controls.Add(UI.Row(UI.Label("本项目时长",100),seconds,UI.Label("秒",35),projectLabel),0,0);
            Keys trigger=(Keys)Preferences.FreezeShortcut;var keyBox=new ImportKeyBox{Width=225,Text=ImportHotkey.Describe(trigger),Margin=new Padding(0,5,8,0)};keyBox.Name="FreezeTrigger";keyBox.Captured=value=>{trigger=value;keyBox.Text=ImportHotkey.Describe(value);};
            var save=UI.Button("保存设置",null,130,true);var clear=UI.Button("不设置",(s,e)=>{trigger=Keys.None;keyBox.Text="未设置";},95);var suggest=UI.Button("建议Ctrl+Alt+F",(s,e)=>{trigger=Keys.Control|Keys.Alt|Keys.F;keyBox.Text=ImportHotkey.Describe(trigger);},155);
            layout.Controls.Add(UI.Row(UI.Label("一键触发",100),keyBox,clear,suggest,save),0,1);
            var read=UI.Button("读取本机快捷键",null,170);var preview=UI.Button("读取当前帧并预览",null,190);var select=UI.Button("选择配置目录",null,150);layout.Controls.Add(UI.Row(read,select,preview),0,2);
            var grid=UI.Grid();UI.Column(grid,"action","操作",180);UI.Column(grid,"binding","当前绑定",220);layout.Controls.Add(grid,0,3);
            var details=new RoundedTextArea();details.Editor.ReadOnly=true;details.Editor.Text="";layout.Controls.Add(details,0,4);
            var apply=UI.Button("立即追加定格",null,160,true);apply.Enabled=false;var stop=UI.Button("停止",null,90);stop.Enabled=false;var review=UI.Button("已核对，解除暂停",null,190);review.Enabled=Data.Bool(Preferences.Project(projectId),"freezePending");var close=UI.Button("关闭",(s,e)=>form.Close(),90);layout.Controls.Add(UI.Row(apply,stop,review,close),0,5);
            string directory=FreezeConfigPath,session=null;ResolveShortcuts keys=null;object plan=null;CancellationTokenSource cancellation=null;bool working=false,attempted=false;
            var inputs=new Control[]{seconds,keyBox,clear,suggest,save,read,select,preview};Action<bool> enable=value=>{foreach(var control in inputs)control.Enabled=value;};
            seconds.ValueChanged+=(s,e)=>{plan=null;apply.Enabled=false;};
            Action load=()=>{plan=null;apply.Enabled=false;try{keys=ResolveShortcuts.Read(directory);grid.Rows.Clear();for(int i=0;i<ResolveShortcuts.Actions.Length;i++)grid.Rows.Add(ResolveShortcuts.Labels[i],keys.Describe(ResolveShortcuts.Actions[i]));foreach(var action in ResolveShortcuts.Actions)keys.Need(action);details.Editor.Text="当前方案："+keys.Name;}catch(Exception error){keys=null;details.Editor.Text=error.Message;}};
            read.Click+=(s,e)=>load();select.Click+=(s,e)=>{string path=FolderPicker.Choose(form,"选择达芬奇 Preferences 配置目录",directory);if(path!=null){directory=path;load();}};
            save.Click+=(s,e)=>{try{SaveFreezeConfiguration(projectId,seconds.Value,trigger,directory);details.Editor.Text="已保存本项目时长："+seconds.Value+"秒。\r\n触发键："+ImportHotkey.Describe(trigger)+"。";}catch(Exception error){details.Editor.Text=error.Message;}};
            review.Click+=(s,e)=>{try{CheckContext(projectId);FreezePending(projectId,false);review.Enabled=false;attempted=false;plan=null;apply.Enabled=false;enable(true);details.Editor.Text="暂停已解除。请重新选中源视频并定位播放头，再按触发键或重新预览。";}catch(Exception error){details.Editor.Text=error.Message;}};
            preview.Click+=async(s,e)=>{if(working||busy||attempted)return;try{
                CheckContext(projectId);if(keys==null)load();if(keys==null)return;keys.CheckUnchanged();working=true;busy=true;apply.Enabled=false;enable(false);
                session=Path.Combine(Settings.Folder,"resolve-freeze",DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,8));Directory.CreateDirectory(session);
                details.Editor.Text="正在读取当前时间线、播放头和片尾位置，请稍候…";
                plan=await Backend.Call("freeze_preview",projectId,Data.Map("path",Path.Combine(session,"核对.otio"),"seconds",seconds.Value));
                details.Editor.Text="时间线："+Data.Text(plan,"timeline")+"　取帧位置："+Data.Text(plan,"timecode")+"\r\n片尾："+Data.Text(plan,"endTimecode")+"　追加"+Data.Text(plan,"duration")+"秒（"+Data.Text(plan,"durationFrames")+"帧），以手动选择为准。\r\n播放头下的片段："+String.Join("；",Data.Items(Data.Get(plan,"candidates")).Select(Convert.ToString))+"\r\n请保持只选中一个视频，执行时不会重新选择源片段。";apply.Enabled=!Data.Bool(Preferences.Project(projectId),"freezePending");
            }catch(Exception error){plan=null;details.Editor.Text=error.Message;}finally{working=false;busy=false;enable(true);}};
            stop.Click+=(s,e)=>{if(cancellation!=null)cancellation.Cancel();};
            apply.Click+=async(s,e)=>{if(working||busy||attempted||plan==null)return;ResolveFreezeWorkflow flow=null;try{
                CheckContext(projectId);keys.CheckUnchanged();if(Data.Bool(Preferences.Project(projectId),"freezePending"))throw new InvalidOperationException("请先核对上次片尾结果并解除暂停。");attempted=true;working=true;busy=true;apply.Enabled=false;enable(false);review.Enabled=false;close.Enabled=false;stop.Enabled=true;cancellation=new CancellationTokenSource();
                string token=Data.Text(plan,"token");flow=new ResolveFreezeWorkflow(keys,stage=>Backend.Call("freeze_step",projectId,Data.Map("token",token,"step",stage)),message=>{details.Editor.Text=message;SetStatus(message);},session,cancellation.Token,Data.Text(plan,"durationTimecode"),true,()=>FreezePending(projectId,true));
                await flow.Run();FreezePending(projectId,false);
            }catch(Exception error){string message=error.Message;if(flow!=null&&!flow.NeedsReview){message+=ClearFreezePendingAfterFailure(projectId);attempted=false;plan=null;enable(true);}details.Editor.Text=message;SetStatus(message);}finally{working=false;busy=false;close.Enabled=true;stop.Enabled=false;review.Enabled=Data.Bool(Preferences.Project(projectId),"freezePending");if(cancellation!=null)cancellation.Dispose();}await RefreshCatalog(false);};
            form.FormClosing+=(s,e)=>{if(working){e.Cancel=true;if(cancellation!=null)cancellation.Cancel();}};StyleDialog(form);return form;
        }
    }
}
