using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        internal void PrepareMediaFixture(){
            ApplySnapshot(Data.Map("connected",true,"projectId","media-fixture","projectName","模拟项目（未连接达芬奇）","timelines",new[]{Data.Map("id","timeline-61","index",1,"name","61","folder","Master","outputName","61","tracks",1),Data.Map("id","timeline-62","index",2,"name","62","folder","Master","outputName","62","tracks",1)},"folders",new[]{Data.Map("id","root","path","Master"),Data.Map("id","music","path","Master / 音乐"),Data.Map("id","sfx","path","Master / 音效")},"presets",new object[0],"sync",Data.Map("state","stopped","rows",new object[0])));
            foreach(var t in Timelines)t.Checked=true;BuildTimelineRows();Navigate("达芬奇");SelectResolveView("时间线");
        }
        internal void RunMediaSmoke(string folder){
            PrepareMediaFixture();
            var tools=Descendants(resolvePages["时间线"]).OfType<SoftButton>().Single(b=>b.Text=="更多工具");
            Check(Descendants(resolvePages["时间线"]).OfType<SoftButton>().Any(b=>b.Text=="素材上轨")&&tools.ContextMenuStrip.Items.ContainsKey("OpenEpisodeDuration"),"overlay is on the toolbar and episode duration is in More Tools");
            var rateFixture=Data.Map("rateMismatch",Data.Map("name","53","path",@"D:\测试\cq-1.mov","sourceFps",30,"timelineFps",24),"completed",2);
            string rateText=OverlayRateMessage(rateFixture);Check(rateText.Contains("30 fps")&&rateText.Contains("24 fps")&&rateText.Contains("本批次剩余")&&rateText.Contains("已完成 2 条"),"rate confirmation names source, target and batch scope");
            Check(OverlayMatching.Candidates("61",new[]{@"D:\超清\061.mp4",@"D:\超清\61.png"}).Length==1,"episode matching and video-only filter");
            Check(OverlayMatching.Candidates("61",new[]{@"D:\超清\61.mp4",@"D:\超清\061.mov"})[0].EndsWith("61.mp4"),"exact filename wins before normalized episode");
            Check(OverlayMatching.Candidates("第61集",new[]{@"D:\超清\61.mp4",@"D:\超清\061.mov"}).Length==2,"ambiguous episodes remain ambiguous");
            Check(OverlayMatching.Candidates("61",new[]{@"D:\超清\文字003.mov",@"D:\超清\61.1.mp4"}).Length==0,"unrelated numbers do not match");
            Check(OverlayMatching.Candidates("61",new[]{@"D:\图片\61.png",@"D:\图片\61.mp4"},true).Single().EndsWith("61.png"),"image mode excludes matching videos");
            Check(AutoImportTarget("music",Folders)=="music"&&AutoImportTarget("sfx",Folders)=="sfx","unique automatic audio folders");
            bool rejected=false;try{AutoImportTarget("music",Folders.Concat(new[]{new MediaFolder{Id="other",Path="Master / 其他 / 音乐"}}));}catch(InvalidOperationException){rejected=true;}Check(rejected,"ambiguous folders refuse automatic import");
            string inputs=Path.Combine(folder,"sequence-inputs-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(inputs);File.WriteAllText(Path.Combine(inputs,"文字10.mov"),"fixture only");File.WriteAllText(Path.Combine(inputs,"文字2.mov"),"fixture only");
            using(var dialog=CreateVideoOverlayDialog()){
                var videoMode=(ComboBox)dialog.Controls.Find("OverlayVideoMode",true)[0];var imageMode=(ComboBox)dialog.Controls.Find("OverlayImageMode",true)[0];var target=(NumericUpDown)dialog.Controls.Find("OverlayVideoTrack",true)[0];
                var options=(SoftButton)dialog.Controls.Find("OverlayTrackSettings",true)[0];
                var preview=(SoftButton)dialog.Controls.Find("OverlayPreview",true)[0];
                dialog.Size=dialog.MinimumSize;dialog.Show(this);Application.DoEvents();
                Check(!videoMode.Visible&&!imageMode.Visible&&!preview.Enabled,"track controls start collapsed and preview waits for matches");
                options.PerformClick();Check(videoMode.Visible&&!imageMode.Visible&&!target.Visible,"expanded track controls show only enabled media and relevant fields");
                Check(videoMode.SelectedIndex==0&&imageMode.SelectedIndex==0&&OverlayMatching.TrackMode(0,false,true)=="first"&&OverlayMatching.TrackMode(0,true,false)=="first","video and image default to first empty above content");
                Check(!target.Enabled,"automatic placement disables explicit track input");videoMode.SelectedIndex=3;Check(target.Enabled&&OverlayMatching.TrackMode(3,false,true)=="track","explicit track remains selectable after adding new option");videoMode.SelectedIndex=2;Check(!target.Enabled&&OverlayMatching.TrackMode(2,false,true)=="new","always new track keeps original behavior");
                Check(OverlayMatching.TrackMode(1,false,true)=="top"&&OverlayMatching.TrackMode(1,true,true)=="above"&&OverlayMatching.TrackMode(1,true,false)=="top","previous automatic modes keep their mappings");
                var directory=(TextBox)dialog.Controls.Find("OverlayDirectory",true)[0];var matching=(ComboBox)dialog.Controls.Find("OverlayMatching",true)[0];var grid=(DataGridView)dialog.Controls.Find("OverlayGrid",true)[0];
                directory.Text=inputs;matching.SelectedIndex=1;WaitForPickerSmoke(()=>matching.Enabled);
                Check(Convert.ToString(grid.Rows[0].Cells[1].Value).EndsWith("文字2.mov")&&Convert.ToString(grid.Rows[1].Cells[1].Value).EndsWith("文字10.mov"),"sequence matching uses numeric filename order");
                Check(preview.Enabled&&!grid.Columns[2].Visible,"complete matches enable preview and unused media column stays hidden");
                directory.Text=Path.Combine(folder,"another-directory");Check(grid.Rows.Cast<DataGridViewRow>().All(r=>Convert.ToString(r.Cells[1].Value)=="未选择"),"directory edits clear stale mappings");
                Check(!preview.Enabled,"invalidated mapping disables preview");
                File.WriteAllText(Path.Combine(inputs,"文字3.mov"),"fixture only");directory.Text=inputs;matching.SelectedIndex=0;WaitForPickerSmoke(()=>matching.Enabled);matching.SelectedIndex=1;WaitForPickerSmoke(()=>matching.Enabled);
                Check(grid.Rows.Cast<DataGridViewRow>().All(r=>Convert.ToString(r.Cells[1].Value)=="未选择"),"sequence count mismatch refuses assignment");
                dialog.Close();
            }
            string pictures=Path.Combine(folder,"image-inputs-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(pictures);File.WriteAllText(Path.Combine(pictures,"61.png"),"matching fixture only");File.WriteAllText(Path.Combine(pictures,"62.jpg"),"matching fixture only");File.WriteAllText(Path.Combine(pictures,"61.mp4"),"matching fixture only");
            using(var dialog=CreateVideoOverlayDialog()){
                var video=(SoftCheckBox)dialog.Controls.Find("OverlayVideo",true)[0];var image=(SoftCheckBox)dialog.Controls.Find("OverlayImage",true)[0];var directory=(TextBox)dialog.Controls.Find("OverlayDirectory",true)[0];var matching=(ComboBox)dialog.Controls.Find("OverlayMatching",true)[0];var grid=(DataGridView)dialog.Controls.Find("OverlayGrid",true)[0];
                File.WriteAllText(Path.Combine(pictures,"62.mp4"),"matching fixture only");image.Checked=true;directory.Text=pictures;matching.SelectedIndex=1;WaitForPickerSmoke(()=>matching.Enabled);
                Check(Convert.ToString(grid.Rows[0].Cells[2].Value).EndsWith("61.png")&&Convert.ToString(grid.Rows[1].Cells[2].Value).EndsWith("62.jpg"),"image sequence mode filters supported pictures");
                Check(video.Checked&&image.Checked&&Convert.ToString(grid.Rows[1].Cells[1].Value).EndsWith("62.mp4"),"videos and images match simultaneously and separately");
                video.Checked=false;Check(Convert.ToString(grid.Rows[0].Cells[1].Value)=="未启用"&&Convert.ToString(grid.Rows[0].Cells[2].Value).EndsWith("61.png"),"image-only mode retains picture mapping");
            }
            foreach(var palette in Palette.All){CurrentPalette=palette;ApplyTheme();
                using(var notification=new ToolboxNotification(palette,"添加到达芬奇音乐","浪漫15（柔和）.MP3\n已添加：模拟项目 / 音乐",5000)){
                    notification.Show();Application.DoEvents();Check(!notification.ShowInTaskbar&&notification.TopMost,"notification lifetime and taskbar behavior");CaptureWindow(notification,Path.Combine(folder,"notification-"+palette.Name+".png"));notification.Close();}
                string longError="片尾副本尚未检测到冻结状态，请核对冻结帧快捷键及副本选择；不会重复发送冻结键，以免取消冻结。\r\n请检查片尾已经生成的副本；本次不会自动重试。";
                using(var notification=new ToolboxNotification(palette,"定格未完成",longError,5000)){
                    notification.Show();Application.DoEvents();Check(notification.Height>148,"long notification grows to fit complete error");CaptureWindow(notification,Path.Combine(folder,"notification-long-"+palette.Name+".png"));notification.Close();}
                int acknowledgements=0;
                using(var notification=new ToolboxNotification(palette,"定格已暂停",longError,15000,"已核对片尾，解除暂停",()=>acknowledgements++)){
                    notification.Show();Application.DoEvents();var action=notification.Controls.OfType<SoftButton>().Single();
                    Check(notification.ClientRectangle.Contains(action.Bounds)&&action.Height>=38,"notice action remains inside window at readable height");
                    CaptureWindow(notification,Path.Combine(folder,"notification-action-"+palette.Name+".png"));action.PerformClick();Check(acknowledgements==1&&!notification.Visible,"review button invokes only acknowledgement once and closes notification");}
                using(var notification=new ToolboxNotification(palette,"长详情",String.Concat(Enumerable.Repeat(longError+"\r\n",40)),5000)){
                    notification.Show();Application.DoEvents();Check(notification.Controls.OfType<RoundedTextArea>().Any(area=>area.Editor.ReadOnly),"very long notification has scrollable read-only details");Check(Screen.FromControl(notification).WorkingArea.Contains(notification.Bounds),"notification remains inside working area");notification.Close();}
                using(var dialog=CreateImportTargetsDialog()){dialog.Show(this);CaptureWindow(dialog,Path.Combine(folder,"targets-"+palette.Name+".png"));dialog.Close();}
                using(var dialog=CreateVideoOverlayDialog()){dialog.Show(this);CaptureWindow(dialog,Path.Combine(folder,"overlay-"+palette.Name+".png"));((SoftCheckBox)dialog.Controls.Find("OverlayImage",true)[0]).Checked=true;CaptureWindow(dialog,Path.Combine(folder,"mixed-overlay-"+palette.Name+".png"));dialog.Close();}
                using(var dialog=CreateVideoOverlayDialog()){
                    dialog.Size=dialog.MinimumSize;dialog.Show(this);dialog.Activate();Application.DoEvents();
                    var directory=(TextBox)dialog.Controls.Find("OverlayDirectory",true)[0];
                    directory.Text=inputs;
                    var markerTab=Descendants(dialog).OfType<SoftButton>().Single(b=>b.Text=="AI 标记");
                    markerTab.PerformClick();Application.DoEvents();
                    var grid=Descendants(dialog).OfType<DataGridView>().Single(g=>g.Visible);
                    var preview=Descendants(dialog).OfType<SoftButton>().Single(b=>b.Text=="检查并预览"&&b.Visible);
                    var apply=Descendants(dialog).OfType<SoftButton>().Single(b=>b.Text=="铺满 AI 标记");
                    Check(grid.Rows.Count==2&&grid.Height>100&&!preview.Enabled&&!apply.Enabled,"Fusion overlay fits minimum size and waits for template selection");
                    CheckDialogCorners(dialog);
                    CaptureWindow(dialog,Path.Combine(folder,"fusion-overlay-"+palette.Name+".png"));
                    Descendants(dialog).OfType<SoftButton>().Single(b=>b.Text=="视频／图片").PerformClick();
                    Check(directory.Visible&&directory.Text==inputs&&!grid.Visible,"switching modes keeps the selected media directory");
                    dialog.Close();
                }
                using(var dialog=CreateOverlayRateConfirmation(rateFixture)){dialog.Show(this);CaptureWindow(dialog,Path.Combine(folder,"rate-confirmation-"+palette.Name+".png"));Check(dialog.CancelButton!=null,"rate dialog has explicit cancellation");dialog.Close();}
                using(var dialog=ExportResultForm.Create(Data.Map("total",9,"complete",0,"incomplete",9,"reportPath",@"D:\导出结果\导出报告_长路径测试.txt"),palette)){dialog.Show(this);CaptureWindow(dialog,Path.Combine(folder,"export-result-"+palette.Name+".png"));dialog.Close();}
                using(var dialog=ExportResultForm.Create(Data.Map("schema",2,"total",10,"complete",0,"review",10,"failed",0,"summary","文件处理无失败；10 条时间线有无独立源文件或未展开内容，依赖待核对","reportPath",@"D:\导出结果\导出报告_依赖核对.txt"),palette)){dialog.Size=dialog.MinimumSize;dialog.Show(this);Check(dialog.Controls[0].Controls.OfType<System.Windows.Forms.Label>().Any(label=>label.Text=="文件处理无失败，部分依赖待核对"),"review-only export is not reported as failure");CaptureWindow(dialog,Path.Combine(folder,"export-review-"+palette.Name+".png"));dialog.Close();}
            }
            Size=MinimumSize;SetStatus("正在复制时间线 5 / 9：57\n素材路径：D:\\长目录\\超清素材\\视频.mov\n详细结果：D:\\导出结果\\导出报告.txt");Application.DoEvents();Check(statusLabel.Height>=Font.Height*3,"footer reserves three complete lines at minimum window size");CaptureWindow(this,Path.Combine(folder,"main-footer.png"));
            File.WriteAllText(Path.Combine(folder,"result.txt"),"PASS: matching, ambiguity, unique audio folders, five-theme notification/target/overlay drawing; simulated data, no Resolve calls");
        }
    }
}
