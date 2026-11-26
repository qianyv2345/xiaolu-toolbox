using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        static void WaitForPickerSmoke(Func<bool> ready){
            var wait=System.Diagnostics.Stopwatch.StartNew();
            while(!ready()&&wait.ElapsedMilliseconds<5000){Application.DoEvents();System.Threading.Thread.Sleep(10);}
            Check(ready(),"picker-related operation completed");
        }
        internal void CheckRenderConfirmation(string folder){
            string replacement=Path.Combine(folder,"重选目录");Directory.CreateDirectory(replacement);
            var editConfigs=new[]{Data.Map("preset","相同预设","target",folder),Data.Map("preset","相同预设","target",folder)};
            string chosen=replacement;int picks=0,updates=0;
            using(var confirm=CreateRenderConfirmation(this,"目录编辑测试",new[]{"第1集"},editConfigs,false,(index,path)=>{Check(index==1,"directory update maps to exact configuration row");updates++;},(owner,title,initial)=>{picks++;Check(initial==Data.Text(editConfigs[1],"target"),"picker starts at displayed directory");return chosen;})){
                confirm.Show(this);var grid=(DataGridView)confirm.Controls.Find("RenderConfirmationGrid",true)[0];
                var doubleClick=typeof(DataGridView).GetMethod("OnCellDoubleClick",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
                Action<int,int> click=(column,row)=>doubleClick.Invoke(grid,new object[]{new DataGridViewCellEventArgs(column,row)});
                click(0,1);click(1,-1);Check(picks==0,"only directory cells open folder picker");
                click(1,1);WaitForPickerSmoke(()=>grid.Enabled);Check(updates==1&&Data.Text(editConfigs[1],"target")==replacement&&Data.Text(editConfigs[0],"target")==folder,"directory change updates pending task and only selected duplicate-preset row");
                chosen=null;click(1,1);Check(updates==1&&Convert.ToString(grid.Rows[1].Cells[1].Value)==replacement,"folder picker cancel preserves selected directory");
                chosen=Path.Combine(folder,"missing-directory");click(1,1);WaitForPickerSmoke(()=>grid.Enabled);Check(updates==1&&Data.Text(editConfigs[1],"target")==replacement,"invalid directory cannot replace task path");
                confirm.Close();
            }
            using(var render=CreateRenderDialog()){
                render.Show(this);var grid=(DataGridView)render.Controls.Find("RenderConfigGrid",true)[0];
                foreach(DataGridViewRow row in grid.Rows)row.Cells[0].Value=false;
                grid.Rows[0].Cells[0].Value=true;grid.Rows[0].Cells[2].Value=folder;grid.EndEdit();render.Close();
            }
            var saved=Settings.Load();var configs=Data.Items(Data.Get(saved.Project(CurrentId),"renderConfigs"));
            Check(configs.Any(c=>Data.Bool(c,"checked")&&Data.Text(c,"target")==folder),"render directories and selections survive disk reload");
            Check(Data.Get(saved.Project("different-project"),"renderConfigs")==null,"render configuration belongs to its project");
            foreach(var palette in Palette.All){
                CurrentPalette=palette;
                using(var confirm=CreateRenderConfirmation(this,"测试项目",new[]{"第1集","第2集"},new[]{Data.Map("preset","成片渲染","target",folder),Data.Map("preset","无字幕","target",Path.Combine(folder,"中文 目录"))},true)){
                    confirm.Show(this);CheckDialogCorners(confirm);
                    var grid=(DataGridView)confirm.Controls.Find("RenderConfirmationGrid",true)[0];
                    var start=(CheckBox)confirm.Controls.Find("RenderAutoStart",true)[0];
                    Check(grid.ReadOnly&&grid.Rows.Count==2&&Convert.ToString(grid.Rows[1].Cells[1].Value).EndsWith("中文 目录"),"confirmation lists precise selected presets and paths");
                    Check(start is SoftCheckBox&&start.Checked,"confirmation offers themed automatic rendering option");
                    CaptureWindow(confirm,Path.Combine(folder,"render-confirm-"+palette.Name+".png"));
                    ((Button)confirm.Controls.Find("RenderConfirm",true)[0]).PerformClick();Check(confirm.DialogResult==DialogResult.OK,"confirmation requires explicit acceptance");
                }
                using(var host=UI.Dialog(this,"进度条主题测试",800,520)){
                    var bar=new SoftProgressBar{Location=new Point(40,60),Width=300,Height=32,Value=55};host.Controls.Add(bar);StyleDialog(host);host.Show(this);
                    Check(bar.Palette==palette,"progress follows theme: "+palette.Name);
                    foreach(int percent in new[]{0,1,55,100}){
                        bar.Value=percent;using(var bitmap=new Bitmap(bar.Width,bar.Height)){
                            bar.DrawToBitmap(bitmap,bar.ClientRectangle);
                            int accent=0;for(int x=0;x<bar.Width;x++)if(bitmap.GetPixel(x,bar.Height/2).ToArgb()==palette.Accent.ToArgb())accent++;
                            Check(percent==0?accent==0:accent>0,"progress fill renders zero, tiny and completed states: "+percent);
                        }
                    }
                    bar.Value=55;CaptureWindow(host,Path.Combine(folder,"progress-"+palette.Name+".png"));host.Close();
                }
            }
            CurrentPalette=Palette.Find("浅樱粉");ApplyTheme();
            using(var render=CreateRenderDialog())using(var timer=new Timer{Interval=50}){
                render.Show(this);bool shown=false;
                timer.Tick+=(s,e)=>{
                    var confirm=Application.OpenForms.Cast<Form>().FirstOrDefault(f=>f.Text=="确认添加渲染任务");
                    if(confirm!=null){shown=true;timer.Stop();((Button)confirm.Controls.Find("RenderCancel",true)[0]).PerformClick();}
                };
                var queue=(Button)render.Controls.Find("RenderQueue",true)[0];
                timer.Start();queue.PerformClick();WaitForPickerSmoke(()=>queue.Enabled);timer.Stop();
                Check(shown,"adding tasks always opens second confirmation even with remembered directories; message="+((Label)render.Controls.Find("RenderMessage",true)[0]).Text+"; enabled="+render.Enabled+"; visible="+render.Visible);
                Check(((Label)render.Controls.Find("RenderMessage",true)[0]).Text.Contains("尚未添加"),"cancel returns without submitting render tasks");render.Close();
            }
            CheckRenderDeletedDirectoryAndDoubleClick(folder);
            CheckExportAutoMatchAndDeliveryConfirmation(folder);
            CheckRenderStop(folder);
        }
        void CheckRenderDeletedDirectoryAndDoubleClick(string folder){
            string parent=Path.Combine(folder,"render-parent");
            string deleted=Path.Combine(parent,"deleted-slot");
            string picked=Path.Combine(parent,"recovered-slot");
            string emptyPicked=Path.Combine(parent,"empty-slot");
            Directory.CreateDirectory(deleted);
            Directory.CreateDirectory(picked);
            Directory.CreateDirectory(emptyPicked);
            Directory.Delete(deleted);

            var saved=Data.Obj(Preferences.Project(CurrentId));
            saved["renderConfigs"]=new[]{
                Data.Map("preset",Presets[0],"target",deleted,"checked",true),
                Data.Map("preset",Presets[1],"target","","checked",false)
            };
            Preferences.Projects[CurrentId]=saved;
            Preferences.LastDirectory=deleted;
            Preferences.Save();

            int picks=0;string nextPick=null;string lastInitial=null;
            using(var render=CreateRenderDialog(null,(owner,title,initial)=>{picks++;lastInitial=initial;return nextPick;})){
                render.Show(this);
                var grid=(DataGridView)render.Controls.Find("RenderConfigGrid",true)[0];
                var queue=(Button)render.Controls.Find("RenderQueue",true)[0];
                var close=(Button)render.Controls.Find("RenderClose",true)[0];
                var msg=(Label)render.Controls.Find("RenderMessage",true)[0];
                Check(grid.Columns[2].ReadOnly,"render directory column prevents raw inline editing");

                // Cancelling re-pick on deleted directory never sticks or locks buttons.
                nextPick=null;
                queue.PerformClick();WaitForPickerSmoke(()=>queue.Enabled);
                Check(picks==1&&lastInitial==parent,"deleted directory picker starts at nearest existing parent");
                Check(queue.Enabled&&close.Text=="关闭"&&msg.Text.Contains("原渲染目录不存在"),"cancelling deleted directory re-pick leaves render dialog responsive");

                // Double-clicking only directory column opens picker, even on empty rows.
                var doubleClick=typeof(DataGridView).GetMethod("OnCellDoubleClick",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
                Action<int,int> dbl=(col,row)=>doubleClick.Invoke(grid,new object[]{new DataGridViewCellEventArgs(col,row)});
                dbl(0,1);dbl(1,1);
                Check(picks==1,"double-clicking checkbox or preset column does not open folder picker");
                nextPick=emptyPicked;
                dbl(2,1);WaitForPickerSmoke(()=>grid.Enabled);
                Check(picks==2&&Convert.ToString(grid.Rows[1].Cells[2].Value)==emptyPicked,"double-clicking empty directory cell sets path");
                nextPick=picked;
                dbl(2,0);WaitForPickerSmoke(()=>grid.Enabled);
                Check(picks==3&&Convert.ToString(grid.Rows[0].Cells[2].Value)==picked,"double-clicking deleted directory cell updates path");
                Check(msg.Text.Contains(picked),"double-click directory update reports new path");
                render.Close();
            }
            var reloaded=Data.Items(Data.Get(Settings.Load().Project(CurrentId),"renderConfigs"));
            Check(Data.Text(reloaded[0],"target")==picked&&Data.Text(reloaded[1],"target")==emptyPicked,"double-clicked render directories persist");
        }
        void CheckExportAutoMatchAndDeliveryConfirmation(string folder){
            Check(DeliveryGuard.IsDeliveryPath(@"D:\2233bf\剧名\交付\成片"),"detects 交付 segment");
            Check(DeliveryGuard.IsDeliveryPath(@"\\NAS\共享\剧名\0导出\0最终交付\第3季"),"detects 0最终交付 segment");
            Check(!DeliveryGuard.IsDeliveryPath(@"\\NAS\交付共享\剧名\粗剪"),"ignores share root name when checking delivery");
            Check(!DeliveryGuard.IsDeliveryPath(Path.Combine(folder,"粗剪")),"non-delivery path does not trigger");

            string dramaRoot=Path.Combine(folder,"清冷权臣好好亲");
            string deliveryRoot=Path.Combine(dramaRoot,"交付");
            string drtDir=Path.Combine(deliveryRoot,"时间线");
            string srtDir=Path.Combine(deliveryRoot,"字幕");
            string mediaDir=Path.Combine(deliveryRoot,"素材");
            Directory.CreateDirectory(Path.Combine(dramaRoot,"素材"));
            Directory.CreateDirectory(Path.Combine(deliveryRoot,"720"));
            Directory.CreateDirectory(Path.Combine(deliveryRoot,"成片"));
            Directory.CreateDirectory(Path.Combine(deliveryRoot,"无字幕"));
            Directory.CreateDirectory(Path.Combine(deliveryRoot,"无音乐"));
            Directory.CreateDirectory(drtDir);
            Directory.CreateDirectory(srtDir);
            Directory.CreateDirectory(mediaDir);

            var directMatch=ExportDirectoryMatcher.Match(deliveryRoot);
            Check(directMatch.Drt==drtDir&&directMatch.Srt==srtDir&&directMatch.Media==mediaDir,"auto-match resolves 时间线/字幕/素材 and skips 无字幕");
            var projectMatch=ExportDirectoryMatcher.Match(dramaRoot);
            Check(projectMatch.Drt==drtDir&&projectMatch.Srt==srtDir&&projectMatch.Media==mediaDir,"project-level parent prefers coherent 交付 sibling set over root 素材");

            string noSubOnly=Path.Combine(folder,"only-nosub");
            Directory.CreateDirectory(Path.Combine(noSubOnly,"无字幕"));
            Directory.CreateDirectory(Path.Combine(noSubOnly,"01_时间线"));
            var partialMatch=ExportDirectoryMatcher.Match(noSubOnly);
            Check(partialMatch.Drt==Path.Combine(noSubOnly,"01_时间线")&&partialMatch.Srt==""&&partialMatch.Media=="","无字幕 never matches subtitle slot and numbered prefix matches");

            string unavailableShare=@"\\unavailable-export-nas\share\交付";
            string localRoot=Path.GetPathRoot(Environment.SystemDirectory);
            Check(PathPicker.StartFolder("",unavailableShare,true)==localRoot,"remembered UNC path falls back to a fixed local root");
            Check(PathPicker.StartFolder(unavailableShare,folder)==folder,"explicit UNC path uses the local fallback for the native picker");
            Check(PathPicker.StartFolder(drtDir,unavailableShare,true)==deliveryRoot,"auto-match starts from the parent of an existing local export directory");

            // Check DeliveryConfirmation UI across all five themes and minimum size.
            foreach(var palette in Palette.All){
                CurrentPalette=palette;
                using(var reminder=CreateDeliveryConfirmation(this,new[]{Path.Combine(deliveryRoot,"成片"),drtDir},"好哒，确认添加")){
                    reminder.Show(this);Application.DoEvents();CheckDialogCorners(reminder);
                    var pathsBox=(TextBox)reminder.Controls.Find("DeliveryPathsPreview",true)[0];
                    var confirmBtn=(Button)reminder.Controls.Find("DeliveryConfirm",true)[0];
                    var cancelBtn=(Button)reminder.Controls.Find("DeliveryCancel",true)[0];
                    Check(pathsBox.ReadOnly&&pathsBox.Text.Contains("交付"),"delivery reminder displays detected delivery paths");
                    Check(reminder.AcceptButton==null&&reminder.ActiveControl==cancelBtn,"delivery reminder defaults focus to cancel so Enter cannot bypass");
                    foreach(var card in Descendants(reminder).OfType<RoundCardPanel>()){
                        var labels=card.Controls.OfType<Label>().ToArray();
                        Check(labels.Length==2,"delivery card has title and body");
                        var topTitle=labels.Single(l=>l.Dock==DockStyle.Top);
                        var body=labels.Single(l=>l.Dock==DockStyle.Fill);
                        Check(body.Top>=topTitle.Bottom,"card title never overlaps body");
                    }
                    CaptureWindow(reminder,Path.Combine(folder,"delivery-confirm-"+palette.Name+".png"));
                    reminder.Size=reminder.MinimumSize;Application.DoEvents();
                    Check(confirmBtn.Right<=confirmBtn.Parent.ClientSize.Width&&cancelBtn.Right<=cancelBtn.Parent.ClientSize.Width,"delivery reminder buttons fit minimum width");
                    CaptureWindow(reminder,Path.Combine(folder,"delivery-confirm-min-"+palette.Name+".png"));
                    cancelBtn.PerformClick();
                    Check(reminder.DialogResult==DialogResult.Cancel,"cancel button returns Cancel");
                }
            }
            CurrentPalette=Palette.Find("浅樱粉");ApplyTheme();

            // Image 3 flow: RenderConfirmation shows real DeliveryConfirmation when target contains 交付.
            var deliveryConfigs=new[]{Data.Map("preset","成片渲染","target",Path.Combine(deliveryRoot,"成片"))};
            using(var confirm=CreateRenderConfirmation(this,"清冷权臣好好亲",new[]{"143","144"},deliveryConfigs,true))using(var timer=new Timer{Interval=40}){
                int step=0;
                timer.Tick+=(s,e)=>{
                    var reminder=Application.OpenForms.Cast<Form>().FirstOrDefault(f=>f.Text=="交付前检查提醒");
                    if(reminder!=null){
                        step++;
                        if(step==1){((Button)reminder.Controls.Find("DeliveryCancel",true)[0]).PerformClick();}
                        else{timer.Stop();((Button)reminder.Controls.Find("DeliveryConfirm",true)[0]).PerformClick();}
                    }
                };
                confirm.Shown+=(s,e)=>{
                    timer.Start();
                    ((Button)confirm.Controls.Find("RenderConfirm",true)[0]).PerformClick();
                    Check(confirm.Visible&&!confirm.IsDisposed,"cancelling delivery reminder keeps RenderConfirmation open");
                    ((Button)confirm.Controls.Find("RenderConfirm",true)[0]).PerformClick();
                };
                Check(confirm.ShowDialog(this)==DialogResult.OK,"confirming delivery reminder allows RenderConfirmation OK");
                Check(step==2,"RenderConfirmation triggered delivery reminder on both attempts");
            }

            // Image 4 flow: ExportDialog auto-match + DeliveryConfirmation + five-theme minimum layout.
            string oldForeign=Path.Combine(folder,"foreign-media");Directory.CreateDirectory(oldForeign);
            var projPrefs=Data.Obj(Preferences.Project(CurrentId));
            projPrefs["drtDir"]="";projPrefs["srtDir"]="";projPrefs["mediaDir"]=oldForeign;
            Preferences.Projects[CurrentId]=projPrefs;Preferences.Save();

            int exportSubmits=0;string pickResult=deliveryRoot;
            var slowMatch=new TaskCompletionSource<bool>();
            using(var export=CreateExportDialog((pid,args)=>{exportSubmits++;return Task.FromResult((object)Data.Map("message","ok"));},
                (owner,title,initial)=>pickResult,root=>{slowMatch.Task.GetAwaiter().GetResult();return ExportDirectoryMatcher.Match(root);}))using(var timer=new Timer{Interval=40}){
                export.Show(this);
                var autoBtn=(Button)export.Controls.Find("ExportAutoMatch",true)[0];
                var applyBtn=(Button)export.Controls.Find("ExportApply",true)[0];
                var closeBtn=(Button)export.Controls.Find("ExportClose",true)[0];
                var drtBox=(TextBox)export.Controls.Find("ExportDir_drt",true)[0];
                var srtBox=(TextBox)export.Controls.Find("ExportDir_srt",true)[0];
                var mediaBox=(TextBox)export.Controls.Find("ExportDir_media",true)[0];
                var msgLbl=(Label)export.Controls.Find("ExportMessage",true)[0];

                autoBtn.PerformClick();
                Check(!autoBtn.Enabled&&!applyBtn.Enabled&&closeBtn.Enabled&&msgLbl.Text.Contains("正在读取"),"pending directory matching leaves the window closable and prevents duplicate actions");
                slowMatch.SetResult(true);
                WaitForPickerSmoke(()=>autoBtn.Enabled);
                Check(drtBox.Text==drtDir&&srtBox.Text==srtDir&&mediaBox.Text==mediaDir,"export auto-match populates all three directories from one parent pick");
                Check(msgLbl.Text.Contains("全部 3 个"),"export auto-match reports matched count");

                // Partial match clears stale foreign path.
                pickResult=noSubOnly;
                autoBtn.PerformClick();
                WaitForPickerSmoke(()=>autoBtn.Enabled);
                Check(drtBox.Text==Path.Combine(noSubOnly,"01_时间线")&&srtBox.Text==""&&mediaBox.Text=="","partial auto-match clears stale paths from other roots");

                // Restore full delivery match for layout & delivery reminder test.
                pickResult=deliveryRoot;
                autoBtn.PerformClick();
                WaitForPickerSmoke(()=>autoBtn.Enabled);
                foreach(var palette in Palette.All){
                    CurrentPalette=palette;StyleDialog(export);
                    export.Size=export.MinimumSize;Application.DoEvents();
                    Check(autoBtn.Right<=autoBtn.Parent.ClientSize.Width&&applyBtn.Right<=applyBtn.Parent.ClientSize.Width&&closeBtn.Right<=closeBtn.Parent.ClientSize.Width,"export dialog fits minimum width in "+palette.Name);
                    CaptureWindow(export,Path.Combine(folder,"export-min-"+palette.Name+".png"));
                }
                export.Size=new Size(1050,520);CurrentPalette=Palette.Find("浅樱粉");StyleDialog(export);

                int reminderHits=0;
                timer.Tick+=(s,e)=>{
                    var reminder=Application.OpenForms.Cast<Form>().FirstOrDefault(f=>f.Text=="交付前检查提醒");
                    if(reminder!=null){
                        reminderHits++;
                        if(reminderHits==1)((Button)reminder.Controls.Find("DeliveryCancel",true)[0]).PerformClick();
                        else{timer.Stop();((Button)reminder.Controls.Find("DeliveryConfirm",true)[0]).PerformClick();}
                    }
                };
                timer.Start();
                applyBtn.PerformClick();
                WaitForPickerSmoke(()=>applyBtn.Enabled);
                Check(exportSubmits==0&&msgLbl.Text.Contains("已取消导出"),"cancelling delivery reminder aborts batch export");
                applyBtn.PerformClick();
                WaitForPickerSmoke(()=>exportSubmits==1);
                timer.Stop();
                Check(reminderHits==2&&exportSubmits==1,"confirming delivery reminder proceeds with batch export");
            }

            Preferences.LastDirectory=unavailableShare;
            projPrefs=Data.Obj(Preferences.Project(CurrentId));
            foreach(string key in new[]{"drtDir","srtDir","mediaDir"})projPrefs[key]="";
            Preferences.Projects[CurrentId]=projPrefs;
            string pickerStart=null;
            var releaseMatch=new TaskCompletionSource<bool>();
            using(var export=CreateExportDialog(null,(owner,title,initial)=>{pickerStart=initial;return title.Contains("父文件夹")?deliveryRoot:null;},
                root=>{releaseMatch.Task.GetAwaiter().GetResult();return ExportDirectoryMatcher.Match(root);})){
                try{
                    export.Show(this);
                    ((Button)export.Controls.Find("ExportPick_drt",true)[0]).PerformClick();
                    Check(pickerStart==localRoot&&Preferences.LastDirectory==unavailableShare,"single export picker bypasses remembered UNC path and preserves it on cancel");
                    pickerStart=null;
                    ((Button)export.Controls.Find("ExportAutoMatch",true)[0]).PerformClick();
                    Check(pickerStart==localRoot,"auto-match opens with a local start when the remembered NAS is offline");
                    ((Button)export.Controls.Find("ExportClose",true)[0]).PerformClick();
                    Check(export.IsDisposed,"closing during a pending match dismisses the export dialog");
                }finally{releaseMatch.TrySetResult(true);}
            }
        }
        void CheckRenderStop(string folder){
            bool started=false,requested=false,finished=false;string cancellation=null;
            using(var render=CreateRenderDialog(async args=>{
                cancellation=Data.Text(args,"cancelFile");started=true;
                var elapsed=System.Diagnostics.Stopwatch.StartNew();
                while(!File.Exists(cancellation)&&elapsed.ElapsedMilliseconds<4000)await System.Threading.Tasks.Task.Delay(20);
                Check(File.Exists(cancellation),"close requests cancellation without waiting for backend gate");finished=true;
                return Data.Map("added",1,"failed",0,"stopped",true,"message","已停止添加，已加入队列的任务保留");
            }))using(var timer=new Timer{Interval=30}){
                render.Show(this);var close=(Button)render.Controls.Find("RenderClose",true)[0];
                timer.Tick+=(s,e)=>{
                    var confirm=Application.OpenForms.Cast<Form>().FirstOrDefault(f=>f.Text=="确认添加渲染任务");
                    if(confirm!=null){((Button)confirm.Controls.Find("RenderConfirm",true)[0]).PerformClick();return;}
                    if(started&&!requested){requested=true;Check(close.Enabled&&close.Text=="停止添加","stop remains available during render queue submission");close.PerformClick();Check(!render.IsDisposed&&!close.Enabled&&close.Text=="正在停止","stop keeps result window open until current step ends");}
                };
                timer.Start();((Button)render.Controls.Find("RenderQueue",true)[0]).PerformClick();
                var wait=System.Diagnostics.Stopwatch.StartNew();
                while(!finished&&wait.ElapsedMilliseconds<5000){Application.DoEvents();System.Threading.Thread.Sleep(10);}Application.DoEvents();timer.Stop();
                Check(finished&&requested&&!render.IsDisposed&&close.Enabled&&close.Text=="关闭","cancelled submission restores close button without auto-closing");
                Check(!((Button)render.Controls.Find("RenderQueue",true)[0]).Enabled,"partial cancellation cannot submit duplicate jobs");
                Check(cancellation!=null&&!File.Exists(cancellation),"cancel signal is cleaned after confirmed result");render.Close();
            }
        }
    }
}
