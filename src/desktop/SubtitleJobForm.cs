using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        string SubtitleTaskRoot{get{return Path.Combine(Settings.Folder,"星酱字幕任务");}}
        SubtitleDelivery SubtitleReceiver(){return new SubtitleDelivery(SubtitleTaskRoot,Backend.Call);}
        sealed class EpisodeChoice {
            internal string Id,Label;
            public override string ToString(){return Label;}
        }
        void OpenSubtitleJob(){
            if(CurrentId==""){SetStatus("请先连接达芬奇并打开时间线");return;}
            using(var form=UI.Dialog(this,"本集字幕任务",900,500)){
                form.MinimumSize=new Size(750,450);
                var layout=UI.Stack(form,50,50,50,50,0,54);
                var heading=UI.Label("正在读取当前时间线…",730);
                var episode=UI.Number(1,1,99999,90);var track=UI.Number(1,1,999,80);
                var language=UI.Combo(120,"中文","英文","自动");
                var wav=new SoftCheckBox{Text="另存 WAV 供试听",AutoSize=true};
                var peer=UI.Text(450);
                string checkout=@"D:\自动化\src\drama_studio\app.py";
                peer.Text=Preferences.XingJiangExePath!=""?Preferences.XingJiangExePath:
                    File.Exists(checkout)?checkout:@"D:\自动化\dist\XingJiangSubStudio\XingJiangSubStudio.exe";
                var pick=UI.Button("选择星酱",(s,e)=>{
                    string file=PathPicker.ChooseFile(form,"选择支持本集字幕任务的星酱","星酱程序|*.exe;app.py");
                    if(file!=null)peer.Text=file;
                },112);
                var tasks=UI.Combo(340);var status=new RoundedTextArea();status.Editor.ReadOnly=true;
                var create=UI.Button("渲染并识别本集",null,160,true);
                var resume=UI.Button("继续所选任务",null,140);
                var verify=UI.Button("核对字幕落位",null,136);
                var locate=UI.Button("定位粗剪首帧",null,136);
                layout.Controls.Add(UI.Row(heading),0,0);
                layout.Controls.Add(UI.Row(UI.Label("集数",48),episode,UI.Label("字幕轨 ST",94),track,UI.Label("对白语种",88),language,wav),0,1);
                layout.Controls.Add(UI.FlexRow(new Control[]{UI.Label("星酱程序",90),peer,pick},0,100,0),0,2);
                layout.Controls.Add(UI.FlexRow(new Control[]{UI.Label("本线任务",82),tasks,resume,locate,verify},0,100,0,0,0),0,3);
                layout.Controls.Add(status,0,4);layout.Controls.Add(UI.Row(create),0,5);
                object context=null;bool working=false;
                string project=CurrentId;
                var service=SubtitleReceiver();
                Action<string> refresh=prefer=>{
                    tasks.Items.Clear();
                    if(Directory.Exists(SubtitleTaskRoot))foreach(string dir in Directory.GetDirectories(SubtitleTaskRoot).OrderByDescending(Directory.GetCreationTimeUtc)){
                        try{
                            string id=Path.GetFileName(dir);var manifest=service.Manifest(id);
                            if(Data.Text(manifest,"project_id")!=project||Data.Text(manifest,"timeline_id")!=Data.Text(context,"timeline_id"))continue;
                            var item=new EpisodeChoice{Id=id,Label="第 "+Data.Text(manifest,"episode")+" 集  "+Directory.GetCreationTime(dir).ToString("MM-dd HH:mm")+"  "+id.Substring(0,8)};
                            tasks.Items.Add(item);if(id==prefer)tasks.SelectedItem=item;
                        }catch(IOException){}catch(ArgumentException){}
                    }
                    if(tasks.SelectedIndex<0&&tasks.Items.Count>0)tasks.SelectedIndex=0;
                };
                Func<string,Task> act=async action=>{
                    if(working||context==null)return;
                    working=true;create.Enabled=resume.Enabled=verify.Enabled=locate.Enabled=false;
                    try{
                        var selected=tasks.SelectedItem as EpisodeChoice;
                        string id=selected==null?"":selected.Id;
                        if(action=="verify"||action=="locate"){
                            if(id=="")throw new InvalidOperationException("请先选择本线任务");
                            var receipt=action=="locate"?await service.Locate(id):await service.Receive(service.PublishedReturn(id));
                            status.Editor.Text=Data.Text(receipt,"message")+Environment.NewLine+Data.Text(receipt,"plan");
                        }else{
                            if(XingJiangBridge==null||!XingJiangBridge.HttpListening)throw new IOException("本机字幕回传端口正被占用，请在托盘退出旧版后重试");
                            await service.CheckPeer(peer.Text);
                            object manifest;
                            if(action=="create"){
                                string dir=XingJiangBridgeService.ResolveProjectDirectory(Preferences.XingJiangProjectsRoot,Data.Text(context,"project_name"));
                                manifest=await service.Prepare(context,(int)episode.Value,(int)track.Value,new[]{"zh","en","auto"}[language.SelectedIndex],
                                    Path.Combine(dir,"粗剪","星酱字幕任务"),XingJiangBridge.BoundPort,wav.Checked);
                                id=Data.Text(manifest,"job_id");refresh(id);
                            }else manifest=service.Manifest(id);
                            status.Editor.Text="正在等待本集渲染与星酱识别。任务 "+id;
                            var receipt=await service.ProcessEpisode(manifest,peer.Text);
                            status.Editor.Text=Data.Text(receipt,"message")+Environment.NewLine+Data.Text(receipt,"plan");
                        }
                    }catch(Exception ex){status.Editor.Text=ex.Message;}
                    finally{working=false;create.Enabled=resume.Enabled=verify.Enabled=locate.Enabled=true;}
                };
                create.Click+=async(s,e)=>await act("create");resume.Click+=async(s,e)=>await act("resume");
                locate.Click+=async(s,e)=>await act("locate");
                verify.Click+=async(s,e)=>await act("verify");create.Enabled=false;
                form.Shown+=async(s,e)=>{
                    try{
                        context=await Backend.Call("subtitle_job_context",project);
                        string name=Data.Text(context,"timeline_name");
                        var match=Regex.Match(name,@"(?:第\s*0*(\d+)\s*集|^0*(\d+)$)");
                        int n;if(match.Success&&Int32.TryParse(match.Groups[1].Success?match.Groups[1].Value:match.Groups[2].Value,out n)&&n>=1&&n<=99999)episode.Value=n;
                        heading.Text=Data.Text(context,"project_name")+"  /  "+name+"    素材箱："+Data.Text(context,"bin_name");
                        status.Editor.Text="请选择已建好的空字幕轨。整条时间线将导出 H.264 粗剪，回传 SRT 后按提示放到该轨，再点「核对字幕落位」。";
                        create.Enabled=true;refresh("");
                    }catch(Exception ex){status.Editor.Text=ex.Message;}
                };
                form.FormClosing+=(s,e)=>{if(working)e.Cancel=true;};StyleDialog(form);form.ShowDialog(this);
            }
        }
    }
}
