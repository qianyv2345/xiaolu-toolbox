using System;
using System.Drawing;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xiaolu.Jianying;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        TextBox jianyingSource,jianyingManuscripts,jianyingOutput;
        ComboBox jianyingMode,jianyingProfile;DataGridView jianyingJobs;Label jianyingMessage,jianyingBackgroundHint;
        SoftCheckBox jianyingBackgroundRecognition,jianyingAutoStart;
        TaskCompletionSource<bool> jianyingResume;
        async Task AwaitJianyingReview(CancellationToken token){
            var gate=new TaskCompletionSource<bool>();jianyingResume=gate;
            ShowJianyingRetry("重试当前步骤");RefreshJianyingProgress();
            try{
                using(token.Register(()=>gate.TrySetCanceled())){
                    while(!gate.Task.IsCompleted){
                        await Task.WhenAny(gate.Task,Task.Delay(100,token));
                        token.ThrowIfCancellationRequested();NativeDesktop.CheckEscape();
                    }
                    await gate.Task;
                }
            }finally{jianyingResume=null;if(!IsDisposed)ShowJianyingRetry(null);}
        }
        SoftButton jianyingPickManuscripts,jianyingStart,jianyingStop,jianyingScan,jianyingRetry;
        readonly List<Control> jianyingInputs=new List<Control>();
        List<SubtitleJob> jianyingPlan=new List<SubtitleJob>();CancellationTokenSource jianyingCancellation;JianyingWorkspace jianyingWorkspace;
        List<SubtitleJob> jianyingRetryBatch;
        bool jianyingRunning;
        bool jianyingFoldersDirty,jianyingPicking;
        SoftProgressBar jianyingProgress;System.Windows.Forms.Timer jianyingProgressTimer;
        DateTime jianyingStarted,jianyingStepStarted;string jianyingStep,jianyingCurrentFile;int jianyingCompleted,jianyingTotal,jianyingCurrentIndex;
        void ReportJianying(string step){jianyingStep=step;jianyingStepStarted=DateTime.Now;RefreshJianyingProgress();}
        static string JianyingInteractionHint(bool canLeaveForeground){return canLeaveForeground?
            "现在可切出：剪映不能最小化，电脑不能锁屏；生成后回到剪映继续。点击停止中止。":
            "当前需保持剪映前台，鼠标键盘由程序使用；按 Esc 或点击停止中止。";}
        void RefreshJianyingProgress(){
            if(IsDisposed||!jianyingRunning)return;
            jianyingProgress.Value=jianyingTotal==0?0:jianyingCompleted*100/jianyingTotal;
            jianyingMessage.Text="已完成 "+jianyingCompleted+" / "+jianyingTotal+" 个"+(String.IsNullOrEmpty(jianyingCurrentFile)?" · 准备中":" · 当前第 "+jianyingCurrentIndex+" 个："+jianyingCurrentFile)+" · 总用时 "+(int)(DateTime.Now-jianyingStarted).TotalSeconds+" 秒\n"+
                "当前步骤："+jianyingStep+" · 本步骤 "+(int)(DateTime.Now-jianyingStepStarted).TotalSeconds+" 秒\n"+
                (jianyingResume!=null?"请检查剪映窗口，点「重试当前步骤」继续本集。":JianyingInteractionHint(jianyingWorkspace!=null&&jianyingWorkspace.RecognitionCanLeaveForeground));
        }
        void BuildJianying(){
            var page=Page("剪映");page.AutoScroll=true;
            var layout=UI.Stack(page,38,284,0,96);layout.Dock=DockStyle.Top;
            layout.Height=Math.Max(585,page.ClientSize.Height);page.SizeChanged+=(s,e)=>layout.Height=Math.Max(585,page.ClientSize.Height);
            layout.Controls.Add(new Label{Text="剪映 · 批量字幕",Dock=DockStyle.Fill,Font=new Font(Font.FontFamily,18,FontStyle.Bold)},0,0);
            RoundCardPanel jyCard;
            var cardTable=UI.CardStack(out jyCard,16,8,true,12,42,50,42,42,42,46);
            jyCard.Margin=new Padding(0,0,0,4);
            jianyingMode=UI.Combo(200,"智能识别（无文稿）","文稿匹配（TXT / MD）");
            jianyingSource=UI.Text(300);jianyingManuscripts=UI.Text(300);jianyingOutput=UI.Text(300);
            jianyingSource.Text=Preferences.JianyingSource;jianyingManuscripts.Text=Preferences.JianyingManuscripts;jianyingOutput.Text=Preferences.JianyingOutput;
            jianyingProfile=UI.Combo(175,"Final Cut Pro X","Premiere Pro","Custom1","Custom2","Custom3");
            var readKeys=UI.Button("读取本机快捷键",(s,e)=>ReadJianyingShortcuts(),160);
            cardTable.Controls.Add(UI.WrapRow(42,UI.Label("处理模式",80),jianyingMode,UI.Label("快捷键方案",90),jianyingProfile,readKeys),0,0);
            jianyingBackgroundRecognition=new SoftCheckBox{Text="识别时可切出（试验）",AutoSize=true,Checked=false,Margin=new Padding(0,2,0,0)};
            jianyingBackgroundHint=new Label{Text="按运行提示切换窗口；剪映勿最小化或锁屏。",Dock=DockStyle.Fill,Margin=Padding.Empty,UseMnemonic=false};
            jianyingAutoStart=new SoftCheckBox{Text="自动启动剪映",AutoSize=true,Checked=true,Margin=new Padding(12,2,0,0)};
            var backgroundRow=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=2,Margin=Padding.Empty};
            backgroundRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));backgroundRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));backgroundRow.RowStyles.Add(new RowStyle(SizeType.Absolute,24));backgroundRow.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            backgroundRow.Controls.Add(jianyingBackgroundRecognition,0,0);backgroundRow.Controls.Add(jianyingAutoStart,1,0);
            backgroundRow.Controls.Add(jianyingBackgroundHint,0,1);backgroundRow.SetColumnSpan(jianyingBackgroundHint,2);cardTable.Controls.Add(backgroundRow,0,1);
            var sourceBrowse=UI.Button("选择素材",async(s,e)=>await PickJianyingFolder(jianyingSource,"选择素材文件夹"),120);
            cardTable.Controls.Add(UI.FlexRow(new Control[]{UI.Label("素材文件夹",100),jianyingSource,sourceBrowse},0,100,0),0,2);
            jianyingPickManuscripts=UI.Button("选择文稿",async(s,e)=>await PickJianyingFolder(jianyingManuscripts,"选择对应文稿文件夹"),120);
            cardTable.Controls.Add(UI.FlexRow(new Control[]{UI.Label("文稿文件夹",100),jianyingManuscripts,jianyingPickManuscripts},0,100,0),0,3);
            var outputBrowse=UI.Button("选择输出目录",async(s,e)=>await PickJianyingFolder(jianyingOutput,"选择 SRT 输出目录"),120);
            cardTable.Controls.Add(UI.FlexRow(new Control[]{UI.Label("字幕输出目录",100),jianyingOutput,outputBrowse},0,100,0),0,4);
            jianyingScan=UI.Button("扫描与配对",(s,e)=>ScanJianyingJobs(),112);
            jianyingStart=UI.Button("开始批处理",async(s,e)=>await StartJianyingBatch(),116,true);jianyingStart.Enabled=false;
            jianyingRetry=UI.Button("重试当前步骤",async(s,e)=>await RetryJianyingBatch(),138,true);jianyingRetry.Name="JianyingRetry";ShowJianyingRetry(null);
            jianyingStop=UI.Button("停止",(s,e)=>StopJianyingBatch(),72);jianyingStop.Enabled=false;
            var checkAll=UI.Button("勾选可处理",(s,e)=>{foreach(DataGridViewRow row in jianyingJobs.Rows)row.Cells[0].Value=((SubtitleJob)row.Tag).Ready;},110);
            var uncheck=UI.Button("取消勾选",(s,e)=>{foreach(DataGridViewRow row in jianyingJobs.Rows)row.Cells[0].Value=false;},90);
            cardTable.Controls.Add(UI.WrapRow(46,jianyingScan,jianyingStart,jianyingStop,checkAll,uncheck,UI.Button("打开输出目录",(s,e)=>{try{OpenFolder(jianyingOutput.Text);}catch(Exception error){jianyingMessage.Text=error.Message;}},120)),0,5);
            layout.Controls.Add(jyCard,0,1);
            jianyingJobs=UI.Grid();UI.CheckColumn(jianyingJobs);UI.Column(jianyingJobs,"media","素材",145);UI.Column(jianyingJobs,"manuscript","对应文稿",145);UI.Column(jianyingJobs,"output","输出文件名",145);UI.Column(jianyingJobs,"state","状态",290);layout.Controls.Add(jianyingJobs,0,2);
            jianyingJobs.CellMouseDown+=(s,e)=>{if(!jianyingRunning&&e.RowIndex>=0&&e.ColumnIndex==0){var row=jianyingJobs.Rows[e.RowIndex];if(((SubtitleJob)row.Tag).Ready)row.Cells[0].Value=!Convert.ToBoolean(row.Cells[0].Value);}};
            var progressPanel=new Panel{Dock=DockStyle.Fill};
            jianyingProgress=new SoftProgressBar{Dock=DockStyle.Top,Height=20,Visible=false};
            jianyingMessage=new Label{Text="",Dock=DockStyle.Fill,Padding=new Padding(0,6,0,0),UseMnemonic=false};
            var feedback=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=Padding.Empty,Padding=Padding.Empty};
            feedback.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));feedback.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            feedback.Controls.Add(jianyingMessage,0,0);jianyingRetry.Anchor=AnchorStyles.Right;feedback.Controls.Add(jianyingRetry,1,0);
            progressPanel.Controls.Add(feedback);progressPanel.Controls.Add(jianyingProgress);layout.Controls.Add(progressPanel,0,3);
            jianyingProgressTimer=new System.Windows.Forms.Timer{Interval=1000};jianyingProgressTimer.Tick+=(s,e)=>RefreshJianyingProgress();
            Disposed+=(s,e)=>jianyingProgressTimer.Dispose();
            jianyingInputs.AddRange(new Control[]{jianyingSource,jianyingManuscripts,jianyingOutput,jianyingMode,jianyingProfile,readKeys,jianyingBackgroundRecognition,jianyingAutoStart,sourceBrowse,jianyingPickManuscripts,outputBrowse,checkAll,uncheck,jianyingScan});
            jianyingMode.SelectedIndexChanged+=(s,e)=>{UpdateJianyingMode();ClearJianyingPreview();};
            foreach(var field in new[]{jianyingSource,jianyingManuscripts,jianyingOutput}){
                field.TextChanged+=(s,e)=>{jianyingFoldersDirty=true;ClearJianyingPreview();};
                field.Validated+=(s,e)=>SaveJianyingFolders();
            }
            FormClosing+=(s,e)=>SaveJianyingFolders();
            UpdateJianyingMode();
        }
        void SaveJianyingFolders(){
            if(!jianyingFoldersDirty)return;
            Preferences.JianyingSource=jianyingSource.Text.Trim();Preferences.JianyingManuscripts=jianyingManuscripts.Text.Trim();Preferences.JianyingOutput=jianyingOutput.Text.Trim();
            try{Preferences.Save();jianyingFoldersDirty=false;}catch(Exception error){jianyingMessage.Text="目录保存失败："+error.Message;}
        }
        async Task PickJianyingFolder(TextBox field,string title){
            if(jianyingPicking||jianyingRunning)return;
            jianyingPicking=true;
            try{
                string path=await PathPicker.ChooseFolderAsync(this,title,field.Text,Preferences.LastDirectory);
                if(path!=null&&!IsDisposed&&!jianyingRunning){field.Text=path;Preferences.LastDirectory=path;jianyingFoldersDirty=true;SaveJianyingFolders();}
            }catch(Exception error){if(!IsDisposed)jianyingMessage.Text="无法打开目录："+error.Message;}
            finally{jianyingPicking=false;}
        }
        void UpdateJianyingMode(){bool manuscript=jianyingMode.SelectedIndex==1;jianyingManuscripts.Enabled=manuscript;jianyingPickManuscripts.Enabled=manuscript;}
        void SetJianyingInputsEnabled(bool enabled){foreach(var control in jianyingInputs)control.Enabled=enabled;if(enabled)UpdateJianyingMode();}
        void ShowJianyingRetry(string text){if(text!=null)jianyingRetry.Text=text;jianyingRetry.Enabled=jianyingRetry.Visible=text!=null;}
        void ResetJianyingRetry(){jianyingRetryBatch=null;ShowJianyingRetry(null);}
        void ClearJianyingPreview(){if(jianyingJobs==null||jianyingRunning)return;ResetJianyingRetry();jianyingPlan.Clear();jianyingJobs.Rows.Clear();if(jianyingProgress!=null)jianyingProgress.Visible=false;if(jianyingStart!=null)jianyingStart.Enabled=false;if(jianyingMessage!=null)jianyingMessage.Text="条件已变更，请重新扫描。";}
        void ScanJianyingJobs(){
            SaveJianyingFolders();
            ResetJianyingRetry();
            jianyingProgress.Visible=false;
            try{
                var jobs=SubtitlePlan.Scan(jianyingSource.Text,jianyingManuscripts.Text,jianyingOutput.Text,jianyingMode.SelectedIndex==1?SubtitleMode.Manuscript:SubtitleMode.Speech);jianyingPlan=jobs;
                jianyingJobs.Rows.Clear();
                foreach(var job in jobs){int index=jianyingJobs.Rows.Add(job.Ready,Path.GetFileName(job.MediaPath),job.ManuscriptPath==null?"—":Path.GetFileName(job.ManuscriptPath),Path.GetFileName(job.OutputPath),job.Ready?"可处理":job.Problem);jianyingJobs.Rows[index].Tag=job;}
                bool ready=LocalOcr.Available(LocalOcr.FindRuntime());jianyingStart.Enabled=ready&&jobs.Any(j=>j.Ready);
                jianyingMessage.Text="扫描 "+jobs.Count+" 个素材，可处理 "+jobs.Count(j=>j.Ready)+" 个，需处理问题 "+jobs.Count(j=>!j.Ready)+" 个。"+(ready?"":"\n缺少识别运行库，请使用包含 jianying-runtime 的完整包。");
            }catch(Exception error){jianyingJobs.Rows.Clear();jianyingPlan.Clear();jianyingStart.Enabled=false;jianyingMessage.Text=error.Message;}
        }
        async Task RetryJianyingBatch(){
            if(jianyingResume!=null){jianyingRetry.Enabled=false;jianyingResume.TrySetResult(true);return;}
            if(jianyingRetryBatch!=null)await StartJianyingBatch(jianyingRetryBatch);
        }
        async Task StartJianyingBatch(List<SubtitleJob> previousBatch=null){
            if(jianyingRunning||jianyingPicking||upgradeExitRequested||exiting)return;
            if(busy){jianyingMessage.Text="工具箱正在处理其他任务，完成后可继续本批字幕。";return;}
            bool keysReady=false;try{keysReady=confirmedJianyingShortcuts!=null&&confirmedJianyingShortcuts.Name==jianyingProfile.Text;if(keysReady)confirmedJianyingShortcuts.CheckUnchanged();}catch{keysReady=false;}
            if(!keysReady&&!ReadJianyingShortcuts())return;
            var selected=previousBatch??jianyingJobs.Rows.Cast<DataGridViewRow>().Where(r=>Convert.ToBoolean(r.Cells[0].Value)).Select(r=>(SubtitleJob)r.Tag).ToList();
            var pending=selected.Where(job=>!job.Published).ToList();
            if(pending.Count==0){jianyingMessage.Text="没有未完成的素材。";return;}
            ResetJianyingRetry();jianyingRunning=true;jianyingCancellation=new CancellationTokenSource();SetJianyingInputsEnabled(false);jianyingStart.Enabled=false;jianyingStop.Enabled=true;
            jianyingTotal=selected.Count;jianyingCompleted=selected.Count(job=>job.Published);jianyingCurrentIndex=0;jianyingCurrentFile="";jianyingStarted=DateTime.Now;jianyingProgress.Visible=true;
            ReportJianying("即将切换剪映，新建专用草稿");jianyingProgressTimer.Start();
            string folder=Path.Combine(ResolveBackend.Logs,"jianying-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
            try{
                await Task.Delay(800,jianyingCancellation.Token);
                confirmedJianyingShortcuts.CheckUnchanged();
                jianyingWorkspace=new JianyingWorkspace(LocalOcr.FindRuntime(),folder,jianyingProfile.Text,message=>{if(!IsDisposed)ReportJianying(message);},jianyingBackgroundRecognition.Checked);
                jianyingWorkspace.ResumeObservation=AwaitJianyingReview;
                await jianyingWorkspace.Prepare(jianyingCancellation.Token,jianyingAutoStart.Checked);
                var mode=jianyingMode.SelectedIndex==1?SubtitleMode.Manuscript:SubtitleMode.Speech;
                await new SubtitleBatch(jianyingWorkspace).Run(pending,mode,job=>{
                    if(IsDisposed)return;foreach(DataGridViewRow row in jianyingJobs.Rows)if(Object.ReferenceEquals(row.Tag,job))row.Cells[4].Value=job.State;
                    jianyingCurrentIndex=selected.IndexOf(job)+1;jianyingCurrentFile=Path.GetFileName(job.MediaPath);jianyingCompleted=selected.Count(j=>j.Published);ReportJianying(job.State);
                },jianyingCancellation.Token);
                jianyingMessage.Text="所选 "+selected.Count+" 个素材处理完成。SRT 已保存到指定目录。";
            }catch(Exception error){
                try{Directory.CreateDirectory(folder);File.WriteAllText(Path.Combine(folder,"error.txt"),error.ToString(),Encoding.UTF8);}catch(IOException){}catch(UnauthorizedAccessException){}
                if(!IsDisposed){
                    if(pending.Any(job=>!job.Published))jianyingRetryBatch=selected;
                    jianyingMessage.Text=(jianyingCancellation.IsCancellationRequested||error is OperationCanceledException?"已停止。":"已暂停："+error.Message)+
                        "\n已保存 "+jianyingCompleted+" / "+jianyingTotal+" 个；当前文件："+(String.IsNullOrEmpty(jianyingCurrentFile)?"尚未开始":jianyingCurrentFile)+
                        (jianyingRetryBatch==null?"\n已保存的字幕保留。":"\n检查剪映窗口后点「重试未完成项」，将跳过已保存的字幕。");
                }
            }
            finally{
                jianyingProgressTimer.Stop();if(jianyingWorkspace!=null){jianyingWorkspace.Dispose();jianyingWorkspace=null;}jianyingCancellation.Dispose();jianyingCancellation=null;jianyingRunning=false;
                if(!IsDisposed){SetJianyingInputsEnabled(true);jianyingStop.Enabled=false;jianyingStart.Enabled=false;ShowJianyingRetry(jianyingRetryBatch==null?null:"重试未完成项");}
            }
        }
        void StopJianyingBatch(){if(jianyingCancellation!=null)jianyingCancellation.Cancel();}
        internal void LoadJianyingWorkbench(object data){
            FormClosing+=(s,e)=>{exiting=true;e.Cancel=false;StopJianyingBatch();};
            jianyingSource.Text=Data.Text(data,"source");jianyingManuscripts.Text=Data.Text(data,"manuscripts");jianyingOutput.Text=Data.Text(data,"output");jianyingMode.SelectedIndex=Data.Text(data,"mode")=="manuscript"?1:0;
            jianyingBackgroundRecognition.Checked=Data.Bool(data,"backgroundRecognition");
            Navigate("剪映");
            string profile=Data.Text(data,"profile");if(jianyingProfile.Items.Contains(profile))jianyingProfile.SelectedItem=profile;ScanJianyingJobs();
            var names=Data.Items(Data.Get(data,"files")).Select(Convert.ToString).ToArray();if(names.Length>0)foreach(DataGridViewRow row in jianyingJobs.Rows)row.Cells[0].Value=((SubtitleJob)row.Tag).Ready&&names.Contains(Path.GetFileName(((SubtitleJob)row.Tag).MediaPath));
            Text="小鹿的妙妙工具箱 · 剪映自动化试验";
        }
    }
}
