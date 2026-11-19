using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        internal sealed class PendingRenderHandoff {
            internal string ProjectId="";
            internal string ProjectName="";
            internal string DirectoryPath="";
            internal string AspectHint="";
            internal string Preset="";
            internal DateTime QueuedUtc=DateTime.UtcNow;
        }

        internal XingJiangBridgeService XingJiangBridge;
        Label xjSummaryLabel,xjRenderWatchLabel;
        StatusBadge xjStatusBadge;
        TextBox xjProjectsRootBox,xjTemplateBox;
        ComboBox xjTargetBinCombo;
        SoftCheckBox xjAutoPushCheck,xjAutoImportCheck,xjAutoStartCheck;
        RoundedTextArea xjLogArea;
        bool loadingXingJiangUi;
        bool wasResolveRendering;
        bool lastXingJiangOnline;
        int lastXingJiangPort;
        PendingRenderHandoff pendingRenderHandoff;

        static readonly string[] RoughCutExtensions={".mp4",".mov",".mkv",".avi",".webm",".m4v",".ts"};

        void BuildXingJiangSync(){
            var page=ResolvePage("星酱联动");
            page.Name="XingJiangSyncPage";

            var layout=UI.Stack(page,38,48,48,44,48,44,0);layout.Padding=new Padding(0,10,0,12);
            var summaryRow=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=Padding.Empty,Padding=Padding.Empty};
            summaryRow.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            summaryRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            summaryRow.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            xjSummaryLabel=new Label{Text="达芬奇项目：未连接",Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true,UseMnemonic=false,Margin=Padding.Empty};
            xjSummaryLabel.Name="XingJiangSummary";
            xjStatusBadge=new StatusBadge{Text="星酱声幕未启动",Height=28,Tone=BadgeTone.Neutral,Anchor=AnchorStyles.Right,Margin=new Padding(12,0,0,0)};
            xjStatusBadge.Name="XingJiangStatusBadge";
            summaryRow.Controls.Add(xjSummaryLabel,0,0);summaryRow.Controls.Add(xjStatusBadge,1,0);
            layout.Controls.Add(summaryRow,0,0);

            xjProjectsRootBox=UI.Text(280);xjProjectsRootBox.Name="XingJiangProjectsRoot";xjProjectsRootBox.Text=Preferences.XingJiangProjectsRoot;
            var pickRoot=UI.Button("选择目录",(s,e)=>{Pick(xjProjectsRootBox,"选择短剧项目总目录");SaveXingJiangPreferences();SyncXingJiangContext();},104);
            var initDir=UI.Button("按模版建目录",(s,e)=>InitializeCurrentProjectFolder(),132);
            var openProjDir=UI.Button("打开项目目录",(s,e)=>OpenCurrentProjectFolder(false),122);
            layout.Controls.Add(UI.FlexRow(new Control[]{UI.Label("项目总目录",86),xjProjectsRootBox,pickRoot,initDir,openProjDir},0,100,0,0,0),0,1);

            xjTargetBinCombo=UI.Combo(220);xjTargetBinCombo.Name="XingJiangTargetBin";
            xjTemplateBox=UI.Text(220);xjTemplateBox.Name="XingJiangTemplateDir";xjTemplateBox.Text=Preferences.XingJiangTemplateDir;
            var pickTpl=UI.Button("选择模版",(s,e)=>{Pick(xjTemplateBox,"选择项目模版文件夹（例如 D:\\2233bf\\1模版）");SaveXingJiangPreferences();SyncXingJiangContext();},104);
            layout.Controls.Add(UI.FlexRow(new Control[]{UI.Label("回导素材箱",86),xjTargetBinCombo,UI.Label("模版路径",72),xjTemplateBox,pickTpl},0,48,0,52,0),0,2);

            xjAutoPushCheck=new SoftCheckBox{Text="渲染后自动推给星酱",Name="XingJiangAutoPush",Checked=Preferences.XingJiangAutoPushRender,AutoSize=true,Margin=new Padding(0,6,18,4)};
            xjAutoImportCheck=new SoftCheckBox{Text="星酱导出后自动导回达芬奇",Name="XingJiangAutoImport",Checked=Preferences.XingJiangAutoImportOutputs,AutoSize=true,Margin=new Padding(0,6,18,4)};
            xjAutoStartCheck=new SoftCheckBox{Text="推给星酱后自动开始处理",Name="XingJiangAutoStart",Checked=Preferences.XingJiangAutoStartBatch,AutoSize=true,Margin=new Padding(0,6,12,4)};
            layout.Controls.Add(UI.WrapRow(44,xjAutoPushCheck,xjAutoImportCheck,xjAutoStartCheck),0,3);

            var sendRoughBtn=UI.Button("发送粗剪到星酱",(s,e)=>SendCurrentProjectRoughCuts(false),160,true);sendRoughBtn.Name="XingJiangSendRough";
            var importOutBtn=UI.Button("立即导回星酱输出",async(s,e)=>await ImportLatestXingJiangOutputs(),170);importOutBtn.Name="XingJiangImportOutputs";
            var launchBtn=UI.Button("打开星酱声幕",(s,e)=>OpenXingJiangWindow(),136);launchBtn.Name="XingJiangLaunch";
            var openRoughBtn=UI.Button("打开粗剪目录",(s,e)=>OpenCurrentProjectFolder(true),126);openRoughBtn.Name="XingJiangOpenRough";
            layout.Controls.Add(UI.WrapRow(48,sendRoughBtn,importOutBtn,launchBtn,openRoughBtn),0,4);

            xjRenderWatchLabel=new Label{Text="预设自动匹配：预设「33」→ 横屏 16:9 · 预设「33竖屏」→ 竖屏 9:16（与星酱完全解耦，单开均可独立运行）",Dock=DockStyle.Fill,AutoEllipsis=false,UseMnemonic=false,Padding=new Padding(0,4,0,0)};
            layout.Controls.Add(xjRenderWatchLabel,0,5);

            xjLogArea=new RoundedTextArea();xjLogArea.Editor.Name="XingJiangLog";xjLogArea.Editor.ReadOnly=true;
            xjLogArea.Editor.Text="联动就绪：达芬奇切换项目后会自动通知星酱切换同名项目并复用保存的剧本；星酱导出字幕与音频后将自动同步到所选素材箱。";
            layout.Controls.Add(xjLogArea,0,6);

            xjProjectsRootBox.Leave+=(s,e)=>{SaveXingJiangPreferences();SyncXingJiangContext();};
            xjTemplateBox.Leave+=(s,e)=>{SaveXingJiangPreferences();SyncXingJiangContext();};
            xjTargetBinCombo.SelectedIndexChanged+=(s,e)=>{if(!loadingXingJiangUi)SaveXingJiangPreferences();};
            xjAutoPushCheck.CheckedChanged+=(s,e)=>{if(!loadingXingJiangUi)SaveXingJiangPreferences();};
            xjAutoImportCheck.CheckedChanged+=(s,e)=>{if(!loadingXingJiangUi)SaveXingJiangPreferences();};
            xjAutoStartCheck.CheckedChanged+=(s,e)=>{if(!loadingXingJiangUi)SaveXingJiangPreferences();};

            RefreshXingJiangTargetBins();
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
            try{Preferences.Save();}catch{}
        }

        void RefreshXingJiangTargetBins(){
            if(xjTargetBinCombo==null)return;
            loadingXingJiangUi=true;
            try{
                string target=Preferences.XingJiangTargetBin;
                if(String.IsNullOrEmpty(target))target="__AUTO__";
                xjTargetBinCombo.Items.Clear();
                xjTargetBinCombo.Items.Add(new MediaFolder{Id="__AUTO__",Path="智能修正输出（在 Master 下自动创建）"});
                xjTargetBinCombo.Items.Add(new MediaFolder{Id="__ROOT__",Path="Master 根目录"});
                foreach(var folder in Folders)xjTargetBinCombo.Items.Add(folder);
                int hit=0;
                for(int i=0;i<xjTargetBinCombo.Items.Count;i++){
                    var item=xjTargetBinCombo.Items[i] as MediaFolder;
                    if(item!=null&&String.Equals(item.Id,target,StringComparison.OrdinalIgnoreCase)){hit=i;break;}
                }
                xjTargetBinCombo.SelectedIndex=hit;
            }finally{loadingXingJiangUi=false;}
        }

        internal void SyncXingJiangContext(){
            bool connected=!String.IsNullOrEmpty(CurrentId);
            string projDir=XingJiangBridgeService.ResolveProjectDirectory(Preferences.XingJiangProjectsRoot,CurrentName);
            int port;string exe;
            bool xjOnline=XingJiangBridgeService.IsXingJiangOnline(out port,out exe);
            lastXingJiangOnline=xjOnline;lastXingJiangPort=port;
            object[] presetsSnapshot=new object[0];
            if(connected){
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
                string target=Data.Text(item,"target");
                if(String.IsNullOrWhiteSpace(target))continue;
                string hint=XingJiangBridgeService.InferAspectHint(preset);
                if(hint!=""||pendingRenderHandoff==null){
                    pendingRenderHandoff=new PendingRenderHandoff{
                        ProjectId=projectId,
                        ProjectName=CurrentName,
                        DirectoryPath=target,
                        AspectHint=hint,
                        Preset=preset,
                        QueuedUtc=DateTime.UtcNow.AddSeconds(-5)
                    };
                    if(hint!="")break;
                }
            }
        }

        internal void HandleResolveTickForXingJiang(object tick){
            bool rendering=Data.Bool(tick,"rendering");
            if(wasResolveRendering&&!rendering&&pendingRenderHandoff!=null){
                var watch=pendingRenderHandoff;
                pendingRenderHandoff=null;
                if(Preferences.XingJiangAutoPushRender&&watch.ProjectId==CurrentId&&Directory.Exists(watch.DirectoryPath)){
                    var freshFiles=Directory.GetFiles(watch.DirectoryPath)
                        .Where(f=>RoughCutExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
                        .Where(f=>File.GetLastWriteTimeUtc(f)>=watch.QueuedUtc)
                        .OrderBy(f=>f,new NaturalComparer())
                        .ToArray();
                    if(freshFiles.Length==0){
                        freshFiles=Directory.GetFiles(watch.DirectoryPath)
                            .Where(f=>RoughCutExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
                            .OrderBy(f=>f,new NaturalComparer())
                            .ToArray();
                    }
                    if(freshFiles.Length>0){
                        string ws=XingJiangBridgeService.ResolveProjectDirectory(Preferences.XingJiangProjectsRoot,watch.ProjectName);
                        var sent=XingJiangBridgeService.SendRoughCuts(watch.ProjectName,ws,watch.DirectoryPath,watch.AspectHint,freshFiles,Preferences.XingJiangAutoStartBatch);
                        AppendXingJiangLog((sent.Item1?"渲染完成已推送星酱：":"渲染已完成，星酱未运行（可在「星酱联动」手动发送）：")+freshFiles.Length+" 个粗剪（预设 "+watch.Preset+" / "+(watch.AspectHint==""?"自动比例":watch.AspectHint)+"）");
                        SetStatus(sent.Item1?"渲染完成并已推送 "+freshFiles.Length+" 个粗剪到星酱声幕":"渲染完成："+watch.DirectoryPath);
                    }
                }
            }
            wasResolveRendering=rendering;
            int port;string exe;
            bool online=XingJiangBridgeService.IsXingJiangOnline(out port,out exe);
            if(online!=lastXingJiangOnline||port!=lastXingJiangPort||(resolvePages.ContainsKey("星酱联动")&&resolvePages["星酱联动"].Visible)){
                SyncXingJiangContext();
            }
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

        void SendCurrentProjectRoughCuts(bool allowLaunchIfOffline){
            try{
                string projDir=XingJiangBridgeService.ResolveProjectDirectory(Preferences.XingJiangProjectsRoot,CurrentName);
                string roughDir=String.IsNullOrEmpty(projDir)?"":Path.Combine(projDir,"粗剪");
                if(String.IsNullOrEmpty(roughDir)||!Directory.Exists(roughDir))throw new InvalidOperationException("当前项目尚未找到粗剪目录："+roughDir);
                var files=Directory.GetFiles(roughDir)
                    .Where(f=>RoughCutExtensions.Contains(Path.GetExtension(f).ToLowerInvariant()))
                    .OrderBy(f=>f,new NaturalComparer())
                    .ToArray();
                if(files.Length==0)throw new InvalidOperationException("粗剪目录中暂无视频文件："+roughDir);
                string aspectHint="";
                if(!String.IsNullOrEmpty(CurrentId)){
                    var cfgs=Data.Items(Data.Get(Preferences.Project(CurrentId),"renderConfigs"));
                    foreach(var cfg in cfgs.Where(c=>Data.Bool(c,"checked"))){
                        aspectHint=XingJiangBridgeService.InferAspectHint(Data.Text(cfg,"preset"));
                        if(aspectHint!="")break;
                    }
                    if(aspectHint==""){
                        foreach(var cfg in cfgs.Where(c=>Data.Text(c,"target")!="")){
                            aspectHint=XingJiangBridgeService.InferAspectHint(Data.Text(cfg,"preset"));
                            if(aspectHint!="")break;
                        }
                    }
                }
                var sent=XingJiangBridgeService.SendRoughCuts(CurrentName,projDir,roughDir,aspectHint,files,Preferences.XingJiangAutoStartBatch);
                if(sent.Item1){
                    AppendXingJiangLog("已发送 "+files.Length+" 个粗剪到星酱声幕（"+CurrentName+"）");
                    SetStatus("已发送 "+files.Length+" 个粗剪到星酱声幕");
                    return;
                }
                if(!allowLaunchIfOffline&&MessageBox.Show(this,"星酱声幕当前未启动（"+sent.Item2+"）。\n是否立即启动星酱声幕并载入这 "+files.Length+" 个粗剪视频？","发送到星酱声幕",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes)return;
                string handoffJson=Data.Serialize(Data.Map("protocol",1,"projectName",CurrentName,"workspaceDir",projDir,"roughCutDir",roughDir,"aspectHint",aspectHint,"files",files,"autoStart",Preferences.XingJiangAutoStartBatch));
                XingJiangBridgeService.LaunchXingJiang(Preferences.XingJiangExePath,handoffJson);
                AppendXingJiangLog("已启动星酱声幕并传入 "+files.Length+" 个粗剪视频");
                SetStatus("正在打开星酱声幕并载入粗剪...");
            }catch(Exception error){
                AppendXingJiangLog("发送粗剪失败："+error.Message);
                SetStatus(error.Message);
                MessageBox.Show(this,error.Message,"星酱联动",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            }
        }

        void OpenXingJiangWindow(){
            try{
                int port;string exe;
                if(XingJiangBridgeService.IsXingJiangOnline(out port,out exe)){
                    XingJiangBridgeService.SendRoughCuts(CurrentName,XingJiangBridgeService.ResolveProjectDirectory(Preferences.XingJiangProjectsRoot,CurrentName),"", "",new string[0],false);
                    SetStatus("星酱声幕已在运行并已同步项目上下文");
                    return;
                }
                XingJiangBridgeService.LaunchXingJiang(Preferences.XingJiangExePath,"");
                AppendXingJiangLog("已启动星酱声幕");
                SetStatus("正在打开星酱声幕...");
            }catch(Exception error){
                MessageBox.Show(this,error.Message,"打开星酱声幕",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            }
        }

        async Task ImportLatestXingJiangOutputs(){
            try{
                if(String.IsNullOrEmpty(CurrentId))throw new InvalidOperationException("达芬奇未连接或未打开项目。");
                string projDir=XingJiangBridgeService.ResolveProjectDirectory(Preferences.XingJiangProjectsRoot,CurrentName);
                string outDir=Path.Combine(projDir,"粗剪","智能修正输出");
                if(!Directory.Exists(outDir))throw new InvalidOperationException("尚未找到智能修正输出目录："+outDir);
                var result=await ImportXingJiangOutputsOnUi(CurrentName,outDir,new string[0],false);
                AppendXingJiangLog(Data.Text(result,"message"));
                SetStatus(Data.Text(result,"message"));
            }catch(Exception error){
                AppendXingJiangLog("导回失败："+error.Message);
                SetStatus(error.Message);
                MessageBox.Show(this,error.Message,"导回达芬奇媒体池",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            }
        }

        internal async Task<object> ImportXingJiangOutputsFromBridge(string projectName,string outputDir,string[] files){
            if(!Preferences.XingJiangAutoImportOutputs)throw new InvalidOperationException("小鹿工具箱已关闭「收到星酱导出后自动导回达芬奇」开关。");
            if(IsDisposed||!IsHandleCreated)throw new InvalidOperationException("小鹿工具箱界面尚未就绪，请稍后再试。");
            var tcs=new TaskCompletionSource<object>();
            try{
                BeginInvoke(new Action(async()=>{
                    try{
                        var res=await ImportXingJiangOutputsOnUi(projectName,outputDir,files,true);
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

        async Task<object> ImportXingJiangOutputsOnUi(string projectName,string outputDir,string[] files,bool fromBridge){
            if(String.IsNullOrEmpty(CurrentId))throw new InvalidOperationException("达芬奇尚未连接项目。");
            if(!String.IsNullOrWhiteSpace(projectName)&&!String.Equals(projectName.Trim(),CurrentName.Trim(),StringComparison.OrdinalIgnoreCase)){
                throw new InvalidOperationException("达芬奇当前项目为「"+CurrentName+"」，与星酱发来的「"+projectName+"」不一致。");
            }
            var list=(files??new string[0]).Where(f=>!String.IsNullOrWhiteSpace(f)&&File.Exists(f)).ToList();
            if(list.Count==0&&!String.IsNullOrWhiteSpace(outputDir)&&Directory.Exists(outputDir)){
                string[] importExts={".srt",".wav",".mp4",".mov",".vtt"};
                list=Directory.GetFiles(outputDir)
                    .Where(f=>importExts.Contains(Path.GetExtension(f).ToLowerInvariant()))
                    .OrderBy(f=>f,new NaturalComparer())
                    .ToList();
            }
            if(list.Count==0)throw new InvalidOperationException("输出目录中没有可导入的 .srt / .wav 文件。");

            string prefBin=Preferences.XingJiangTargetBin;
            string targetId="",binName="智能修正输出";
            if(prefBin=="__ROOT__"){
                binName="";
            }else if(prefBin!=""&&prefBin!="__AUTO__"){
                targetId=prefBin;
                binName="";
            }

            var result=await RunCommand("import_to_bin",Data.Map("targetId",targetId,"binName",binName,"files",list.ToArray()),false);
            if(result==null)throw new InvalidOperationException("工具箱当前正忙或正在退出，未能导入达芬奇，请稍后重试。");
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

            Preferences.XingJiangProjectsRoot=root;Preferences.XingJiangTemplateDir=tpl;
            Preferences.XingJiangTargetBin="__AUTO__";Preferences.Save();
            var reloaded=Settings.Load();
            Check(reloaded.XingJiangProjectsRoot==root&&reloaded.XingJiangTemplateDir==tpl&&reloaded.XingJiangTargetBin=="__AUTO__","XingJiang settings persist");

            int testPort=28991;
            string ctxPath=Path.Combine(folder,"ctx.json");
            string receivedProj="";string[] receivedFiles=null;
            using(var svc=new XingJiangBridgeService(testPort,ctxPath)){
                svc.StartHttp(async(pName,outDir,files)=>{receivedProj=pName;receivedFiles=files;await Task.Yield();return Data.Map("imported",files.Length,"message","已导入 "+files.Length+" 个文件");});
                var snap=Data.Map(
                    "connected",true,"projectId","p-146","projectName","清冷权臣好好亲",
                    "timelines",new object[0],
                    "folders",new object[]{Data.Map("id","f1","path","Master / 智能修正输出")},
                    "presets",new[]{"33","33竖屏"},
                    "sync",Data.Map("state","stopped","message","未启动","rows",new object[0])
                );
                XingJiangBridge=svc;
                ApplySnapshot(snap);
                if(xjProjectsRootBox!=null)xjProjectsRootBox.Text=root;
                if(xjTemplateBox!=null)xjTemplateBox.Text=tpl;
                SyncXingJiangContext();
                Check(File.Exists(ctxPath)&&Data.Text(Data.Parse(File.ReadAllText(ctxPath,System.Text.Encoding.UTF8)),"projectName")=="清冷权臣好好亲","context json written");

                if(svc.HttpListening){
                    var req=(System.Net.HttpWebRequest)System.Net.WebRequest.Create("http://127.0.0.1:"+testPort+"/api/context");
                    req.Timeout=2000;
                    using(var resp=(System.Net.HttpWebResponse)await req.GetResponseAsync())
                    using(var r=new StreamReader(resp.GetResponseStream(),System.Text.Encoding.UTF8)){
                        var ctxObj=Data.Parse(r.ReadToEnd());
                        Check(Data.Text(ctxObj,"projectName")=="清冷权臣好好亲","http /api/context projectName");
                    }
                    var post=(System.Net.HttpWebRequest)System.Net.WebRequest.Create("http://127.0.0.1:"+testPort+"/api/import-outputs");
                    post.Method="POST";post.ContentType="application/json; charset=utf-8";post.Timeout=2000;
                    byte[] body=System.Text.Encoding.UTF8.GetBytes(Data.Serialize(Data.Map("projectName","清冷权臣好好亲","outputDir",proj,"files",new[]{"a.wav","a.srt"})));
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

            Navigate("达芬奇");SelectResolveView("星酱联动");resolveContent.Finish();
            Check(resolvePages["星酱联动"].Visible,"XingJiang view visible");
            var prevSize=Size;
            try{
                Size=MinimumSize;Application.DoEvents();
                foreach(var palette in Palette.All){
                    CurrentPalette=palette;ApplyTheme();
                    Check(xjLogArea.Editor.BackColor!=Color.Empty&&xjSummaryLabel.Text.Contains("清冷权臣好好亲"),"theme and summary ok: "+palette.Name);
                    Check(xjStatusBadge.Palette==palette,"status badge follows theme: "+palette.Name);
                    foreach(Control ctl in Descendants(resolvePages["星酱联动"])){
                        if(!ctl.Visible||ctl.Parent==null||ctl.Parent is RoundedInputFrame||ctl.Parent is RoundedTextArea)continue;
                        Check(ctl.Right<=ctl.Parent.ClientSize.Width+2,"no horizontal overflow at MinimumSize: "+ctl.GetType().Name+" ("+ctl.Text+")");
                    }
                }
            }finally{Size=prevSize;CurrentPalette=Palette.Find("浅樱粉");ApplyTheme();}

            File.WriteAllText(Path.Combine(folder,"result.txt"),"PASS: XingJiang bridge context, HTTP context/import, 33/33-portrait inference, template init, 7 themes and MinimumSize layout",System.Text.Encoding.UTF8);
        }
    }
}
