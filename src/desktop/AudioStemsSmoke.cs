using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Windows.Forms;
using System.Threading.Tasks;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        internal void RunAudioStemsSmoke(string folder,bool skipScreenCapture=false){
            PrepareMediaFixture();
            int requests=0;
            using(var retry=CreateAudioStemsDialog(args=>{
                Check(Data.Text(args,"preset")=="音频","named audio preset is passed to backend");
                Check(Data.Bool(args,"autoStart")==(requests==0),"checked and unchecked render choices reach the backend");requests++;return Task.FromResult(Data.Map("failed",1,"added",0,"copies",0,"output","","preflight",true,"message","请先核对音频预设。\n本次未创建副本、未添加渲染任务；调整后可直接重试。"));
            })){
                retry.Show(this);((TextBox)retry.Controls.Find("AudioStemsDirectory",true)[0]).Text=folder;
                var apply=(Button)retry.Controls.Find("AudioStemsApply",true)[0];apply.PerformClick();Application.DoEvents();
                var status=(RoundedTextArea)retry.Controls.Find("AudioStemsStatus",true)[0];
                Check(requests==1&&apply.Enabled&&apply.Text=="添加并渲染","safe preflight failure does not lock submission");
                Check(status.Editor.Text.Contains("未添加渲染任务")&&status.Editor.Text.Contains("\r\n")&&!status.Editor.Text.Contains("不要直接重复"),"safe preflight message has real line breaks and no uncertain-queue warning");
                Check(!retry.Controls.Find("AudioStemsStop",true)[0].Enabled,"stop disabled after safe preflight return");
                var autoStart=(CheckBox)retry.Controls.Find("AudioStemsAutoStart",true)[0];
                Check(autoStart.Enabled&&autoStart.Checked,"auto-render is on by default and unlocked after preflight");
                autoStart.Checked=false;Check(apply.Text=="添加分轨任务","manual mode labels queue-only action");
                apply.PerformClick();Application.DoEvents();Check(requests==2,"safe preflight can be retried in the same window");retry.Close();
            }
            CheckAudioStemsRetry(folder);
            foreach(var palette in Palette.All){
                CurrentPalette=palette;ApplyTheme();
                using(var render=CreateRenderDialog()){
                    render.Size=render.MinimumSize;render.Show(this);Application.DoEvents();
                    var open=(Button)render.Controls.Find("AudioStemsOpen",true)[0];
                    Check(open.Visible&&open.Right<=open.Parent.ClientSize.Width,"WAV entry fits minimum render dialog");render.Close();
                }
                using(var dialog=CreateAudioStemsDialog()){
                    dialog.Show(this);Application.DoEvents();
                    var grid=(DataGridView)dialog.Controls.Find("AudioStemsGroups",true)[0];
                    Check(grid.Rows.Count==3&&Convert.ToString(grid.Rows[0].Cells[1].Value)=="A1–A5"&&Convert.ToString(grid.Rows[2].Cells[1].Value)=="A11–A17","fixed category mapping visible");
                    Check(Convert.ToString(grid.Rows[0].Cells[2].Value)==@"对白\时间线名.wav"&&Convert.ToString(grid.Rows[1].Cells[2].Value)==@"音效\时间线名.wav"&&Convert.ToString(grid.Rows[2].Cells[2].Value)==@"音乐\时间线名.wav","preview shows category folders with original timeline filenames");
                    Check(grid.ReadOnly&&grid.CellBorderStyle==DataGridViewCellBorderStyle.None&&grid.DefaultCellStyle.BackColor==palette.Surface,"shared themed grid without internal lines");
                    var path=(TextBox)dialog.Controls.Find("AudioStemsDirectory",true)[0];
                    Check(path.Parent is RoundedInputFrame,"rounded native output input");
                    var status=(RoundedTextArea)dialog.Controls.Find("AudioStemsStatus",true)[0];
                    Check(status.Editor.ReadOnly,"result can be selected without editing");
                    ((Button)dialog.Controls.Find("AudioStemsApply",true)[0]).PerformClick();
                    Check(status.Editor.Text.Contains("目录"),"empty path validation stays local without backend calls");
                    path.Text=@"D:\分轨导出\中文长目录\第001集至第100集\音频交付";
                    CaptureWindow(dialog,Path.Combine(folder,"stems-"+palette.Name+".png"));
                    dialog.Size=dialog.MinimumSize;Application.DoEvents();
                    Check(grid.GetRowDisplayRectangle(2,false).Bottom<=grid.ClientSize.Height&&!grid.Controls.OfType<VScrollBar>().Any(scroll=>scroll.Visible),"all three categories fit without scrolling at minimum size");
                    var autoStart=(SoftCheckBox)dialog.Controls.Find("AudioStemsAutoStart",true)[0];
                    Check(autoStart.Visible&&autoStart.Checked&&autoStart.Width>=autoStart.GetPreferredSize(Size.Empty).Width&&autoStart.Right<=autoStart.Parent.ClientSize.Width,"full auto-render option fits minimum window");
                    foreach(var name in new[]{"AudioStemsApply","AudioStemsRetry","AudioStemsStop","AudioStemsClose","AudioStemsChoose","AudioStemsOrganize"}){
                        var button=dialog.Controls.Find(name,true)[0];Check(button.Visible&&button.Right<=button.Parent.ClientSize.Width&&button.Bottom<=button.Parent.ClientSize.Height,"minimum layout fits "+name);
                    }
                    Check(path.Width>=200&&status.Height>=60,"minimum layout preserves input and readable result");
                    CaptureWindow(dialog,Path.Combine(folder,"stems-min-"+palette.Name+".png"));
                    if(!skipScreenCapture&&(palette.Name=="浅樱粉"||palette.Name=="曜石黑"||palette.Name=="纯净白")){
                        dialog.TopMost=true;dialog.BringToFront();dialog.Activate();Application.DoEvents();dialog.Refresh();
                        using(var bitmap=new Bitmap(dialog.Width,dialog.Height)){
                            using(var graphics=Graphics.FromImage(bitmap))graphics.CopyFromScreen(dialog.Location,Point.Empty,dialog.Size);
                            bitmap.Save(Path.Combine(folder,"stems-screen-"+palette.Name+".png"));
                        }
                        dialog.TopMost=false;
                    }
                    dialog.Close();
                }
            }
            File.WriteAllText(Path.Combine(folder,"result.txt"),"PASS: available themes, fixed grouping, shared controls, invalid path, default/minimum layout; simulated fixture, no Resolve calls");
        }
        void CheckAudioStemsRetry(string folder){
            int submits=0;bool returned=false;string retryFile=null;
            using(var dialog=CreateAudioStemsDialog(async args=>{
                submits++;retryFile=Data.Text(args,"retryFile");Check(Data.Text(args,"reportRoot")!=Data.Text(args,"target"),"reports are separate from audio output root");
                if(OperationProgress!=null)OperationProgress(Data.Map("index",14,"total",45,"message","模拟切页等待","waitingForPageRetry",true));
                var watch=System.Diagnostics.Stopwatch.StartNew();while(!File.Exists(retryFile)&&watch.ElapsedMilliseconds<3000)await Task.Delay(20);
                Check(File.Exists(retryFile),"retry button writes an out-of-band signal while submit is pending");returned=true;
                return Data.Map("added",45,"copies",45,"output",folder,"renderStarted",true,"message","已启动本批 45 个分轨任务的渲染。");
            })){
                dialog.Show(this);((TextBox)dialog.Controls.Find("AudioStemsDirectory",true)[0]).Text=folder;
                var retry=(Button)dialog.Controls.Find("AudioStemsRetry",true)[0];Check(!retry.Enabled,"retry starts disabled");
                var apply=(Button)dialog.Controls.Find("AudioStemsApply",true)[0];apply.PerformClick();Check(retry.Enabled,"page-wait progress enables retry");
                Check(!dialog.Controls.Find("AudioStemsAutoStart",true)[0].Enabled,"render choice locked while submitting");
                retry.PerformClick();Check(!retry.Enabled&&submits==1,"retry never resubmits the entire batch");
                var wait=System.Diagnostics.Stopwatch.StartNew();while(!returned&&wait.ElapsedMilliseconds<4000){Application.DoEvents();System.Threading.Thread.Sleep(10);}Application.DoEvents();
                Check(returned&&!retry.Enabled&&!File.Exists(retryFile),"completion disables retry and clears its signal");
                Check(!apply.Enabled&&apply.Text=="已启动本批渲染","confirmed start is visible and cannot resubmit");dialog.Close();
            }
        }
    }
}
