using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xiaolu.Jianying;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        sealed class SubtitleOverlayRow {
            internal Timeline Timeline;
            internal DataGridViewRow View;
            internal string Path,Text;
            internal object Expected;
            internal object[] Cues;
        }

        static string SubtitleEpisode(string name){
            string episode=OverlayMatching.Episode(name);
            if(episode!="")return episode;
            var matches=Regex.Matches(name,@"(?:第\s*0*([0-9]+)\s*集|(?<![A-Za-z0-9])EP(?:ISODE)?[\s._-]*0*([0-9]+)(?![0-9]))",RegexOptions.IgnoreCase);
            if(matches.Count==0){
                var leading=Regex.Match(name,@"^0*([0-9]+)[\s._-]+[^0-9]+$");
                return leading.Success?leading.Groups[1].Value:"";
            }
            if(matches.Count!=1)return "";
            return (matches[0].Groups[1].Value+matches[0].Groups[2].Value).TrimStart('0').PadLeft(1,'0');
        }

        internal static string MatchOverlaySubtitle(string name,string[] files){
            var exact=files.Where(f=>String.Equals(Path.GetFileNameWithoutExtension(f),name,StringComparison.OrdinalIgnoreCase)).ToArray();
            var episode=SubtitleEpisode(name);
            var matches=exact.Length>0?exact:files.Where(f=>episode!=""&&SubtitleEpisode(Path.GetFileNameWithoutExtension(f))==episode).ToArray();
            if(matches.Length!=1)throw new InvalidDataException(matches.Length==0?"未找到对应 SRT":"同集有多个 SRT，请整理后重新选择目录");
            return matches[0];
        }

        static async Task InsertSubtitleMenu(string path,Func<Task<bool>> beforeInsert){
            var workspace=ResolveWorkspaceWindows.Read(true);
            NativeDesktop.Activate(workspace.Initial.Handle);
            var start=new ProcessStartInfo(Path.Combine(ResolveBackend.Payload,"SubtitleInsertMenu.exe"),workspace.ProcessId.ToString()){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
                StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8
            };
            using(var process=Process.Start(start)){
                try{
                    // The input pipe uses the system console encoding on .NET Framework.
                    // Send the UTF-8 file name as ASCII so Chinese names survive any code page.
                    process.StandardInput.WriteLine(Convert.ToBase64String(Encoding.UTF8.GetBytes(Path.GetFileName(path))));
                    for(;;){
                        var line=process.StandardOutput.ReadLineAsync();
                        if(await Task.WhenAny(line,Task.Delay(20000))!=line)throw new TimeoutException("达芬奇菜单响应超时，请检查本集 ST1。");
                        string message=await line;
                        if(message=="SENT")return;
                        if(message!="READY")throw new IOException((await process.StandardError.ReadToEndAsync()).Trim());
                        process.StandardInput.WriteLine(await beforeInsert()?"INSERT":"NEXT");
                    }
                }finally{
                    process.StandardInput.Close();
                    if(!process.HasExited&&!process.WaitForExit(1000))process.Kill();
                }
            }
        }

        void OpenBatchOverlaySubtitles(Form owner,List<Timeline> selected,string project){
            using(var form=UI.Dialog(owner,"素材上轨 · 批量 SRT 字幕",950,610)){
                form.MinimumSize=new Size(740,470);
                var layout=UI.Stack(form,48,0,52,52);
                var directory=UI.Text();directory.ReadOnly=true;
                var browse=UI.Button("选择字幕目录",null,148);
                var apply=UI.Button("批量上到 ST1",null,158,true);
                var manual=UI.Button("单集手动",null,112);
                var close=UI.Button("关闭",(s,e)=>form.Close(),90);
                var status=new Label{Dock=DockStyle.Fill,Text="选择目录后按同名或集数匹配。ST1 已有其他字幕时，原字幕轨整体上移。"};
                var grid=UI.Grid();grid.MultiSelect=false;
                UI.Column(grid,"timeline","时间线",130);UI.Column(grid,"subtitle","字幕文件",215);UI.Column(grid,"result","匹配 / 上轨结果",340);
                var rows=new List<SubtitleOverlayRow>();
                foreach(var t in selected){
                    int index=grid.Rows.Add(t.Name,"","待匹配");rows.Add(new SubtitleOverlayRow{Timeline=t,View=grid.Rows[index]});
                }
                layout.Controls.Add(UI.FlexRow(new Control[]{UI.Label("字幕目录",90),directory,browse},0,100,0),0,0);
                layout.Controls.Add(grid,0,1);layout.Controls.Add(status,0,2);
                layout.Controls.Add(UI.Row(apply,manual,close),0,3);
                bool busy=false,ready=false;
                int done=0;
                Dictionary<string,object> pending=null;
                object[] locks=new object[0];
                Func<Task> restoreLocks=async()=>{
                    if(locks.Length==0)return;
                    var result=await Backend.Call("subtitle_job_batch_unlock",project,Data.Map("selected_id",pending["selected_id"],
                        "timeline_id",pending["timeline_id"],"locks",locks));
                    locks=Data.Items(Data.Get(result,"locks"));
                    if(locks.Length>0)throw new IOException("临时锁尚未恢复："+Data.Text(result,"lock_error"));
                };
                Action update=()=>{
                    browse.Enabled=close.Enabled=!busy;manual.Enabled=!busy&&pending==null;
                    apply.Enabled=!busy&&ready;
                };
                manual.Click+=(s,e)=>{ready=false;update();OpenOverlaySubtitles(form,selected,project);};
                browse.Click+=async(s,e)=>{
                    if(busy)return;
                    busy=true;update();
                    try{
                        string folder=await PathPicker.ChooseFolderAsync(form,"选择分集 SRT 字幕目录",directory.Text,Preferences.LastDirectory);
                        if(folder==null)return;
                        await restoreLocks();
                        directory.Text=folder;ready=false;pending=null;done=0;
                        foreach(var r in rows){r.Expected=null;r.Path=null;r.View.Cells[1].Value="";r.View.Cells[2].Value="待匹配";}
                        string[] files=await Task.Run(()=>Directory.GetFiles(folder,"*.srt").Where(f=>Path.GetExtension(f).Equals(".srt",StringComparison.OrdinalIgnoreCase)).ToArray());
                        foreach(var r in rows){
                            try{
                                r.Path=MatchOverlaySubtitle(r.Timeline.Name,files);
                                r.View.Cells[1].Value=Path.GetFileName(r.Path);r.View.Cells[1].ToolTipText=r.Path;
                            }catch(InvalidDataException error){r.View.Cells[2].Value=error.Message;}
                        }
                        var previewRows=new List<SubtitleOverlayRow>();
                        foreach(var r in rows.Where(x=>x.Path!=null)){
                            try{
                                if(rows.Count(x=>x.Path==r.Path)>1)throw new InvalidDataException("多条时间线匹配到同一个 SRT");
                                r.Text=await Task.Run(()=>File.ReadAllText(r.Path,new UTF8Encoding(false,true)));
                                r.Cues=SubtitleDelivery.Cues(r.Text);
                                previewRows.Add(r);
                            }catch(Exception error){r.View.Cells[2].Value=error.Message;r.View.Cells[2].ToolTipText=error.Message;}
                        }
                        if(previewRows.Count>0){
                            status.Text="正在连续预览 "+previewRows.Count+" 条时间线…";
                            var result=await Backend.Call("subtitle_job_batch_preview_all",project,Data.Map("rows",
                                previewRows.Select(r=>Data.Map("selected_id",r.Timeline.Id,"cues",r.Cues)).ToArray()));
                            var byId=Data.Items(Data.Get(result,"rows")).ToDictionary(v=>Data.Text(v,"selected_id"));
                            foreach(var r in previewRows){
                                var row=byId[r.Timeline.Id];
                                r.Expected=Data.Get(row,"plan");
                                var method=Data.Text(r.Expected,"method");
                                r.View.Cells[2].ToolTipText=Data.Text(row,"error");
                                r.View.Cells[2].Value=r.Expected==null?Data.Text(row,"error"):r.Cues.Length+" 条 · "+
                                    (method=="skip"?"已一致，跳过":method=="empty"?"使用空 ST1":Data.Number(r.Expected,"count")==0?"新建 ST1":"原字幕上移，新建 ST1");
                            }
                        }
                        ready=rows.All(r=>r.Expected!=null);
                        status.Text=ready?"已匹配 "+rows.Count+" 集。"+(rows.Any(r=>Data.Bool(r.Expected,"native")&&Data.Text(r.Expected,"method")!="skip")?
                            "点「批量上到 ST1」后会自动插入并逐集核对。请让达芬奇媒体池保持可见。":"核对清单后批量上轨。"):"部分集数未通过预览，请查看逐集结果。";
                    }catch(Exception error){ready=false;status.Text=error.Message;}
                    finally{busy=false;update();}
                };
                apply.Click+=async(s,e)=>{
                    if(busy||!ready)return;
                    busy=true;ready=false;update();SubtitleOverlayRow current=null;string failure=null;
                    try{
                        foreach(var r in rows.Skip(done)){
                            current=r;status.Text="正在处理 "+r.Timeline.Name+"（"+(done+1)+"/"+rows.Count+"）…";
                            using(var file=new FileStream(r.Path,FileMode.Open,FileAccess.Read,FileShare.Read))
                            using(var reader=new StreamReader(file,new UTF8Encoding(false,true),true)){
                                if(await reader.ReadToEndAsync()!=r.Text)throw new IOException("SRT 自预览后已变化，请重新选择目录");
                                if(pending==null){
                                    var result=await Backend.Call("subtitle_job_batch_apply",project,
                                        Data.Map("selected_id",r.Timeline.Id,"expected",r.Expected,"path",r.Path,"cues",r.Cues));
                                    if(!Data.Bool(result,"native")){
                                        r.View.Cells[2].Value=Data.Text(result,"message");done++;continue;
                                    }
                                    pending=Data.Obj(result);pending["selected_id"]=r.Timeline.Id;
                                    pending["path"]=r.Path;pending["cues"]=r.Cues;
                                }
                                await restoreLocks();
                                var placement=await Backend.Call("subtitle_job_batch_locate",project,pending);
                                locks=Data.Items(Data.Get(placement,"locks"));
                                string lockError=Data.Text(placement,"lock_error");
                                if(lockError!="")throw new IOException(lockError);
                                status.Text="正在插入并核对 "+r.Timeline.Name+" 的 ST1…";
                                await InsertSubtitleMenu(r.Path,async()=>Data.Bool(await Backend.Call("subtitle_job_before_insert",project,pending),"matches"));
                                var wait=Stopwatch.StartNew();
                                while(!Data.Bool(await Backend.Call("subtitle_job_inspect",project,pending),"aligned")){
                                    if(wait.ElapsedMilliseconds>=6000)throw new IOException("已发送插入命令，未在 ST1 读到字幕，请检查本集。");
                                    await Task.Delay(180);
                                }
                                await restoreLocks();
                                pending=null;r.View.Cells[2].Value="ST1 已核对 "+r.Cues.Length+" 条字幕";
                                r.View.Cells[2].ToolTipText="";done++;
                            }
                        }
                        status.Text="已核对 "+done+" 集的 ST1 字幕。";
                    }catch(Exception error){failure=error.Message;}
                    if(failure!=null){
                        string message=failure;
                        try{await restoreLocks();}catch(Exception cleanup){message+="；"+cleanup.Message;}
                        current.View.Cells[2].Value=current.View.Cells[2].ToolTipText=message;
                        foreach(var r in rows.Skip(done+1))r.View.Cells[2].Value="未处理";
                        status.Text="已核对 "+done+" 集，在 "+current.Timeline.Name+" 停止。"+message;
                    }
                    busy=false;update();
                };
                form.FormClosing+=async(s,e)=>{
                    if(busy){e.Cancel=true;return;}
                    if(locks.Length==0)return;
                    e.Cancel=true;busy=true;update();
                    try{await restoreLocks();}
                    catch(Exception error){status.Text=error.Message;return;}
                    finally{busy=false;update();}
                    form.BeginInvoke((Action)(()=>form.Close()));
                };
                form.CancelButton=close;update();StyleDialog(form);form.ShowDialog(owner);
            }
        }
    }
}
