using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Threading.Tasks;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        static void Check(bool condition,string message){if(!condition)throw new Exception(message);}
        static void CaptureWindow(Form form,string path){Application.DoEvents();form.Refresh();using(var image=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(image,new Rectangle(Point.Empty,form.Size));image.Save(path,System.Drawing.Imaging.ImageFormat.Png);}}
#if RECORDING
        static void WaitFloating(CaptureFloatingWindow target){var sw=System.Diagnostics.Stopwatch.StartNew();while(target.Animating&&sw.ElapsedMilliseconds<1200){Application.DoEvents();System.Threading.Thread.Sleep(10);}Application.DoEvents();}
        void CheckFloatingWindowUi(string folder){
            using(var preview=new CaptureFloatingWindow(Icon,()=>Task.FromResult(0),()=>{},()=>Task.FromResult(0),()=>{},()=>{},false)){
                preview.RestorePreferences(true,100);
                preview.ShowFloating();Application.DoEvents();
                foreach(string themeName in new[]{"浅樱粉","曜石黑"}){
                    var palette=Palette.Find(themeName);
                    preview.Style(palette);
                    preview.UpdateState(Xiaolu.Recording.CaptureState.Idle,TimeSpan.Zero,true,false,false,false);
                    preview.SetPresentation(true);WaitFloating(preview);
                    Check(preview.Compact&&!preview.Capsule&&preview.Width==preview.Height,"floating idle ball square bounds: "+preview.Width+"x"+preview.Height+", Anim="+preview.Animating);
                    CaptureWindow(preview,Path.Combine(folder,"floating-ball-"+themeName+".png"));
                    preview.UpdateState(Xiaolu.Recording.CaptureState.Recording,TimeSpan.FromSeconds(75),false,true,true,false);
                    WaitFloating(preview);
                    Check(preview.Capsule&&preview.Width>preview.Height,"floating active capsule bounds: "+preview.Width+"x"+preview.Height+", Capsule="+preview.Capsule+", Anim="+preview.Animating);
                    CaptureWindow(preview,Path.Combine(folder,"floating-capsule-"+themeName+".png"));
                    preview.SetPresentation(false);WaitFloating(preview);
                    Check(!preview.Compact&&preview.StartButton.Visible&&preview.PauseButton.Visible&&preview.StopButton.Visible,"floating expanded panel visible buttons");
                    CaptureWindow(preview,Path.Combine(folder,"floating-panel-"+themeName+".png"));
                    preview.UpdateState(Xiaolu.Recording.CaptureState.Paused,TimeSpan.FromSeconds(128),false,true,true,false);
                    if(themeName=="浅樱粉")CaptureWindow(preview,Path.Combine(folder,"floating-paused-"+themeName+".png"));
                }
                preview.SetSizePercent(150);WaitFloating(preview);int largeW=preview.Width;
                preview.SetSizePercent(75);WaitFloating(preview);Check(preview.Width*2==largeW,"floating panel 75/150 scaling exactness");
                preview.RestorePreferences(true,100);
                preview.UpdateState(Xiaolu.Recording.CaptureState.Idle,TimeSpan.Zero,true,false,false,false);WaitFloating(preview);
                var action=preview.CompactActionBounds;
                Check(preview.HitCompactAction(new Point(action.Left+action.Width/2,action.Top+action.Height/2))&&!preview.HitCompactAction(action.Location),"floating ball action hit region");
            }
        }
