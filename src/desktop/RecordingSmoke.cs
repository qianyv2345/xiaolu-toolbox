#if RECORDING
using System;
using System.IO;
using System.Drawing;
using System.Linq;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xiaolu.Recording;
using Xiaolu.Obs;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        async Task WaitCapture(CaptureState wanted,int timeout=15000){
            var watch=Stopwatch.StartNew();while(capture.State!=wanted){if(capture.State==CaptureState.Failed)throw new Exception(capture.Error);if(watch.ElapsedMilliseconds>timeout)throw new TimeoutException("等待录屏状态："+wanted+"，实际："+capture.State);await Task.Delay(50);}
        }
        internal async Task RunRecordingSmoke(string folder){
            Navigate("录屏");EnsureCapture();EnsureCaptureFloating();
            var savedPaths=new System.Collections.Generic.List<string>();var savedReady=new System.Collections.Generic.List<bool>();capture.Saved+=path=>{savedReady.Add(File.Exists(path)&&new FileInfo(path).Length>0&&!File.Exists(path+".recording"));savedPaths.Add(path);};
            Check(CaptureFileUnderSources(@"C:\录屏\子目录\视频.mp4",new[]{@"C:\录屏"})&&!CaptureFileUnderSources(@"C:\录屏其他\视频.mp4",new[]{@"C:\录屏"}),"recording sync notification respects source boundaries");
            foreach(var palette in Palette.All){CurrentPalette=palette;ApplyTheme();Application.DoEvents();Check(captureFolder.Parent is RoundedInputFrame,"recording rounded field");Check(captureStart.Palette==palette,"recording theme");captureFloating.Style(palette);Check(captureFloating.StartButton.Palette==palette&&captureFloating.BackColor==palette.Surface,"floating window supports every theme");CheckComboPopup(captureMode);CaptureWindow(this,Path.Combine(folder,"recording-"+palette.Name+".png"));}
            CurrentPalette=Palette.Find("浅樱粉");ApplyTheme();
            captureFolder.Text=Path.Combine(folder,"中文 视频输出");SelectCaptureFps(60);SaveCapturePreferences();captureFolder.Text="";SelectCaptureFps(30);LoadCapturePreferences();Check(SelectedCaptureFps()==60&&captureFolder.Text.EndsWith("中文 视频输出"),"recording preferences round trip");
            Check(CaptureGeometry.OutputSize(1920,1080,1)==new Size(1280,720),"720p output preserves aspect");
            Check(CaptureGeometry.OutputSize(1080,1920,2)==new Size(1080,1920),"portrait output preserves aspect");
            Check(MapCaptureSelection(new Rectangle(0,0,720,405),new Rectangle(0,0,360,203),new Size(1920,1080))==new Rectangle(0,0,960,540),"thumbnail selection maps to physical source pixels");
            Check(CaptureRegionPicker.Normalized(new Point(201,151),new Point(10,10))==new Rectangle(10,10,190,140),"reverse region drag uses even pixels");
            Keys newStart=Keys.Control|Keys.Alt|Keys.F7,newPause=Keys.Control|Keys.Alt|Keys.F8;
            Check(TryApplyCaptureKeys(newStart,newPause)=="","custom hotkey settings accepted");captureStartKey=Keys.None;capturePauseKey=Keys.None;LoadCapturePreferences();
            Check(captureStartKey==newStart&&capturePauseKey==newPause,"custom hotkeys persist");Check(TryApplyCaptureKeys(newStart,newStart)!=""&&capturePauseKey==newPause,"duplicate hotkeys reject without changing original");
            using(var dialog=new CaptureHotkeyDialog(this,CurrentPalette,newStart,newPause,TryApplyCaptureKeys)){dialog.Show(this);CaptureWindow(dialog,Path.Combine(folder,"hotkeys.png"));dialog.Close();}
            using(var blocker=new Form()){
                Keys blocked=Keys.None;for(int key=(int)Keys.F2;key<=(int)Keys.F11;key++){
                    var candidate=Keys.Control|Keys.Alt|Keys.Shift|(Keys)key;if(RegisterHotKey(blocker.Handle,0x6240,CaptureKeyModifiers(candidate),(uint)(candidate&Keys.KeyCode))){blocked=candidate;break;}
                }
                Check(blocked!=Keys.None,"test can reserve an unused native hotkey");
                try{captureWorkbench=true;Keys previous=captureStartKey;Check(TryApplyCaptureKeys(blocked,Keys.None)!=""&&captureStartKey==previous,"native hotkey conflict rolls back settings");}
                finally{UnregisterHotKey(blocker.Handle,0x6240);}
                try{Check(TryApplyCaptureKeys(blocked,Keys.None)==""&&hotkeyStart,"custom native hotkey registers after conflict is removed");}
                finally{UnregisterCaptureKeys();captureWorkbench=false;TryApplyCaptureKeys(newStart,newPause);}
            }
            Check(!captureHideMain.Checked,"main window stays visible by default");
            captureHideMain.Checked=true;SaveCapturePreferences();captureLoadingPreferences=true;captureHideMain.Checked=false;captureLoadingPreferences=false;LoadCapturePreferences();Check(captureHideMain.Checked,"hide-main preference persists");captureHideMain.Checked=false;
            captureFloatingAuto.Checked=false;SaveCapturePreferences();captureLoadingPreferences=true;captureFloatingAuto.Checked=true;captureLoadingPreferences=false;LoadCapturePreferences();Check(!captureFloatingAuto.Checked,"automatic floating preference persists");captureFloatingAuto.Checked=true;
            ToggleCaptureFloating();UpdateCaptureUi();await Task.Delay(240);
            Check(captureFloating.Compact&&!captureFloating.Capsule&&captureFloating.Width==captureFloating.Height,"idle floating control is a ball");
            foreach(int scale in new[]{75,100,125,150}){
                captureFloating.RestorePreferences(true,scale);var action=captureFloating.CompactActionBounds;
                Check(captureFloating.HitCompactAction(new Point(action.Left+action.Width/2,action.Top+action.Height/2))&&!captureFloating.HitCompactAction(action.Location),"only the painted center circle is actionable at "+scale+"%");
            }
            captureFloating.RestorePreferences(true,100);int ballWidth=captureFloating.Width;
            var outer=new Point(5,captureFloating.Height/2);
            FloatingMouse(captureFloating,true,outer);FloatingMouse(captureFloating,false);await Task.Delay(60);
            Check(!capture.Active&&captureFloating.Compact,"pressing outside and releasing inside never records or expands");
            FloatingMouse(captureFloating,true);FloatingMouse(captureFloating,false,outer);await Task.Delay(60);
            Check(!capture.Active&&captureFloating.Compact,"pressing inside and releasing outside never records or expands");
            FloatingMouse(captureFloating,true);await Task.Delay(360);FloatingMouse(captureFloating,false);await Task.Delay(200);
            Check(!capture.Active,"holding the ball does not accidentally start recording");
            var cursorBefore=Cursor.Position;var oldLocation=captureFloating.Location;
            var dragClock=Stopwatch.StartNew();FloatingMouse(captureFloating,true);Cursor.Position=new Point(cursorBefore.X-70,cursorBefore.Y+30);
            typeof(Control).GetMethod("OnMouseMove",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(captureFloating,new object[]{new MouseEventArgs(MouseButtons.Left,0,1,1,0)});
            Check(captureFloating.Location!=oldLocation&&dragClock.ElapsedMilliseconds<300,"ball moves on the first drag event without holding or releasing");
            FloatingMouse(captureFloating,false);Cursor.Position=cursorBefore;
            Check(!capture.Active&&captureFloating.Compact,"quick center drag never starts recording or expands panel");
            oldLocation=captureFloating.Location;FloatingMouse(captureFloating,true);
            Cursor.Position=new Point(cursorBefore.X-25,cursorBefore.Y+25);
            FloatingMove(captureFloating);Cursor.Position=cursorBefore;FloatingMove(captureFloating);FloatingMouse(captureFloating,false);
            Check(captureFloating.Location==oldLocation&&!capture.Active&&captureFloating.Compact,"dragging out and back still suppresses the click");
            FloatingMouse(captureFloating,true,outer);FloatingMouse(captureFloating,false,outer);Check(!capture.Active&&!captureFloating.Compact,"ball outer ring expands the panel without recording");Check(captureFloating.Animating,"shape change starts a timed animation");await Task.Delay(90);Check(captureFloating.Width>ballWidth,"shape animation has intermediate frames");await Task.Delay(200);
            for(int wait=0;wait<20&&captureFloating.Animating;wait++)await Task.Delay(50);
            Check(!captureFloating.Animating&&captureFloating.StartButton.Visible,"expanded panel exposes recording controls after animation");
            ((ToolStripMenuItem)captureFloating.Actions.Items[4]).DropDownItems[3].PerformClick();await Task.Delay(260);int largePanel=captureFloating.Width;
            captureFloating.SetSizePercent(75);await Task.Delay(260);Check(captureFloating.Width*2==largePanel,"floating panel supports bounded size changes");
            captureFloating.SetPresentation(true);captureFloating.SetSizePercent(125);await Task.Delay(260);SaveCapturePreferences();
            captureFloating.RestorePreferences(false,75);LoadCapturePreferences();Check(captureFloating.Compact&&captureFloating.SizePercent==125,"floating size and presentation persist");
            captureFloating.SetSizePercent(100);await Task.Delay(260);captureFloating.Hide();
            var log=new System.Collections.Generic.List<string>();
            using(var fixture=new RecordingFixture()){
                fixture.Show();await Task.Delay(600);
                var screen=Screen.FromControl(fixture);var client=fixture.RectangleToScreen(fixture.ClientRectangle);
                var crop=new Rectangle(client.X-screen.Bounds.X,client.Y-screen.Bounds.Y,640,360);
                var window=new CaptureTarget{Title="测试窗口",Window=fixture.Handle};
                captureMode.SelectedIndex=1;RefreshCaptureTargets();
                for(int i=0;i<captureTarget.Items.Count;i++)if(((CaptureTarget)captureTarget.Items[i]).Window==fixture.Handle)captureTarget.SelectedIndex=i;
                Check(captureTarget.Items.Cast<CaptureTarget>().Any(item=>item.Window==fixture.Handle),"normal application window is listed");
                using(var transient=new Form{Text="新打开的测试窗口",ShowInTaskbar=true})using(var tool=new Form{Text="输入法样式辅助工具条",FormBorderStyle=FormBorderStyle.FixedToolWindow,ShowInTaskbar=false}){
                    transient.Show();tool.Show();await Task.Delay(2400);
                    Check(captureTarget.Items.Cast<CaptureTarget>().Any(item=>item.Window==transient.Handle),"timer discovers a newly opened window");
                    Check(!captureTarget.Items.Cast<CaptureTarget>().Any(item=>item.Window==tool.Handle),"tool windows are filtered");
                    Check(((CaptureTarget)captureTarget.SelectedItem).Window==fixture.Handle,"automatic refresh preserves selection");
                    fixture.Text="已更名的测试窗口";await Task.Delay(2400);
                    Check(((CaptureTarget)captureTarget.SelectedItem).Title==fixture.Text,"window title updates without losing selection");
                    IntPtr closed=transient.Handle;transient.Close();await Task.Delay(2400);
                    Check(!captureTarget.Items.Cast<CaptureTarget>().Any(item=>item.Window==closed),"timer removes closed windows");
                    fixture.WindowState=FormWindowState.Minimized;RefreshCaptureTargets();
                    Check(captureTarget.SelectedIndex<0&&!captureStart.Enabled,"lost target never falls back to another window");
                    fixture.WindowState=FormWindowState.Normal;RefreshCaptureTargets();
                    Check(((CaptureTarget)captureTarget.SelectedItem).Window==fixture.Handle,"restored original window regains selection");
                }
                captureResolution.SelectedIndex=1;captureBitrate.SelectedIndex=0;SelectCaptureFps(30);captureSystem.SelectedIndex=0;captureMic.SelectedIndex=0;
                captureHideMain.Checked=true;string validFolder=captureFolder.Text;captureFolder.Text="\0";await StartCapture();Check(Visible&&!capture.Active,"invalid start does not hide the main window");captureFolder.Text=validFolder;
                var startClock=Stopwatch.StartNew();ToggleCaptureFloating();UpdateCaptureUi();FloatingMouse(captureFloating,true);FloatingMouse(captureFloating,false);await WaitCapture(CaptureState.Recording);await Task.Delay(240);Check(captureFloating.Capsule&&captureFloating.Width>captureFloating.Height,"center dot starts real recording and expands into a timer capsule");Check(!Visible&&captureFloating.Visible&&capture.Active,"hide-main mode leaves the floating recorder usable");Restore();
                cursorBefore=Cursor.Position;oldLocation=captureFloating.Location;FloatingMouse(captureFloating,true);Cursor.Position=new Point(cursorBefore.X-30,cursorBefore.Y+20);FloatingMove(captureFloating);
                Check(captureFloating.Location!=oldLocation,"recording capsule moves immediately from the inner stop button");FloatingMouse(captureFloating,false);Cursor.Position=cursorBefore;
                Check(capture.Active&&captureFloating.Capsule,"dragging the stop button does not stop recording");var timerPoint=new Point(captureFloating.Width*3/4,captureFloating.Height/2);FloatingMouse(captureFloating,true,timerPoint);FloatingMouse(captureFloating,false,timerPoint);await Task.Delay(240);Check(capture.Active&&captureFloating.Capsule,"capsule timer tap keeps its shape without ending recording");var hit=captureFloating.CompactActionBounds;Check(captureFloating.HitCompactAction(new Point(hit.Right+6,captureFloating.Height/2)),"stop hit area extends beyond the painted square");captureFloating.Actions.Items[1].PerformClick();await Task.Delay(260);
                Check(captureFloating.Visible&&captureFloating.PauseButton.Enabled&&captureFloating.StopButton.Enabled,"recording automatically shows enabled floating controls");
                captureFloating.Close();await Task.Delay(300);Check(!captureFloating.Visible,"manual hide is respected during recording");ToggleCaptureFloating();Check(captureFloating.Visible,"floating controls can reopen manually");captureFloating.Close();captureFloatingAuto.Checked=false;captureFloatingAuto.Checked=true;Check(captureFloating.Visible,"enabling automatic mode shows the active recorder");
                Close();Check(!Visible&&captureFloating.Visible&&capture.Active,"floating controls survive hiding the main window");Restore();log.Add("first_start_ms="+startClock.ElapsedMilliseconds);
                int previewBefore=capturePreviewFrames;await Task.Delay(1800);Check(capturePreviewFrames-previewBefore>=10,"native recording preview delivers at least ten frames in 1.8 seconds");
                Check(Math.Min(capture.OutputWidth,capture.OutputHeight)==720,"720p reaches worker output");
                capturePreviewToggle.Checked=false;await Task.Delay(350);int offFrames=capturePreviewFrames;double offElapsed=capture.Elapsed.TotalSeconds;await Task.Delay(400);
                Check(capturePreviewFrames==offFrames&&capturePreview.Image==null,"preview off stops frame delivery and clears image");Check(capture.Elapsed.TotalSeconds>offElapsed&&capture.Active,"recording continues with preview disabled");
                capturePreviewToggle.Checked=true;await Task.Delay(700);Check(capturePreviewFrames>offFrames,"preview can be enabled during recording");
                string windowRecording=capture.FilePath;
                var beforeMinimize=capture.Elapsed;
                fixture.WindowState=FormWindowState.Minimized;await Task.Delay(1200);
                Check(capture.State==CaptureState.Recording&&capture.Elapsed>beforeMinimize&&savedPaths.Count==0,"minimizing the target keeps the recording running");
                fixture.WindowState=FormWindowState.Normal;
                fixture.Backdrop=Color.FromArgb(40,120,60);
                await Task.Delay(1400);
                Check(capture.State==CaptureState.Recording&&capture.FilePath==windowRecording,"restoring the target keeps the same recording");
                bool duplicate=false;try{capture.Start(new CaptureRequest{Target=window,Folder=captureFolder.Text});}catch(InvalidOperationException){duplicate=true;}Check(duplicate,"double start rejected");
                captureFloating.Actions.Items[2].PerformClick();await WaitCapture(CaptureState.Paused);Check(captureFloating.PauseButton.Text=="继续","floating pause changes to resume");double elapsed=capture.Elapsed.TotalSeconds;await Task.Delay(1200);Check(Math.Abs(capture.Elapsed.TotalSeconds-elapsed)<0.1,"paused elapsed frozen");
                captureFloating.PauseButton.PerformClick();await WaitCapture(CaptureState.Recording);await Task.Delay(1700);captureFloating.SetPresentation(true);await Task.Delay(240);Hide();var stopEdge=new Point(captureFloating.CompactActionBounds.Right+6,captureFloating.Height/2);FloatingMouse(captureFloating,true,stopEdge);FloatingMouse(captureFloating,false,stopEdge);await WaitCapture(CaptureState.Idle);await Task.Delay(300);Check(!captureFloating.Capsule&&captureFloating.Width==captureFloating.Height,"capsule inner stop square saves real recording and shrinks back into a ball");Check(await StopCapture(),"floating stop saves window recording");Check(!captureFloating.Visible&&Visible,"auto floating closes after saving and auto-hidden main window returns");log.Add("window="+capture.FilePath);log.Add("active_seconds="+capture.Elapsed.TotalSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture));
                string first=capture.FilePath;long length=new FileInfo(first).Length;
                captureFloatingAuto.Checked=false;ToggleCaptureFloating();
                capture.Start(new CaptureRequest{Target=new CaptureTarget{Title="框选测试",Display=screen.DeviceName,Crop=crop},Folder=captureFolder.Text,Fps=30,Resolution=2,Bitrate=12000000});await WaitCapture(CaptureState.Recording);await Task.Delay(2000);Check(await StopCapture(),"region recording saved");Check(captureFloating.Visible,"manual floating remains open when automatic mode is off");captureFloating.Close();captureFloatingAuto.Checked=true;log.Add("region="+capture.FilePath);Check(capture.OutputWidth==1920&&capture.OutputHeight==1080,"1080p reaches worker output");Check(new FileInfo(first).Length==length&&capture.FilePath!=first,"previous MP4 preserved");
                capture.Start(new CaptureRequest{Target=new CaptureTarget{Title="屏幕测试",Display=screen.DeviceName},Folder=captureFolder.Text});await WaitCapture(CaptureState.Recording);await Task.Delay(1500);Check(await StopCapture(),"display recording saved");log.Add("screen="+capture.FilePath);
                string tone=Path.Combine(folder,"tone.wav");WriteTestTone(tone);
                using(var sound=new System.Media.SoundPlayer(tone)){
                    sound.Load();sound.PlayLooping();
                    try{capture.Start(new CaptureRequest{Target=new CaptureTarget{Title="声音测试",Display=screen.DeviceName,Crop=crop},Folder=captureFolder.Text,SystemAudio=true,OutputDevice=captureOutputs.Where(d=>Data.Bool(d,"isDefault")).Select(d=>Data.Text(d,"id")).FirstOrDefault()??""});await WaitCapture(CaptureState.Recording);await Task.Delay(2000);Check(await StopCapture(),"system audio recording saved");log.Add("audio="+capture.FilePath);}finally{sound.Stop();}
                }
                fixture.Freeze();await Task.Delay(200);
                capture.Start(new CaptureRequest{Target=new CaptureTarget{Title="静态区域测试",Display=screen.DeviceName,Crop=crop},Folder=captureFolder.Text,Fps=60});await WaitCapture(CaptureState.Recording);await Task.Delay(1500);
                capture.PauseResume();await WaitCapture(CaptureState.Paused);await Task.Delay(600);capture.PauseResume();await WaitCapture(CaptureState.Recording);await Task.Delay(1000);Check(await StopCapture(),"static region after pause saved");log.Add("static="+capture.FilePath);
                capture.Start(new CaptureRequest{Target=new CaptureTarget{Title="失效窗口",Window=new IntPtr(1)},Folder=captureFolder.Text});await WaitCapture(CaptureState.Failed);Check(!capture.Active&&capture.Error!=""&&savedPaths.Count==5,"invalid window reports failure and never emits a saved-file notification");Check(File.Exists(capture.DiagnosticPath)&&File.ReadAllText(capture.DiagnosticPath).Contains("FINISH failed"),"failure has a readable persistent session log");
                capture.Start(new CaptureRequest{Target=window,Folder=captureFolder.Text});await WaitCapture(CaptureState.Recording);await Task.Delay(600);
                string interrupted=capture.FilePath;int killed=0;
                foreach(var owned in Process.GetProcessesByName("obs64"))using(owned){try{if(String.Equals(owned.MainModule.FileName,ObsRuntime.PayloadExe,StringComparison.OrdinalIgnoreCase)){owned.Kill();killed++;}}catch(System.ComponentModel.Win32Exception){}}
                Check(killed==1,"failure test ends only its own isolated OBS instance");await WaitCapture(CaptureState.Failed);Check(!capture.Active&&!File.Exists(interrupted+".recording")&&savedPaths.Count==5,"unexpected OBS exit releases recording state and never publishes an unfinished file");
                // Exercise the same exit path as the tray while a real encoder is active.
                int longSeconds;Int32.TryParse(Environment.GetEnvironmentVariable("XIAOLU_RECORDING_LONG_SECONDS"),out longSeconds);longSeconds=Math.Max(0,Math.Min(3600,longSeconds));
                if(longSeconds>0){SelectCaptureFps(60);captureResolution.SelectedIndex=0;captureBitrate.SelectedIndex=1;captureSystem.SelectedIndex=1;captureMic.SelectedIndex=0;}
                captureHideMain.Checked=false;await StartCapture();await WaitCapture(CaptureState.Recording);Check(Visible,"keep-main mode leaves the main window visible when recording starts");await Task.Delay(longSeconds>0?longSeconds*1000:1000);
                Close();Check(!Visible&&capture.Active,"close hides while recording continues");Restore();await ExitAsync();Check(!capture.Active&&savedPaths.Count==6,"tray exit finalizes recording and emits saved-file notification");log.Add("exit="+capture.FilePath);
                fixture.Close();
            }
            Check(savedReady.Count==6&&savedReady.All(ready=>ready),"save notifications name completed files with released reservations");
            File.WriteAllLines(Path.Combine(folder,"recording-files.txt"),log);
            File.WriteAllText(Path.Combine(folder,"result.txt"),"PASS: resolution / bitrate worker settings, native preview, physical selection, five-theme floating UI, hide-main preference, failed validation visibility, main hide / restore and retain modes, auto floating closes after save, manual floating remains open, inner dot / stop square real start and stop, outer ring and timer expand without recording changes, cross-zone press-release safety, four-scale circle hit regions, animated panel transitions, immediate ball / capsule drag, out-and-back drag and tap safety, size and presentation persistence, automatic/manual floating controls, pause/resume/stop from floating window, saved-file events, automatic window discovery / rename / removal, stable selection, helper filtering, lost-target safety, persistent failure logs, settings, even region, actual window / region / display / system-audio / static recordings, pause clock, repeat start, no overwrite, invalid target recovery, hide continues and exit finalizes. Microphone not verified.");
        }
        static void FloatingMove(Control target){typeof(Control).GetMethod("OnMouseMove",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(target,new object[]{new MouseEventArgs(MouseButtons.Left,0,1,1,0)});}
        static void FloatingMouse(CaptureFloatingWindow target,bool down){var bounds=target.CompactActionBounds;FloatingMouse(target,down,new Point(bounds.Left+bounds.Width/2,bounds.Top+bounds.Height/2));}
        static void FloatingMouse(Control target,bool down,Point point){typeof(Control).GetMethod(down?"OnMouseDown":"OnMouseUp",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(target,new object[]{new MouseEventArgs(MouseButtons.Left,1,point.X,point.Y,0)});}
        static void WriteTestTone(string path){using(var writer=new BinaryWriter(File.Create(path))){int samples=44100;writer.Write(System.Text.Encoding.ASCII.GetBytes("RIFF"));writer.Write(36+samples*2);writer.Write(System.Text.Encoding.ASCII.GetBytes("WAVEfmt "));writer.Write(16);writer.Write((short)1);writer.Write((short)1);writer.Write(44100);writer.Write(88200);writer.Write((short)2);writer.Write((short)16);writer.Write(System.Text.Encoding.ASCII.GetBytes("data"));writer.Write(samples*2);for(int i=0;i<samples;i++)writer.Write((short)(Math.Sin(2*Math.PI*440*i/44100)*3500));}}
    }
    internal sealed class RecordingFixture:Form {
        readonly Timer animation=new Timer{Interval=33};int frame;
        internal Color Backdrop=Color.FromArgb(30,45,65);
        internal RecordingFixture(){Text="小鹿录屏测试画面";ClientSize=new Size(640,360);StartPosition=FormStartPosition.Manual;Location=new Point(Screen.PrimaryScreen.WorkingArea.X+60,Screen.PrimaryScreen.WorkingArea.Y+80);TopMost=true;DoubleBuffered=true;animation.Tick+=(s,e)=>{frame++;Invalidate();};animation.Start();}
        protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);e.Graphics.Clear(Backdrop);using(var brush=new SolidBrush(Color.FromArgb(252,108,133)))e.Graphics.FillEllipse(brush,30+frame*5%500,130,70,70);using(var font=new Font("Microsoft YaHei UI",24))using(var brush=new SolidBrush(Color.White))e.Graphics.DrawString("小鹿录屏测试\n帧 "+frame,font,brush,25,20);}
        internal void Freeze(){animation.Stop();}
        protected override void Dispose(bool disposing){if(disposing)animation.Dispose();base.Dispose(disposing);}
    }
}
#endif
