#if RECORDING
using System;
using System.Drawing;
using System.Windows.Forms;
using Xiaolu.Recording;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        CaptureFloatingWindow captureFloating;CheckBox captureFloatingAuto,captureHideMain;SoftButton captureFloatingToggle;
        bool captureFloatingWasActive,captureMainAutoHidden;
        bool captureFloatingCompact=true;int captureFloatingSize=100;
        bool captureFloatingSuppressed,captureSyncSending;string captureSyncPending="",captureSyncProjectId="";DateTime captureSyncRetry;
        void BuildCaptureFloatingControls(TableLayoutPanel layout){
            captureFloatingAuto=new SoftCheckBox{Text="录制时自动显示悬浮窗",Checked=true,AutoSize=true,Margin=new Padding(0,10,16,0)};
            captureHideMain=new SoftCheckBox{Text="开始录制时隐藏主窗口",AutoSize=true,Margin=new Padding(0,10,16,0)};
            captureInputs.Add(captureHideMain);captureHideMain.CheckedChanged+=(s,e)=>SaveCapturePreferences();
            captureFloatingToggle=UI.Button("显示悬浮窗",(s,e)=>ToggleCaptureFloating(),125);
            layout.Controls.Add(UI.WrapRow(46,captureFloatingAuto,captureHideMain,captureFloatingToggle),0,9);
            captureFloatingAuto.CheckedChanged+=(s,e)=>{captureFloatingSuppressed=false;SaveCapturePreferences();UpdateCaptureFloating();};
        }
        void UpdateCaptureFloatingTheme(){UpdateCaptureFloating();}
        void EnsureCaptureFloating(){
            if(captureFloating!=null&&!captureFloating.IsDisposed)return;
            captureFloating=new CaptureFloatingWindow(Icon,async()=>await StartCapture(),()=>PauseCapture(),async()=>await StopCapture(),()=>{Restore();Navigate("录屏");},()=>{captureFloatingSuppressed=true;UpdateCaptureFloating();},!testMode,(compact,size)=>{captureFloatingCompact=compact;captureFloatingSize=size;SaveCapturePreferences();},()=>OpenLogs(),async()=>await ExitAsync());
            captureFloating.RestorePreferences(captureFloatingCompact,captureFloatingSize);
        }
        void ToggleCaptureFloating(){
            EnsureCaptureFloating();MaintainCaptureBackend();captureFloatingSuppressed=captureFloating.Visible;
            if(captureFloating.Visible)captureFloating.Hide();else captureFloating.ShowFloating();UpdateCaptureFloating();
        }
        void UpdateCaptureFloating(){
            if(captureFloatingAuto==null||IsDisposed)return;
            bool active=capture!=null&&capture.Active;
            bool finished=captureFloatingWasActive&&!active;captureFloatingWasActive=active;
            if(finished&&captureFloatingAuto.Checked&&captureFloating!=null&&!captureFloating.IsDisposed)captureFloating.Hide();
            if(active&&captureFloatingAuto.Checked&&!captureFloatingSuppressed){EnsureCaptureFloating();if(!captureFloating.Visible)captureFloating.ShowFloating();}
            if(captureFloating!=null&&!captureFloating.IsDisposed){
                captureFloating.Style(CurrentPalette);captureFloating.UpdateState(capture==null?CaptureState.Idle:capture.State,capture==null?TimeSpan.Zero:capture.Elapsed,captureStart.Enabled,capturePause.Enabled,captureStop.Enabled,capturePreparing);
            }
            captureFloatingToggle.Text=captureFloating!=null&&captureFloating.Visible?"隐藏悬浮窗":"显示悬浮窗";
        }
        void CaptureSaved(string path){
            if(testMode||syncState!="running"||CurrentId==""||!CaptureFileUnderSources(path,syncSources))return;
            captureSyncPending=path;captureSyncProjectId=CurrentId;captureSyncRetry=DateTime.MinValue;FlushCaptureSync();
        }
        internal static bool CaptureFileUnderSources(string path,System.Collections.Generic.IEnumerable<string> sources){
            string file=System.IO.Path.GetFullPath(path);
            foreach(string source in sources){string root=System.IO.Path.GetFullPath(source).TrimEnd('\\')+"\\";if(file.StartsWith(root,StringComparison.OrdinalIgnoreCase))return true;}return false;
        }
        async void FlushCaptureSync(){
            if(testMode||captureSyncPending==""||captureSyncSending||busy||polling||exiting||DateTime.UtcNow<captureSyncRetry)return;
            if(CurrentId!=captureSyncProjectId)return;
            if(syncState!="running"||!CaptureFileUnderSources(captureSyncPending,syncSources)){captureSyncPending="";return;}
            string path=captureSyncPending,id=CurrentId;if(id=="")return;captureSyncSending=true;
            try{var result=await Backend.Call("sync_saved",id,Data.Map("path",path));if(CurrentId==id&&Data.Get(result,"sync")!=null)UpdateSync(Data.Get(result,"sync"));if(captureSyncPending==path)captureSyncPending="";}
            catch(Exception error){captureSyncRetry=DateTime.UtcNow.AddSeconds(3);SetStatus("录像已保存，自动同步检查稍后重试："+error.Message);}
            finally{captureSyncSending=false;}
        }
    }
}
#endif
