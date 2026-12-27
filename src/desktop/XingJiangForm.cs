using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        internal XingJiangBridgeService XingJiangBridge;
        internal Func<string,string,bool> XingJiangAutoLauncherForTest;
        Label xjSummaryLabel,xjRenderWatchLabel;
        StatusBadge xjStatusBadge;
        SoftButton xjSendRoughBtn,xjLaunchBtn;
        TextBox xjProjectsRootBox,xjTemplateBox;
        ComboBox xjTargetBinCombo;
        SoftCheckBox xjAutoPushCheck,xjAutoImportCheck,xjAutoStartCheck;
        RoundedTextArea xjLogArea;
        bool loadingXingJiangUi, deferredXingJiangFolders;
        bool wasResolveRendering;
        bool lastXingJiangOnline;
        int lastXingJiangPort;
        DateTime xjLastAutoLaunchUtc=DateTime.MinValue;
        string pendingRenderProject;

        static readonly TimeSpan XingJiangLaunchCooldown=TimeSpan.FromSeconds(15);
        static readonly string[] RoughCutExtensions={".mp4",".mov",".mkv",".avi",".webm",".m4v",".ts"};

        void BuildXingJiangSync(){
            var page=ResolvePage("星酱联动");
            page.Name="XingJiangSyncPage";

            var layout=UI.Stack(page,48,126,158,0);layout.Padding=new Padding(0,10,0,12);
            var summaryRow=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3,RowCount=1,Margin=Padding.Empty,Padding=Padding.Empty};
            summaryRow.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            summaryRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            summaryRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            summaryRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            var subtitles = UI.Button("本集字幕任务", (s, e) => OpenSubtitleJob(), 148);
            subtitles.Margin = new Padding(12, 0, 0, 8);
            summaryRow.Controls.Add(subtitles, 2, 0);
            xjSummaryLabel=new Label{Text="达芬奇项目：未连接",Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true,UseMnemonic=false,Margin=Padding.Empty};
            xjSummaryLabel.Name="XingJiangSummary";xjSummaryLabel.Margin=new Padding(0,0,0,8);TrackFullText(xjSummaryLabel);
            xjStatusBadge=new StatusBadge{Text="星酱声幕未启动",Height=28,Tone=BadgeTone.Neutral,Anchor=AnchorStyles.Right,Margin=new Padding(12,0,0,8)};
            xjStatusBadge.Name="XingJiangStatusBadge";
            summaryRow.Controls.Add(xjSummaryLabel,0,0);summaryRow.Controls.Add(xjStatusBadge,1,0);
            layout.Controls.Add(summaryRow,0,0);

            RoundCardPanel xjPathCard;
            var pathTable=UI.CardStack(out xjPathCard,14,10,true,12,48,48);
            xjProjectsRootBox=UI.Text(280);xjProjectsRootBox.Name="XingJiangProjectsRoot";xjProjectsRootBox.Text=Preferences.XingJiangProjectsRoot;
            var pickRoot=UI.Button("选择目录",async(s,e)=>{await Pick(xjProjectsRootBox,"选择短剧项目总目录");SaveXingJiangPreferences();SyncXingJiangContext();},104);
            var initDir=UI.Button("按模版建目录",(s,e)=>InitializeCurrentProjectFolder(),132);
            var openProjDir=UI.Button("打开项目目录",(s,e)=>OpenCurrentProjectFolder(false),122);
            pathTable.Controls.Add(UI.FlexRow(new Control[]{UI.Label("项目总目录",86),xjProjectsRootBox,pickRoot,initDir,openProjDir},0,100,0,0,0),0,0);

            xjTargetBinCombo=UI.Combo(220);xjTargetBinCombo.Name="XingJiangTargetBin";
            xjTemplateBox=UI.Text(220);xjTemplateBox.Name="XingJiangTemplateDir";xjTemplateBox.Text=Preferences.XingJiangTemplateDir;
            var pickTpl=UI.Button("选择模版",async(s,e)=>{await Pick(xjTemplateBox,"选择项目模版文件夹（例如 D:\\2233bf\\1模版）");SaveXingJiangPreferences();SyncXingJiangContext();},104);
            pathTable.Controls.Add(UI.FlexRow(new Control[]{UI.Label("回导素材箱",86),xjTargetBinCombo,UI.Label("模版路径",72),xjTemplateBox,pickTpl},0,48,0,52,0),0,1);
            layout.Controls.Add(xjPathCard,0,1);

            RoundCardPanel xjOpCard;
            var opTable=UI.CardStack(out xjOpCard,14,10,true,12,42,48,38);
            xjAutoPushCheck=new SoftCheckBox{Text="渲染后自动推给星酱",Name="XingJiangAutoPush",Checked=Preferences.XingJiangAutoPushRender,AutoSize=true,Margin=new Padding(0,4,18,4)};
            xjAutoImportCheck=new SoftCheckBox{Text="星酱导出后自动导回达芬奇",Name="XingJiangAutoImport",Checked=Preferences.XingJiangAutoImportOutputs,AutoSize=true,Margin=new Padding(0,4,18,4)};
            xjAutoStartCheck=new SoftCheckBox{Text="推给星酱后自动开始处理",Name="XingJiangAutoStart",Checked=Preferences.XingJiangAutoStartBatch,AutoSize=true,Margin=new Padding(0,4,12,4)};
            opTable.Controls.Add(UI.WrapRow(42,xjAutoPushCheck,xjAutoImportCheck,xjAutoStartCheck),0,0);

            xjSendRoughBtn=UI.Button("发送粗剪到星酱",async(s,e)=>await SendCurrentProjectRoughCuts(false),160,false);xjSendRoughBtn.Name="XingJiangSendRough";
            var importOutBtn=UI.Button("立即导回星酱输出",async(s,e)=>await ImportLatestXingJiangOutputs(),170);importOutBtn.Name="XingJiangImportOutputs";
            xjLaunchBtn=UI.Button("启动星酱",async(s,e)=>await OpenXingJiangWindow(),156,true);xjLaunchBtn.Name="XingJiangLaunch";xjLaunchBtn.Icon=Icons.Play;xjLaunchBtn.AccessibleName="启动星酱";
            var openRoughBtn=UI.Button("打开粗剪目录",(s,e)=>OpenCurrentProjectFolder(true),126);openRoughBtn.Name="XingJiangOpenRough";
            opTable.Controls.Add(UI.WrapRow(48,xjSendRoughBtn,importOutBtn,xjLaunchBtn,openRoughBtn),0,1);

            xjRenderWatchLabel=new Label{Text="自动联动预设：仅预设「星酱横屏」→ 16:9 ·「星酱竖屏」→ 9:16 渲染完成时推给或拉起星酱",Dock=DockStyle.Fill,AutoEllipsis=true,UseMnemonic=false,Padding=new Padding(0,4,0,2)};
            opTable.Controls.Add(xjRenderWatchLabel,0,2);
            layout.Controls.Add(xjOpCard,0,2);

            xjLogArea=new RoundedTextArea();xjLogArea.Editor.Name="XingJiangLog";xjLogArea.Editor.ReadOnly=true;
            xjLogArea.Editor.Text="连接达芬奇并启动星酱后，可发送当前项目的粗剪。开启自动导回后，字幕与音频会同步到所选素材箱。";
            layout.Controls.Add(xjLogArea,0,3);

            xjProjectsRootBox.Leave+=(s,e)=>{SaveXingJiangPreferences();SyncXingJiangContext();};
            xjTemplateBox.Leave+=(s,e)=>{SaveXingJiangPreferences();SyncXingJiangContext();};
            xjTargetBinCombo.DropDownClosed += (s, e) => {
                if (deferredXingJiangFolders && !loadingXingJiangUi) Dispatch(() => RefreshXingJiangTargetBins());
            };
            xjTargetBinCombo.SelectedIndexChanged+=(s,e)=>{if(!loadingXingJiangUi)SaveXingJiangPreferences();};
            xjAutoPushCheck.CheckedChanged+=(s,e)=>{
                if(loadingXingJiangUi)return;
                SaveXingJiangPreferences();
                if(xjAutoPushCheck.Checked)TryAutoLaunchXingJiang("已启用「渲染后自动推给星酱」，正在自动启动星酱声幕...","正在自动启动星酱声幕...",BuildCurrentProjectHandoffJson());
            };
            xjAutoImportCheck.CheckedChanged+=(s,e)=>{if(!loadingXingJiangUi)SaveXingJiangPreferences();};
            xjAutoStartCheck.CheckedChanged+=(s,e)=>{if(!loadingXingJiangUi)SaveXingJiangPreferences();};

            RefreshXingJiangTargetBins();
            UpdateXingJiangLaunchButton(false);
        }

        void SaveXingJiangPreferences(){
            if(loadingXingJiangUi)return;
            if(xjProjectsRootBox!=null&&!String.IsNullOrWhiteSpace(xjProjectsRootBox.Text))Preferences.XingJiangProjectsRoot=xjProjectsRootBox.Text.Trim();
            if(xjTemplateBox!=null&&!String.IsNullOrWhiteSpace(xjTemplateBox.Text))Preferences.XingJiangTemplateDir=xjTemplateBox.Text.Trim();
            if(xjAutoPushCheck!=null)Preferences.XingJiangAutoPushRender=xjAutoPushCheck.Checked;
            if(xjAutoImportCheck!=null)Preferences.XingJiangAutoImportOutputs=xjAutoImportCheck.Checked;
            if(xjAutoStartCheck!=null)Preferences.XingJiangAutoStartBatch=xjAutoStartCheck.Checked;
            if(xjTargetBinCombo!=null){
                var sel=xjTargetBinCombo.SelectedItem as MediaFolder;
                if(sel!=null)Preferences.XingJiangTargetBin=sel.Id;
            }
            try{Preferences.Save();}catch(Exception error){SetStatus("星酱联动设置保存失败。"+error.Message);}
        }

        void RefreshXingJiangTargetBins(bool changed = false) {
            if (xjTargetBinCombo == null) return;
            var choices = new List<MediaFolder> {
                new MediaFolder { Id = "__AUTO__", Path = "智能修正输出（自动创建）" },
                new MediaFolder { Id = "__ROOT__", Path = "Master 根目录" }
            };
            choices.AddRange(Folders);
            string target = Preferences.XingJiangTargetBin;
            if (String.IsNullOrEmpty(target) || target == "智能修正输出") target = "__AUTO__";
            if (!choices.Any(f => f.Id == target))
                choices.Add(new MediaFolder { Id = target, Path = "原素材箱不可用，请重新选择" });
            loadingXingJiangUi = true;
            try {
                deferredXingJiangFolders = !MediaFolderPicker.Refresh(xjTargetBinCombo, choices, target, changed);
            } finally { loadingXingJiangUi = false; }
        }

        internal void UpdateXingJiangLaunchButton(bool online){
            if(xjLaunchBtn!=null){
                string label=online?"切到星酱窗口":"启动星酱";
                string icon=online?Icons.Screen:Icons.Play;
                bool launchPrimary=!online;
                bool changed=xjLaunchBtn.Text!=label||xjLaunchBtn.Icon!=icon||xjLaunchBtn.Primary!=launchPrimary;
                xjLaunchBtn.Text=label;
                xjLaunchBtn.AccessibleName=label;
                xjLaunchBtn.Icon=icon;
                xjLaunchBtn.Primary=launchPrimary;
                if(changed)xjLaunchBtn.Invalidate();
            }
            if(xjSendRoughBtn!=null&&xjSendRoughBtn.Primary!=online){
                xjSendRoughBtn.Primary=online;
                xjSendRoughBtn.Invalidate();
            }
        }

        internal Func<bool> XingJiangOnlineCheckerForTest;

        bool CheckXingJiangOnline(out int port,out string exe){
            if(XingJiangOnlineCheckerForTest!=null){
                port=XingJiangOnlineCheckerForTest()?19888:0;
                exe="";
                return port>0;
            }
            return XingJiangBridgeService.IsXingJiangOnline(out port,out exe);
        }

        internal void SyncXingJiangContext(){
            bool connected=!String.IsNullOrEmpty(CurrentId);
            string projDir=XingJiangBridgeService.ResolveProjectDirectory(Preferences.XingJiangProjectsRoot,CurrentName);
            int port;string exe;
            bool xjOnline=CheckXingJiangOnline(out port,out exe);
            lastXingJiangOnline=xjOnline;lastXingJiangPort=port;
            object[] presetsSnapshot=new object[0];
            if(connected){
                try{Preferences.RememberXingJiangProject(CurrentId,CurrentName);}
                catch(Exception ex){AppendXingJiangLog("项目标识映射未能保存。"+ex.Message);}
                var stored=Data.Items(Data.Get(Preferences.Project(CurrentId),"renderConfigs"));
                if(stored.Length>0)presetsSnapshot=stored;
            }
            if(XingJiangBridge!=null){
                XingJiangBridge.UpdateContext(connected,CurrentId,CurrentName,Preferences.XingJiangProjectsRoot,Preferences.XingJiangTemplateDir,presetsSnapshot);
            }
            if(xjSummaryLabel!=null){
                string projState=connected?("达芬奇项目："+CurrentName+(Directory.Exists(projDir)?"（目录已存在）":"（目录未创建）")):"达芬奇项目：未连接";
                if(xjSummaryLabel.Text!=projState)xjSummaryLabel.Text=projState;
            }
            if(xjStatusBadge!=null){
                string badgeText=xjOnline?("星酱声幕在线 (:"+port+")"):"星酱声幕未启动";
                BadgeTone badgeTone=xjOnline?BadgeTone.Success:BadgeTone.Neutral;
                if(xjStatusBadge.Text!=badgeText)xjStatusBadge.Text=badgeText;
                if(xjStatusBadge.Tone!=badgeTone)xjStatusBadge.Tone=badgeTone;
            }
            UpdateXingJiangLaunchButton(xjOnline);
        }

        internal void HandleSnapshotXingJiangPresets(object state){
            object info=Data.Get(state,"xingJiangPresetInstall");
            if(info==null)return;
            string[] installed=Data.Items(Data.Get(info,"installed")).Select(x=>Convert.ToString(x)).Where(x=>!String.IsNullOrEmpty(x)).ToArray();
            string[] warnings=Data.Items(Data.Get(info,"warnings")).Select(x=>Convert.ToString(x)).Where(x=>!String.IsNullOrEmpty(x)).ToArray();
            if(installed.Length>0){
                string msg="已自动为当前项目安装星酱预设："+String.Join("、",installed);
                AppendXingJiangLog(msg);
                SetStatus(msg);
            }
            if(warnings.Length>0){
                AppendXingJiangLog("星酱预设自动安装提示："+String.Join("；",warnings));
            }
        }

        Task<Tuple<bool,string>> SendHandoff(string json){
            int port;string exe;
            if(!CheckXingJiangOnline(out port,out exe)||testMode)return Task.FromResult(Tuple.Create(false,"星酱未连接"));
            return Task.Run(()=>XingJiangBridgeService.SendToPeer(port,json));
        }

        string BuildCurrentProjectHandoffJson(){
            string projDir=XingJiangBridgeService.ResolveProjectDirectory(Preferences.XingJiangProjectsRoot,CurrentName);
            return XingJiangBridgeService.HandoffJson(CurrentId,CurrentName,projDir,"","",new string[0],false);
        }

        static string[] ListRoughCutVideos(string directory){
            if(String.IsNullOrEmpty(directory)||!Directory.Exists(directory))return new string[0];
            return Directory.GetFiles(directory)
                .Where(f=>RoughCutExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
                .OrderBy(f=>f,new NaturalComparer())
                .ToArray();
        }

        bool StartXingJiangProcess(string handoffJson){
            if(XingJiangAutoLauncherForTest!=null)return XingJiangAutoLauncherForTest(Preferences.XingJiangExePath,handoffJson??"");
            XingJiangBridgeService.LaunchXingJiang(Preferences.XingJiangExePath,handoffJson??"");
            return true;
        }

        internal bool TryAutoLaunchXingJiang(string logReason,string statusText,string handoffJson=""){
            int port;string exe;
            if(CheckXingJiangOnline(out port,out exe))return false;
            if((DateTime.UtcNow-xjLastAutoLaunchUtc)<XingJiangLaunchCooldown)return false;
            if(testMode&&XingJiangAutoLauncherForTest==null)return false;
            xjLastAutoLaunchUtc=DateTime.UtcNow;
            try{
                if(!StartXingJiangProcess(handoffJson))return false;
                if(!String.IsNullOrEmpty(logReason))AppendXingJiangLog(logReason);
                if(!String.IsNullOrEmpty(statusText))SetStatus(statusText);
                return true;
            }catch(Exception error){
                AppendXingJiangLog("自动启动星酱失败："+error.Message);
                SetStatus("自动启动星酱失败："+error.Message);
                return false;
            }
        }

        void AppendXingJiangLog(string text){
            string line="["+DateTime.Now.ToString("HH:mm:ss")+"] "+text;
            if(xjLogArea!=null&&!xjLogArea.IsDisposed){
                string existing=xjLogArea.Editor.Text;
                string updated=String.IsNullOrEmpty(existing)?line:(line+"\r\n"+existing);
                if(updated.Length>8000){
                    int cut=updated.LastIndexOf('\n',8000);
                    updated=cut>0?updated.Substring(0,cut).TrimEnd('\r','\n'):updated.Substring(0,8000);
                }
                xjLogArea.Editor.Text=updated;
                xjLogArea.Editor.SelectionStart=0;
                xjLogArea.Editor.SelectionLength=0;
            }
        }

        internal void NotifyRenderQueued(string projectId,object[] configs){
            if(configs==null||configs.Length==0)return;
            foreach(var item in configs){
                string preset=Data.Text(item,"preset");
                if(!XingJiangBridgeService.IsXingJiangAutoLaunchPreset(preset))continue;
                string target=Data.Text(item,"target");
                if(String.IsNullOrWhiteSpace(target))continue;
                pendingRenderProject=projectId;break;
            }
        }

        internal async Task HandleResolveTickForXingJiang(object tick){
            bool rendering=Data.Bool(tick,"rendering");
            bool renderEnded=wasResolveRendering&&!rendering;
            wasResolveRendering=rendering;
            try{await CompleteRenderXingJiangHandoff(tick,renderEnded);}
            catch(Exception ex){AppendXingJiangLog("粗剪交接未完成。"+ex.Message);SetStatus(ex.Message);}
            int port;string exe;
            bool online=CheckXingJiangOnline(out port,out exe);
            if(online!=lastXingJiangOnline||port!=lastXingJiangPort||(resolvePages.ContainsKey("星酱联动")&&resolvePages["星酱联动"].Visible)){
                SyncXingJiangContext();
            }
        }

        static string[] ResolveJobOutputVideoFiles(string targetDir,string outputFilename){
            if(String.IsNullOrWhiteSpace(targetDir)||!Directory.Exists(targetDir))return new string[0];
            string cleanName=(outputFilename??"").Trim();
            if(cleanName==""||cleanName.IndexOfAny(Path.GetInvalidFileNameChars())>=0)return new string[0];
            try{
                string candidate=Path.GetFullPath(Path.Combine(targetDir,cleanName));
                string ext=Path.GetExtension(candidate).ToLowerInvariant();
                if(RoughCutExtensions.Contains(ext)&&File.Exists(candidate))return new[]{candidate};
                if(ext==""){
                    var matches=RoughCutExtensions.Select(e=>candidate+e).Where(File.Exists).ToArray();
                    if(matches.Length==1)return matches;
                }
            }catch(IOException){return new string[0];}catch(ArgumentException){return new string[0];}catch(NotSupportedException){return new string[0];}
            return new string[0];
        }

        async Task PushOrAutoLaunchRoughCuts(string id,string projectName,string workspaceDir,string roughDir,string aspectHint,string[] files,string detail){
            CheckContext(id);
            string handoffJson=XingJiangBridgeService.HandoffJson(id,projectName,workspaceDir,roughDir,aspectHint,files,Preferences.XingJiangAutoStartBatch);
            var sent=await SendHandoff(handoffJson);CheckContext(id);
            if(sent.Item1){
                AppendXingJiangLog("渲染完成已推送星酱："+files.Length+" 个粗剪"+detail);
                SetStatus("渲染完成并已推送 "+files.Length+" 个粗剪到星酱声幕");
                return;
            }
            if(!TryAutoLaunchXingJiang("渲染完成且星酱未启动，已自动拉起并传入 "+files.Length+" 个粗剪"+detail,"渲染完成，已自动启动星酱声幕并载入粗剪...",handoffJson)){
                string reason="星酱尚未确认接收"+detail+"，请核对后手动发送。"+sent.Item2;
                AppendXingJiangLog(reason);SetStatus(reason);
            }
        }

        async Task PushCompletedXingJiangJobs(object[] completedJobs){
            string id=CurrentId,name=CurrentName;
            string ws=XingJiangBridgeService.ResolveProjectDirectory(Preferences.XingJiangProjectsRoot,CurrentName);
            var groups=new List<Tuple<string,string,string,List<string>>>();
            var groupIndex=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
            var seenFiles=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var job in completedJobs){
                string preset=Data.Text(job,"preset").Trim();
                string hint=XingJiangBridgeService.InferAspectHint(preset);
                string targetDir=Data.Text(job,"targetDir").Trim();
                string outputFilename=Data.Text(job,"outputFilename").Trim();
                string key=preset+"|"+hint+"|"+targetDir;
                int idx;
                if(!groupIndex.TryGetValue(key,out idx)){
                    idx=groups.Count;
                    groupIndex[key]=idx;
                    groups.Add(Tuple.Create(preset,hint,targetDir,new List<string>()));
                }
                var exact=await Task.Run(()=>ResolveJobOutputVideoFiles(targetDir,outputFilename));CheckContext(id);
                if(exact.Length==0)AppendXingJiangLog("未找到可确认的渲染输出："+outputFilename+"　"+targetDir);
                foreach(string f in exact){
                    if(seenFiles.Add(f))groups[idx].Item4.Add(f);
                }
            }
            foreach(var g in groups){
                string preset=g.Item1,hint=g.Item2,targetDir=g.Item3;
                var files=g.Item4.ToArray();
                string presetDesc="（预设 "+preset+" / "+(hint==""?"自动比例":hint)+"）";
                if(files.Length>0){
                    await PushOrAutoLaunchRoughCuts(id,name,ws,targetDir,hint,files,presetDesc);
                }else{
                    AppendXingJiangLog("渲染完成"+presetDesc+"，未能确认对应视频，请核对输出目录："+targetDir);
                }
            }
        }

        async Task CompleteRenderXingJiangHandoff(object tick,bool renderEnded){
            object jobsObj=Data.Get(tick,"xingJiangRenderJobs");
            if(jobsObj!=null){
                var completedJobs=Data.Items(jobsObj)
                    .Where(j=>XingJiangBridgeService.IsXingJiangAutoLaunchPreset(Data.Text(j,"preset")))
                    .ToArray();
                if(completedJobs.Length>0){
                    pendingRenderProject=null;
                    if(!Preferences.XingJiangAutoPushRender)return;
                    await PushCompletedXingJiangJobs(completedJobs);
                    return;
                }
            }
            if(!renderEnded)return;
            string watch=pendingRenderProject;
            pendingRenderProject=null;
            if(Preferences.XingJiangAutoPushRender&&watch!=null&&watch==CurrentId)
                AppendXingJiangLog("渲染已停止，当前没有确认完成的星酱输出，请核对渲染队列。");
        }

        void InitializeCurrentProjectFolder(){
            try{
                if(String.IsNullOrEmpty(CurrentName))throw new InvalidOperationException("请先在达芬奇中打开项目。");
                string projDir=XingJiangBridgeService.ResolveProjectDirectory(Preferences.XingJiangProjectsRoot,CurrentName);
                XingJiangBridgeService.InitializeProjectFromTemplate(Preferences.XingJiangTemplateDir,projDir);
                SyncXingJiangContext();
                AppendXingJiangLog("已按模版初始化项目目录："+projDir);
                SetStatus("已按模版初始化项目目录："+projDir);
            }catch(Exception error){
                AppendXingJiangLog("建目录失败："+error.Message);
                SetStatus(error.Message);
            }
        }

        void OpenCurrentProjectFolder(bool roughOnly){
            try{
                string projDir=XingJiangBridgeService.ResolveProjectDirectory(Preferences.XingJiangProjectsRoot,CurrentName);
                string target=roughOnly?Path.Combine(projDir,"粗剪"):projDir;
                if(String.IsNullOrEmpty(target)||!Directory.Exists(target))target=Preferences.XingJiangProjectsRoot;
                if(Directory.Exists(target))FolderLauncher.Open(target);
            }catch(Exception error){SetStatus(error.Message);}
        }

        async Task SendCurrentProjectRoughCuts(bool allowLaunchIfOffline){
            if(!xjSendRoughBtn.Enabled)return;
            xjSendRoughBtn.Enabled=false;string id=CurrentId;
            try{
                string projDir=XingJiangBridgeService.ResolveProjectDirectory(Preferences.XingJiangProjectsRoot,CurrentName);
                string roughDir=String.IsNullOrEmpty(projDir)?"":Path.Combine(projDir,"粗剪");
                if(String.IsNullOrEmpty(roughDir)||!Directory.Exists(roughDir))throw new InvalidOperationException("当前项目尚未找到粗剪目录："+roughDir);
                var files=await Task.Run(()=>ListRoughCutVideos(roughDir));CheckContext(id);
                if(files.Length==0)throw new InvalidOperationException("粗剪目录中暂无视频文件："+roughDir);
                string aspectHint="";
                if(!String.IsNullOrEmpty(CurrentId)){
                    var cfgs=Data.Items(Data.Get(Preferences.Project(CurrentId),"renderConfigs"));
                    foreach(var cfg in cfgs.Where(c=>Data.Bool(c,"checked")&&XingJiangBridgeService.IsXingJiangAutoLaunchPreset(Data.Text(c,"preset")))){
                        aspectHint=XingJiangBridgeService.InferAspectHint(Data.Text(cfg,"preset"));
                        if(aspectHint!="")break;
                    }
                    if(aspectHint==""){
                        foreach(var cfg in cfgs.Where(c=>Data.Bool(c,"checked"))){
                            aspectHint=XingJiangBridgeService.InferAspectHint(Data.Text(cfg,"preset"));
                            if(aspectHint!="")break;
                        }
                    }
                    if(aspectHint==""){
                        foreach(var cfg in cfgs.Where(c=>Data.Text(c,"target")!="")){
                            aspectHint=XingJiangBridgeService.InferAspectHint(Data.Text(cfg,"preset"));
                            if(aspectHint!="")break;
                        }
                    }
                }
                string handoffJson=XingJiangBridgeService.HandoffJson(id,CurrentName,projDir,roughDir,aspectHint,files,Preferences.XingJiangAutoStartBatch);
                var sent=await SendHandoff(handoffJson);CheckContext(id);
                if(sent.Item1){
                    AppendXingJiangLog("已发送 "+files.Length+" 个粗剪到星酱声幕（"+CurrentName+"）");
                    SetStatus("已发送 "+files.Length+" 个粗剪到星酱声幕");
                    return;
                }
                int port;string exe;if(CheckXingJiangOnline(out port,out exe))throw new IOException(sent.Item2);
                if(!allowLaunchIfOffline&&!UI.AskConfirm(this,CurrentPalette,"发送到星酱声幕","星酱声幕当前未启动（"+sent.Item2+"）。\n是否立即启动星酱声幕并载入这 "+files.Length+" 个粗剪视频？","立即启动","取消"))return;
                xjLastAutoLaunchUtc=DateTime.UtcNow;
                StartXingJiangProcess(handoffJson);
                AppendXingJiangLog("已启动星酱声幕并传入 "+files.Length+" 个粗剪视频");
                SetStatus("正在打开星酱声幕并载入粗剪...");
            }catch(Exception error){
                AppendXingJiangLog("发送粗剪失败："+error.Message);
                SetStatus(error.Message);
                UI.ShowInfo(this,CurrentPalette,"星酱联动",error.Message,true);
            }finally{xjSendRoughBtn.Enabled=true;}
        }

        async Task OpenXingJiangWindow(){
            if(!xjLaunchBtn.Enabled)return;
            xjLaunchBtn.Enabled=false;
            try{
                int port;string exe;
                if(CheckXingJiangOnline(out port,out exe)){
                    var sent=await SendHandoff(BuildCurrentProjectHandoffJson());
                    if(sent.Item1){
                        AppendXingJiangLog("已切换到星酱声幕窗口并同步项目上下文");
                        SetStatus("星酱声幕已在运行并已同步项目上下文");
                        return;
                    }else throw new IOException(sent.Item2);
                }
                xjLastAutoLaunchUtc=DateTime.UtcNow;
                StartXingJiangProcess(BuildCurrentProjectHandoffJson());
                AppendXingJiangLog("已启动星酱声幕");
                SetStatus("正在启动星酱声幕...");
                SyncXingJiangContext();
            }catch(Exception error){
                UI.ShowInfo(this,CurrentPalette,"启动星酱",error.Message,true);
            }finally{xjLaunchBtn.Enabled=true;}
        }

        async Task ImportLatestXingJiangOutputs(){
            try{
                if(String.IsNullOrEmpty(CurrentId))throw new InvalidOperationException("达芬奇未连接或未打开项目。");
                string projDir=XingJiangBridgeService.ResolveProjectDirectory(Preferences.XingJiangProjectsRoot,CurrentName);
                if(String.IsNullOrEmpty(projDir))throw new InvalidOperationException("尚未配置当前项目目录，请检查星酱联动设置。");
                string outDir=Path.Combine(projDir,"粗剪","智能修正输出");
                var result=await ImportXingJiangOutputsOnUi(CurrentId,outDir,new string[0],false);
                AppendXingJiangLog(Data.Text(result,"message"));
                SetStatus(Data.Text(result,"message"));
            }catch(Exception error){
                AppendXingJiangLog("导回失败："+error.Message);
                SetStatus(error.Message);
                UI.ShowInfo(this,CurrentPalette,"导回达芬奇媒体池",error.Message,true);
            }
        }

        internal async Task<object> ImportXingJiangOutputsFromBridge(string projectName,string expectedId,string outputDir,string[] files){
            if(!Preferences.XingJiangAutoImportOutputs)throw new InvalidOperationException("小鹿工具箱已关闭「收到星酱导出后自动导回达芬奇」开关。");
            if(IsDisposed||!IsHandleCreated)throw new InvalidOperationException("小鹿工具箱界面尚未就绪，请稍后再试。");
            var tcs=new TaskCompletionSource<object>();
            try{
                BeginInvoke(new Action(async()=>{
                    try{
                        var res=await ImportXingJiangOutputsOnUi(expectedId,outputDir,files,true);
                        tcs.TrySetResult(res);
                    }catch(Exception ex){
                        tcs.TrySetException(ex);
                    }
                }));
            }catch(Exception ex){
                tcs.TrySetException(ex);
            }
            return await tcs.Task.ConfigureAwait(false);
        }

        async Task<object> ImportXingJiangOutputsOnUi(string expectedId,string outputDir,string[] files,bool fromBridge){
            if(String.IsNullOrEmpty(CurrentId))throw new InvalidOperationException("达芬奇尚未连接项目。");
            if(String.IsNullOrWhiteSpace(expectedId))throw new InvalidOperationException("缺少达芬奇项目 ID，未导入任何文件。");
            string projectId=expectedId;
            CheckContext(projectId);
            var list=await Task.Run(()=>XingJiangBridgeService.OutputFiles(outputDir,files,fromBridge,projectId));
            CheckContext(projectId);

            string prefBin=Preferences.XingJiangTargetBin;
            string targetId="",binName="智能修正输出";
            if(prefBin=="__ROOT__"){
                binName="";
            }else if(prefBin!=""&&prefBin!="__AUTO__"&&prefBin!="智能修正输出"){
                if (!Folders.Any(folder => folder.Id == prefBin))
                    throw new InvalidOperationException("原回导素材箱不可用，请刷新项目或在星酱联动中重新选择。");
                targetId=prefBin;
                binName="";
            }

            var result=await RunCommand("import_to_bin",Data.Map("targetId",targetId,"binName",binName,"files",list.ToArray()),false);
            if(result==null)throw new InvalidOperationException("导回未完成。"+statusLabel.Text);
            string msg=Data.Text(result,"message");
            AppendXingJiangLog((fromBridge?"[自动回导] ":"")+msg);
            SetStatus(msg);
            return result;
        }

        internal async Task RunXingJiangSmoke(string folder){
            string root=Path.Combine(folder,"projects"),tpl=Path.Combine(folder,"template"),proj=Path.Combine(root,"清冷权臣好好亲");
            Directory.CreateDirectory(root);Directory.CreateDirectory(Path.Combine(tpl,"codex"));Directory.CreateDirectory(Path.Combine(tpl,"粗剪"));
            File.WriteAllText(Path.Combine(tpl,"codex","manual.md"),"template doc",System.Text.Encoding.UTF8);
            Directory.CreateDirectory(Path.Combine(proj,"粗剪"));
            Directory.CreateDirectory(Path.Combine(proj,"codex"));
            File.WriteAllText(Path.Combine(proj,"粗剪","53.mp4"),"keep-existing",System.Text.Encoding.UTF8);
            File.WriteAllText(Path.Combine(proj,"codex","manual.md"),"existing",System.Text.Encoding.UTF8);

            XingJiangBridgeService.InitializeProjectFromTemplate(tpl,proj);
            Check(Directory.Exists(Path.Combine(proj,"交付","字幕")),"template subdir created");
            Check(File.ReadAllText(Path.Combine(proj,"codex","manual.md"))=="existing","template copy preserves existing files");
            Check(XingJiangBridgeService.InferAspectHint("33")=="16:9","preset 33 landscape hint");
            Check(XingJiangBridgeService.InferAspectHint("33竖屏")=="9:16","preset 33 portrait hint");
            Check(XingJiangBridgeService.InferAspectHint("星酱横屏")=="16:9","preset XingJiang landscape hint");
            Check(XingJiangBridgeService.InferAspectHint("星酱竖屏")=="9:16","preset XingJiang portrait hint");
            Check(XingJiangBridgeService.IsXingJiangAutoLaunchPreset("星酱横屏")&&XingJiangBridgeService.IsXingJiangAutoLaunchPreset("星酱竖屏"),"XingJiang presets trigger auto-launch");
            Check(!XingJiangBridgeService.IsXingJiangAutoLaunchPreset("Audio Only")&&!XingJiangBridgeService.IsXingJiangAutoLaunchPreset("音频")&&!XingJiangBridgeService.IsXingJiangAutoLaunchPreset("33"),"non-XingJiang presets do not trigger auto-launch");

            string payload = Path.Combine(folder, "payload");
            ResolveBackend.ExtractTo(payload);
            Check(File.Exists(Path.Combine(payload,"presets","星酱横屏.xml")),"bundled XingJiang landscape preset extracted");
            Check(File.Exists(Path.Combine(payload,"presets","星酱竖屏.xml")),"bundled XingJiang portrait preset extracted");

            Preferences.XingJiangProjectsRoot=root;Preferences.XingJiangTemplateDir=tpl;
            Preferences.XingJiangTargetBin="__AUTO__";Preferences.Save();
            var reloaded=Settings.Load();
            Check(reloaded.XingJiangProjectsRoot==root&&reloaded.XingJiangTemplateDir==tpl&&reloaded.XingJiangTargetBin=="__AUTO__","XingJiang settings persist");

            var probe=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);
            probe.Start();int testPort=((System.Net.IPEndPoint)probe.LocalEndpoint).Port;probe.Stop();
            string ctxPath=Path.Combine(folder,"ctx.json");
            string receivedProj="";string[] receivedFiles=null;
            using(var svc=new XingJiangBridgeService(testPort,ctxPath)){
                svc.StartHttp(async(pName,pId,outDir,files)=>{receivedProj=pName;receivedFiles=files;await Task.Yield();return Data.Map("imported",files.Length,"message","已导入 "+files.Length+" 个文件");});
                var snap=Data.Map(
                    "connected",true,"projectId","p-146","projectName","清冷权臣好好亲",
                    "timelines",new object[0],
                    "folders",new object[]{Data.Map("id","f1","path","Master / 智能修正输出")},
                    "presets",new[]{"星酱横屏","星酱竖屏"},
                    "xingJiangPresetInstall",Data.Map("installed",new[]{"星酱横屏","星酱竖屏"},"warnings",new object[0]),
                    "sync",Data.Map("state","stopped","message","未启动","rows",new object[0])
                );
                XingJiangBridge=svc;
                ApplySnapshot(snap);
                Preferences.RememberXingJiangProject("p-other","清冷权臣好好亲");
                bool rejected=false;
                try{await ImportXingJiangOutputsOnUi("",proj,new string[0],true);}
                catch(InvalidOperationException ex){rejected=ex.Message.Contains("项目 ID");}
                Check(rejected,"unbound callback stops before reading files or contacting Resolve");
                rejected=false;
                try{await ImportXingJiangOutputsOnUi("p-other",proj,new string[0],true);}
                catch(InvalidOperationException){rejected=true;}
                Check(rejected,"same-name callback with another project ID is rejected");
                Check(xjLogArea.Editor.Text.Contains("已自动为当前项目安装星酱预设：星酱横屏、星酱竖屏"),"snapshot logs auto-installed XingJiang presets");
                if(xjProjectsRootBox!=null)xjProjectsRootBox.Text=root;
                if(xjTemplateBox!=null)xjTemplateBox.Text=tpl;
                SyncXingJiangContext();
                Check(File.Exists(ctxPath)&&Data.Text(Data.Parse(File.ReadAllText(ctxPath,System.Text.Encoding.UTF8)),"projectName")=="清冷权臣好好亲","context json written");

                Check(svc.HttpListening,"isolated HTTP listener bound to the test port");
                {
                    var req=(System.Net.HttpWebRequest)System.Net.WebRequest.Create("http://127.0.0.1:"+testPort+"/api/context");
                    req.Timeout=2000;
                    using(var resp=(System.Net.HttpWebResponse)await req.GetResponseAsync())
                    using(var r=new StreamReader(resp.GetResponseStream(),System.Text.Encoding.UTF8)){
                        var ctxObj=Data.Parse(r.ReadToEnd());
                        Check(Data.Text(ctxObj,"projectName")=="清冷权臣好好亲","http /api/context projectName");
                    }
                    var post=(System.Net.HttpWebRequest)System.Net.WebRequest.Create("http://127.0.0.1:"+testPort+"/api/import-outputs");
                    post.Method="POST";post.ContentType="application/json; charset=utf-8";post.Timeout=2000;
                    byte[] body=System.Text.Encoding.UTF8.GetBytes(Data.Serialize(Data.Map("projectName","清冷权臣好好亲","projectId",CurrentId,"outputDir",proj,"files",new[]{"a.wav","a.srt"})));
                    post.ContentLength=body.Length;
                    using(var s=await post.GetRequestStreamAsync())s.Write(body,0,body.Length);
                    using(var resp=(System.Net.HttpWebResponse)await post.GetResponseAsync())
                    using(var r=new StreamReader(resp.GetResponseStream(),System.Text.Encoding.UTF8)){
                        var resObj=Data.Parse(r.ReadToEnd());
                        Check(Data.Bool(resObj,"ok")&&receivedProj=="清冷权臣好好亲"&&receivedFiles.Length==2,"http /api/import-outputs roundtrip");
                    }
                }
                XingJiangBridge=null;
            }

            bool mockOnline=false;
            var launches=new List<string>();
            XingJiangOnlineCheckerForTest=()=>mockOnline;
            XingJiangAutoLauncherForTest=(exePath,handoffJson)=>{launches.Add(handoffJson);return true;};
            try{
                SyncXingJiangContext();
                Check(xjLaunchBtn!=null&&xjLaunchBtn.Text=="启动星酱"&&xjLaunchBtn.Primary&&!xjSendRoughBtn.Primary,"offline highlights launch button");
                Check(xjLaunchBtn.Icon==Icons.Play&&xjStatusBadge.Text=="星酱声幕未启动","offline badge and play icon");

                mockOnline=true;
                SyncXingJiangContext();
                Check(xjLaunchBtn.Text=="切到星酱窗口"&&!xjLaunchBtn.Primary&&xjSendRoughBtn.Primary,"online switches to activate button and highlights send");
                Check(xjLaunchBtn.Icon==Icons.Screen&&xjStatusBadge.Text.StartsWith("星酱声幕在线"),"online badge and screen icon");

                mockOnline=false;
                SyncXingJiangContext();
                Check(xjLaunchBtn.Text=="启动星酱"&&xjLaunchBtn.Primary,"returns to highlighted launch button when offline");

                xjLastAutoLaunchUtc=DateTime.MinValue;
                xjAutoPushCheck.Checked=false;
                launches.Clear();
                xjAutoPushCheck.Checked=true;
                Check(launches.Count==1&&launches[0].Contains("清冷权臣好好亲"),"checking auto-push auto-launches offline XingJiang");

                // Cooldown prevents duplicate spawn during startup window.
                xjAutoPushCheck.Checked=false;
                xjAutoPushCheck.Checked=true;
                Check(launches.Count==1,"cooldown blocks duplicate auto-launch during startup");

                xjLastAutoLaunchUtc=DateTime.MinValue;
                NotifyRenderQueued("p-146",new[]{Data.Map("preset","Audio Only","target",Path.Combine(proj,"粗剪"))});
                await HandleResolveTickForXingJiang(Data.Map("rendering",true));
                await HandleResolveTickForXingJiang(Data.Map("rendering",false));
                Check(launches.Count==1,"audio render completion never auto-launches XingJiang");

                xjLastAutoLaunchUtc=DateTime.MinValue;
                NotifyRenderQueued("p-146",new[]{Data.Map("preset","33","target",Path.Combine(proj,"粗剪"))});
                await HandleResolveTickForXingJiang(Data.Map("rendering",true));
                await HandleResolveTickForXingJiang(Data.Map("rendering",false));
                Check(launches.Count==1,"non-XingJiang preset queued render never auto-launches XingJiang");

                xjLastAutoLaunchUtc=DateTime.MinValue;
                NotifyRenderQueued("p-146",new[]{Data.Map("preset","星酱横屏","target",Path.Combine(proj,"粗剪"))});
                await HandleResolveTickForXingJiang(Data.Map("rendering",true));
                await HandleResolveTickForXingJiang(Data.Map("rendering",false));
                Check(launches.Count==1,"no delivery based only on the rendering stop flag");
                await HandleResolveTickForXingJiang(Data.Map("rendering",false,"xingJiangRenderJobs",new object[]{
                    Data.Map("jobId","j-landscape","preset","星酱横屏","targetDir",Path.Combine(proj,"粗剪"),"outputFilename","53.mp4")}));
                Check(launches.Count==2&&launches[1].Contains("16:9")&&launches[1].Contains("53.mp4"),"XingJiang landscape render completion launches offline XingJiang with rough cuts");

                xjLastAutoLaunchUtc=DateTime.MinValue;
                await HandleResolveTickForXingJiang(Data.Map("rendering",true,"xingJiangRenderJobs",new object[0]));
                await HandleResolveTickForXingJiang(Data.Map("rendering",false,"xingJiangRenderJobs",new object[0]));
                Check(launches.Count==2,"standalone non-XingJiang render completion does not launch XingJiang");

                string dlDir=Path.Combine(folder,"downloads");
                Directory.CreateDirectory(dlDir);
                File.WriteAllText(Path.Combine(dlDir,"79.mp4"),"rendered",System.Text.Encoding.UTF8);
                File.WriteAllText(Path.Combine(dlDir,"unrelated.mp4"),"old-other",System.Text.Encoding.UTF8);
                xjLastAutoLaunchUtc=DateTime.MinValue;
                await HandleResolveTickForXingJiang(Data.Map("rendering",true,"xingJiangRenderJobs",new object[0]));
                await HandleResolveTickForXingJiang(Data.Map("rendering",false,"xingJiangRenderJobs",new object[]{
                    Data.Map("jobId","j-xj-1","preset","星酱竖屏","targetDir",dlDir,"outputFilename","79.mp4","timelineName","79")
                }));
                Check(launches.Count==3&&launches[2].Contains("9:16")&&launches[2].Contains("79.mp4")&&!launches[2].Contains("unrelated.mp4"),"Resolve queue XingJiang portrait job launches with exact rendered file only");
                Check(Data.Text(Data.Parse(launches[2]),"roughCutDir")==""&&Data.Items(Data.Get(Data.Parse(launches[2]),"files")).Length==1,"explicit files cannot fall back to a whole directory in the peer");
                Check(ResolveJobOutputVideoFiles(dlDir,"").Length==0&&ResolveJobOutputVideoFiles(dlDir,"unknown.mp4").Length==0,"missing output does not send other videos");
                Check(ResolveJobOutputVideoFiles(dlDir,"79").Length==1&&ResolveJobOutputVideoFiles(dlDir,Path.Combine(dlDir,"79.mp4")).Length==0,"unique native basename accepted and external paths rejected");
                File.WriteAllText(Path.Combine(dlDir,"79.mov"),"fixture");
                Check(ResolveJobOutputVideoFiles(dlDir,"79").Length==0,"ambiguous extension requires manual review");

                xjLastAutoLaunchUtc=DateTime.MinValue;
                xjAutoPushCheck.Checked=false;
                await HandleResolveTickForXingJiang(Data.Map("rendering",false,"xingJiangRenderJobs",new object[]{
                    Data.Map("jobId","j-xj-2","preset","星酱横屏","targetDir",dlDir,"outputFilename","79.mp4","timelineName","79")
                }));
                Check(launches.Count==3,"unchecked auto-push skips auto-launch even for XingJiang preset");
                loadingXingJiangUi=true;xjAutoPushCheck.Checked=true;loadingXingJiangUi=false;SaveXingJiangPreferences();

                mockOnline=true;
                xjLastAutoLaunchUtc=DateTime.MinValue;
                xjAutoPushCheck.Checked=false;
                xjAutoPushCheck.Checked=true;
                await HandleResolveTickForXingJiang(Data.Map("rendering",true));
                await HandleResolveTickForXingJiang(Data.Map("rendering",false));
                Check(launches.Count==3,"no auto-launch when XingJiang is already online");
            }finally{
                XingJiangOnlineCheckerForTest=null;
                XingJiangAutoLauncherForTest=null;
                xjLastAutoLaunchUtc=DateTime.MinValue;
                pendingRenderProject=null;
                wasResolveRendering=false;
                mockOnline=false;
                SyncXingJiangContext();
            }

            Navigate("达芬奇");SelectResolveView("星酱联动");resolveContent.Finish();
            Check(resolvePages["星酱联动"].Visible,"XingJiang view visible");
            var prevSize=Size;
            try{
                Size=MinimumSize;Application.DoEvents();
                foreach(var palette in Palette.All){
                    CurrentPalette=palette;ApplyTheme();
                    Check(xjLogArea.Editor.BackColor!=Color.Empty&&xjSummaryLabel.Text.Contains("清冷权臣好好亲"),"theme and summary ok: "+palette.Name);
                    Check(xjStatusBadge.Palette==palette,"status badge follows theme: "+palette.Name);
                    CaptureWindow(this,Path.Combine(folder,"xingjiang-"+palette.Name+"-min.png"));
                    foreach(Control ctl in Descendants(resolvePages["星酱联动"])){
                        if(!ctl.Visible||ctl.Parent==null||ctl.Parent is RoundedInputFrame||ctl.Parent is RoundedTextArea)continue;
                        Check(ctl.Right<=ctl.Parent.ClientSize.Width+2,"no horizontal overflow at MinimumSize: "+ctl.GetType().Name+" ("+ctl.Text+")");
                    }
                }
            }finally{Size=prevSize;CurrentPalette=Palette.Find("浅樱粉");ApplyTheme();}

            File.WriteAllText(Path.Combine(folder,"result.txt"),"PASS: XingJiang bridge context, HTTP context/import, 星酱横屏/星酱竖屏 auto-launch gate, template init, 5 themes and MinimumSize layout",System.Text.Encoding.UTF8);
        }
    }
}