#endif
        internal async Task RunUiSmoke(string folder,bool skipScreenCapture=false){
            WindowChrome.ShowWindow(Handle,5);Activate();Application.DoEvents();
            CheckThemedInputs(folder);
#if RECORDING
            CheckCaptureControlStability();
#endif
            Check(Owner==null,"standalone window is not owned by Resolve");
            Check(Text==ToolboxName+" · "+Application.ProductVersion&&tray.Text==ToolboxName,"caption and tray show product name without edition label");
            Check(TopMost==Preferences.AlwaysOnTop,"pin follows saved setting on startup");
            if(TopMost)TogglePin();
            Check(!TopMost&&!captionPin.Pinned&&captionPin.Text=="","pin initially off and icon only");
            captionPin.TestClick();
            Check(TopMost&&Settings.Load().AlwaysOnTop&&captionPin.Pinned&&(WindowChrome.GetWindowLongW(Handle,-20)&8)!=0,"pin sets native topmost style and persists: managed="+TopMost+", saved="+Settings.Load().AlwaysOnTop+", pin="+captionPin.Pinned+", native="+WindowChrome.GetWindowLongW(Handle,-20)+", status="+statusLabel.Text);
            var sidebar=Descendants(this).OfType<ChromePanel>().Single();
            foreach(var palette in Palette.All){
                CurrentPalette=palette;ApplyTheme();Check(TopMost&&captionPin.Palette==palette,"pin remains enabled across themes");
                Check(sidebar.BackColor==palette.Background&&sidebar.Controls[0].BackColor==palette.Background&&navigationRail.BackColor==palette.Background,"sidebar meets native caption in the same color: "+palette.Name);
                CaptureWindow(this,Path.Combine(folder,"pin-"+palette.Name+".png"));
                Check(captionPin.Visible&&captionPin.Bottom<=PointToScreen(Point.Empty).Y,"pin is above client content in caption");
                if(!skipScreenCapture)using(var image=new Bitmap(Width,Math.Min(100,Height))){using(var graphics=Graphics.FromImage(image))graphics.CopyFromScreen(Location,Point.Empty,image.Size);image.Save(Path.Combine(folder,"caption-"+palette.Name+".png"));}
            }
            Hide();Check(!captionPin.Visible,"caption hides with owner");Restore();Application.DoEvents();Check(TopMost&&Visible&&captionPin.Visible,"pin survives tray hide and restore");
            var pinOffset=captionPin.Location- (Size)Location;var originalLocation=Location;Location=new Point(Location.X+10,Location.Y+10);Application.DoEvents();Check(captionPin.Location-(Size)Location==pinOffset,"caption follows window movement");Location=originalLocation;
            WindowState=FormWindowState.Maximized;Application.DoEvents();Check(captionPin.Visible&&captionPin.Bottom<=PointToScreen(Point.Empty).Y,"caption stays in maximized titlebar");WindowState=FormWindowState.Normal;Application.DoEvents();
            WindowState=FormWindowState.Minimized;Application.DoEvents();Restore();Check(TopMost&&WindowState==FormWindowState.Normal,"pin survives minimize and restore");
            captionPin.TestClick();Check(!TopMost&&!Settings.Load().AlwaysOnTop&&!captionPin.Pinned&&(WindowChrome.GetWindowLongW(Handle,-20)&8)==0,"unpin clears native topmost style and persists");
            CurrentPalette=Palette.Find(Preferences.Theme);ApplyTheme();
            Check(navigation.Count==(RecordingBuild?7:6)&&navigation.ContainsKey("窗口管理")&&!navigation.ContainsKey("Helios")&&navigation.ContainsKey("文件工具")&&navigation.ContainsKey("达芬奇")&&!navigation.ContainsKey("文件夹同步"),"module navigation hierarchy");
            Check(!pages["首页"].Controls.Cast<Control>().SelectMany(Descendants).Any(c=>c is SoftButton),"home quick actions removed");
            Check(statusLabel.Text=="","no startup footer remark");
            string mixed=Path.Combine(folder,"中文 日志目录").Replace('\\','/');string prepared=FolderLauncher.Prepare(mixed);Check(Directory.Exists(prepared)&&!prepared.Contains("/"),"normalized directory path with spaces and Chinese");
            Navigate("首页");CaptureWindow(this,Path.Combine(folder,"01-home.png"));
            var sample=new object[]{Data.Map("id","sample10","index",1,"name","10","folder","Master / 精剪","tracks",1,"outputName","10"),Data.Map("id","sample2","index",3,"name","2","folder","Master / 精剪","tracks",1,"outputName","2"),Data.Map("id","sample3","index",2,"name","0000","folder","Master / 模板","tracks",0,"outputName","0000")};
            var state=Data.Map("connected",true,"projectId","test-project","projectName","界面测试项目","timelines",sample,"folders",new[]{Data.Map("id","folder1","path","Master"),Data.Map("id","folder2","path","Master / 精剪")},"presets",new[]{"成片渲染","成片渲染720竖屏","成片渲染无字幕"},"sync",Data.Map("state","stopped","message","未启动","rows",new object[0]));
            ApplySnapshot(state);Check(TimelineGrid.Rows.Count==3,"timeline count");Check(((Timeline)TimelineGrid.Rows[1].Tag).Name=="2","natural numeric sorting");
            Check(FolderFilter.Text=="全部文件夹","folder selector default");
            var monitoring=Data.Map("state","running","checking",false,"message","自动监控中，等待下次检查","rows",new object[0]);
            var syncReply=new TaskCompletionSource<object>();
            var starting=RunCommand("sync_start",Data.Map(),false,()=>syncReply.Task);
            Check(syncMessage.Text=="正在启动自动同步…"&&!syncStart.Enabled&&!syncNow.Enabled&&!syncStop.Enabled&&!syncBrowse.Enabled,
                "sync feedback and controls update before backend acknowledgement");
            UpdateSync(Data.Get(state,"sync"));
            Check(syncMessage.Text=="正在启动自动同步…"&&!progress.Visible,"stale idle poll cannot replace pending state and no fake percentage is shown");
            var duplicate=await RunCommand("sync_now",Data.Map(),false,()=>{throw new Exception("duplicate reached backend");});
            Check(duplicate==null&&statusLabel.Text=="","duplicate sync click does not replace pending feedback");
            syncReply.SetResult(Data.Map("sync",monitoring,"message","同步已启动"));
            await starting;
            Check(syncMessage.Text=="自动监控中，等待下次检查"&&syncStop.Enabled&&!syncStart.Enabled,"acknowledgement updates sync state before restoring controls");
            syncReply=new TaskCompletionSource<object>();
            var stopping=RunCommand("sync_stop",Data.Map(),false,()=>syncReply.Task);
            Check(syncMessage.Text=="正在停止同步…"&&!syncStop.Enabled,"stop feedback appears immediately");
            syncReply.SetException(new InvalidOperationException("测试同步错误"));
            await stopping;
            Check(syncStop.Enabled&&syncMessage.Text=="自动监控中，等待下次检查"&&statusLabel.Text=="测试同步错误","failed stop restores current state and allows retry");
            SetStatus("");
            UpdateSync(monitoring);UpdateStatus(Data.Map("connected",true,"sync",monitoring));
            Check(syncStop.Enabled&&!syncStart.Enabled&&tray.Text.Contains("等待变化"),"idle monitoring remains stoppable and displays waiting");
            Data.Obj(monitoring)["checking"]=true;UpdateStatus(Data.Map("connected",true,"sync",monitoring));Check(tray.Text.Contains("正在检查文件夹"),"active scan displays checking");
            UpdateSync(monitoring);Check(timer.Interval==250,"active synchronization continues at 250ms without overlapping requests");
            var syncRows=Enumerable.Range(0,1000).Select(index=>(object)Data.Map("kind","素材","path","folder/"+index+".mp4","target","Master / source","status","已存在")).ToArray();
            Data.Obj(monitoring)["rows"]=syncRows.Take(500).ToArray();UpdateSync(monitoring);var retained=syncGrid.Rows[0];
            Data.Obj(monitoring)["rows"]=syncRows;UpdateSync(monitoring);Check(syncGrid.Rows.Count==1000&&Object.ReferenceEquals(retained,syncGrid.Rows[0])&&syncGrid.Rows[999].Height==syncGrid.RowTemplate.Height,"growing synchronization list appends rows without replacing existing rows or changing height");
            Data.Obj(syncRows[0])["status"]="文件已修改";UpdateSync(monitoring);Check(Convert.ToString(syncGrid.Rows[0].Cells[3].Value)=="文件已修改","changed sync statuses replace stale table values");
            Check(syncGrid.VirtualMode&&Object.ReferenceEquals(retained,syncGrid.Rows[0]),"status-only update retains the virtual sync row");
            UpdateSync(Data.Map("state","running","rowsOmitted",true,"message","后台同步"));Check(syncGrid.RowCount==1000&&Convert.ToString(syncGrid.Rows[0].Cells[3].Value)=="文件已修改","background polls keep loaded details until a full refresh");
            Data.Obj(monitoring)["rows"]=syncRows.Skip(990).ToArray();UpdateSync(monitoring);Check(syncGrid.RowCount==10&&Convert.ToString(syncGrid.Rows[9].Cells[1].Value)=="folder/999.mp4","a smaller sync snapshot replaces retained values and drops obsolete rows");
            UpdateSync(Data.Get(state,"sync"));UpdateStatus(state);Check(timer.Interval==1000&&syncGrid.Rows.Count==0,"idle synchronization restores one-second polling and clears rows");
            SetChecked(0,true);SetChecked(1,true);Check(Chosen().Count==2,"native checkbox selection");
            Navigate("达芬奇");SelectResolveView("时间线");Check(FolderFilter.Parent is RoundedInputFrame&&Search.Parent is RoundedInputFrame,"rounded timeline inputs");Check(scriptOverlayBtn!=null&&scriptOverlayBtn.Visible,"script overlay entry button visible");Check(scriptOverlayBtn.Parent!=null&&scriptOverlayBtn.Parent.Parent is SplitToolbarPanel,"script overlay button in top resolve toolbar");CheckScriptOverlayUi(folder);CaptureWindow(this,Path.Combine(folder,"02-timelines.png"));
            Check(TimelineGrid is RoundedGrid&&TimelineGrid.Region!=null&&!TimelineGrid.Region.IsVisible(0,0),"timeline grid actual rounded region");CheckComboPopup(FolderFilter);
            foreach(var p in Palette.All){CurrentPalette=p;ApplyTheme();CheckSoftCheckBoxPalette(p);Check(Descendants(this).OfType<CheckBox>().All(c=>c is SoftCheckBox&&((SoftCheckBox)c).Palette==p),"checkbox controls use shared theme");Check(Descendants(this).OfType<SoftCheckBox>().Where(c=>c.AutoSize).All(c=>c.Width>=c.GetPreferredSize(Size.Empty).Width),"automatic checkbox widths fit their complete labels");Check(TimelineGrid.DefaultCellStyle.BackColor==p.Surface,"theme grid colors");CheckComboPopup(FolderFilter);}
            CurrentPalette=Palette.Find("浅樱粉");ApplyTheme();CaptureWindow(this,Path.Combine(folder,"03-pink.png"));
            using(var dialog=CreateManagementDialog()){
                dialog.Show(this);
                var operation=(ComboBox)dialog.Controls.Find("ManagementOperation",true)[0];
                Check(operation.SelectedIndex==1,"management defaults to copy");
                operation.SelectedIndex=0;
                var start=(NumericUpDown)dialog.Controls.Find("RenameStart",true)[0];start.Value=293;
                var preview=(DataGridView)dialog.Controls.Find("RenamePreview",true)[0];Check(Convert.ToString(preview.Rows[0].Cells[3].Value)=="293","live rename preview");Check(Convert.ToString(preview.Rows[1].Cells[3].Value)=="294","sequential rename preview");CaptureWindow(dialog,Path.Combine(folder,"04-rename.png"));
                CheckDialogCorners(dialog);
                operation.SelectedIndex=1;Check(preview.Rows.Count==10,"copy count preview");Check(Convert.ToString(preview.Rows[9].Cells[3].Value)=="302","copy numbering preview");CaptureWindow(dialog,Path.Combine(folder,"05-copy.png"));
                var episodes=(TextBox)dialog.Controls.Find("CopyEpisodes",true)[0];
                episodes.Text="1-10 20-30";
                Check(preview.RowCount==21&&Convert.ToString(preview.Rows[10].Cells[3].Value)=="20"&&!start.Enabled,"copy ranges skip gaps");
                episodes.Text="1-2.4-5";
                Check(preview.RowCount==4&&Convert.ToString(preview.Rows[2].Cells[3].Value)=="4","dot-separated copy ranges");
                CaptureWindow(dialog,Path.Combine(folder,"05-copy-episodes.png"));dialog.Close();
            }
            using(var dialog=CreateTrackDialog()){dialog.Show(this);CheckDialogCorners(dialog);CaptureWindow(dialog,Path.Combine(folder,"06-tracks.png"));dialog.Close();}
            using(var dialog=CreateRenderDialog()){dialog.Show(this);CheckDialogCorners(dialog);CaptureWindow(dialog,Path.Combine(folder,"07-render.png"));dialog.Close();}
            CheckRenderConfirmation(folder);
            using(var dialog=CreateExportDialog()){dialog.Show(this);CheckDialogCorners(dialog);CaptureWindow(dialog,Path.Combine(folder,"08-export.png"));dialog.Close();}
            using(var dialog=CreateDeliveryDialog()){
                dialog.Show(this);
                var grid=(DataGridView)dialog.Controls.Find("DeliveryGrid",true).Single();
                var dual=(CheckBox)dialog.Controls.Find("DeliveryDual",true).Single();dual.Checked=true;
                Check(grid.Rows.Count==7&&grid.Columns["second"].Visible,"delivery includes both destination columns and all export types");
                dialog.Size=dialog.MinimumSize;CaptureWindow(dialog,Path.Combine(folder,"08-delivery.png"));dialog.Close();
            }
            Navigate("达芬奇");SelectResolveView("文件夹同步");Check(resolvePages["文件夹同步"].Parent==resolveContent,"sync nested in Resolve module");Check(syncSource.Parent is RoundedInputFrame&&syncTarget.Parent is RoundedInputFrame,"rounded sync inputs");CaptureWindow(this,Path.Combine(folder,"09-sync.png"));
#if RECORDING
            Navigate("录屏");CaptureWindow(this,Path.Combine(folder,"11-recording.png"));
            CheckFloatingWindowUi(folder);
            using(var keysDialog=new CaptureHotkeyDialog(this,CurrentPalette,captureStartKey,capturePauseKey,TryApplyCaptureKeys)){
                keysDialog.Show(this);CheckDialogCorners(keysDialog);var input=(TextBox)keysDialog.Controls.Find("CaptureStartKey",true)[0];
                var command=typeof(CaptureKeyBox).GetMethod("ProcessCmdKey",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
                var args=new object[]{Message.Create(input.Handle,0x0100,IntPtr.Zero,IntPtr.Zero),Keys.Control|Keys.Alt|Keys.F7};command.Invoke(input,args);
                Check(input.Text=="Ctrl+Alt+F7","hotkey input captures command-key combinations");CaptureWindow(keysDialog,Path.Combine(folder,"custom-hotkeys.png"));keysDialog.Close();
            }
            foreach(var palette in Palette.All){using(var dialog=new CaptureHotkeyDialog(this,palette,captureStartKey,capturePauseKey,TryApplyCaptureKeys)){dialog.Show(this);Application.DoEvents();CheckDialogCorners(dialog);dialog.Close();}}
#endif
            SetSyncSources(new[]{@"C:\素材甲",@"D:\素材乙"});Check(syncSource.ReadOnly&&syncSources.Count==2&&syncSource.Text.Contains("2 个"),"multi-folder source summary");
            var syncFolders=new[]{new MediaFolder{Id="root",Path="Master"},new MediaFolder{Id="generated",Path="Master / 生成素材"},new MediaFolder{Id="recordings",Path="Master / 录屏素材"}};
            foreach(var palette in Palette.All){using(var dialog=new SyncSourcesDialog(this,palette,syncSources,syncFolders)){
                dialog.Show(this);Application.DoEvents();CheckDialogCorners(dialog);
                var grid=(DataGridView)dialog.Controls.Find("SyncSourcesGrid",true)[0];var destination=(ComboBox)dialog.Controls.Find("SyncSourceDestination",true)[0];var apply=(SoftButton)dialog.Controls.Find("ApplySyncDestination",true)[0];
                grid.ClearSelection();grid.Rows[0].Selected=true;destination.SelectedIndex=2;apply.PerformClick();
                Check(dialog.Targets[SyncSources.Key(syncSources[0])]=="generated"&&!dialog.Targets.ContainsKey(SyncSources.Key(syncSources[1])),"source target applies only to selected row");
                grid.ClearSelection();grid.Rows[1].Selected=true;destination.SelectedIndex=3;apply.PerformClick();
                Check(dialog.Targets[SyncSources.Key(syncSources[1])]=="recordings","second source retains independent target");
                CaptureWindow(dialog,Path.Combine(folder,"sync-sources-"+palette.Name+".png"));
                dialog.Size=dialog.MinimumSize;Application.DoEvents();Check(apply.Right<=apply.Parent.ClientSize.Width&&grid.Height>100,"mapping controls fit minimum dialog");
                CaptureWindow(dialog,Path.Combine(folder,"sync-sources-min-"+palette.Name+".png"));
                grid.SelectAll();destination.SelectedIndex=0;apply.PerformClick();Check(dialog.Targets.Count==0,"common destination restores selected sources");dialog.Close();
            }}
            Navigate("设置");
            Check(importKeyLabel.Text!="","import shortcut label initialized");
            foreach(var palette in Palette.All){using(var dialog=new ImportShortcutDialog(this,palette,Keys.Control|Keys.Alt|Keys.D,ApplyImportShortcut)){
                dialog.Show(this);Application.DoEvents();CheckDialogCorners(dialog);
                var input=Descendants(dialog).OfType<ImportKeyBox>().Single();
                var command=typeof(ImportKeyBox).GetMethod("ProcessCmdKey",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);
                command.Invoke(input,new object[]{Message.Create(input.Handle,0x0100,IntPtr.Zero,IntPtr.Zero),Keys.Control|Keys.Alt|Keys.F6});
                Check(input.Text==ImportHotkey.Describe(Keys.Control|Keys.Alt|Keys.F6),"import shortcut captures custom combination");
                if(palette.Name=="浅樱粉")CaptureWindow(dialog,Path.Combine(folder,"import-shortcut-dialog.png"));dialog.Close();
            }}
            var note=(Label)Controls.Find("SettingsNote",true)[0];Check(note.ClientSize.Height-note.Padding.Vertical>=note.Font.Height*2,"settings note fits both lines");CaptureWindow(this,Path.Combine(folder,"10-settings.png"));
            foreach(var combo in Descendants(pages["设置"]).OfType<ComboBox>())CheckComboPopup(combo);
            Check(Palette.All.Length==5&&Palette.All.Select(p=>p.Name).SequenceEqual(new[]{"曜石黑","纯净白","雾霭蓝","浅樱粉","浅薄荷"}),"five themes configured");
            Check(Palette.Find("石墨灰").Name=="浅樱粉"&&Palette.Find("香草暖咖").Name=="浅樱粉"&&Palette.Find("达芬奇经典").Name=="浅樱粉","removed themes fall back to pink");
            Preferences.Theme="石墨灰";Preferences.Save();Check(Settings.Load().Theme=="浅樱粉","removed saved theme loads pink default");
            var themeSelector=Descendants(pages["设置"]).OfType<ComboBox>().Single(c=>c.Items.Contains("浅樱粉"));
            Check(themeSelector.Items.Count==5&&themeSelector.Items.Cast<object>().Select(x=>x.ToString()).SequenceEqual(new[]{"曜石黑","纯净白","雾霭蓝","浅樱粉","浅薄荷"}),"settings theme dropdown lists five themes");
            CheckJianyingPreview(folder);Navigate("设置");
            int caption;int hr=WindowChrome.DwmGetWindowAttribute(Handle,35,out caption,4);if(hr==0)Check(caption==WindowChrome.ColorRef(CurrentPalette.Background),"caption follows palette");
            Preferences.Theme="浅薄荷";Preferences.Save();Check(Settings.Load().Theme=="浅薄荷","settings persistence");
            var many=new System.Collections.Generic.List<object>();for(int i=0;i<60;i++)many.Add(Data.Map("id","scroll"+i,"index",i+1,"name",i.ToString("000"),"folder","Master / 精剪","tracks",1,"outputName",i.ToString("000")));
            var scrolling=Data.Obj(state);scrolling["timelines"]=many.ToArray();ApplySnapshot(scrolling);Navigate("达芬奇");SelectResolveView("时间线");Application.DoEvents();
            TimelineGrid.Refresh();((RoundedGrid)TimelineGrid).UpdateThumb();var scroll=TimelineGrid.Controls.OfType<GridScrollThumb>().Single();Check(scroll.Visible,"themed scrollbar visible for many rows: rows="+TimelineGrid.Rows.Count+", size="+TimelineGrid.Size+", controls="+String.Join(";",TimelineGrid.Controls.Cast<Control>().Select(c=>c.GetType().Name+":"+c.Visible+":"+c.Bounds)));scroll.VerifyScroll();
            foreach(var p in Palette.All){CurrentPalette=p;ApplyTheme();CaptureWindow(this,Path.Combine(folder,"scroll-"+p.Name+".png"));}
            CurrentPalette=Palette.Find("浅樱粉");ApplyTheme();
            CheckMinimumNoOverflow(folder);
            var changed=Data.Obj(state);changed["projectId"]="different-project";changed["projectName"]="另一个项目";changed["timelines"]=new object[0];ApplySnapshot(changed);Check(Timelines.Count==0&&CurrentId=="different-project","project switch refresh");
            Close();Check(!IsDisposed&&!Visible&&timer.Enabled,"close hides while dispatcher remains alive");Restore();Check(Visible,"restore hidden standalone window");
            testMode=false;WindowState=FormWindowState.Minimized;Check(Visible&&ShowInTaskbar&&WindowState==FormWindowState.Minimized&&timer.Enabled,"minimize stays on taskbar");Restore();testMode=true;
        }
        void CheckMinimumNoOverflow(string folder){
            var prevSize=Size;
            try{
                Size=MinimumSize;Application.DoEvents();
                Check(connectionBadge!=null&&connectionBadge.Visible&&connectionBadge.Right<=connectionBadge.Parent.ClientSize.Width,"header connection badge fits minimum window");
                foreach(var view in new[]{"时间线","文件夹同步","星酱联动"}){
                    Navigate("达芬奇");SelectResolveView(view);resolveContent.Finish();Application.DoEvents();
                    foreach(var ctl in Descendants(pages["达芬奇"])){
                        if(!ctl.Visible||ctl.Parent==null||ctl.Parent is RoundedInputFrame||ctl.Parent is RoundedTextArea)continue;
                        if(ctl is SoftButton||ctl is RoundedInputFrame||ctl is StatusBadge){
                            Check(ctl.Right<=ctl.Parent.ClientSize.Width+1&&ctl.Bottom<=ctl.Parent.ClientSize.Height+1,"no overflow in Resolve/"+view+": "+ctl.GetType().Name+" ("+ctl.Text+")");
                        }
                    }
                    CaptureWindow(this,Path.Combine(folder,"resolve-min-"+view+".png"));
                }
                foreach(var tab in new[]{"设置","文件工具"}){
                    Navigate(tab);content.Finish();Application.DoEvents();
                    foreach(var ctl in Descendants(pages[tab])){
                        if(!ctl.Visible||ctl.Parent==null||ctl.Parent is RoundedInputFrame||ctl.Parent is RoundedTextArea)continue;
                        if(ctl is SoftButton||ctl is RoundedInputFrame||ctl is StatusBadge){
                            Check(ctl.Right<=ctl.Parent.ClientSize.Width+1,"no overflow in "+tab+": "+ctl.GetType().Name+" ("+ctl.Text+")");
                        }
                    }
                }
#if RECORDING
                Navigate("录屏");content.Finish();Application.DoEvents();
                foreach(var ctl in Descendants(pages["录屏"])){
                    if(!ctl.Visible||ctl.Parent==null||ctl.Parent is RoundedInputFrame||ctl.Parent is RoundedTextArea)continue;
                    if(ctl is SoftButton||ctl is RoundedInputFrame){
                        Check(ctl.Right<=ctl.Parent.ClientSize.Width+1,"no overflow in 录屏: "+ctl.GetType().Name+" ("+ctl.Text+")");
                    }
                }
                CaptureWindow(this,Path.Combine(folder,"recording-min.png"));
#endif
                Navigate("达芬奇");SelectResolveView("时间线");resolveContent.Finish();
            }finally{Size=prevSize;Application.DoEvents();}
        }
        static void CheckSoftCheckBoxPalette(Palette palette){
            using(var check=new SoftCheckBox{Text="主题选项",Checked=true,Size=new Size(180,32)}){
                palette.Apply(check);check.CreateControl();
                Func<Color,int> pixels=color=>{int count=0;using(var bitmap=new Bitmap(check.Width,check.Height)){check.DrawToBitmap(bitmap,new Rectangle(Point.Empty,check.Size));for(int y=0;y<bitmap.Height;y++)for(int x=0;x<bitmap.Width;x++)if(bitmap.GetPixel(x,y).ToArgb()==color.ToArgb())count++;}return count;};
                int selected=pixels(palette.Accent);Check(selected>30,"checked glyph uses palette accent: "+palette.Name);
                check.Checked=false;Check(pixels(palette.Accent)<selected,"unchecked glyph clears accent fill: "+palette.Name);
                typeof(CheckBox).GetMethod("OnClick",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(check,new object[]{EventArgs.Empty});Check(check.Checked,"themed checkbox retains native toggling");
                check.Enabled=false;Check(pixels(palette.Selection)>30,"disabled checked glyph uses muted theme fill: "+palette.Name);
            }
        }
        void CheckJianyingPreview(string folder){
            string fixture=Path.Combine(folder,"jianying-fixture"),media=Path.Combine(fixture,"素材"),texts=Path.Combine(fixture,"文稿"),output=Path.Combine(fixture,"输出");
            Directory.CreateDirectory(media);Directory.CreateDirectory(texts);
            File.WriteAllText(Path.Combine(media,"167.mp4"),"mock media");File.WriteAllText(Path.Combine(media,"293.mp4"),"mock media");File.WriteAllText(Path.Combine(texts,"第167集.md"),"测试台词");
            Navigate("剪映");jianyingSource.Text=media;jianyingManuscripts.Text=texts;jianyingOutput.Text=output;jianyingMode.SelectedIndex=1;ScanJianyingJobs();
            Check(jianyingJobs.Rows.Count==2,"Jianying media preview");Check(Convert.ToString(jianyingJobs.Rows[0].Cells[2].Value)=="第167集.md","Jianying episode alias pairing");
            Check(Convert.ToString(jianyingJobs.Rows[1].Cells[4].Value)=="缺少对应文稿","Jianying missing manuscript visible");Check(!Convert.ToBoolean(jianyingJobs.Rows[1].Cells[0].Value),"missing manuscript unchecked");Check(!Directory.Exists(output),"Jianying scan never creates exports");
            Check(!jianyingBackgroundRecognition.Checked,"Jianying background recognition is opt-in");
            Check(jianyingAutoStart.Checked,"Jianying automatic launch is enabled by default");
            jianyingAutoStart.Checked=false;
            Check(jianyingJobs.Rows.Count==2&&jianyingWorkspace==null,"changing launch preference preserves scan");
            jianyingAutoStart.Checked=true;
            Check(!jianyingRetry.Visible&&!jianyingRetry.Enabled,"Jianying retry appears beside the error when needed");
            var savedFolders=Settings.Load();
            Check(savedFolders.JianyingSource==media&&savedFolders.JianyingManuscripts==texts&&savedFolders.JianyingOutput==output,"all three subtitle folders persist independently");
            jianyingBackgroundRecognition.Checked=true;
            Check(jianyingJobs.Rows.Count==2&&!Directory.Exists(output)&&jianyingWorkspace==null,"Jianying background option does not operate drafts or create outputs");
            foreach(var palette in Palette.All){
                CurrentPalette=palette;ApplyTheme();Check(jianyingJobs.DefaultCellStyle.BackColor==palette.Surface,"Jianying theme grid");CheckComboPopup(jianyingMode);
                Check(jianyingBackgroundRecognition.Palette==palette,"Jianying background checkbox uses theme");
                Check(jianyingAutoStart.Palette==palette,"Jianying launch option uses current theme");
                Check(jianyingBackgroundRecognition.Width>=jianyingBackgroundRecognition.GetPreferredSize(Size.Empty).Width,"Jianying background checkbox label fits");
                var hintSize=TextRenderer.MeasureText(jianyingBackgroundHint.Text,jianyingBackgroundHint.Font,new Size(jianyingBackgroundHint.Width,Int32.MaxValue),TextFormatFlags.WordBreak);
                Check(hintSize.Height<=jianyingBackgroundHint.Height,"Jianying background limitations fit");
                CaptureWindow(this,Path.Combine(folder,"jianying-"+palette.Name+".png"));
            }
            var normalJianyingSize=Size;
            try{
                Size=MinimumSize;Application.DoEvents();
                var hintSize=TextRenderer.MeasureText(jianyingBackgroundHint.Text,jianyingBackgroundHint.Font,new Size(jianyingBackgroundHint.Width,Int32.MaxValue),TextFormatFlags.WordBreak);
                Check(jianyingAutoStart.Left>=jianyingBackgroundRecognition.Right&&jianyingAutoStart.Right<=jianyingAutoStart.Parent.ClientSize.Width&&jianyingAutoStart.Width>=jianyingAutoStart.GetPreferredSize(Size.Empty).Width,"Jianying launch option fits minimum window");
                Check(hintSize.Height<=jianyingBackgroundHint.Height,"Jianying background limitations fit minimum window width");
                Check(jianyingJobs.Height>=jianyingJobs.ColumnHeadersHeight+jianyingJobs.RowTemplate.Height,"Jianying minimum window retains a task row");
                ShowJianyingRetry("重试当前步骤");Application.DoEvents();
                Check(jianyingRetry.Visible&&jianyingRetry.Enabled&&jianyingRetry.Primary&&jianyingRetry.Parent==jianyingMessage.Parent&&jianyingRetry.Parent.ClientRectangle.Contains(jianyingRetry.Bounds),"Jianying retry fits beside the minimum window status");
                ShowJianyingRetry(null);
                pages["剪映"].ScrollControlIntoView(jianyingMessage);Application.DoEvents();
                Check(pages["剪映"].RectangleToClient(jianyingMessage.RectangleToScreen(jianyingMessage.ClientRectangle)).Bottom<=pages["剪映"].ClientSize.Height,"Jianying minimum window can reach progress text");
                CaptureWindow(this,Path.Combine(folder,"jianying-minimum.png"));
            }finally{Size=normalJianyingSize;pages["剪映"].AutoScrollPosition=Point.Empty;Application.DoEvents();}
            try{
                jianyingRunning=true;SetJianyingInputsEnabled(false);Check(!jianyingBackgroundRecognition.Enabled,"Jianying background choice locked during batch");
                Check(!jianyingAutoStart.Enabled,"Jianying launch choice locked during batch");
                jianyingTotal=3;jianyingCompleted=1;jianyingCurrentIndex=2;jianyingCurrentFile="168.mp4";jianyingStarted=DateTime.Now.AddSeconds(-25);jianyingProgress.Visible=true;
                ReportJianying("复制回读，核对文稿完整内容");jianyingStepStarted=DateTime.Now.AddSeconds(-7);RefreshJianyingProgress();
                Check(jianyingProgress.Value==33&&jianyingMessage.Text.Contains("1 / 3")&&jianyingMessage.Text.Contains("第 2 个：168.mp4")&&jianyingMessage.Text.Contains("本步骤 7 秒"),"Jianying batch counts filename step elapsed");
                Check(jianyingMessage.Text.Contains("当前需保持剪映前台")&&!jianyingMessage.Text.Contains("现在可切出"),"Jianying checked option alone never promises background input");
                Check(JianyingInteractionHint(true).Contains("现在可切出")&&JianyingInteractionHint(true).Contains("不能最小化")&&JianyingInteractionHint(true).Contains("不能锁屏")&&JianyingInteractionHint(true).Contains("回到剪映"),"Jianying read-only phase explains return and capture limits");
                foreach(var palette in Palette.All){CurrentPalette=palette;ApplyTheme();CaptureWindow(this,Path.Combine(folder,"jianying-progress-"+palette.Name+".png"));Check(jianyingProgress.Palette==palette,"Jianying progress theme");Check(jianyingMessage.Height-jianyingMessage.Padding.Vertical>=jianyingMessage.Font.Height*3,"three progress lines fit");}
                jianyingCompleted=3;ReportJianying("完成");Check(jianyingProgress.Value==100,"Jianying progress only reaches 100 after all jobs complete");
            }finally{jianyingRunning=false;SetJianyingInputsEnabled(true);jianyingProgress.Visible=false;jianyingBackgroundRecognition.Checked=false;}
            Check(jianyingBackgroundRecognition.Enabled&&!Directory.Exists(output),"Jianying background option restored without export writes");
            jianyingMode.SelectedIndex=0;Check(!jianyingManuscripts.Enabled&&!jianyingPickManuscripts.Enabled&&jianyingJobs.Rows.Count==0,"Jianying mode clears stale preview");ScanJianyingJobs();Check(jianyingJobs.Rows.Cast<DataGridViewRow>().All(r=>Convert.ToString(r.Cells[4].Value)=="可处理"),"speech mode needs no manuscript");
            jianyingSource.Text+="x";Check(jianyingJobs.Rows.Count==0,"Jianying path edit clears stale preview");
        }
        static void CheckComboPopup(ComboBox combo){
            if(!combo.Visible||!combo.Enabled||combo.Items.Count==0)return;int before=combo.SelectedIndex;
            combo.DroppedDown=true;Application.DoEvents();Check(combo is SoftComboBox&&((SoftComboBox)combo).PopupRounded,"dropdown actual native rounded region");Check(((SoftComboBox)combo).PopupBorderless,"dropdown native border and sunken edges removed");combo.DroppedDown=false;Application.DoEvents();Check(combo.SelectedIndex==before,"rounding preserves dropdown selection");
        }
        void CheckDialogCorners(Form dialog){
            Check(dialog.ShowIcon&&dialog.Icon!=null,"dialog has application icon: "+dialog.Text);
            using(var expected=Icon.ToBitmap())using(var actual=dialog.Icon.ToBitmap()){
                Check(expected.Size==actual.Size,"dialog icon size: "+dialog.Text);
                for(int y=0;y<expected.Height;y++)for(int x=0;x<expected.Width;x++)Check(expected.GetPixel(x,y)==actual.GetPixel(x,y),"dialog uses application icon: "+dialog.Text);
            }
            var themed=dialog as ThemedForm;Check(themed!=null&&themed.WindowPalette!=null,"dialog uses window theme: "+dialog.Text);
            foreach(var attribute in new[]{35,36,34}){
                int actual;int hr=WindowChrome.DwmGetWindowAttribute(dialog.Handle,attribute,out actual,4);
                Color expected=attribute==35?themed.WindowPalette.Background:attribute==36?themed.WindowPalette.Text:themed.WindowPalette.Line;
                if(hr==0)Check(actual==WindowChrome.ColorRef(expected),"dialog native chrome matches palette: "+dialog.Text+" / "+attribute);
            }
            foreach(var grid in Descendants(dialog).OfType<DataGridView>())Check(grid is RoundedGrid&&grid.Region!=null&&!grid.Region.IsVisible(0,0),"management grid rounded region");
            foreach(var combo in Descendants(dialog).OfType<ComboBox>())CheckComboPopup(combo);
        }
        void CheckScriptOverlayUi(string folder){
            Preferences.ScriptOverlayExcludeCapture=true;
            var hud=scriptOverlayForm=new ScriptOverlayForm(Preferences,CurrentPalette,Icon,true,SyncScriptOverlayState,restoreLastScript:false,offlineLayout:true);
            var doc=ScriptParser.ParseLines(new[]{
                "第1集",
                "Perla（OS）：我叫Perla……",
                "Perla （OS）: I'm Perla...",
                "Javier：（电话音）老大，怎么半天联系不上你？",
                "Javier: （电话音） Boss, why couldn't I reach you for so long?"
            },"smoke-script.docx");
            hud.LoadParsedDocument(doc,"第1集",false);
            hud.ShowOverlay();Application.DoEvents();
            Check(hud.HideFromCapture,"overlay capture exclusion enabled");
            hud.SetClickThrough(true);
            scriptOverlayBtn.ContextMenuStrip.Items[0].PerformClick();Application.DoEvents();
            Check(!hud.HideFromCapture&&!Preferences.ScriptOverlayExcludeCapture&&!hud.ClickThrough&&Screen.FromControl(scriptOverlayBtn).WorkingArea.Contains(hud.Location),"remote overlay recovery");
            Check(hud.Visible&&scriptOverlayBtn.Active&&scriptOverlayBtn.Navigation,"script overlay toggles active nav button");
            Check(hud.HitTestResizeBorder(new Point(2,hud.Height/2))==10,"HUD left edge resize hit test");
            Check(hud.HitTestResizeBorder(new Point(hud.Width-2,hud.Height/2))==11,"HUD right edge resize hit test");
            Check(hud.HitTestResizeBorder(new Point(hud.Width-4,hud.Height-4))==17,"HUD bottom-right corner resize hit test");
            int widened=hud.MinimumSize.Width+140;
            hud.Width=widened;Application.DoEvents();
            hud.ApplyMonitorStatus(new ScriptOcrStatus{State=ScriptWatchState.Matched,OcrText="我叫Perla",Match=ScriptFuzzyMatcher.Match("我叫Perla",doc.Lines,"第1集")});
            Application.DoEvents();
            int compactHeight=hud.Height;
            Check(!hud.TranslationVisible&&hud.Width==widened,"Chinese OCR hides translation area while keeping custom width");
            CaptureWindow(hud,Path.Combine(folder,"script-hud-zh.png"));
            hud.ApplyMonitorStatus(new ScriptOcrStatus{State=ScriptWatchState.Matched,OcrText="I'm Perla",Match=ScriptFuzzyMatcher.Match("I'm Perla",doc.Lines,"第1集")});
            Application.DoEvents();
            int enHeight=hud.Height;
            Check(hud.TranslationVisible&&hud.Height>compactHeight&&hud.Width==widened,"English OCR expands translation area while keeping custom width");
            CaptureWindow(hud,Path.Combine(folder,"script-hud-en.png"));

            // Bilingual mode + Focus mode (shrinkable to subtitle width + auto word-wrap)
            hud.SetBilingualMode(true);
            hud.ApplyMonitorStatus(new ScriptOcrStatus{State=ScriptWatchState.Matched,OcrText="老大，怎么半天联系不上你？",Match=ScriptFuzzyMatcher.Match("老大，怎么半天联系不上你？",doc.Lines,"第1集")});
            Application.DoEvents();
            Check(hud.BilingualDisplay&&hud.TranslationVisible&&hud.Height>enHeight,"bilingual mode displays both Zh and En even on Chinese OCR");
            hud.SetFocusMode(true);
            // Compare the same cue in the same mode. The normal toolbar may occupy two rows.
            hud.Width=UI.Px(hud,540);
            hud.ApplyMonitorStatus(new ScriptOcrStatus{State=ScriptWatchState.Matched,OcrText="Boss, why couldn't I reach you for so long?",Match=ScriptFuzzyMatcher.Match("Boss, why couldn't I reach you for so long?",doc.Lines,"第1集")});
            Application.DoEvents();
            int wideFocusHeight=hud.Height;
            hud.Width=UI.Px(hud,260);
            Application.DoEvents();
            CaptureWindow(hud,Path.Combine(folder,"script-hud-focus.png"));
            Check(hud.FocusMode&&hud.VisibleTopBarControlCountForTest==2,"focus mode keeps only Settings/Close");
            Check(hud.Width==UI.Px(hud,260),"focus mode allows 260 logical pixels");
            Check(hud.TranslationVisible&&hud.Height>wideFocusHeight,"narrow focus mode wraps bilingual lines: "+wideFocusHeight+" to "+hud.Height);
            hud.SetFocusMode(false);
            hud.SetBilingualMode(false);
            Application.DoEvents();
            Check(!hud.FocusMode&&hud.VisibleTopBarControlCountForTest==9&&hud.Width==widened,"exiting focus mode restores full toolbar");

            // Full-episode floating preview window: gap detection + live status sync
            hud.TogglePreviewWindow();
            Application.DoEvents();
            var pv=hud.PreviewWindow;
            foreach(Form window in new Form[]{hud,pv}){
                var audit=Descendants(window).OfType<SoftButton>().Single(x=>x.Text=="核对本集");
                Check(audit.Visible&&audit.Parent.ClientRectangle.Contains(audit.Bounds),"direct subtitle audit entry is visible");
                Check(!audit.Parent.Controls.Cast<Control>().Any(c=>c!=audit&&c.Visible&&c.Bounds.IntersectsWith(audit.Bounds)),"audit entry has its own toolbar space");
            }
            Check(pv.Visible&&pv.FilteredCountForTest>=2,"full-episode preview window opens and lists episode lines");
            Check(pv.VisitedCountForTest==2&&pv.ReviewCount==0,"hidden preview retains both completed lines");
            pv.ClearVisitedMarks();
            pv.ApplyMonitorStatus(new ScriptOcrStatus{State=ScriptWatchState.Matched,OcrText="Boss, why couldn't I reach you?",Match=ScriptFuzzyMatcher.Match("Boss, why couldn't I reach you?",doc.Lines,"第1集")});
            Application.DoEvents();
            Check(pv.VisitedCountForTest==0&&pv.ReviewCount==1&&pv.ActiveLineIndexForTest==doc.Lines[1].LineIndex,"partial line stays active for review");
            const string remaining="for so long?";
            hud.ApplyMonitorStatus(new ScriptOcrStatus{State=ScriptWatchState.Matched,OcrText=remaining,Match=ScriptFuzzyMatcher.Match(remaining,doc.Lines,"第1集")});
            Application.DoEvents();
            Check(pv.VisitedCountForTest==1&&pv.ReviewCount==0&&pv.ActiveLineIndexForTest==doc.Lines[1].LineIndex,"second fragment completes the active line");
            CaptureWindow(pv,Path.Combine(folder,"script-episode-preview.png"));
            hud.TogglePreviewWindow();
            Application.DoEvents();
            Check(!pv.Visible,"full-episode preview window closes independently");

            foreach(var p in Palette.All){hud.Style(p);Application.DoEvents();}
            hud.HideOverlay();Application.DoEvents();
            Check(!hud.Visible&&!scriptOverlayBtn.Active,"script overlay closes cleanly");
        }
        static System.Collections.Generic.IEnumerable<Control> Descendants(Control root){yield return root;foreach(Control child in root.Controls)foreach(var item in Descendants(child))yield return item;}
        internal async Task RunLiveReadOnlySmoke(string output){
            var state=await Backend.Call("snapshot","");Check(Data.Bool(state,"connected"),"Resolve connected");ApplySnapshot(state);Navigate("达芬奇");SelectResolveView("时间线");CaptureWindow(this,Path.Combine(output,"real-project.png"));
            File.WriteAllText(Path.Combine(output,"snapshot.json"),Data.Serialize(state));Check(Owner==null,"independent window owner");await Backend.Stop();
        }
    }
}
