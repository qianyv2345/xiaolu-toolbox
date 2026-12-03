using System;
using System.Threading.Tasks;
#if RECORDING
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Xiaolu.Recording;
#endif

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
#if RECORDING
        internal static readonly bool RecordingBuild=true;
        RecordingSession capture;
        ComboBox captureMode,captureTarget,captureFps;
        TextBox captureFolder;
        CheckBox captureCursor,capturePreviewToggle;ComboBox captureSystem,captureMic,captureResolution,captureBitrate;
        object[] captureOutputs=new object[0],captureMics=new object[0];PictureBox capturePreview;Label capturePreviewHint;bool captureFilling;int capturePreviewFrames;
        SoftButton captureStart,capturePause,captureStop,captureRefresh,captureRegion,captureWake;
        Label captureStatus,captureTime,captureResult,captureKeys;
        Rectangle captureCrop;
        readonly List<Control> captureInputs=new List<Control>();
        System.Windows.Forms.Timer captureTimer,capturePreviewTimer;
        bool capturePreparing,hotkeyStart,hotkeyPause;
        bool captureWorkbench;string captureNotice="";ToolStripItem captureTrayStop;
        [DllImport("user32.dll")]static extern bool RegisterHotKey(IntPtr hwnd,int id,uint mods,uint key);
        [DllImport("user32.dll")]static extern bool UnregisterHotKey(IntPtr hwnd,int id);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetWindowText(IntPtr hwnd,System.Text.StringBuilder text,int count);
        DateTime captureTargetsUpdated=DateTime.MinValue;int captureTargetMode=-1;CaptureTarget captureRememberedTarget;
        const int RecordHotkey=0x5841,PauseHotkey=0x5842;
        void BuildRecording(){
            var page=Page("录屏");page.AutoScroll=true;
            var layout=UI.Stack(page,42,42,42,42,42,42,42,48,42,48,0);layout.Dock=DockStyle.Top;
            layout.Height=Math.Max(650,page.ClientSize.Height);page.SizeChanged+=(s,e)=>layout.Height=Math.Max(650,page.ClientSize.Height);
            layout.Controls.Add(new Label{Text="录屏",Dock=DockStyle.Fill,Font=new Font(Font.FontFamily,18,FontStyle.Bold)},0,0);
            captureFolder=UI.Text(300);captureFolder.Text=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),"小鹿录屏");
            var browse=UI.Button("选择文件夹",async(s,e)=>{try{string path=await PathPicker.ChooseFolderAsync(this,"选择录屏保存目录",captureFolder.Text);if(path!=null)captureFolder.Text=path;}catch(Exception error){SetStatus(error.Message);}},130);browse.Icon=Icons.Folder;
            var openDir=UI.Button("打开目录",(s,e)=>OpenFolder(captureFolder.Text),110);openDir.Icon=Icons.Folder;openDir.Ghost=true;
            layout.Controls.Add(UI.FlexRow(new Control[]{UI.Label("保存位置",90),captureFolder,browse,openDir},0,100,0,0),0,1);
            captureMode=UI.Combo(150,"整个显示器","指定窗口","屏幕区域");captureTarget=UI.Combo(260);captureRefresh=UI.Button("刷新列表",(s,e)=>RefreshCaptureTargets(),120);captureRefresh.Icon=Icons.Refresh;captureRefresh.Ghost=true;
            layout.Controls.Add(UI.FlexRow(new Control[]{UI.Label("采集方式",90),captureMode,captureTarget,captureRefresh},0,0,100,0),0,2);
            captureResolution=UI.Combo(180,"原始尺寸","720p（等比）","1080p（等比）","1440p（等比）","2160p / 4K（等比）","4320p / 8K（等比）");
            captureBitrate=UI.Combo(120,"4 Mbps","8 Mbps","12 Mbps","20 Mbps","30 Mbps","50 Mbps","80 Mbps","100 Mbps","150 Mbps","200 Mbps");captureBitrate.SelectedIndex=1;
            captureFps=UI.Combo(100,"24 FPS","25 FPS","30 FPS","50 FPS","60 FPS","120 FPS");SelectCaptureFps(30);
            layout.Controls.Add(UI.WrapRow(44,UI.Label("输出分辨率",90),captureResolution,UI.Label("视频码率",80),captureBitrate,UI.Label("帧率",50),captureFps),0,3);
            captureRegion=UI.Button("框选区域",(s,e)=>ChooseCaptureRegion(),120);captureRegion.Icon=Icons.Screen;
            captureCursor=new SoftCheckBox{Text="录制鼠标",Checked=true,AutoSize=true,Margin=new Padding(12,8,12,0)};
            captureKeys=new Label{Text="Ctrl+Shift+F9 开始/停止　Ctrl+Shift+F10 暂停/继续",AutoSize=true,Margin=new Padding(12,8,0,0)};
            layout.Controls.Add(UI.WrapRow(44,captureRegion,captureCursor,captureKeys),0,4);
            captureSystem=UI.Combo(240,"不录制","默认播放设备");captureMic=UI.Combo(240,"不录制","默认麦克风");captureSystem.SelectedIndex=1;
            var refreshAudio=UI.Button("刷新声音",async(s,e)=>await RefreshCaptureAudio(),110);refreshAudio.Icon=Icons.Refresh;refreshAudio.Ghost=true;
            layout.Controls.Add(UI.FlexRow(new Control[]{UI.Label("系统声音",90),captureSystem,UI.Label("麦克风",60),captureMic,refreshAudio},0,50,0,50,0),0,5);
            BuildCaptureApplicationAudio(layout);
            captureStart=UI.Button("开始录制",async(s,e)=>await StartCapture(),112,true);captureStart.Icon=Icons.Record;
            capturePause=UI.Button("暂停",(s,e)=>PauseCapture(),86);capturePause.Icon=Icons.Pause;
            captureStop=UI.Button("停止并保存",async(s,e)=>await StopCapture(),126);captureStop.Icon=Icons.Stop;captureStop.Danger=true;
            captureWake=UI.Button("唤醒 OBS",(s,e)=>MaintainCaptureBackend(true),90);captureInputs.Add(captureWake);
            var encoding=UI.Button("编码设置",(s,e)=>ConfigureCaptureEncoding(),88);captureInputs.Add(encoding);
            var openFile=UI.Button("查看录制文件",(s,e)=>OpenCaptureFile(),140);openFile.Icon=Icons.Video;
            var hotkeys=UI.Button("快捷键设置",(s,e)=>ConfigureCaptureKeys(),126);hotkeys.Icon=Icons.Settings;
            layout.Controls.Add(UI.WrapRow(46,captureStart,capturePause,captureStop,openFile,hotkeys,encoding,captureWake),0,7);
            captureStatus=UI.Label("就绪",680);captureStatus.AutoEllipsis=true;captureTime=UI.Label("00:00:00",140);captureTime.Font=new Font(Font.FontFamily,18,FontStyle.Bold);
            layout.Controls.Add(UI.FlexRow(new Control[]{captureTime,captureStatus},0,100),0,8);
            var previewCard=new RoundCardPanel{Dock=DockStyle.Fill,Margin=new Padding(0,6,0,0),Padding=new Padding(14,10,14,10),HoverEffect=false,Radius=14};
            var previewHost=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Margin=Padding.Empty};
            previewHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));previewHost.RowStyles.Add(new RowStyle(SizeType.Absolute,36));previewHost.RowStyles.Add(new RowStyle(SizeType.Percent,100));previewHost.RowStyles.Add(new RowStyle(SizeType.Absolute,40));
            capturePreviewHint=new Label{Text="预览 · 拖动可框选录屏区域",Width=520,Height=26,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true,Margin=new Padding(0,1,0,0)};
            capturePreview=new PictureBox{Dock=DockStyle.Fill,SizeMode=PictureBoxSizeMode.Zoom,Margin=Padding.Empty};
            captureResult=new Label{Text="",Dock=DockStyle.Fill,AutoEllipsis=true,Padding=new Padding(0,6,0,0)};
            capturePreviewToggle=new SoftCheckBox{Text="显示预览",Checked=true,AutoSize=true,Margin=new Padding(0,2,12,0)};
            previewHost.Controls.Add(UI.Row(capturePreviewToggle,capturePreviewHint),0,0);previewHost.Controls.Add(capturePreview,0,1);previewHost.Controls.Add(captureResult,0,2);previewCard.Controls.Add(previewHost);layout.Controls.Add(previewCard,0,10);BuildCaptureFloatingControls(layout);
            captureInputs.AddRange(new Control[]{captureMode,captureTarget,captureFps,captureCursor,captureSystem,captureMic,captureResolution,captureBitrate,captureFolder,browse,captureRefresh,captureRegion,refreshAudio});
            captureMode.SelectedIndexChanged+=(s,e)=>{if(captureFilling)return;captureCrop=Rectangle.Empty;RefreshCaptureTargets();};
            captureTarget.SelectedIndexChanged+=(s,e)=>{if(captureFilling)return;captureCrop=Rectangle.Empty;captureNotice="";captureRememberedTarget=captureTarget.SelectedItem as CaptureTarget;InvalidateCapturePreview();UpdateCaptureUi();};
            captureResolution.SelectedIndexChanged+=(s,e)=>{InvalidateCapturePreview();UpdateCaptureUi();};
            captureTimer=new System.Windows.Forms.Timer{Interval=250};captureTimer.Tick+=(s,e)=>{AutoRefreshCaptureTargets();UpdateCaptureUi();FlushCaptureSync();MaintainCaptureBackend();};captureTimer.Start();
            capturePreviewTimer=new System.Windows.Forms.Timer{Interval=100};capturePreviewTimer.Tick+=(s,e)=>RefreshCapturePreview();
            captureTarget.DropDown+=(s,e)=>RefreshCaptureTargets();
            InitializeCapturePreview();LoadCapturePreferences();
            capturePreview.Visible=capturePreviewToggle.Checked;if(!capturePreviewToggle.Checked)capturePreviewHint.Text="预览已关闭，录制不受影响。";capturePreviewToggle.CheckedChanged+=(s,e)=>{InvalidateCapturePreview();capturePreview.Visible=capturePreviewToggle.Checked;if(capture!=null)capture.SetPreviewEnabled(capturePreviewToggle.Checked&&Visible&&pages["录屏"].Visible);if(!capturePreviewToggle.Checked)capturePreviewHint.Text="预览已关闭，录制不受影响。";SyncCaptureTimers();SaveCapturePreferences();};RefreshCaptureTargets();UpdateCaptureUi();
            captureSystem.SelectedIndexChanged+=(s,e)=>{if(!captureFilling)SaveCapturePreferences();};
            captureMic.SelectedIndexChanged+=(s,e)=>{if(!captureFilling)SaveCapturePreferences();};
            VisibleChanged+=(s,e)=>SyncCaptureTimers();Resize+=(s,e)=>SyncCaptureTimers();
            Shown+=async(s,e)=>{SyncCaptureTimers();MaintainCaptureBackend();await RefreshCaptureAudio();};
            HandleCreated+=(s,e)=>RegisterCaptureKeys();HandleDestroyed+=(s,e)=>UnregisterCaptureKeys();
        }
        void SyncCaptureTimers(){
            if(capturePreviewTimer==null||IsDisposed||capturePreviewDisposed)return;
            bool onRecordingPage=pages.ContainsKey("录屏")&&pages["录屏"].Visible&&Visible&&WindowState!=FormWindowState.Minimized;
            bool active=capture!=null&&capture.Active;
            bool wantPreview=onRecordingPage&&capturePreviewToggle!=null&&capturePreviewToggle.Checked&&!active;
            if(capturePreviewTimer.Enabled!=wantPreview)capturePreviewTimer.Enabled=wantPreview;
            if(captureTimer!=null){
                int wantInterval=(onRecordingPage||active)?250:1000;
                if(captureTimer.Interval!=wantInterval)captureTimer.Interval=wantInterval;
            }
        }
        void EnsureCapture(){if(capture==null){capture=new RecordingSession();capture.Changed+=UpdateCaptureUi;capture.Saved+=CaptureSaved;capture.PreviewFrame+=bytes=>{if(capturePreviewToggle.Checked&&pages["录屏"].Visible&&Visible&&WindowState!=FormWindowState.Minimized){ShowCapturePreview(bytes);capturePreviewFrames++;}};}}
        void AutoRefreshCaptureTargets(){
            if(!Visible||WindowState==FormWindowState.Minimized||!pages["录屏"].Visible||captureTarget.DroppedDown||capturePreparing||(capture!=null&&capture.Active)||(DateTime.UtcNow-captureTargetsUpdated).TotalSeconds<2)return;
            RefreshCaptureTargets();
        }
        void RefreshCaptureTargets(){
            if(capturePreparing||(capture!=null&&capture.Active))return;
            captureTargetsUpdated=DateTime.UtcNow;
            try{
                bool changedMode=captureTargetMode!=captureMode.SelectedIndex;
                var previous=changedMode?null:(captureTarget.SelectedItem as CaptureTarget)??captureRememberedTarget;
                var targets=captureMode.SelectedIndex==1?CaptureWindowCatalog.List():Screen.AllScreens.Select(screen=>new CaptureTarget{Title=screen.DeviceName+"  "+screen.Bounds.Width+"×"+screen.Bounds.Height+(screen.Primary?"（主屏）":""),Display=screen.DeviceName}).ToList();
                if(!changedMode&&targets.Count==captureTarget.Items.Count&&targets.Where((item,index)=>{var old=(CaptureTarget)captureTarget.Items[index];return old.Window!=item.Window||old.ProcessId!=item.ProcessId||old.Display!=item.Display||old.Title!=item.Title;}).Any()==false)return;
                int selected=previous==null?(targets.Count>0?0:-1):targets.FindIndex(item=>item.Window==previous.Window&&item.ProcessId==previous.ProcessId&&item.Display==previous.Display);
                captureFilling=true;captureTarget.BeginUpdate();
                try{captureTarget.Items.Clear();captureTarget.Items.AddRange(targets.Cast<object>().ToArray());captureTarget.SelectedIndex=selected;}
                finally{captureTarget.EndUpdate();captureFilling=false;}
                captureTargetMode=captureMode.SelectedIndex;
                if(changedMode)captureRememberedTarget=null;
                if(selected>=0){captureRememberedTarget=targets[selected];if(captureNotice.StartsWith("原录制窗口",StringComparison.Ordinal))captureNotice="";}
                else if(previous!=null){captureRememberedTarget=previous;captureNotice="原录制窗口已关闭或最小化，请恢复窗口或重新选择。";}
                if(changedMode||selected<0||previous==null)InvalidateCapturePreview();
                captureStatus.Text=targets.Count==0?"没有可录制的目标，请打开或恢复窗口。":"就绪";
            }catch(Exception error){captureStatus.Text="无法刷新录制目标："+error.Message;}
            UpdateCaptureUi();
        }
        void ChooseCaptureRegion(){
            var target=captureTarget.SelectedItem as CaptureTarget;if(target==null)return;
            var screen=Screen.AllScreens.FirstOrDefault(s=>s.DeviceName==target.Display);if(screen==null){RefreshCaptureTargets();return;}
            using(var picker=new CaptureRegionPicker(screen.Bounds,CurrentPalette.Accent)){
                if(picker.ShowDialog(this)==DialogResult.OK){captureCrop=picker.Selection;InvalidateCapturePreview();captureNotice="区域 "+captureCrop.Width+"×"+captureCrop.Height+"（"+captureCrop.X+", "+captureCrop.Y+"）";}
            }
            UpdateCaptureUi();
        }
        async Task StartCapture(){
            if(upgradeExitRequested||exiting||capturePreparing||(capture!=null&&capture.Active))return;
            captureFloatingSuppressed=false;capturePreparing=true;UpdateCaptureUi();
            captureNotice="";
            try{
                
                var target=captureTarget.SelectedItem as CaptureTarget;if(target==null)throw new InvalidOperationException("请选择录制目标。");
                if(captureMode.SelectedIndex==2&&captureCrop.IsEmpty)throw new InvalidOperationException("请先点击“框选区域”。");
                if(target.Window!=IntPtr.Zero){var current=CaptureWindowCatalog.Read(target.Window);if(current==null||current.ProcessId!=target.ProcessId)throw new InvalidOperationException("目标窗口已关闭、隐藏或最小化，请恢复窗口后重新选择。");}
                string title=target.Title;if(target.Window!=IntPtr.Zero){var currentTitle=new System.Text.StringBuilder(1024);if(GetWindowText(target.Window,currentTitle,currentTitle.Capacity)>0)title=currentTitle.ToString();}
                var selected=new CaptureTarget{Title=title,Display=target.Display,Window=target.Window,ProcessId=target.ProcessId,Crop=captureMode.SelectedIndex==2?captureCrop:Rectangle.Empty};
                if(captureAudioMode.SelectedIndex==1&&captureAudioApp.SelectedIndex<0)throw new InvalidOperationException("请选择声音应用；应用未运行时请先打开，再刷新声音。");
                string folder=Path.GetFullPath(captureFolder.Text.Trim());
                EnsureCapture();SaveCapturePreferences();
                captureStatus.Text="准备录制…";await Task.Yield();
                if(captureHideMain.Checked&&Visible){captureMainAutoHidden=WindowState!=FormWindowState.Minimized;Hide();}
                capture.Start(new CaptureRequest{Target=selected,Folder=folder,Fps=SelectedCaptureFps(),SystemAudio=captureAudioMode.SelectedIndex==0&&captureSystem.SelectedIndex>0,ApplicationAudio=captureAudioMode.SelectedIndex==1,AudioApplication=captureAudioApplication,Microphone=captureMic.SelectedIndex>0,Cursor=captureCursor.Checked,Resolution=captureResolution.SelectedIndex,Bitrate=SelectedCaptureBitrate(),OutputDevice=CaptureDeviceId(captureSystem,captureOutputs),InputDevice=CaptureDeviceId(captureMic,captureMics),Preview=capturePreviewToggle.Checked,Encoding=captureEncoding.Copy()});
            }catch(Exception error){captureNotice="未开始："+error.Message;}
            finally{capturePreparing=false;UpdateCaptureUi();}
        }
        void PauseCapture(){try{if(capture!=null)capture.PauseResume();}catch(Exception error){captureStatus.Text=error.Message;}}
        async Task<bool> StopCapture(){
            if(capture==null)return true;
            var stop=capture.Stop();if(await Task.WhenAny(stop,Task.Delay(30000))!=stop){captureStatus.Text="仍在保存，请稍候；文件完成前不会退出工具箱。";return false;}
            return await stop;
        }
        void UpdateCaptureUi(){
            if(captureStart==null||IsDisposed)return;
            bool active=capture!=null&&capture.Active;
            if(!active&&!capturePreparing&&captureMainAutoHidden){captureMainAutoHidden=false;if(!exiting&&!Visible)Restore();}
            if(active){capture.SetPreviewWidth(CapturePreviewWidth(capture.OutputWidth,capture.OutputHeight));capture.SetPreviewEnabled(capturePreviewToggle.Checked&&Visible&&WindowState!=FormWindowState.Minimized&&pages["录屏"].Visible);}
            // Apply each control's final state once. Enabling everything first and
            // disabling mode-specific inputs again makes native controls flicker
            // on every 250 ms tick, even while the page is idle.
            foreach(var control in captureInputs){
                bool enabled=!active&&!capturePreparing;
                if(control==captureBitrate)enabled&=captureEncoding.RateControl=="CBR";
                else if(control==captureRegion)enabled&=captureMode.SelectedIndex==2&&captureTarget.SelectedIndex>=0;
                else if(control==captureSystem)enabled&=captureAudioMode.SelectedIndex==0;
                else if(control==captureAudioApp)enabled&=captureAudioMode.SelectedIndex==1;
                else if(control==captureWake)enabled&=!captureWakeBusy;
                if(control.Enabled!=enabled)control.Enabled=enabled;
            }
            captureStart.Enabled=!active&&!capturePreparing&&captureTarget.SelectedIndex>=0;
            capturePause.Enabled=active&&(capture.State==CaptureState.Recording||capture.State==CaptureState.Paused);
            captureStop.Enabled=active&&capture.State!=CaptureState.Stopping;
            capturePause.Text=capture!=null&&capture.State==CaptureState.Paused?"继续":"暂停";
            if(captureTrayStop!=null){captureTrayStop.Visible=active;captureTrayStop.Enabled=active&&capture.State!=CaptureState.Stopping;}
            string nextCaptureTray=active?"小鹿的妙妙工具箱 · "+(capture.State==CaptureState.Paused?"录屏已暂停":capture.State==CaptureState.Stopping?"录屏保存中":"正在录屏")+" "+capture.Elapsed.ToString(@"hh\:mm\:ss"):null;
            if(nextCaptureTray!=null&&tray!=null&&tray.Text!=nextCaptureTray)tray.Text=nextCaptureTray;
            SyncCaptureTimers();
            UpdateCaptureFloating();
            if(capture==null){if(captureNotice!="")captureStatus.Text=captureNotice;return;}
            captureTime.Text=capture.Elapsed.ToString(@"hh\:mm\:ss");
            if(active)captureStatus.Text=capture.State==CaptureState.Starting?"正在启动录制…":capture.State==CaptureState.Paused?"已暂停":capture.State==CaptureState.Stopping?"正在保存 MP4…":"正在录制";
            else if(capture.State==CaptureState.Failed)captureStatus.Text="录制失败："+capture.Error;
            else if(capture.FilePath!="")captureStatus.Text="已保存";
            else captureStatus.Text=capture.BackendStatus;
            if(active&&capture.PerformanceWarning!="")captureStatus.Text=capture.PerformanceWarning;
            if(active&&capture.OutputWidth>0)captureStatus.Text+="　"+capture.OutputWidth+"×"+capture.OutputHeight+"　"+CaptureQualityText()+"　"+capture.EncoderLabel;
            if(!active&&captureNotice!="")captureStatus.Text=captureNotice;
            if(capture.FilePath!="")captureResult.Text=(active?"当前文件：":capture.Error==""?"已保存：":"未完成文件（请勿当作成片）：")+capture.FilePath+(capture.State==CaptureState.Failed&&capture.DiagnosticPath!=""?"\n排查日志："+capture.DiagnosticPath:"");
        }
        void RegisterCaptureKeys(){
            if(!testMode||captureWorkbench){
                if(captureStartKey!=Keys.None)hotkeyStart=RegisterHotKey(Handle,RecordHotkey,CaptureKeyModifiers(captureStartKey),(uint)(captureStartKey&Keys.KeyCode));
                if(capturePauseKey!=Keys.None)hotkeyPause=RegisterHotKey(Handle,PauseHotkey,CaptureKeyModifiers(capturePauseKey),(uint)(capturePauseKey&Keys.KeyCode));
            }
            UpdateCaptureKeyText();
        }
        void UnregisterCaptureKeys(){if(hotkeyStart)UnregisterHotKey(Handle,RecordHotkey);if(hotkeyPause)UnregisterHotKey(Handle,PauseHotkey);hotkeyStart=hotkeyPause=false;}
        protected override void WndProc(ref Message m){if(m.Msg==0x0312){if(captureEditingHotkeys)return;if(m.WParam.ToInt32()==RecordHotkey){ToggleCapture();return;}if(m.WParam.ToInt32()==PauseHotkey){PauseCapture();return;}}base.WndProc(ref m);}
        async void ToggleCapture(){if(capturePreparing)return;if(capture!=null&&capture.Active)await StopCapture();else await StartCapture();}
        void ConfigureRecordingTray(){captureTrayStop=new ToolStripMenuItem("停止录屏并保存",null,async(s,e)=>await StopCapture()){Visible=false};trayMenu.Items.Insert(2,captureTrayStop);}
        internal void ShowRecordingWorkbench(){captureWorkbench=true;tray.Visible=true;Text="小鹿的妙妙工具箱 · OBS 录屏独立试用（不连接达芬奇）";Restore();Navigate("录屏");RegisterCaptureKeys();}
        bool captureLoadingPreferences;
        string CapturePreferencesPath {get{return Path.Combine(Settings.Folder,"录屏设置.json");}}
        void LoadCapturePreferences(){try{captureLoadingPreferences=true;if(!File.Exists(CapturePreferencesPath))return;var data=Data.Parse(File.ReadAllText(CapturePreferencesPath));string folder=Data.Text(data,"folder");if(!String.IsNullOrWhiteSpace(folder))captureFolder.Text=folder;SelectCaptureFps(Data.Number(data,"fps",30));captureEncoding=CaptureEncodingOptions.Load(data);captureAudioMode.SelectedIndex=Data.Bool(data,"applicationAudio")?1:0;captureAudioApplication=Data.Text(data,"audioApplication");FillCaptureApplications();captureCursor.Checked=!Data.Bool(data,"hideCursor");capturePreviewToggle.Checked=!Data.Bool(data,"hidePreview");captureFloatingAuto.Checked=!Data.Bool(data,"disableAutoFloating");captureHideMain.Checked=Data.Bool(data,"hideMainOnStart");captureFloatingCompact=!Data.Bool(data,"expandedFloating");captureFloatingSize=Math.Max(75,Math.Min(150,Data.Number(data,"floatingSize",100)));if(captureFloating!=null)captureFloating.RestorePreferences(captureFloatingCompact,captureFloatingSize);if(Data.Get(data,"startHotkey")!=null)captureStartKey=(Keys)Data.Number(data,"startHotkey");if(Data.Get(data,"pauseHotkey")!=null)capturePauseKey=(Keys)Data.Number(data,"pauseHotkey");if(!ValidCaptureKey(captureStartKey))captureStartKey=Keys.Control|Keys.Shift|Keys.F9;if(!ValidCaptureKey(capturePauseKey))capturePauseKey=Keys.Control|Keys.Shift|Keys.F10;captureResolution.SelectedIndex=Math.Max(0,Math.Min(captureResolution.Items.Count-1,Data.Number(data,"resolution")));int rate=Data.Number(data,"bitrate",8000000);for(int i=0;i<captureBitrate.Items.Count;i++)if(Convert.ToString(captureBitrate.Items[i])==(rate/1000000)+" Mbps")captureBitrate.SelectedIndex=i;}catch{}finally{captureLoadingPreferences=false;}}
        void SaveCapturePreferences(){if(captureLoadingPreferences)return;Directory.CreateDirectory(Settings.Folder);var data=Data.Obj(Data.Map("folder",captureFolder.Text.Trim(),"fps",SelectedCaptureFps(),"hideCursor",!captureCursor.Checked,"hidePreview",!capturePreviewToggle.Checked,"disableAutoFloating",!captureFloatingAuto.Checked,"hideMainOnStart",captureHideMain.Checked,"expandedFloating",!captureFloatingCompact,"floatingSize",captureFloatingSize,"startHotkey",(int)captureStartKey,"pauseHotkey",(int)capturePauseKey,"resolution",captureResolution.SelectedIndex,"bitrate",SelectedCaptureBitrate(),"outputDevice",CaptureDeviceId(captureSystem,captureOutputs),"inputDevice",CaptureDeviceId(captureMic,captureMics),"applicationAudio",captureAudioMode.SelectedIndex==1,"audioApplication",captureAudioApplication,"systemEnabled",captureSystem.SelectedIndex>0,"micEnabled",captureMic.SelectedIndex>0));captureEncoding.Save(data);SettingsFile.Write(CapturePreferencesPath,Data.Serialize(data));}
        async Task<bool> StopRecordingBeforeExit(){if(capturePreparing)return false;captureShutdownRequested=true;bool saved=await StopCapture();if(upgradeExitRequested&&!saved||capture!=null&&capture.Active){captureShutdownRequested=false;return false;}return true;}
        void DisposeRecording(){captureShutdownRequested=true;if(captureFloating!=null)captureFloating.Dispose();UnregisterCaptureKeys();capturePreviewDisposed=true;if(capturePreview!=null&&capturePreview.Image!=null){capturePreview.Image.Dispose();capturePreview.Image=null;}if(captureTimer!=null){captureTimer.Stop();captureTimer.Dispose();}if(capturePreviewTimer!=null){capturePreviewTimer.Stop();capturePreviewTimer.Dispose();}if(capture!=null)capture.Dispose();}
