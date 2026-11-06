using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xiaolu.Jianying;

namespace Xiaolu.Desktop {
    internal sealed class ResolveFreezeWorkflow {
        readonly ResolveShortcuts keys;readonly Func<string,Task<object>> step;readonly Action<string> report;readonly CancellationToken token;
        readonly string folder,durationTimecode;readonly bool activate;readonly Action markPending;DesktopWindow window;ResolveWorkspaceWindows workspace;int resumeGeneration;
        internal bool NeedsReview {get;private set;}
        [DllImport("user32.dll")]static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")]static extern IntPtr GetClipboardOwner();
        [DllImport("user32.dll")]static extern short GetAsyncKeyState(int key);
        internal ResolveFreezeWorkflow(ResolveShortcuts bindings,Func<string,Task<object>> backend,Action<string> progress,string directory,CancellationToken cancellation,string targetDuration="00:00:02:00",bool activateWindow=true,Action beforePaste=null){keys=bindings;step=backend;report=progress;folder=directory;token=cancellation;durationTimecode=targetDuration;activate=activateWindow;markPending=beforePaste;}
        internal static async Task WaitModifiersReleased(CancellationToken token){DateTime until=DateTime.UtcNow.AddSeconds(4);while(new[]{16,17,18}.Any(key=>(GetAsyncKeyState(key)&0x8000)!=0)){if(DateTime.UtcNow>=until)throw new InvalidOperationException("请松开快捷键的Ctrl、Alt或Shift后重试。");await Task.Delay(50,token);}}
        void CheckCancellation(){token.ThrowIfCancellationRequested();NativeDesktop.CheckEscape();keys.CheckUnchanged();}
        internal static async Task WaitWorkspace(ResolveWorkspaceWindows target,ResolveShortcuts bindings,Action<string> progress,CancellationToken cancellation){await ResolveBusyWait.Ready(()=>target.InputState(IntPtr.Zero),()=>{NativeDesktop.CheckEscape();bindings.CheckUnchanged();},progress,cancellation);}
        async Task<bool> Ready(DesktopWindow dialog=null){
            bool resumed=false;
            while(await ResolveBusyWait.Ready(()=>workspace.InputState(dialog==null?IntPtr.Zero:dialog.Handle),CheckCancellation,report,token)){
                await ResumeCheck();resumed=true;
            }
            if(dialog==null)window=workspace.Foreground(NativeDesktop.GetForegroundWindow());return resumed;
        }
        async Task ResumeCheck(){CheckCancellation();await step("resume_check");resumeGeneration++;report("达芬奇已恢复，核对通过，继续当前步骤。");}
        async Task<object> Step(string action,DesktopWindow dialog=null){await Ready(dialog);return await step(action);}
        async Task Key(string action,bool opensDialog=false){
            bool paste=action=="editPaste";
            for(int attempt=0;;attempt++){
                if(attempt>=8)throw new TimeoutException("达芬奇输入连续受到打断，尚未发送当前按键。");
                await Ready();
                try{
                    if(paste){if(markPending!=null)markPending();NeedsReview=true;}
                    Send(window.Handle,ResolveShortcuts.ToKeys(keys.Need(action)));break;
                }catch(ForegroundChangedException error){
                    // NativeDesktop.Key checks foreground BEFORE SendInput.
                    // Only this exception proves the key has not been sent.
                    if(paste)NeedsReview=false;
                    if(error.ProcessId!=0&&error.ProcessId!=workspace.ProcessId)throw;
                }
                await Ready();await ResumeCheck();
            }
            await Task.Delay(160,token);CheckCancellation();if(!opensDialog)await Ready();
        }
        internal static void Send(IntPtr target,Keys value){var modifiers=new System.Collections.Generic.List<ushort>();if((value&Keys.Control)!=0)modifiers.Add(17);if((value&Keys.Alt)!=0)modifiers.Add(18);if((value&Keys.Shift)!=0)modifiers.Add(16);NativeDesktop.Key(target,(ushort)(value&Keys.KeyCode),modifiers.ToArray());}
        // At the empty tail only the verified new video remains. Selecting at
        // the playhead is sufficient; deselect-all can collide with screen tools.
        async Task Select(){await Key("viewActiveWindowSelectionTimeline");await Key("editSelectItemAtPlayhead");}
        async Task WaitStep(string action){var active=Stopwatch.StartNew();long paused=0;do{long before=active.ElapsedMilliseconds;await Ready();paused+=active.ElapsedMilliseconds-before;if(Data.Bool(await step(action),"ready"))return;await Task.Delay(180,token);}while(active.ElapsedMilliseconds-paused<12000);throw new TimeoutException("等待达芬奇更新结果超时，请核对片尾副本；不会重复发送已发出的按键。");}
        static DataObject ClipboardSnapshot(){var source=Clipboard.GetDataObject();if(source==null)return null;var result=new DataObject();foreach(string format in source.GetFormats(false)){object value=source.GetData(format,false);var stream=value as MemoryStream;if(stream!=null)value=new MemoryStream(stream.ToArray());result.SetData(format,false,value);}return result;}
        internal static uint ClipboardOwnership(uint before,uint after,int ownerProcess,int resolveProcess){
            if(after==before)return 0;
            if(ownerProcess!=resolveProcess)throw new InvalidOperationException("复制期间系统剪贴板被其他程序修改，尚未粘贴。");
            return after;
        }
        static async Task<Exception> WarmOcr(LocalOcr ocr,CancellationToken token){try{await ocr.Start(token);return null;}catch(Exception error){return error;}}
        internal async Task Run(){
            if(!LocalOcr.Available(LocalOcr.FindRuntime()))throw new InvalidOperationException("当前包缺少本地识别运行库，请使用完整包。");
            foreach(string action in ResolveShortcuts.Actions)keys.Need(action);
            workspace=ResolveWorkspaceWindows.Read(activate,true);window=workspace.Initial;
            DataObject previous=null;uint owned=0;
            var ocr=new LocalOcr(LocalOcr.FindRuntime(),folder);
            try{
                // Load OCR while the read checks and internal copy run. Await
                // readiness before the first paste, so startup failure edits nothing.
                var ocrReady=WarmOcr(ocr,token);
                previous=ClipboardSnapshot();if(activate&&NativeDesktop.ProcessId(NativeDesktop.GetForegroundWindow())!=workspace.ProcessId){NativeDesktop.Activate(window.Handle);await Task.Delay(250,token);}await Ready();await WaitModifiersReleased(token);await Ready();
                await Step("before_copy");report("正在复制你手动选中的视频片段");await Key("viewActiveWindowSelectionTimeline");uint before=GetClipboardSequenceNumber();await Key("editCopy");
                // Resolve timeline copy uses its own clipboard and may leave the
                // Windows sequence/owner unchanged. The pasted clip is verified
                // against the complete baseline before any freezing or cleanup.
                uint after=GetClipboardSequenceNumber();owned=ClipboardOwnership(before,after,NativeDesktop.ProcessId(GetClipboardOwner()),window.ProcessId);
                var ocrError=await ocrReady;if(ocrError!=null)throw new InvalidOperationException("定格识别程序未能就绪："+ocrError.Message,ocrError);
                await Step("before_paste");report("正在将完整副本放到片尾并核对内容");await Key("editPaste");await WaitStep("paste_ready");
                object copy=await Step("after_paste");await Select();await Step("before_freeze");
                if(!Data.Bool(copy,"frozen")){report("正在冻结副本中的指定帧");await Key("clipFreezeFrame");}
                await WaitStep("freeze_ready");report("已核对冻结帧，正在设置项目要求的时长："+durationTimecode);
                // after_freeze has just verified the baseline. Check again
                // before submitting the duration dialog, after OCR/input.
                await Key("clipChangeClipDuration",true);await SetDuration(ocr);await WaitStep("duration_ready");
                object result=await Step("finish");if(!Data.Bool(result,"verified"))throw new InvalidOperationException("未收到最终定格核对结果。");NeedsReview=false;report(Data.Text(result,"message"));
            }catch(Exception error){try{File.AppendAllText(Path.Combine(folder,"freeze-error.log"),DateTime.Now.ToString("O")+" "+error+Environment.NewLine);}catch{}throw new InvalidOperationException(error.Message.Replace("剪映","达芬奇")+"\r\n"+(NeedsReview?"请检查片尾已经生成的副本；本次不会自动重试。":"尚未粘贴，本次未新增片段，可重新触发。"),error);}
            finally{ocr.Dispose();try{if(owned!=0&&GetClipboardSequenceNumber()==owned){if(previous==null)Clipboard.Clear();else Clipboard.SetDataObject(previous,true,5,50);}}catch{report("剪贴板恢复未完成；请核对片尾处理结果。");}}
        }
        static bool DurationTitle(string title){return title.IndexOf("时长",StringComparison.OrdinalIgnoreCase)>=0||title.IndexOf("Duration",StringComparison.OrdinalIgnoreCase)>=0;}
        internal static OcrWord DurationField(OcrFrame frame){
            var fields=frame.Words.Where(w=>w.score>=0.65&&Regex.IsMatch(OcrFrame.Normal(w.text),@"^\d{2}:\d{2}:\d{2}:\d{2}$")).ToArray();
            if(fields.Length!=1)throw new InvalidOperationException("未唯一识别时长输入框，已停止，请手动取消弹窗。");return fields[0];
        }
        internal static OcrWord DurationApply(OcrFrame frame){
            var buttons=frame.Words.Where(w=>w.score>=0.65&&(OcrFrame.Normal(w.text)=="更改"||OcrFrame.Normal(w.text)=="change")).ToArray();
            if(buttons.Length!=1)throw new InvalidOperationException("未唯一识别时长窗口的更改按钮，尚未提交。");return buttons[0];
        }
        async Task SetDuration(LocalOcr ocr){
            DesktopWindow dialog=null;var active=Stopwatch.StartNew();long paused=0;
            Func<DesktopWindow> find=()=>{var matches=NativeDesktop.Windows(workspace.ProcessId).Where(w=>DurationTitle(w.Title)).ToArray();if(matches.Length>1)throw new InvalidOperationException("存在多个时长弹窗，已停止。");return matches.FirstOrDefault();};
            while(active.ElapsedMilliseconds-paused<6000){
                long before=active.ElapsedMilliseconds;
                bool waited=await ResolveBusyWait.Ready(()=>{dialog=find();return workspace.InputState(dialog==null?IntPtr.Zero:dialog.Handle);},CheckCancellation,report,token);
                paused+=active.ElapsedMilliseconds-before;if(waited)await ResumeCheck();
                dialog=find();if(dialog!=null)break;await Task.Delay(120,token);
            }
            if(dialog==null)throw new InvalidOperationException("未找到修改片段时长窗口，已停止。");
            // Only the dialog's editable value can be re-entered. Never replay
            // paste, freeze, or a submitted Change click after a backup.
            for(int attempt=0;;attempt++){
                if(attempt>=8)throw new TimeoutException("时长输入连续受到打断，尚未提交，请核对弹窗。");
                try{
                    await Ready(dialog);int generation=resumeGeneration;
                    var frame=await ocr.Observe(dialog.Handle,token);var field=DurationField(frame);
                    await Ready(dialog);if(generation!=resumeGeneration)continue;
                    NativeDesktop.Click(frame,field);NativeDesktop.Key(dialog.Handle,65,17);NativeDesktop.Text(dialog.Handle,durationTimecode);NativeDesktop.Key(dialog.Handle,9);await Task.Delay(160,token);
                    await Ready(dialog);generation=resumeGeneration;
                    frame=await ocr.Observe(dialog.Handle,token);if(OcrFrame.Normal(DurationField(frame).text)!=durationTimecode)throw new InvalidOperationException("目标时长未回读一致，尚未提交。");
                    var apply=DurationApply(frame);await Step("before_duration",dialog);await Ready(dialog);
                    if(generation!=resumeGeneration)continue;
                    NativeDesktop.Click(frame,apply);break;
                }catch(ForegroundChangedException error){
                    if(error.ProcessId!=0&&error.ProcessId!=workspace.ProcessId)throw;
                }
                await Ready(dialog);await ResumeCheck();
            }
            // Tab commits the timecode but may focus a duration preset. Enter
            // would then choose that preset instead of submitting the dialog.
            await Task.Delay(100,token);await Ready();
        }
    }
}
