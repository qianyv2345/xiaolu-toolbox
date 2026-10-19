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
        internal void RunUiSmoke(string folder){
            Check(Owner==null,"standalone window is not owned by Resolve");
            Check(navigation.Count==4&&navigation.ContainsKey("达芬奇模块")&&!navigation.ContainsKey("文件夹同步"),"module navigation hierarchy");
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
            Navigate("达芬奇模块");SelectResolveView("文件夹同步");Check(resolvePages["文件夹同步"].Parent==resolveContent,"sync nested in Resolve module");Check(syncSource.Parent is RoundedInputFrame&&syncTarget.Parent is RoundedInputFrame,"rounded sync inputs");CaptureWindow(this,Path.Combine(folder,"09-sync.png"));Navigate("设置");
            var note=(Label)Controls.Find("SettingsNote",true)[0];Check(note.ClientSize.Height-note.Padding.Vertical>=note.Font.Height*2,"settings note fits both lines");CaptureWindow(this,Path.Combine(folder,"10-settings.png"));
            foreach(var combo in Descendants(pages["设置"]).OfType<ComboBox>())CheckComboPopup(combo);
            CheckJianyingPreview(folder);Navigate("设置");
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
        void CheckJianyingPreview(string folder){
            string fixture=Path.Combine(folder,"jianying-fixture"),media=Path.Combine(fixture,"素材"),texts=Path.Combine(fixture,"文稿"),output=Path.Combine(fixture,"输出");
            Directory.CreateDirectory(media);Directory.CreateDirectory(texts);
            File.WriteAllText(Path.Combine(media,"167.mp4"),"mock media");File.WriteAllText(Path.Combine(media,"293.mp4"),"mock media");File.WriteAllText(Path.Combine(texts,"第167集.md"),"测试台词");
            Navigate("剪映");jianyingSource.Text=media;jianyingManuscripts.Text=texts;jianyingOutput.Text=output;jianyingMode.SelectedIndex=1;ScanJianyingJobs();
            Check(jianyingJobs.Rows.Count==2,"Jianying media preview");Check(Convert.ToString(jianyingJobs.Rows[0].Cells[2].Value)=="第167集.md","Jianying episode alias pairing");
            Check(Convert.ToString(jianyingJobs.Rows[1].Cells[4].Value)=="缺少对应文稿","Jianying missing manuscript visible");Check(!Convert.ToBoolean(jianyingJobs.Rows[1].Cells[0].Value),"missing manuscript unchecked");Check(!Directory.Exists(output),"Jianying scan never creates exports");
            foreach(var palette in Palette.All){CurrentPalette=palette;ApplyTheme();Check(jianyingJobs.DefaultCellStyle.BackColor==palette.Surface,"Jianying theme grid");CheckComboPopup(jianyingMode);CaptureWindow(this,Path.Combine(folder,"jianying-"+palette.Name+".png"));}
            jianyingMode.SelectedIndex=0;Check(!jianyingManuscripts.Enabled&&!jianyingPickManuscripts.Enabled&&jianyingJobs.Rows.Count==0,"Jianying mode clears stale preview");ScanJianyingJobs();Check(jianyingJobs.Rows.Cast<DataGridViewRow>().All(r=>Convert.ToString(r.Cells[4].Value)=="可处理"),"speech mode needs no manuscript");
            jianyingSource.Text+="x";Check(jianyingJobs.Rows.Count==0,"Jianying path edit clears stale preview");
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
        internal async Task RunLiveReadOnlySmoke(string output){
            var state=await Backend.Call("snapshot","");Check(Data.Bool(state,"connected"),"Resolve connected");ApplySnapshot(state);Navigate("达芬奇模块");SelectResolveView("时间线");CaptureWindow(this,Path.Combine(output,"real-project.png"));
            File.WriteAllText(Path.Combine(output,"snapshot.json"),Data.Serialize(state));Check(Owner==null,"independent window owner");await Backend.Stop();
        }
    }
}
