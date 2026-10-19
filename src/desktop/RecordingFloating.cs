#if RECORDING
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xiaolu.Recording;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        CaptureFloatingWindow captureFloating;CheckBox captureFloatingAuto;SoftButton captureFloatingToggle;
        bool captureFloatingSuppressed,captureSyncSending;string captureSyncPending="",captureSyncProjectId="";DateTime captureSyncRetry;
        void BuildCaptureFloatingControls(TableLayoutPanel layout){
            captureFloatingAuto=new SoftCheckBox{Text="录制时自动显示悬浮窗",Checked=true,AutoSize=true,Margin=new Padding(0,8,16,0)};
            captureFloatingToggle=UI.Button("显示悬浮窗",(s,e)=>ToggleCaptureFloating(),125);
            layout.Controls.Add(UI.Row(captureFloatingAuto,captureFloatingToggle,UI.Label("可拖动；隐藏主窗口后仍可控制录制。",420)),0,8);
            captureFloatingAuto.CheckedChanged+=(s,e)=>{captureFloatingSuppressed=false;SaveCapturePreferences();UpdateCaptureFloating();};
        }
        void UpdateCaptureFloatingTheme(){UpdateCaptureFloating();}
        void EnsureCaptureFloating(){
            if(captureFloating!=null&&!captureFloating.IsDisposed)return;
            captureFloating=new CaptureFloatingWindow(Icon,async()=>await StartCapture(),()=>PauseCapture(),async()=>await StopCapture(),()=>{Restore();Navigate("录屏");},()=>{captureFloatingSuppressed=true;UpdateCaptureFloating();},!testMode);
        }
        void ToggleCaptureFloating(){
            EnsureCaptureFloating();captureFloatingSuppressed=captureFloating.Visible;
            if(captureFloating.Visible)captureFloating.Hide();else captureFloating.ShowFloating();UpdateCaptureFloating();
        }
        void UpdateCaptureFloating(){
            if(captureFloatingAuto==null||IsDisposed)return;
            bool active=capture!=null&&capture.Active;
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
    internal sealed class CaptureFloatingWindow:Form {
        internal readonly SoftButton StartButton,PauseButton,StopButton;readonly Label clock,state;
        readonly Action hidden;readonly bool excludeCapture;Palette palette;Point dragStart,windowStart;bool dragging;
        [DllImport("user32.dll")]static extern bool SetWindowDisplayAffinity(IntPtr window,uint affinity);
        protected override bool ShowWithoutActivation{get{return true;}}
        protected override CreateParams CreateParams{get{var value=base.CreateParams;value.ExStyle|=0x80;return value;}}
        internal CaptureFloatingWindow(Icon icon,Func<Task> start,Action pause,Func<Task> stop,Action restore,Action hide,bool exclude=true){
            Text="小鹿录屏悬浮窗";Icon=icon;hidden=hide;excludeCapture=exclude;FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;StartPosition=FormStartPosition.Manual;Font=new Font("Microsoft YaHei UI",10);AutoScaleMode=AutoScaleMode.Dpi;ClientSize=new Size(344,108);DoubleBuffered=true;
            var top=new Panel{Bounds=new Rectangle(10,8,324,36)};Controls.Add(top);
            state=new Label{Text="就绪",Bounds=new Rectangle(0,5,76,28),TextAlign=ContentAlignment.MiddleLeft};clock=new Label{Text="00:00:00",Bounds=new Rectangle(76,2,134,32),Font=new Font(Font.FontFamily,17,FontStyle.Bold),TextAlign=ContentAlignment.MiddleCenter};top.Controls.Add(state);top.Controls.Add(clock);
            var main=UI.Button("主窗",(s,e)=>restore(),56);main.Bounds=new Rectangle(214,1,56,32);top.Controls.Add(main);
            var close=UI.Button("×",(s,e)=>HideFloating(),40);close.Bounds=new Rectangle(278,1,40,32);top.Controls.Add(close);
            StartButton=UI.Button("开始",async(s,e)=>await start(),98,true);PauseButton=UI.Button("暂停",(s,e)=>pause(),98);StopButton=UI.Button("结束",async(s,e)=>await stop(),108);
            StartButton.Bounds=new Rectangle(12,56,98,38);PauseButton.Bounds=new Rectangle(118,56,98,38);StopButton.Bounds=new Rectangle(224,56,108,38);Controls.Add(StartButton);Controls.Add(PauseButton);Controls.Add(StopButton);
            foreach(Control surface in new Control[]{top,state,clock}){
                surface.MouseDown+=(s,e)=>{if(e.Button!=MouseButtons.Left)return;dragging=true;dragStart=Cursor.Position;windowStart=Location;surface.Capture=true;};
                surface.MouseMove+=(s,e)=>{if(dragging){var point=Cursor.Position;Location=new Point(windowStart.X+point.X-dragStart.X,windowStart.Y+point.Y-dragStart.Y);}};
                surface.MouseUp+=(s,e)=>{dragging=false;surface.Capture=false;KeepOnScreen();};
            }
            Location=new Point(Screen.PrimaryScreen.WorkingArea.Right-Width-24,Screen.PrimaryScreen.WorkingArea.Top+24);
        }
        void HideFloating(){Hide();if(hidden!=null)hidden();}
        internal void ShowFloating(){KeepOnScreen();Show();}
        void KeepOnScreen(){var area=Screen.FromPoint(new Point(Left+Width/2,Top+Height/2)).WorkingArea;Location=new Point(Math.Max(area.Left,Math.Min(Left,area.Right-Width)),Math.Max(area.Top,Math.Min(Top,area.Bottom-Height)));}
        internal void Style(Palette value){if(palette==value)return;palette=value;value.Apply(this);Invalidate();}
        internal void UpdateState(CaptureState value,TimeSpan elapsed,bool start,bool pause,bool stop,bool preparing){clock.Text=elapsed.ToString(@"hh\:mm\:ss");state.Text=preparing||value==CaptureState.Starting?"准备中":value==CaptureState.Recording?"● 录制中":value==CaptureState.Paused?"已暂停":value==CaptureState.Stopping?"保存中":value==CaptureState.Failed?"录制失败":"就绪";StartButton.Enabled=start;PauseButton.Enabled=pause;StopButton.Enabled=stop;PauseButton.Text=value==CaptureState.Paused?"继续":"暂停";}
        protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);if(excludeCapture)SetWindowDisplayAffinity(Handle,0x11);}
        protected override void OnResize(EventArgs e){base.OnResize(e);if(Width<32||Height<32)return;using(var shape=RoundedTrayMenu.Shape(ClientRectangle,16)){var old=Region;Region=new Region(shape);if(old!=null)old.Dispose();}}
        protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;using(var shape=RoundedTrayMenu.Shape(new Rectangle(0,0,Width-1,Height-1),16))using(var pen=new Pen((palette??Palette.Find("浅樱粉")).Line))e.Graphics.DrawPath(pen,shape);}
        protected override void OnFormClosing(FormClosingEventArgs e){if(e.CloseReason==CloseReason.UserClosing){e.Cancel=true;HideFloating();}base.OnFormClosing(e);}
    }
}
#endif
