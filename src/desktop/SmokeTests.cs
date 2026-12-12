using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Drawing;
using System.Windows.Forms;
using System.Threading.Tasks;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        static void Check(bool condition,string message){if(!condition)throw new Exception(message);}
        static void CaptureWindow(Form form,string path){Application.DoEvents();form.Refresh();using(var image=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(image,new Rectangle(Point.Empty,form.Size));image.Save(path,System.Drawing.Imaging.ImageFormat.Png);}}
        internal void RunUiSmoke(string folder){
            Check(Owner==null,"standalone window is not owned by Resolve");
            Check(navigation.Count==5&&navigation.ContainsKey("达芬奇模块")&&navigation.ContainsKey("录屏")&&!navigation.ContainsKey("文件夹同步"),"module navigation hierarchy");
            Check(!pages["首页"].Controls.Cast<Control>().SelectMany(Descendants).Any(c=>c is SoftButton),"home quick actions removed");
            Check(statusLabel.Text=="","no startup footer remark");
            string mixed=Path.Combine(folder,"中文 日志目录").Replace('\\','/');string prepared=FolderLauncher.Prepare(mixed);Check(Directory.Exists(prepared)&&!prepared.Contains("/"),"normalized directory path with spaces and Chinese");
            Navigate("首页");CaptureWindow(this,Path.Combine(folder,"01-home.png"));
            var sample=new object[]{Data.Map("id","sample10","index",1,"name","10","folder","Master / 精剪","tracks",1,"outputName","10"),Data.Map("id","sample2","index",3,"name","2","folder","Master / 精剪","tracks",1,"outputName","2"),Data.Map("id","sample3","index",2,"name","0000","folder","Master / 模板","tracks",0,"outputName","0000")};
            var state=Data.Map("connected",true,"projectId","test-project","projectName","界面测试项目","timelines",sample,"folders",new[]{Data.Map("id","folder1","path","Master"),Data.Map("id","folder2","path","Master / 精剪")},"presets",new[]{"成片渲染","成片渲染720竖屏","成片渲染无字幕"},"sync",Data.Map("state","stopped","message","未启动","rows",new object[0]));
            ApplySnapshot(state);Check(TimelineGrid.Rows.Count==3,"timeline count");Check(((Timeline)TimelineGrid.Rows[1].Tag).Name=="2","natural numeric sorting");
            Check(FolderFilter.Text=="全部文件夹","folder selector default");
            SetChecked(0,true);SetChecked(1,true);Check(Chosen().Count==2,"native checkbox selection");
            Navigate("达芬奇模块");SelectResolveView("时间线");Check(FolderFilter.Parent is RoundedInputFrame&&Search.Parent is RoundedInputFrame,"rounded timeline inputs");CaptureWindow(this,Path.Combine(folder,"02-timelines.png"));
            Check(TimelineGrid is RoundedGrid&&TimelineGrid.Region!=null&&!TimelineGrid.Region.IsVisible(0,0),"timeline grid actual rounded region");CheckComboPopup(FolderFilter);
            foreach(var p in Palette.All){CurrentPalette=p;ApplyTheme();Check(TimelineGrid.DefaultCellStyle.BackColor==p.Surface,"theme grid colors");CheckComboPopup(FolderFilter);}
            CurrentPalette=Palette.Find("浅樱粉");ApplyTheme();CaptureWindow(this,Path.Combine(folder,"03-pink.png"));
            using(var dialog=CreateManagementDialog()){
                dialog.Show(this);var start=(NumericUpDown)dialog.Controls.Find("RenameStart",true)[0];start.Value=293;
                var preview=(DataGridView)dialog.Controls.Find("RenamePreview",true)[0];Check(Convert.ToString(preview.Rows[0].Cells[3].Value)=="293","live rename preview");Check(Convert.ToString(preview.Rows[1].Cells[3].Value)=="294","sequential rename preview");CaptureWindow(dialog,Path.Combine(folder,"04-rename.png"));
                CheckDialogCorners(dialog);
                ((ComboBox)dialog.Controls.Find("ManagementOperation",true)[0]).SelectedIndex=1;Check(preview.Rows.Count==10,"copy count preview");Check(Convert.ToString(preview.Rows[9].Cells[3].Value)=="302","copy numbering preview");CaptureWindow(dialog,Path.Combine(folder,"05-copy.png"));dialog.Close();
            }
            using(var dialog=CreateTrackDialog()){dialog.Show(this);CheckDialogCorners(dialog);CaptureWindow(dialog,Path.Combine(folder,"06-tracks.png"));dialog.Close();}
            using(var dialog=CreateRenderDialog()){dialog.Show(this);CheckDialogCorners(dialog);CaptureWindow(dialog,Path.Combine(folder,"07-render.png"));dialog.Close();}
            using(var dialog=CreateExportDialog()){dialog.Show(this);CheckDialogCorners(dialog);CaptureWindow(dialog,Path.Combine(folder,"08-export.png"));dialog.Close();}
            Navigate("达芬奇模块");SelectResolveView("文件夹同步");Check(resolvePages["文件夹同步"].Parent==resolveContent,"sync nested in Resolve module");Check(syncSource.Parent is RoundedInputFrame&&syncTarget.Parent is RoundedInputFrame,"rounded sync inputs");CaptureWindow(this,Path.Combine(folder,"09-sync.png"));
            Navigate("录屏");Check(obsStart.Enabled&&!obsStop.Enabled,"record page initial state");Check(obsFolder.Parent is RoundedInputFrame&&obsMonitor.Parent is RoundedInputFrame,"rounded record inputs");Check(obsFolder.Text.EndsWith("小鹿录屏"),"default record folder");CaptureWindow(this,Path.Combine(folder,"11-record.png"));
            obsMode.SelectedItem=ModeWindow;Application.DoEvents();Check(obsWindowRow.Visible&&!obsMonitorRow.Visible,"window mode shows the window row");
            obsMode.SelectedItem=ModeRegion;Application.DoEvents();Check(obsRegionRow.Visible&&!obsWindowRow.Visible,"region mode shows the region row");CaptureWindow(this,Path.Combine(folder,"12-record-region.png"));
            obsMode.SelectedItem=ModeScreen;Application.DoEvents();Check(obsMonitorRow.Visible&&!obsRegionRow.Visible,"screen mode shows the monitor row");
            foreach(var combo in Descendants(pages["录屏"]).OfType<ComboBox>())CheckComboPopup(combo);
            Navigate("设置");
            var note=(Label)Controls.Find("SettingsNote",true)[0];Check(note.ClientSize.Height-note.Padding.Vertical>=note.Font.Height*2,"settings note fits both lines");CaptureWindow(this,Path.Combine(folder,"10-settings.png"));
            foreach(var combo in Descendants(pages["设置"]).OfType<ComboBox>())CheckComboPopup(combo);
            int caption;int hr=WindowChrome.DwmGetWindowAttribute(Handle,35,out caption,4);if(hr==0)Check(caption==WindowChrome.ColorRef(CurrentPalette.Background),"caption follows palette");
            Preferences.Theme="浅薄荷";Preferences.Save();Check(Settings.Load().Theme=="浅薄荷","settings persistence");
            var many=new System.Collections.Generic.List<object>();for(int i=0;i<60;i++)many.Add(Data.Map("id","scroll"+i,"index",i+1,"name",i.ToString("000"),"folder","Master / 精剪","tracks",1,"outputName",i.ToString("000")));
            var scrolling=Data.Obj(state);scrolling["timelines"]=many.ToArray();ApplySnapshot(scrolling);Navigate("达芬奇模块");SelectResolveView("时间线");Application.DoEvents();
            TimelineGrid.Refresh();((RoundedGrid)TimelineGrid).UpdateThumb();var scroll=TimelineGrid.Controls.OfType<GridScrollThumb>().Single();Check(scroll.Visible,"themed scrollbar visible for many rows: rows="+TimelineGrid.Rows.Count+", size="+TimelineGrid.Size+", controls="+String.Join(";",TimelineGrid.Controls.Cast<Control>().Select(c=>c.GetType().Name+":"+c.Visible+":"+c.Bounds)));scroll.VerifyScroll();
            foreach(var p in Palette.All){CurrentPalette=p;ApplyTheme();CaptureWindow(this,Path.Combine(folder,"scroll-"+p.Name+".png"));}
            CurrentPalette=Palette.Find("浅樱粉");ApplyTheme();
            var changed=Data.Obj(state);changed["projectId"]="different-project";changed["projectName"]="另一个项目";changed["timelines"]=new object[0];ApplySnapshot(changed);Check(Timelines.Count==0&&CurrentId=="different-project","project switch refresh");
            Close();Check(!IsDisposed&&!Visible&&timer.Enabled,"close hides while dispatcher remains alive");Restore();Check(Visible,"restore hidden standalone window");
            testMode=false;WindowState=FormWindowState.Minimized;Check(Visible&&ShowInTaskbar&&WindowState==FormWindowState.Minimized&&timer.Enabled,"minimize stays on taskbar");Restore();testMode=true;
        }
        static void CheckComboPopup(ComboBox combo){
            if(!combo.Visible||!combo.Enabled||combo.Items.Count==0)return;int before=combo.SelectedIndex;
            combo.DroppedDown=true;Application.DoEvents();Check(combo is SoftComboBox&&((SoftComboBox)combo).PopupRounded,"dropdown actual native rounded region");Check(((SoftComboBox)combo).PopupBorderless,"dropdown native border and sunken edges removed");combo.DroppedDown=false;Application.DoEvents();Check(combo.SelectedIndex==before,"rounding preserves dropdown selection");
        }
        static void CheckDialogCorners(Form dialog){
            foreach(var grid in Descendants(dialog).OfType<DataGridView>())Check(grid is RoundedGrid&&grid.Region!=null&&!grid.Region.IsVisible(0,0),"management grid rounded region");
            foreach(var combo in Descendants(dialog).OfType<ComboBox>())CheckComboPopup(combo);
        }
        static System.Collections.Generic.IEnumerable<Control> Descendants(Control root){yield return root;foreach(Control child in root.Controls)foreach(var item in Descendants(child))yield return item;}
        // 复现「框选区域」：打开全屏拖选层，截图确认它真的显示，再模拟一次拖拽确认参数被写入。
        [System.Runtime.InteropServices.DllImport("user32.dll")]static extern bool PostMessage(IntPtr window,uint message,IntPtr wparam,IntPtr lparam);
        static IntPtr Coordinates(int x,int y){return (IntPtr)((y<<16)|(x&0xFFFF));}
        internal void RunRegionPickerSmoke(string output){
            Navigate("录屏");
            var screens=Screen.AllScreens;var screen=screens[0];
            obsX.Value=0;obsY.Value=0;obsW.Value=16;obsH.Value=16;
            var watch=new Timer{Interval=700};bool found=false;var diagnostics=new System.Collections.Generic.Dictionary<string,object>();diagnostics["virtual"]=SystemInformation.VirtualScreen.ToString();
            watch.Tick+=(s,e)=>{
                watch.Stop();
                CaptureDesktop(SystemInformation.VirtualScreen,Path.Combine(output,"picker-overlay.png"));
                Form picker=null;foreach(Form form in Application.OpenForms){var candidate=form as RegionPicker;if(candidate!=null)picker=candidate;}
                if(picker==null){File.WriteAllText(Path.Combine(output,"picker-missing.txt"),"no RegionPicker form was shown");return;}
                found=true;
                diagnostics["bounds"]=picker.Bounds.ToString();diagnostics["dpi"]=picker.DeviceDpi;
                IntPtr hit=WindowFromPoint(new Point(picker.Left+picker.Width/2,picker.Top+picker.Height/2));
                diagnostics["hit"]=hit.ToInt64();diagnostics["handle"]=picker.Handle.ToInt64();
                PostMessage(picker.Handle,0x0201,(IntPtr)1,Coordinates(120,120));
                PostMessage(picker.Handle,0x0200,(IntPtr)1,Coordinates(420,360));
                PostMessage(picker.Handle,0x0202,IntPtr.Zero,Coordinates(420,360));
            };
            watch.Start();
            PickRegion();
            watch.Stop();watch.Dispose();
            diagnostics["x"]=(int)obsX.Value;diagnostics["y"]=(int)obsY.Value;diagnostics["w"]=(int)obsW.Value;diagnostics["h"]=(int)obsH.Value;diagnostics["mode"]=CurrentMode();diagnostics["shown"]=found;
            File.WriteAllText(Path.Combine(output,"picker-result.json"),Data.Serialize(diagnostics),new UTF8Encoding(false));
            Check(found,"RegionPicker was shown");
            Check((int)obsW.Value>100&&(int)obsH.Value>100,"drag updated the region size: "+Data.Serialize(diagnostics));
        }
        [System.Runtime.InteropServices.DllImport("user32.dll")]static extern IntPtr WindowFromPoint(Point point);
        // CopyFromScreen 的组合枚举会被参数校验拒绝，这里直接用 BitBlt + CAPTUREBLT，
        // 才能把半透明遮罩（分层窗口）一起截进来。
        [System.Runtime.InteropServices.DllImport("gdi32.dll")]static extern bool BitBlt(IntPtr destination,int x,int y,int width,int height,IntPtr source,int sourceX,int sourceY,int operation);
        [System.Runtime.InteropServices.DllImport("user32.dll")]static extern IntPtr GetDC(IntPtr window);
        [System.Runtime.InteropServices.DllImport("user32.dll")]static extern int ReleaseDC(IntPtr window,IntPtr context);
        static void CaptureDesktop(Rectangle bounds,string path){
            using(var image=new Bitmap(bounds.Width,bounds.Height))
            using(var graphics=Graphics.FromImage(image)){
                IntPtr source=GetDC(IntPtr.Zero);
                try{
                    IntPtr destination=graphics.GetHdc();
                    try{BitBlt(destination,0,0,bounds.Width,bounds.Height,source,bounds.X,bounds.Y,0x00CC0020|0x40000000);}
                    finally{graphics.ReleaseHdc(destination);}
                }finally{ReleaseDC(IntPtr.Zero,source);}
                image.Save(path,System.Drawing.Imaging.ImageFormat.Png);
            }
        }
        // 验证「打开工具就自动启动 OBS」这条路径。
        internal async Task RunObsAutostartSmoke(string output){
            await PrepareObsInBackground();
            Check(obsClient!=null&&obsClient.Connected,"OBS auto-started on launch");
            Check(obsState=="ready","record page ready after auto-start: "+obsState);
            Navigate("录屏");Application.DoEvents();CaptureWindow(this,Path.Combine(output,"autostart.png"));
            if(obs!=null)obs.Stop();
        }
        internal async Task RunLiveReadOnlySmoke(string output){            var state=await Backend.Call("snapshot","");Check(Data.Bool(state,"connected"),"Resolve connected");ApplySnapshot(state);Navigate("达芬奇模块");SelectResolveView("时间线");CaptureWindow(this,Path.Combine(output,"real-project.png"));
            File.WriteAllText(Path.Combine(output,"snapshot.json"),Data.Serialize(state));Check(Owner==null,"independent window owner");await Backend.Stop();
        }
        // 用真实 OBS 走一遍界面路径：准备组件、启动、录制、停止，并确认文件落盘。
        // 中途反复切换采集方式，覆盖并发下发的场景：这类竞态曾让 OBS 崩溃。
        internal async Task RunObsUiSmoke(string output){
            Navigate("录屏");obsFolder.Text=Path.Combine(output,"record");Directory.CreateDirectory(obsFolder.Text);
            await StartRecordingAsync();Check(obsState=="recording","recording started from the record page");
            Application.DoEvents();CaptureWindow(this,Path.Combine(output,"record-recording.png"));
            await Task.Delay(2500);
            await StopRecordingAsync();Check(obsState=="ready","recording stopped from the record page");
            Check(!String.IsNullOrEmpty(obsFile)&&File.Exists(obsFile),"recording file exists: "+obsFile);
            for(int wait=0;wait<20&&new FileInfo(obsFile).Length==0;wait++)await Task.Delay(250);
            Check(new FileInfo(obsFile).Length>0,"recording file has content: "+obsFile);
            await Task.Delay(3500);
            Application.DoEvents();
            Check(obsPreview.Image!=null,"live preview rendered after recording stopped");
            CaptureWindow(this,Path.Combine(output,"record-ready.png"));
            for(int round=0;round<3;round++){
                obsMode.SelectedItem=ModeScreen;await Task.Delay(300);
                obsMode.SelectedItem=ModeRegion;await Task.Delay(300);
                obsMode.SelectedItem=ModeWindow;await Task.Delay(500);
            }
            obsMode.SelectedItem=ModeScreen;await Task.Delay(400);
            Check(obsState=="ready","OBS survived rapid capture-mode switching: state="+obsState+" status="+statusLabel.Text+" connected="+(obsClient!=null&&obsClient.Connected));
            await StartRecordingAsync();Check(obsState=="recording","second recording started after switching modes");
            await Task.Delay(1500);
            await StopRecordingAsync();Check(obsState=="ready","second recording stopped");
            Check(obsClient!=null&&obsClient.Connected,"OBS connection alive after the stress loop");
            await Task.Delay(200);if(obs!=null)obs.Stop();
        }
    }
}
