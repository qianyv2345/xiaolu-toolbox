using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        internal Form CreateAudioStemsDialog(Func<object,Task<object>> submit=null){
            var selected=Chosen();string projectId=CurrentId;
            var dialog=UI.Dialog(this,"小鹿的妙妙工具箱 · 分轨 WAV",1000,720);
            var layout=UI.Stack(dialog,36,166,46,70,0,52);
            var header=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=Padding.Empty};
            header.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.Controls.Add(new Label{Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,Text="已勾选 "+selected.Count+" 条时间线 · 共 "+selected.Count*3+" 个整集 WAV · 预设：音频"},0,0);
            var autoStart=new SoftCheckBox{Name="AudioStemsAutoStart",Text="添加完成后自动渲染本批",AutoSize=true,Checked=true,Anchor=AnchorStyles.Right};
            header.Controls.Add(autoStart,1,0);layout.Controls.Add(header,0,0);
            var grid=UI.Grid();grid.Name="AudioStemsGroups";
            UI.Column(grid,"group","声音分类",110);UI.Column(grid,"tracks","合并音轨",160);UI.Column(grid,"name","整理后文件",360);
            grid.Rows.Add("对白","A1–A5",@"对白\时间线名.wav");grid.Rows.Add("音效","A6–A10",@"音效\时间线名.wav");grid.Rows.Add("音乐","A11–A17",@"音乐\时间线名.wav");
            layout.Controls.Add(grid,0,1);
            var path=UI.Text(600);path.Name="AudioStemsDirectory";
            var choose=UI.Button("选择目录",null,120);choose.Name="AudioStemsChoose";
            var organize=UI.Button("整理文件名",null,120);organize.Name="AudioStemsOrganize";
            var pathRow=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=4,Margin=Padding.Empty};
            pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,86));pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,132));
            pathRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,132));
            path.Dock=DockStyle.Fill;var frame=new RoundedInputFrame(path){Dock=DockStyle.Fill,Margin=new Padding(0,3,10,3)};
            pathRow.Controls.Add(UI.Label("输出目录",80),0,0);pathRow.Controls.Add(frame,1,0);pathRow.Controls.Add(choose,2,0);pathRow.Controls.Add(organize,3,0);layout.Controls.Add(pathRow,0,2);
            choose.Click+=async(s,e)=>{try{string value=await PathPicker.ChooseFolderAsync(dialog,"选择分轨 WAV 输出目录",path.Text,Preferences.LastDirectory);if(value!=null)path.Text=value;}catch(Exception error){SetStatus(error.Message);}};
            var hint=new Label{Dock=DockStyle.Fill,UseMnemonic=false,Text="按对白、音乐、音效分文件夹；渲染后点“整理文件名”，改为原集名.wav。\n副本继续使用唯一名称；只整理已完成任务，文件占用或目标已存在时跳过。\n请先整理文件名，再移除队列任务；确认完成后按批次记录清理副本。",Padding=new Padding(0,5,0,0)};
            layout.Controls.Add(hint,0,3);
            var status=new RoundedTextArea{Dock=DockStyle.Fill};status.Name="AudioStemsStatus";status.Editor.ReadOnly=true;
            Action<string> show=message=>status.Editor.Text=(message??"").Replace("\r\n","\n").Replace("\n","\r\n");
            status.Editor.Text="请确认“音频”预设使用 Wave、线性 PCM、48 kHz、24 bit及立体声主总线。切页超时后可点击“重试切页”继续当前批次，或停止添加；已完成任务保留。";layout.Controls.Add(status,0,4);
            Func<string> applyText=()=>autoStart.Checked?"添加并渲染":"添加分轨任务";
            var apply=UI.Button(applyText(),null,180,true);apply.Name="AudioStemsApply";
            autoStart.CheckedChanged+=(s,e)=>apply.Text=applyText();
            var stop=UI.Button("停止添加",null,120);stop.Enabled=false;stop.Name="AudioStemsStop";
            stop.Width=100;var retry=UI.Button("重试切页",null,120);retry.Name="AudioStemsRetry";retry.Enabled=false;
            var close=UI.Button("关闭",(s,e)=>dialog.Close(),90);close.Name="AudioStemsClose";
            var bar=new SoftProgressBar{Width=110,Height=28,Visible=false,Margin=new Padding(8,6,8,0)};
            layout.Controls.Add(UI.Row(apply,retry,stop,bar,close),0,5);
            bool working=false,readingReport=false,submitted=false,stopRequested=false,renderStarted=false;string cancelFile=null,retryFile=null,lastReport=null;
            Action<object> progressHandler=data=>{if(dialog.IsDisposed||!working||stopRequested)return;status.Editor.Text=Data.Number(data,"index")+" / "+Data.Number(data,"total")+"　"+Data.Text(data,"message");retry.Enabled=Data.Bool(data,"waitingForPageRetry");bar.Value=Math.Min(100,Data.Number(data,"index")*100/Math.Max(1,Data.Number(data,"total",1)));};
            Action<string> errorHandler=message=>{if(!dialog.IsDisposed&&working)show(message+"\n请检查达芬奇队列及本次副本文件夹；不要直接重复添加。");};
            OperationProgress+=progressHandler;OperationError+=errorHandler;
            stop.Click+=(s,e)=>{try{if(cancelFile==null)return;File.WriteAllText(cancelFile,"stop");stopRequested=true;retry.Enabled=false;stop.Enabled=false;status.Editor.Text="正在停止添加，等待当前步骤结束；已加入队列的任务保留。";}catch(Exception error){status.Editor.Text="停止请求未写入："+error.Message;}};
            retry.Click+=(s,e)=>{try{if(!working||retryFile==null||stopRequested)return;File.WriteAllText(retryFile,"retry");retry.Enabled=false;status.Editor.Text="已请求重试切页，将从当前步骤继续；不会重复添加已完成任务。";}catch(Exception error){status.Editor.Text="重试请求未写入："+error.Message;}};
            organize.Click+=async(s,e)=>{
                if(working||busy){show("请等待当前任务结束后再整理文件名。");return;}bool acquired=false;
                working=readingReport=true;organize.Enabled=apply.Enabled=choose.Enabled=path.Enabled=autoStart.Enabled=false;
                try{
                    string reportFile=String.IsNullOrEmpty(lastReport)?null:Path.Combine(lastReport,"结果.json");
                    show("正在查找分轨批次记录…");
                    bool reportExists=await Task.Run(()=>File.Exists(reportFile));
                    if(dialog.IsDisposed||!dialog.Visible)return;
                    if(!reportExists){
                        string reportRoot=Path.Combine(Settings.Folder,"resolve-audio-stems");
                        string output=path.Text;
                        var reports=await Task.Run(()=>AudioStemRenamer.FindReports(reportRoot,projectId,output));
                        if(dialog.IsDisposed||!dialog.Visible)return;
                        if(reports.Length==1)reportFile=reports[0];
                        else{
                            reportFile=PathPicker.ChooseFile(dialog,"选择本批结果.json（批次记录位于工具箱配置目录）",
                                "批次记录 (结果.json)|结果.json",reports.Length>0?Path.GetDirectoryName(reports[0]):reportRoot,"结果.json");
                            if(reportFile==null){show("已取消选择批次记录。");return;}
                        }
                    }
                    show("正在读取分轨批次记录…");
                    var renamer=await Task.Run(()=>new AudioStemRenamer(reportFile));
                    if(dialog.IsDisposed||!dialog.Visible)return;
                    CheckContext(renamer.ProjectId);
                    string directory=Path.GetDirectoryName(reportFile);path.Text=renamer.OutputDirectory;
                    if(busy)throw new InvalidOperationException("请等待当前任务结束。");
                    acquired=true;busy=true;readingReport=false;close.Enabled=false;
                    show("正在只读核对渲染完成状态；只整理本批文件，不覆盖已有文件。");
                    var checkedJobs=await Backend.Call("audio_stems_rename_check",renamer.ProjectId,Data.Map("jobIds",renamer.JobIds));
                    var result=await Task.Run(()=>renamer.Rename(checkedJobs));lastReport=directory;show(Data.Text(result,"message"));
                }catch(Exception error){if(!dialog.IsDisposed)show(error.Message);}
                finally{if(acquired)busy=false;working=readingReport=false;if(!dialog.IsDisposed){organize.Enabled=true;apply.Enabled=choose.Enabled=path.Enabled=autoStart.Enabled=!submitted;close.Enabled=true;}}
            };
            apply.Click+=async(s,e)=>{
                if(working||submitted)return;
                try{
                    CheckContext(projectId);if(String.IsNullOrWhiteSpace(path.Text))throw new InvalidOperationException("请选择已存在的输出目录。");
                    string target=Path.GetFullPath(path.Text.Trim());
                    if(!Directory.Exists(target))throw new InvalidOperationException("请选择已存在的输出目录。");
                    path.Text=target;working=true;stopRequested=false;apply.Enabled=false;organize.Enabled=false;choose.Enabled=false;path.Enabled=false;autoStart.Enabled=false;close.Enabled=false;stop.Enabled=true;retry.Enabled=false;bar.Visible=true;
                    cancelFile=Path.Combine(Path.GetTempPath(),"xiaolu-audio-stems-"+Guid.NewGuid().ToString("N")+".stop");
                    retryFile=cancelFile+".retry";string reportRoot=Path.Combine(Settings.Folder,"resolve-audio-stems");Directory.CreateDirectory(reportRoot);
                    status.Editor.Text="正在核对音轨和整集范围，并创建分轨任务……";
                    // Once sent, an uncertain transport result must not offer a
                    // blind retry: the queue may already contain some jobs.
                    submitted=true;
                    var args=Data.Map("ids",selected.Select(t=>t.Id).ToArray(),"target",target,"preset","音频","autoStart",autoStart.Checked,"cancelFile",cancelFile,"retryFile",retryFile,"reportRoot",reportRoot,"tempDir",Path.GetTempPath());
                    var result=submit==null?await RunCommand("audio_stems",args,false):await submit(args);
                    if(result!=null){lastReport=Data.Text(result,"report");show(Data.Text(result,"message"));renderStarted=Data.Bool(result,"renderStarted");submitted=Data.Number(result,"added")>0||Data.Number(result,"copies")>0||Data.Text(result,"output")!="";}
                }catch(Exception error){status.Editor.Text=error.Message;}
                finally{
                    working=false;if(cancelFile!=null){try{File.Delete(cancelFile);}catch{}cancelFile=null;}
                    if(retryFile!=null){try{File.Delete(retryFile);}catch{}retryFile=null;}
                    if(!dialog.IsDisposed){apply.Enabled=!submitted;apply.Text=renderStarted?"已启动本批渲染":submitted?"请到达芬奇核对队列":applyText();organize.Enabled=true;choose.Enabled=path.Enabled=autoStart.Enabled=!submitted;close.Enabled=true;stop.Enabled=false;retry.Enabled=false;if(!submitted)bar.Visible=false;}
                }
            };
            dialog.FormClosing+=(s,e)=>{if(working&&!readingReport)e.Cancel=true;};
            dialog.FormClosed+=(s,e)=>{OperationProgress-=progressHandler;OperationError-=errorHandler;};
            StyleDialog(dialog);return dialog;
        }
    }
}