#else
        internal static readonly bool RecordingBuild=false;
        void UpdateCaptureFloatingTheme(){}
        void BuildRecording(){}
        Task<bool> StopRecordingBeforeExit(){return Task.FromResult(true);}
        void DisposeRecording(){}
        void ConfigureRecordingTray(){}
#endif
    }
#if RECORDING
    internal sealed class CaptureRegionPicker:Form {
        readonly Rectangle screenBounds;internal Rectangle Selection;Point start,current;bool dragging;readonly Color accent;
        internal CaptureRegionPicker(Rectangle bounds,Color color){screenBounds=bounds;AutoScaleMode=AutoScaleMode.None;accent=color;Text="拖动框选录屏区域 · Esc 取消";FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.Manual;Bounds=bounds;ShowInTaskbar=false;TopMost=true;BackColor=Color.Black;Opacity=0.45;Cursor=Cursors.Cross;DoubleBuffered=true;KeyPreview=true;}
        protected override void OnShown(EventArgs e){base.OnShown(e);Bounds=screenBounds;Activate();Focus();}
        protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);if(e.Button!=MouseButtons.Left)return;start=current=e.Location;dragging=true;Capture=true;}
        protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);if(dragging){current=new Point(Math.Max(0,Math.Min(ClientSize.Width,e.X)),Math.Max(0,Math.Min(ClientSize.Height,e.Y)));Invalidate();}}
        protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);if(!dragging)return;dragging=false;Capture=false;Selection=Normalized(start,current);if(Selection.Width>=16&&Selection.Height>=16){DialogResult=DialogResult.OK;Close();}else Invalidate();}
        internal static Rectangle Normalized(Point a,Point b){return new Rectangle(Math.Min(a.X,b.X),Math.Min(a.Y,b.Y),Math.Abs(a.X-b.X)/2*2,Math.Abs(a.Y-b.Y)/2*2);}
        protected override void OnKeyDown(KeyEventArgs e){base.OnKeyDown(e);if(e.KeyCode==Keys.Escape){DialogResult=DialogResult.Cancel;Close();}}
        protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);using(var font=new Font("Microsoft YaHei UI",16))using(var brush=new SolidBrush(Color.White))e.Graphics.DrawString("拖动选择区域，松开确认 · Esc 取消",font,brush,24,24);if(dragging){var r=Normalized(start,current);using(var pen=new Pen(accent,3))e.Graphics.DrawRectangle(pen,r);using(var brush=new SolidBrush(Color.White))e.Graphics.DrawString(r.Width+" × "+r.Height,Font,brush,r.Left+8,r.Top+8);}}
    }
#endif
}
