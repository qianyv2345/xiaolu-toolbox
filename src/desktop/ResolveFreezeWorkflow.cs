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
        readonly string folder,durationTimecode,mode;readonly bool activate,templateHasAudio;readonly Action markPending;DesktopWindow window;ResolveWorkspaceWindows workspace;int resumeGeneration;
        bool hasAnyPaste;
        internal bool NeedsReview {get;private set;}
        internal bool FreezeCompleted {get;private set;}
        internal bool TemplateCompleted {get;private set;}
        internal string WrittenSummary {get;private set;}
        [DllImport("user32.dll")]static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")]static extern IntPtr GetClipboardOwner();
        [DllImport("user32.dll")]static extern short GetAsyncKeyState(int key);
        internal ResolveFreezeWorkflow(ResolveShortcuts bindings,Func<string,Task<object>> backend,Action<string> progress,string directory,CancellationToken cancellation,string targetDuration="00:00:02:00",bool activateWindow=true,Action beforePaste=null,string workflowMode="plain",bool hasAudio=false){
            keys=bindings;step=backend;report=progress;folder=directory;token=cancellation;durationTimecode=targetDuration;activate=activateWindow;markPending=beforePaste;
            mode=String.IsNullOrEmpty(workflowMode)?"plain":workflowMode;templateHasAudio=hasAudio;WrittenSummary="尚未修改时间线";
        }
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
        async Task Key(string action,bool opensDialog=false,string checkBeforeSend=null){
            bool paste=action=="editPaste";
            for(int attempt=0;;attempt++){
                if(attempt>=8)throw new TimeoutException("达芬奇输入连续受到打断，尚未发送当前按键。");
                await Ready();
                if(checkBeforeSend!=null){
                    await step(checkBeforeSend);
                    if(await Ready())continue;
                }
                try{
                    if(paste&&!hasAnyPaste){if(markPending!=null)markPending();NeedsReview=true;WrittenSummary="片尾可能已生成副本";}
                    Send(window.Handle,ResolveShortcuts.ToKeys(keys.Need(action)));
                    if(paste)hasAnyPaste=true;
                    break;
                }catch(ForegroundChangedException error){
                    // NativeDesktop.Key checks foreground BEFORE SendInput.
                    // Only clear NeedsReview if nothing has been pasted yet.
                    if(paste&&!hasAnyPaste){NeedsReview=false;WrittenSummary="尚未修改时间线";}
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
        internal static string PendingMessage(string action){
            if(action=="paste_ready")return "粘贴后未检测到新增视频，请核对片尾及粘贴快捷键；不会再次粘贴。";
            if(action=="freeze_ready")return "片尾副本尚未检测到冻结状态，请核对冻结帧快捷键及副本选择；不会重复发送冻结键，以免取消冻结。";
            if(action=="move_track_ready")return "定格片段跨轨移动尚未确认到位，请核对目标视频轨；不会重复移动。";
            if(action=="template_video_ready")return "片尾模板视频层粘贴未确认到位，请核对时间线；不会重复粘贴。";
            if(action=="template_combined_ready")return "已发送模板粘贴，但画面或音效未在预期位置确认。请核对片尾及目标音轨。";
            if(action=="template_audio_ready")return "片尾模板音效粘贴未确认到位，请核对目标音轨；不会重复粘贴。";
            return "片尾副本尚未达到目标时长，请核对时长窗口是否已提交；不会再次提交。";
        }
        internal static string FormatFailure(string rawMessage,bool needsReview,bool freezeCompleted,bool templateCompleted,string writtenSummary,bool cancelled){
            string clean=(rawMessage??"").Replace("剪映","达芬奇");
            if(freezeCompleted&&!templateCompleted){
                return "定格成功、模板未完成："+clean+"\r\n已写入内容："+(String.IsNullOrEmpty(writtenSummary)?"定格画面":writtenSummary)+"。请核对片尾后解除暂停，不要直接重复触发。";
            }
            if(cancelled&&needsReview){
                return clean+"\r\n已停止操作；已写入内容："+(String.IsNullOrEmpty(writtenSummary)?"片尾可能已生成副本":writtenSummary)+"。请人工核对时间线后解除暂停。";
            }
            return clean+"\r\n"+(needsReview?"请检查片尾已经生成的副本；本次不会自动重试。":"尚未粘贴，本次未新增片段，可重新触发。");
        }
        async Task WaitStep(string action){var active=Stopwatch.StartNew();long paused=0;do{long before=active.ElapsedMilliseconds;await Ready();paused+=active.ElapsedMilliseconds-before;if(Data.Bool(await step(action),"ready"))return;await Task.Delay(180,token);}while(active.ElapsedMilliseconds-paused<12000);throw new TimeoutException(PendingMessage(action));}
        static DataObject ClipboardSnapshot(){var source=Clipboard.GetDataObject();if(source==null)return null;var result=new DataObject();foreach(string format in source.GetFormats(false)){object value=source.GetData(format,false);var stream=value as MemoryStream;if(stream!=null)value=new MemoryStream(stream.ToArray());result.SetData(format,false,value);}return result;}
        internal static uint ClipboardOwnership(uint before,uint after,int ownerProcess,int resolveProcess){
            if(after==before)return 0;
            if(ownerProcess!=resolveProcess)throw new InvalidOperationException("复制期间系统剪贴板被其他程序修改，尚未粘贴。");
            return after;
        }
        internal static async Task<Exception> WarmOcr(LocalOcr ocr,CancellationToken token){try{await ocr.Start(token,5);return null;}catch(Exception error){return error;}}
        internal async Task Run(LocalOcr prepared=null,Task<Exception> preparation=null){
            if(!LocalOcr.Available(LocalOcr.FindRuntime()))throw new InvalidOperationException("当前包缺少本地识别运行库，请使用完整包。");
            foreach(string action in ResolveShortcuts.Actions)keys.Need(action);
            if(mode=="full")keys.Need("editSelectAll");
            workspace=ResolveWorkspaceWindows.Read(activate,true);window=workspace.Initial;
            DataObject previous=null;uint owned=0;
            var ocr=prepared??new LocalOcr(LocalOcr.FindRuntime(),folder);
            Exception caught=null;
            try{
                // Load OCR while the read checks and internal copy run. Await
                // readiness before the first paste, so startup failure edits nothing.
                var ocrReady=preparation??WarmOcr(ocr,token);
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
                await WaitStep("freeze_ready");report("已核对冻结帧，正在设置目标时长："+durationTimecode);
                // after_freeze has just verified the baseline. Check again
                // before submitting the duration dialog, after OCR/input.
                await Key("clipChangeClipDuration",true);await SetDuration(ocr);await WaitStep("duration_ready");
                object verify=await Step("verify_freeze");
                if(Data.Bool(verify,"needsMove")){
                    int delta=Data.Number(verify,"delta");
                    string moveAction=delta<0?"editMoveClipsDown":"editMoveClipsUp";
                    keys.Need(moveAction);
                    report("正在将定格片段落位到目标轨 V"+Data.Text(verify,"targetTrack"));
                    await Step("before_move_track");
                    await Select();
                    for(int i=0;i<Math.Abs(delta);i++)await Key(moveAction);
                    await WaitStep("move_track_ready");
                    await Step("after_move_track");
                }
                FreezeCompleted=true;
                WrittenSummary="已生成并核对 V"+Data.Text(verify,"targetTrack")+" 定格画面";
                if(mode=="full"){
                    report("定格已完成，正在准备片尾模板…");
                    object vPrep=await Step("template_prepare_video");
                    bool combined=Data.Bool(vPrep,"combined");
                    await Key("viewActiveWindowSelectionTimeline");await Key("editSelectAll");await Key("editCopy");
                    await Step("template_before_paste_video");
                    report((combined?"正在一并粘贴模板画面和音效（":"正在插入片尾模板视频层（")+Data.Text(vPrep,"pasteTimecode")+"）");
                    await Key("viewActiveWindowSelectionTimeline");
                    await Key("editPaste",checkBeforeSend:combined?"template_check_paste":null);
                    if(combined)WrittenSummary="定格画面已写入，已发送模板画面和音效粘贴";
                    await WaitStep(combined?"template_combined_ready":"template_video_ready");
                    await Step("template_after_paste_video");
                    WrittenSummary=combined?"定格画面、模板视频层及片尾音效已写入":"定格画面与片尾模板视频层已写入";
                    if(templateHasAudio&&!combined){
                        report("正在写入片尾音效到目标音轨…");
                        object aPrep=await Step("template_prepare_audio");
                        if(!Data.Bool(aPrep,"applied")){
                            await Key("viewActiveWindowSelectionTimeline");await Key("editSelectAll");await Key("editCopy");
                            await Step("template_before_paste_audio");
                            report("正在插入片尾音效到 A"+Data.Text(aPrep,"targetTrack")+"（"+Data.Text(aPrep,"pasteTimecode")+"）");
                            await Key("viewActiveWindowSelectionTimeline");await Key("editPaste");
                            await WaitStep("template_audio_ready");
                        }else{
                            report("已写入片尾音效到 A"+Data.Text(aPrep,"targetTrack")+"（"+Data.Text(aPrep,"pasteTimecode")+"），正在核对…");
                        }
                        await Step("template_after_paste_audio");
                        WrittenSummary="定格画面、模板视频层及片尾音效已写入";
                    }
                }
                object result=await Step("finish");if(!Data.Bool(result,"verified"))throw new InvalidOperationException("未收到最终定格核对结果。");
                NeedsReview=false;TemplateCompleted=true;report(Data.Text(result,"message"));
            }catch(Exception error){caught=error;}
            if(caught!=null){
                try{await step("abort_cleanup");}catch(Exception cleanupError){
                    caught=new InvalidOperationException(caught.Message+" 临时状态未确认恢复，请核对轨道锁定状态和临时模板："+cleanupError.Message,caught);
                }
                try{File.AppendAllText(Path.Combine(folder,"freeze-error.log"),DateTime.Now.ToString("O")+" "+caught+Environment.NewLine);}catch{}
                ocr.Dispose();
                try{if(owned!=0&&GetClipboardSequenceNumber()==owned){if(previous==null)Clipboard.Clear();else Clipboard.SetDataObject(previous,true,5,50);}}catch{report("剪贴板恢复未完成；请核对片尾处理结果。");}
                throw new InvalidOperationException(FormatFailure(caught.Message,NeedsReview,FreezeCompleted,TemplateCompleted,WrittenSummary,caught is OperationCanceledException),caught);
            }
            if(prepared==null)ocr.Dispose();
            try{if(owned!=0&&GetClipboardSequenceNumber()==owned){if(previous==null)Clipboard.Clear();else Clipboard.SetDataObject(previous,true,5,50);}}catch{report("剪贴板恢复未完成；请核对片尾处理结果。");}
        }
        static bool DurationTitle(string title){return title.IndexOf("时长",StringComparison.OrdinalIgnoreCase)>=0||title.IndexOf("Duration",StringComparison.OrdinalIgnoreCase)>=0;}
        internal static OcrWord DurationField(OcrFrame frame){
            var fields=frame.Words.Where(w=>w.score>=0.65&&Regex.IsMatch(DurationValue(w.text),@"^\d{2}:\d{2}:\d{2}:\d{2}$")).ToArray();
            var labels=frame.Words.Where(w=>w.score>=0.65&&(OcrFrame.Normal(w.text)=="时长"||OcrFrame.Normal(w.text)=="duration")).ToArray();
            if(labels.Length>1)throw new InvalidOperationException("未唯一识别时长标签，已停止，请手动核对弹窗。");
            // Qt popup captures may include timecodes from the timeline behind it.
            // Use the label's row and right-hand value, never the first timecode.
            if(labels.Length==1){var label=labels[0];fields=fields.Where(w=>w.x>=label.x+label.width&&Math.Abs(w.Center.Y-label.Center.Y)<=Math.Max(label.height,w.height)*0.6).ToArray();}
            if(fields.Length!=1)throw new InvalidOperationException("未唯一识别时长输入框，已停止，请手动取消弹窗。");return fields[0];
        }
        // The focus border/caret may be recognized as a bracket beside the
        // timecode. Strip only those edge marks, never guess missing digits.
        internal static string DurationValue(string text){return OcrFrame.Normal(text).Trim('[',']','|','(',')','（','）');}
        internal static OcrWord DurationApply(OcrFrame frame){
            var buttons=frame.Words.Where(w=>w.score>=0.65&&(OcrFrame.Normal(w.text)=="更改"||OcrFrame.Normal(w.text)=="change")).ToArray();
            if(buttons.Length!=1)throw new InvalidOperationException("未唯一识别时长窗口的更改按钮，尚未提交。");return buttons[0];
        }
        DesktopWindow FindDurationDialog(){
            var matches=NativeDesktop.Windows(workspace.ProcessId).Where(w=>DurationTitle(w.Title)).ToArray();
            if(matches.Length>1)throw new InvalidOperationException("存在多个时长弹窗，已停止。");return matches.FirstOrDefault();
        }
        async Task<DesktopWindow> DurationTarget(){
            DesktopWindow current=null;
            // A hidden/destroyed Qt popup is not a busy input target forever.
            // Follow the current popup, or wait for the original workspace.
            while(await ResolveBusyWait.Ready(()=>{current=FindDurationDialog();return workspace.InputState(current==null?IntPtr.Zero:current.Handle);},CheckCancellation,report,token))await ResumeCheck();
            return FindDurationDialog();
        }
        async Task RequireDurationDialog(DesktopWindow expected){
            var current=await DurationTarget();
            if(current==null||current.Handle!=expected.Handle)throw new DurationDialogLostException();
        }
        async Task<DesktopWindow> AcquireDurationDialog(){
            // Allow a delayed popup to appear before sending another open key.
            for(int i=0;i<8;i++){var current=await DurationTarget();if(current!=null)return current;await Task.Delay(100,token);}return await DurationTarget();
        }
        async Task ReopenDurationDialog(){
            await ResumeCheck();await step("before_duration");
            // Re-select the verified copy at its playhead before reopening. All
            // three keys are safe selection/dialog actions, never paste/freeze.
            foreach(string action in new[]{"viewActiveWindowSelectionTimeline","editSelectItemAtPlayhead","clipChangeClipDuration"}){
                if(await DurationTarget()!=null)return;
                await step("before_duration");
                if(await DurationTarget()!=null)return;
                var foreground=NativeDesktop.GetForegroundWindow();
                window=workspace.Windows.FirstOrDefault(w=>w.Handle==foreground);
                if(window==null){int process=NativeDesktop.ProcessId(foreground);if(process!=0&&process!=workspace.ProcessId)throw new ForegroundChangedException("前台已切换到其他程序，定格操作已停止。",process);throw new DurationDialogLostException();}
                try{Send(window.Handle,ResolveShortcuts.ToKeys(keys.Need(action)));}
                catch(ForegroundChangedException error){if(error.ProcessId!=0&&error.ProcessId!=workspace.ProcessId)throw;throw new DurationDialogLostException();}
                await Task.Delay(160,token);CheckCancellation();
            }
        }
        async Task FillDuration(LocalOcr ocr,DesktopWindow dialog){
            bool submitting=false;
            try{
                await RequireDurationDialog(dialog);int generation=resumeGeneration;
                var frame=await ocr.Observe(dialog.Handle,token,model:5);var field=DurationField(frame);
                await RequireDurationDialog(dialog);if(generation!=resumeGeneration)throw new DurationDialogLostException();
                NativeDesktop.Click(frame,field);NativeDesktop.Key(dialog.Handle,65,17);NativeDesktop.Text(dialog.Handle,durationTimecode);NativeDesktop.Key(dialog.Handle,9);await Task.Delay(160,token);
                await RequireDurationDialog(dialog);if(generation!=resumeGeneration)throw new DurationDialogLostException();
                frame=await ocr.Observe(dialog.Handle,token,model:5);if(DurationValue(DurationField(frame).text)!=durationTimecode)throw new InvalidOperationException("目标时长未回读一致，尚未提交。");
                var apply=DurationApply(frame);await RequireDurationDialog(dialog);await step("before_duration");await RequireDurationDialog(dialog);
                if(generation!=resumeGeneration)throw new DurationDialogLostException();
                // Once a click may have been sent, only final read-side checks
                // may continue. A successful click must never enter the retry.
                submitting=true;NativeDesktop.Click(frame,apply);
            }catch(ForegroundChangedException error){
                // This exception is thrown only before mouse/key input is sent.
                if(error.ProcessId!=0&&error.ProcessId!=workspace.ProcessId)throw;throw new DurationDialogLostException();
            }catch(Exception error){
                if(error is OperationCanceledException||submitting)throw;
                IntPtr foreground=NativeDesktop.GetForegroundWindow();
                if((foreground==IntPtr.Zero||NativeDesktop.ProcessId(foreground)==workspace.ProcessId)&&
                   (FindDurationDialog()==null||workspace.InputState(dialog.Handle)==ResolveInputState.Busy))throw new DurationDialogLostException();
                throw;
            }
        }
        async Task SetDuration(LocalOcr ocr){
            await ResolveDurationRecovery.Run(AcquireDurationDialog,ReopenDurationDialog,dialog=>FillDuration(ocr,dialog),CheckCancellation,report);
            // Tab commits the timecode but may focus a duration preset. Enter
            // would then choose that preset instead of submitting the dialog.
            await Task.Delay(100,token);await Ready();
        }
    }
}
