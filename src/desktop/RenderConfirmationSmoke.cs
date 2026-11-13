using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        internal void CheckRenderConfirmation(string folder){
            string replacement=Path.Combine(folder,"重选目录");Directory.CreateDirectory(replacement);
            var editConfigs=new[]{Data.Map("preset","相同预设","target",folder),Data.Map("preset","相同预设","target",folder)};
            string chosen=replacement;int picks=0,updates=0;
            using(var confirm=CreateRenderConfirmation(this,"目录编辑测试",new[]{"第1集"},editConfigs,false,(index,path)=>{Check(index==1,"directory update maps to exact configuration row");updates++;},(owner,title,initial)=>{picks++;Check(initial==Data.Text(editConfigs[1],"target"),"picker starts at displayed directory");return chosen;})){
                confirm.Show(this);var grid=(DataGridView)confirm.Controls.Find("RenderConfirmationGrid",true)[0];
                var doubleClick=typeof(DataGridView).GetMethod("OnCellDoubleClick",System.Reflection.BindingFlags.NonPublic|System.Reflection.BindingFlags.Instance);
                Action<int,int> click=(column,row)=>doubleClick.Invoke(grid,new object[]{new DataGridViewCellEventArgs(column,row)});
                click(0,1);click(1,-1);Check(picks==0,"only directory cells open folder picker");
                click(1,1);Check(updates==1&&Data.Text(editConfigs[1],"target")==replacement&&Data.Text(editConfigs[0],"target")==folder,"directory change updates pending task and only selected duplicate-preset row");
                chosen=null;click(1,1);Check(updates==1&&Convert.ToString(grid.Rows[1].Cells[1].Value)==replacement,"folder picker cancel preserves selected directory");
                chosen=Path.Combine(folder,"missing-directory");click(1,1);Check(updates==1&&Data.Text(editConfigs[1],"target")==replacement,"invalid directory cannot replace task path");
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
                timer.Start();((Button)render.Controls.Find("RenderQueue",true)[0]).PerformClick();timer.Stop();
                Check(shown,"adding tasks always opens second confirmation even with remembered directories; message="+((Label)render.Controls.Find("RenderMessage",true)[0]).Text+"; enabled="+render.Enabled+"; visible="+render.Visible);
                Check(((Label)render.Controls.Find("RenderMessage",true)[0]).Text.Contains("尚未添加"),"cancel returns without submitting render tasks");render.Close();
            }
            CheckRenderStop(folder);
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
