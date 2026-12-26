using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Drawing;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm:ThemedForm {
        const string ToolboxName="小鹿的妙妙工具箱";
        internal readonly Settings Preferences;internal readonly ResolveBackend Backend;
        readonly TaskHistory taskHistory=new TaskHistory(Path.Combine(Settings.Folder,"任务记录.json"));
        internal readonly List<Timeline> Timelines=new List<Timeline>();internal readonly List<MediaFolder> Folders=new List<MediaFolder>();
        internal string[] Presets=new string[0];internal string CurrentId="",CurrentName="",CurrentTimelineId="",CurrentTimelineName="";
        internal Palette CurrentPalette;internal DataGridView TimelineGrid;internal ComboBox FolderFilter;internal TextBox Search;
        readonly Dictionary<string,Panel> pages=new Dictionary<string,Panel>();readonly Dictionary<string,SoftButton> navigation=new Dictionary<string,SoftButton>();
        readonly Dictionary<string,Panel> resolvePages=new Dictionary<string,Panel>();readonly Dictionary<string,SoftButton> resolveTabs=new Dictionary<string,SoftButton>();PageHost resolveContent;
        NavigationRail navigationRail;string currentPage;
        CaptionPin captionPin;readonly ToolTip statusTip=new ToolTip{AutoPopDelay=30000,InitialDelay=350,ReshowDelay=100};
        PageHost content;bool navigationMotionForTest;Label projectLabel,statusLabel,selectionLabel,homeState;StatusBadge connectionBadge;SoftProgressBar progress;
        NotifyIcon tray;RoundedTrayMenu trayMenu;System.Windows.Forms.Timer timer;EventWaitHandle wake;
        bool busy,polling,exiting,testMode,dragging,dragValue,suppressFilterBuild;int sortColumn=2;bool descending;
        ScriptOverlayForm scriptOverlayForm;SoftButton scriptOverlayBtn;ToolStripMenuItem scriptOverlayTrayToggle,scriptOverlayTrayLock,scriptOverlayTrayPreview;
        volatile int scriptAutoMatchGen;string lastScriptAutoMatchKey="",scriptProjectId="";
        internal Task ScriptMatchTask=Task.FromResult(0);
        readonly ResolveReadinessGate resolveReadiness=new ResolveReadinessGate();DateTime nextPollUtc=DateTime.MinValue;int pollFailures,probedPid;string deferredCatalogId;
        TextBox syncSource,xingJiangExeBox;ComboBox syncTarget;NumericUpDown syncInterval;SoftButton syncStart,syncStop,syncNow,syncBrowse;
        DataGridView syncGrid;Label syncMessage;string syncState="stopped",syncStateMessage="未启动",syncPendingMessage="";
        static Icon LoadToolboxIcon(){
            using(var data=typeof(MainForm).Assembly.GetManifestResourceStream("Payload.toolbox-icon.ico")){
                if(data==null)return Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                using(var icon=new Icon(data,SystemInformation.IconSize))return (Icon)icon.Clone();
            }
        }
        internal MainForm(EventWaitHandle wakeEvent,bool test=false){
            wake=wakeEvent;testMode=test;Preferences=Settings.Load();CurrentPalette=Palette.Find(Preferences.Theme);Backend=new ResolveBackend(Preferences);
            Text=ToolboxName+" · "+Application.ProductVersion;Icon=LoadToolboxIcon();Font=new Font("Microsoft YaHei UI",10);TopMost=Preferences.AlwaysOnTop;
            Size=new Size(1360,880);MinimumSize=new Size(1100,720);StartPosition=FormStartPosition.CenterScreen;AutoScaleMode=AutoScaleMode.Dpi;
            BuildShell();BuildHome();BuildResolveModule();BuildTimelines();BuildSync();BuildXingJiangSync();BuildJianying();BuildRecording();BuildSettings();BuildFileTools();InitializeImportHotkey();InitializeFreezeHotkey();BuildWindowManagement();SelectResolveView("时间线");Navigate("首页");ApplyTheme();
            captionPin=new CaptionPin(this,TogglePin);UpdatePin();
            content.PreparePages();
            Backend.Progress+=data=>Dispatch(()=>{
                int value=Data.Number(data,"index"),total=Data.Number(data,"total",1);progress.Visible=true;progress.Value=Math.Min(100,value*100/Math.Max(1,total));SetStatus(value+" / "+total+"　"+Data.Text(data,"message"));
                var timeline=Timelines.FirstOrDefault(t=>t.Id==Data.Text(data,"timelineId"));if(timeline!=null){timeline.Result=Data.Text(data,"message");foreach(DataGridViewRow row in TimelineGrid.Rows)if(row.Tag==timeline)row.Cells[6].Value=timeline.Result;}
                if(OperationProgress!=null)OperationProgress(data);
            });
            Backend.Disconnected+=message=>Dispatch(()=>{PauseSort("连接中断，轮询已暂停");SetConnectionState("连接已断开",BadgeTone.Danger);homeState.Text="达芬奇连接已断开";if(!exiting)SetStatus(message);});
            trayMenu=new RoundedTrayMenu();trayMenu.Items.Add("打开工具箱",null,(s,e)=>Restore());trayMenu.Items.Add("隐藏到托盘",null,(s,e)=>Hide());trayMenu.Items.Add("查看日志",null,(s,e)=>OpenLogs());trayMenu.Items.Add(new ToolStripSeparator());var exitItem=trayMenu.Items.Add("退出工具箱",null,async(s,e)=>await ExitAsync());exitItem.Tag="exit";exitItem.ForeColor=Color.FromArgb(222,66,87);
            tray=new NotifyIcon{Icon=Icon,Text=ToolboxName,ContextMenuStrip=trayMenu,Visible=!test};tray.DoubleClick+=(s,e)=>Restore();
            ConfigureRecordingTray();ConfigureWindowTray();ConfigureScriptOverlayTray();
            if(!testMode){
                XingJiangBridge=new XingJiangBridgeService();
                XingJiangBridge.StartHttp(ImportXingJiangOutputsFromBridge,SubtitleReceiver().Receive);
                SyncXingJiangContext();
            }
            timer=new System.Windows.Forms.Timer{Interval=1000};timer.Tick+=async(s,e)=>{if(wake!=null&&wake.WaitOne(0))Restore();if(!testMode){DeliveryReports.ScheduleCleanup();await ProcessExplorerImport();await PollAsync();}};timer.Start();
            Shown+=async(s,e)=>{if(!testMode){StartReleaseChecks();await Task.WhenAll(CheckRelease(false),PollAsync());if(!exiting&&Preferences.LoadWarning!="")SetStatus(Preferences.LoadWarning);}};
            FormClosed+=(s,e)=>{if(releaseTimer!=null)releaseTimer.Dispose();};
            FormClosing+=(s,e)=>{if(!exiting&&e.CloseReason!=CloseReason.WindowsShutDown){e.Cancel=true;Hide();}};
            FormClosed+=(s,e)=>{if(scriptOverlayForm!=null&&!scriptOverlayForm.IsDisposed)scriptOverlayForm.Dispose();windowManager.Dispose();DisposeWindowImages();if(notification!=null)notification.Close();if(XingJiangBridge!=null)XingJiangBridge.Dispose();captionPin.Dispose();statusTip.Dispose();StopJianyingBatch();if(jianyingWorkspace!=null)jianyingWorkspace.Dispose();DisposeRecording();timer.Stop();timer.Dispose();tray.Visible=false;tray.Dispose();trayMenu.Dispose();Backend.Dispose();};
        }
        internal event Action<object> OperationProgress;
        void Dispatch(Action action){if(!IsDisposed&&IsHandleCreated)try{BeginInvoke(action);}catch{}}
        void BuildShell(){
            var shell=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=3,Margin=Padding.Empty};shell.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,192));shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));shell.RowStyles.Add(new RowStyle(SizeType.Absolute,80));shell.RowStyles.Add(new RowStyle(SizeType.Percent,100));shell.RowStyles.Add(new RowStyle(SizeType.Absolute,82));Controls.Add(shell);
            var sidebar=new ChromePanel{Dock=DockStyle.Fill,RightDivider=true,Margin=Padding.Empty,Padding=new Padding(0,0,1,0)};
            var sideTable=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Margin=Padding.Empty};sideTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));sideTable.RowStyles.Add(new RowStyle(SizeType.Absolute,80));sideTable.RowStyles.Add(new RowStyle(SizeType.Percent,100));sidebar.Controls.Add(sideTable);
            var brand=new FlowLayoutPanel{Dock=DockStyle.Fill,Padding=new Padding(16,18,8,8),WrapContents=false};brand.Controls.Add(new PictureBox{Image=Icon.ToBitmap(),SizeMode=PictureBoxSizeMode.Zoom,Size=new Size(38,38),Margin=new Padding(0,2,10,0)});
            var brandText=new FlowLayoutPanel{FlowDirection=FlowDirection.TopDown,WrapContents=false,AutoSize=true,Margin=Padding.Empty};
            brandText.Controls.Add(new Label{Text=ToolboxName,AutoSize=true,Font=new Font(Font.FontFamily,10.5f,FontStyle.Bold),Margin=Padding.Empty});
            var verTag=new Label{Name="BrandVersionTag",Text="v"+Application.ProductVersion+" · 桌面端",AutoSize=true,Font=new Font(Font.FontFamily,8.5f),Margin=new Padding(0,2,0,0)};
            brandText.Controls.Add(verTag);brand.Controls.Add(brandText);sideTable.Controls.Add(brand,0,0);
            var rail=navigationRail=new NavigationRail{Dock=DockStyle.Fill,Padding=new Padding(12,10,6,12),FlowDirection=FlowDirection.TopDown,WrapContents=false};
            var navIcons=new Dictionary<string,string>{{"首页",Icons.Home},{"达芬奇",Icons.Video},{"录屏",Icons.Record},{"剪映",Icons.Cut},{"文件工具",Icons.Folder},{"窗口管理",Icons.Screen},{"设置",Icons.Settings}};
            foreach(string title in (RecordingBuild?new[]{"首页","达芬奇","录屏","剪映","文件工具","窗口管理","设置"}:new[]{"首页","达芬奇","剪映","文件工具","窗口管理","设置"})){
                string name=title;var button=UI.Button(name,(s,e)=>Navigate(name),166);button.Navigation=true;button.ExternalIndicator=true;button.SelectionProgress=0;button.Height=46;button.Margin=new Padding(0,0,0,8);
                if(navIcons.ContainsKey(name))button.Icon=navIcons[name];
                rail.Controls.Add(button);navigation[name]=button;
            }
            sideTable.Controls.Add(rail,0,1);shell.Controls.Add(sidebar,0,0);shell.SetRowSpan(sidebar,3);
            var header=new TableLayoutPanel{Name="MainHeader",Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Padding=new Padding(22,14,20,10),Margin=Padding.Empty};
            header.RowStyles.Add(new RowStyle(SizeType.Percent,100));header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            header.Paint+=(s,e)=>{if(CurrentPalette!=null&&header.Width>40)using(var pen=new Pen(Color.FromArgb(120,CurrentPalette.Line),1f))e.Graphics.DrawLine(pen,22,header.Height-1,header.Width-20,header.Height-1);};
            projectLabel=new Label{Text="尚未连接达芬奇",Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,Font=new Font(Font.FontFamily,13,FontStyle.Bold),AutoEllipsis=true,UseMnemonic=false};
            connectionBadge=new StatusBadge{Text="未连接达芬奇",Height=28,Tone=BadgeTone.Neutral,Anchor=AnchorStyles.Right,Margin=new Padding(12,0,0,0)};
            header.Controls.Add(projectLabel,0,0);header.Controls.Add(connectionBadge,1,0);shell.Controls.Add(header,1,0);
            content=new PageHost{Dock=DockStyle.Fill};shell.Controls.Add(content,1,1);
            var footer=new TableLayoutPanel{Name="MainFooter",Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Padding=new Padding(22,10,20,8),Margin=Padding.Empty};footer.RowStyles.Add(new RowStyle(SizeType.Percent,100));footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,160));
            footer.Paint+=(s,e)=>{if(CurrentPalette!=null&&footer.Width>40)using(var pen=new Pen(Color.FromArgb(120,CurrentPalette.Line),1f))e.Graphics.DrawLine(pen,22,0,footer.Width-20,0);};
            statusLabel=new Label{Name="MainStatus",Text="",Dock=DockStyle.Fill,Margin=Padding.Empty,TextAlign=ContentAlignment.TopLeft,AutoEllipsis=true,UseMnemonic=false};progress=new SoftProgressBar{Dock=DockStyle.Fill,Visible=false,Style=ProgressBarStyle.Continuous};footer.Controls.Add(statusLabel,0,0);footer.Controls.Add(progress,1,0);shell.Controls.Add(footer,1,2);
        }
        void UpdatePin(){if(captionPin!=null)captionPin.SetState(CurrentPalette,TopMost);}
        void TogglePin(){
            bool next=!TopMost,previous=Preferences.AlwaysOnTop;Preferences.AlwaysOnTop=next;
            try{Preferences.Save();}catch(Exception error){Preferences.AlwaysOnTop=previous;SetStatus("置顶设置保存失败："+error.Message);return;}
            TopMost=next;UpdatePin();
        }
        Panel Page(string name){var page=new BufferedPanel{Dock=DockStyle.Fill,Visible=false};pages[name]=page;content.Controls.Add(page);return page;}
        internal void Navigate(string name){
            Panel next;
            if(name==null||!pages.TryGetValue(name,out next)||name==currentPage)return;
            int direction=currentPage==null?1:Math.Sign(navigation[name].TabIndex-navigation[currentPage].TabIndex);
            bool animate=currentPage!=null&&NavigationMotion;
            currentPage=name;
            content.Switch(next,animate,direction==0?1:direction);
            navigationRail.Select(navigation[name],animate);
            if(name=="窗口管理"){windowManager.PrepareDefault();windowManager.RefreshMonitors();windowManager.Refresh();UpdateWindowView();}
#if RECORDING
            SyncCaptureTimers();
#endif
        }
        bool NavigationMotion {get{return (!testMode||navigationMotionForTest)&&Visible&&WindowState!=FormWindowState.Minimized&&(navigationMotionForTest||NavigationEffects.Enabled);}}
        void BuildHome(){
            var layout=UI.Stack(Page("首页"),50,132,48,0);layout.Padding=new Padding(24,18,24,18);
            var title=new Label{Text="工作模块",Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,Font=new Font(Font.FontFamily,15,FontStyle.Bold),UseMnemonic=false};
            layout.Controls.Add(title,0,0);

            int cardCount=RecordingBuild?3:2;
            var cardsTable=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=cardCount,RowCount=1,Margin=Padding.Empty,Padding=Padding.Empty};
            for(int i=0;i<cardCount;i++)cardsTable.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100f/cardCount));
            cardsTable.RowStyles.Add(new RowStyle(SizeType.Percent,100));

            var resolveCard=new ModernHomeCard{Dock=DockStyle.Fill,CardIcon=Icons.Video,CardTitle="达芬奇工具箱",CardDescription="时间线管理、分集时长、渲染与交付。",Margin=new Padding(0,0,8,0)};
            resolveCard.Click+=(s,e)=>Navigate("达芬奇");
            var recordCard=new ModernHomeCard{Dock=DockStyle.Fill,CardIcon=Icons.Record,CardTitle="高质量录屏",CardDescription="录制屏幕或窗口，独立采集应用声音。",Margin=new Padding(4,0,4,0)};
            recordCard.Click+=(s,e)=>Navigate("录屏");
            var jianyingCard=new ModernHomeCard{Dock=DockStyle.Fill,CardIcon=Icons.Cut,CardTitle="剪映自动化",CardDescription="配对素材和文稿，批量识别并导出字幕。",Margin=new Padding(8,0,0,0)};
            jianyingCard.Click+=(s,e)=>Navigate("剪映");

            cardsTable.Controls.Add(resolveCard,0,0);
            if(RecordingBuild)cardsTable.Controls.Add(recordCard,1,0);else recordCard.Dispose();
            cardsTable.Controls.Add(jianyingCard,cardCount-1,0);
            layout.Controls.Add(cardsTable,0,1);
            homeState=new Label{Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false,AutoEllipsis=true};
            layout.Controls.Add(homeState,0,2);
        }
        void ChooseRuntime(){try{string path=PathPicker.ChooseFile(this,"选择达芬奇安装目录中的 fuscript.exe","达芬奇脚本运行库|fuscript.exe");if(path!=null){Preferences.RuntimePath=path;Preferences.Save();SetStatus("运行库位置已保存");}}catch(Exception error){SetStatus(error.Message);}}
        string currentResolveView="时间线";
        static readonly string[] resolveViewOrder={"时间线","文件夹同步","星酱联动"};
        void BuildResolveModule(){
            var layout=UI.Stack(Page("达芬奇"),56,0);layout.Padding=new Padding(18,10,18,0);
            var bar=new SplitToolbarPanel{BaseRowHeight=56};
            var timeline=UI.Button("时间线工具",(s,e)=>SelectResolveView("时间线"),132);timeline.Icon=Icons.Tracks;
            var sync=UI.Button("文件夹同步",(s,e)=>SelectResolveView("文件夹同步"),132);sync.Icon=Icons.Refresh;
            var xj=UI.Button("星酱联动",(s,e)=>SelectResolveView("星酱联动"),120);xj.Icon=Icons.Export;
            timeline.Navigation=true;sync.Navigation=true;xj.Navigation=true;resolveTabs["时间线"]=timeline;resolveTabs["文件夹同步"]=sync;resolveTabs["星酱联动"]=xj;
            foreach(var tab in new[]{timeline,sync,xj}){tab.Margin=new Padding(0,0,8,4);bar.LeftBar.Controls.Add(tab);}
            scriptOverlayBtn=UI.Button("剧本对照",(s,e)=>ToggleScriptOverlay(),120);scriptOverlayBtn.Name="OpenScriptOverlay";scriptOverlayBtn.Icon=Icons.Manage;scriptOverlayBtn.Navigation=true;scriptOverlayBtn.Margin=new Padding(0,0,8,4);
            statusTip.SetToolTip(scriptOverlayBtn,"左键开关剧本对照，右键可在当前屏幕找回悬浮窗并允许远控显示");
            var recoveryMenu=new RoundedTrayMenu();
            recoveryMenu.Items.Add("移到本屏并允许远控显示",null,(s,e)=>{
                var screen=Screen.FromControl(scriptOverlayBtn);
                var hud=EnsureScriptOverlay();
                if(!hud.Visible)ToggleScriptOverlay();
                hud.RecoverOnScreen(screen);
            });
            recoveryMenu.Opening+=(s,e)=>recoveryMenu.ApplyTheme(CurrentPalette);
            scriptOverlayBtn.ContextMenuStrip=recoveryMenu;
            scriptOverlayBtn.Disposed+=(s,e)=>recoveryMenu.Dispose();
            bar.LeftBar.Controls.Add(scriptOverlayBtn);
            var connect=UI.Button("连接达芬奇",async(s,e)=>await RefreshCatalog(true),126);connect.Icon=Icons.Refresh;connect.Margin=new Padding(0,0,8,4);
            var settingsMenu=new RoundedTrayMenu();
            settingsMenu.Items.Add("选择运行库",null,(s,e)=>ChooseRuntime());
            settingsMenu.Items.Add("音乐／音效目录",null,(s,e)=>OpenImportTargets());
            var settings=UI.MenuButton("达芬奇设置",134,settingsMenu);settings.Margin=new Padding(0,0,0,4);
            bar.RightBar.Controls.Add(connect);bar.RightBar.Controls.Add(settings);
            layout.Controls.Add(bar,0,0);
            resolveContent=new PageHost{Dock=DockStyle.Fill};layout.Controls.Add(resolveContent,0,1);
        }
        Panel ResolvePage(string name){var panel=new Panel{Dock=DockStyle.Fill,Visible=false};resolvePages[name]=panel;resolveContent.Controls.Add(panel);return panel;}
        internal void SelectResolveView(string name){
            Panel next;if(!resolvePages.TryGetValue(name,out next))return;
            int prevIdx=Array.IndexOf(resolveViewOrder,currentResolveView),nextIdx=Array.IndexOf(resolveViewOrder,name);
            int dir=(nextIdx>=0&&prevIdx>=0&&nextIdx<prevIdx)?-1:1;currentResolveView=name;
            resolveContent.Switch(next,NavigationMotion,dir);
            foreach(var pair in resolveTabs){pair.Value.Active=pair.Key==name;pair.Value.Invalidate();}
            if(name=="星酱联动")SyncXingJiangContext();
        }
        void BuildTimelines(){
            var layout=UI.Stack(ResolvePage("时间线"),124,48,0);layout.Padding=new Padding(0,10,0,12);
            RoundCardPanel tlCard;
            var cardTable=UI.CardStack(out tlCard,14,10,true,12,48,46);
            tlCard.Margin=new Padding(0,0,0,10);
            var btnManage=UI.Button("时间线管理",(s,e)=>OpenManagement(),124);btnManage.Icon=Icons.Manage;
            var btnRender=UI.Button("批量渲染",(s,e)=>OpenRender(),114);btnRender.Icon=Icons.Play;
            var btnExport=UI.Button("批量导出",(s,e)=>OpenExport(),114);btnExport.Icon=Icons.Export;
            var delivery=UI.Button("一键交付",(s,e)=>OpenDelivery(),120,true);delivery.Name="OpenDelivery";delivery.Icon=Icons.Export;
            var overlay=UI.Button("素材上轨",(s,e)=>OpenVideoOverlay(),112);overlay.Name="OpenVideoOverlay";overlay.Icon=Icons.Video;
            var tools=new RoundedTrayMenu();
            tools.Items.Add("轨道管理",null,(s,e)=>OpenTracks());
            tools.Items.Add("音轨角色",null,(s,e)=>OpenAudioRoles());
            tools.Items.Add(new ToolStripSeparator());
            tools.Items.Add("分集时长",null,(s,e)=>OpenEpisodeDuration()).Name="OpenEpisodeDuration";
            tools.Items.Add("当前帧接片尾",null,(s,e)=>OpenFreezeFrame());
            tools.Items.Add("无余帧转场",null,(s,e)=>OpenCutHandles());
            tools.Items.Add(new ToolStripSeparator());
            tools.Items.Add("时间线质检",null,(s,e)=>OpenTimelineQuality());
            tools.Items.Add("查找媒体池素材",null,(s,e)=>OpenMediaBin());
            tools.Items.Add("任务记录",null,(s,e)=>OpenTaskHistory());
            cardTable.Controls.Add(UI.WrapRow(48,btnManage,btnRender,btnExport,overlay,delivery,UI.MenuButton("更多工具",116,tools)),0,0);
            FolderFilter=UI.Combo(240,"全部文件夹");Search=UI.Text(240);Search.TextChanged+=(s,e)=>{if(!suppressFilterBuild)BuildTimelineRows();};FolderFilter.SelectedIndexChanged+=(s,e)=>{if(!suppressFilterBuild)BuildTimelineRows();};
            var btnClear=UI.Button("清除筛选",(s,e)=>{Search.Text="";FolderFilter.SelectedIndex=0;},112);btnClear.Icon=Icons.Clear;btnClear.Ghost=true;
            cardTable.Controls.Add(UI.FlexRow(new Control[]{UI.Label("文件夹",58),FolderFilter,UI.Label("查找",46),Search,btnClear},0,46,0,54,0),0,1);
            layout.Controls.Add(tlCard,0,0);
            TimelineGrid=UI.Grid();UI.CheckColumn(TimelineGrid);UI.Column(TimelineGrid,"index","编号",54);UI.Column(TimelineGrid,"name","时间线 ↑",118);UI.Column(TimelineGrid,"folder","所在文件夹",180);UI.Column(TimelineGrid,"tracks","字幕轨数",72);UI.Column(TimelineGrid,"output","导出文件名",112);UI.Column(TimelineGrid,"result","结果",214);
            TimelineGrid.CellMouseDown+=(s,e)=>{if(e.RowIndex>=0&&e.ColumnIndex==0&&e.Button==MouseButtons.Left){dragging=true;var t=(Timeline)TimelineGrid.Rows[e.RowIndex].Tag;dragValue=!t.Checked;SetChecked(e.RowIndex,dragValue);}};
            TimelineGrid.CellMouseEnter+=(s,e)=>{if(dragging&&Control.MouseButtons==MouseButtons.Left&&e.RowIndex>=0&&e.ColumnIndex==0)SetChecked(e.RowIndex,dragValue);};
            TimelineGrid.MouseUp+=(s,e)=>dragging=false;TimelineGrid.MouseLeave+=(s,e)=>{if(Control.MouseButtons!=MouseButtons.Left)dragging=false;};
            TimelineGrid.ColumnHeaderMouseClick+=(s,e)=>{if(e.ColumnIndex==0){bool all=VisibleTimelines().All(t=>t.Checked);foreach(var t in VisibleTimelines())t.Checked=!all;BuildTimelineRows();}else if(e.ColumnIndex==1||e.ColumnIndex==2){if(sortColumn==e.ColumnIndex)descending=!descending;else{sortColumn=e.ColumnIndex;descending=false;}BuildTimelineRows();}};
            selectionLabel=UI.Label("已勾选 0 条",240);
            selectionLabel.AutoSize=true;selectionLabel.Padding=new Padding(4,8,0,0);
            var selectionBar=UI.WrapRow(48,
                UI.Button("勾选当前列表",(s,e)=>CheckVisible(1),110),
                UI.Button("取消当前列表",(s,e)=>CheckVisible(0),110),
                UI.Button("反选当前列表",(s,e)=>CheckVisible(2),110),
                UI.Button("勾选高亮行",(s,e)=>CheckHighlighted(true),100),
                UI.Button("取消高亮行",(s,e)=>CheckHighlighted(false),100),
                UI.Button("清空全部勾选",(s,e)=>{foreach(var t in Timelines)t.Checked=false;BuildTimelineRows();},116),
                selectionLabel);
            selectionBar.AutoSize=true;selectionBar.AutoSizeMode=AutoSizeMode.GrowAndShrink;selectionBar.Dock=DockStyle.Top;
            layout.RowStyles[1].SizeType=SizeType.AutoSize;
            layout.Controls.Add(selectionBar,0,1);
            layout.Controls.Add(TimelineGrid,0,2);
        }
        IEnumerable<Timeline> VisibleTimelines(){string folder=FolderFilter==null||FolderFilter.SelectedIndex<=0?"":Convert.ToString(FolderFilter.SelectedItem);string search=Search==null?"":Search.Text.Trim();return Timelines.Where(t=>(folder==""||t.Folder==folder)&&(search==""||t.Name.IndexOf(search,StringComparison.OrdinalIgnoreCase)>=0));}
        internal void BuildTimelineRows(){
            if(TimelineGrid==null)return;int first=TimelineGrid.FirstDisplayedScrollingRowIndex;var selected=new HashSet<string>(TimelineGrid.SelectedRows.Cast<DataGridViewRow>().Select(r=>((Timeline)r.Tag).Id));
            var values=VisibleTimelines().ToList();if(sortColumn==1)values=descending?values.OrderByDescending(t=>t.Index).ToList():values.OrderBy(t=>t.Index).ToList();else values=descending?values.OrderByDescending(t=>t.Name,new NaturalComparer()).ToList():values.OrderBy(t=>t.Name,new NaturalComparer()).ToList();
            TimelineGrid.SuspendLayout();
            try{
                TimelineGrid.Rows.Clear();
                if(values.Count>0){
                    var additions=new DataGridViewRow[values.Count];int h=TimelineGrid.RowTemplate.Height;
                    for(int i=0;i<values.Count;i++){
                        var t=values[i];var row=new DataGridViewRow{Height=h,Tag=t};
                        row.CreateCells(TimelineGrid,t.Checked,t.Index,t.Name,t.Folder,t.Tracks,t.Output,t.Result);
                        additions[i]=row;
                    }
                    TimelineGrid.Rows.AddRange(additions);
                    foreach(DataGridViewRow row in additions)if(selected.Contains(((Timeline)row.Tag).Id))row.Selected=true;
                }
                if(first>=0&&first<TimelineGrid.Rows.Count)TimelineGrid.FirstDisplayedScrollingRowIndex=first;
                TimelineGrid.Columns[1].HeaderText="编号"+(sortColumn==1?(descending?" ↓":" ↑"):"");TimelineGrid.Columns[2].HeaderText="时间线"+(sortColumn==2?(descending?" ↓":" ↑"):"");SelectionSummary();
            }finally{TimelineGrid.ResumeLayout();}
        }
        void SetChecked(int row,bool value){var t=(Timeline)TimelineGrid.Rows[row].Tag;t.Checked=value;TimelineGrid.Rows[row].Cells[0].Value=value;SelectionSummary();}
        void CheckVisible(int mode){foreach(var t in VisibleTimelines())t.Checked=mode==2?!t.Checked:mode==1;BuildTimelineRows();}
        void CheckHighlighted(bool value){foreach(DataGridViewRow row in TimelineGrid.SelectedRows)((Timeline)row.Tag).Checked=value;BuildTimelineRows();}
        void SelectionSummary(){int count=Timelines.Count(t=>t.Checked);int visibleChecked=VisibleTimelines().Count(t=>t.Checked);selectionLabel.Text="显示 "+TimelineGrid.Rows.Count+" / "+Timelines.Count+" 条　　已勾选 "+count+" 条（隐藏 "+(count-visibleChecked)+" 条）";}
        internal List<Timeline> Chosen(){var chosen=Timelines.Where(t=>t.Checked).ToList();if(chosen.Count==0)throw new InvalidOperationException("请先在时间线列表中勾选时间线。");return chosen;}
        void BuildSync(){
            var layout=UI.Stack(ResolvePage("文件夹同步"),44,180,0,58);layout.Padding=new Padding(0,6,0,10);
            layout.Controls.Add(new Label{Text="文件夹同步",Dock=DockStyle.Fill,Font=new Font(Font.FontFamily,17,FontStyle.Bold)},0,0);
            RoundCardPanel syncCard;
            var cardLayout=UI.CardStack(out syncCard,16,12,true,12,46,46,52);
            syncCard.Margin=new Padding(0,0,0,10);
            syncSource=UI.Text(300);syncSource.ReadOnly=true;syncBrowse=UI.Button("选择源文件夹",(s,e)=>EditSyncSources(),150);cardLayout.Controls.Add(UI.FlexRow(new Control[]{UI.Label("源文件夹",110),syncSource,syncBrowse},0,100,0),0,0);
            syncTarget=UI.Combo(300);cardLayout.Controls.Add(UI.FlexRow(new Control[]{UI.Label("媒体池父文件夹",110),syncTarget,UI.Button("刷新文件夹",async(s,e)=>await RefreshCatalog(true),150)},0,100,0),0,1);
            syncInterval=UI.Number(5,2,300,85);syncStart=UI.Button("开始自动同步",async(s,e)=>await StartSync(false),160,true);syncNow=UI.Button("立即同步",async(s,e)=>await StartSync(true),120);syncStop=UI.Button("停止同步",async(s,e)=>await StopSync(),120);
            cardLayout.Controls.Add(UI.WrapRow(50,UI.Label("检查间隔（秒）",110),syncInterval,syncStart,syncNow,syncStop),0,2);
            layout.Controls.Add(syncCard,0,1);
            syncGrid=UI.Grid();UI.Column(syncGrid,"kind","类型",55);UI.Column(syncGrid,"path","相对路径",200);UI.Column(syncGrid,"target","媒体池位置",220);UI.Column(syncGrid,"state","状态",130);layout.Controls.Add(syncGrid,0,2);
            InitializeSyncGrid();
            syncMessage=new Label{Text="未启动",Dock=DockStyle.Fill,Padding=new Padding(0,12,0,0),AutoEllipsis=true,UseMnemonic=false};layout.Controls.Add(syncMessage,0,3);
            UpdateSyncControls();
        }
        async Task StartSync(bool once){try{
            if(syncPendingMessage!="")return;
            if(busy){SetStatus("请等待当前达芬奇操作完成，再启动文件夹同步。");return;}
            var folder=syncTarget.SelectedItem as MediaFolder;if(folder==null)throw new InvalidOperationException("请连接达芬奇并选择媒体池父文件夹。");
            var sources=SyncSources.Validated(syncSources,true,syncSourceTargets,folder.Id);
            SaveProjectSync();await RunCommand(once?"sync_now":"sync_start",Data.Map("source",syncSources.Count==0?"":syncSources[0],"sources",sources,"mappings",SyncSources.Mappings(sources,syncSourceTargets),"targetId",folder.Id,"interval",(int)syncInterval.Value),false);
        }catch(Exception error){SetStatus(error.Message);}}
        Task StopSync(){return RunCommand("sync_stop",Data.Map(),false);}
        void SaveProjectSync(){var existing=Data.Obj(Preferences.Project(CurrentId));existing["syncSource"]=syncSources.Count==0?"":syncSources[0];existing["syncSources"]=syncSources.ToArray();existing["syncMappings"]=SyncSources.Mappings(syncSources,syncSourceTargets);existing["syncTarget"]=(syncTarget.SelectedItem as MediaFolder)==null?"":((MediaFolder)syncTarget.SelectedItem).Id;existing["syncInterval"]=(int)syncInterval.Value;Preferences.Projects[CurrentId]=existing;Preferences.Save();}
        void UpdateSyncControls(){
            string message=syncPendingMessage!=""?syncPendingMessage:syncStateMessage;
            if(syncMessage.Text!=message)syncMessage.Text=message;
            bool running=syncState=="running",pending=syncPendingMessage!="";
            syncStart.Enabled=!running&&!busy&&!pending;
            syncStop.Enabled=running&&!busy&&!pending;
            syncNow.Enabled=!busy&&!pending;
            syncSource.Enabled=syncTarget.Enabled=syncBrowse.Enabled=syncInterval.Enabled=!running&&!pending;
        }
        void UpdateSync(object state){
            if(timer!=null)timer.Interval=Data.Bool(state,"checking")?250:1000;
            syncState=Data.Text(state,"state");string message=Data.Text(state,"message");syncStateMessage=String.IsNullOrEmpty(message)?"未启动":message;
            UpdateSyncControls();
            if(syncState=="running"){syncSourceTargets=SyncSources.ReadTargets(state,"mappings");SetSyncSources(SyncSources.Read(state,"sources","source"));syncInterval.Value=Math.Max(2,Math.Min(300,Data.Number(state,"interval",5)));string id=Data.Text(state,"targetId");for(int i=0;i<syncTarget.Items.Count;i++)if(((MediaFolder)syncTarget.Items[i]).Id==id)syncTarget.SelectedIndex=i;}
            if(!Data.Bool(state,"rowsOmitted"))UpdateSyncRows(Data.Items(Data.Get(state,"rows")));
        }
        void BuildSettings(){
            var layout=UI.Stack(Page("设置"),50,124,178,56,0);layout.Controls.Add(new Label{Text="设置",Dock=DockStyle.Fill,Font=new Font(Font.FontFamily,18,FontStyle.Bold)},0,0);
            RoundCardPanel appearanceCard,integCard;
            var c1=UI.CardStack(out appearanceCard,16,12,true,12,48,48);
            var themes=UI.Combo(240,Palette.All.Select(p=>p.Name).ToArray());themes.SelectedItem=CurrentPalette.Name;themes.SelectedIndexChanged+=(s,e)=>{Preferences.Theme=Convert.ToString(themes.SelectedItem);Preferences.Save();CurrentPalette=Palette.Find(Preferences.Theme);ApplyTheme();};c1.Controls.Add(UI.Row(UI.Label("界面主题",110),themes),0,0);
            c1.Controls.Add(UI.Row(UI.Label("运行日志",110),UI.Button("打开日志目录",(s,e)=>OpenLogs(),160),UI.Button("打开配置目录",(s,e)=>OpenFolder(Settings.Folder),160),UI.Button("检查更新",async(s,e)=>await CheckRelease(true),112)),0,1);
            layout.Controls.Add(appearanceCard,0,1);
            var c2=UI.CardStack(out integCard,16,12,true,12,50,48,50);
            c2.Controls.Add(UI.WrapRow(50,UI.Label("素材右键菜单",110),UI.Button("启用第一层右键菜单",async(s,e)=>await ChangeModernExplorerMenu(true),220),UI.Button("移除右键菜单",async(s,e)=>await ChangeModernExplorerMenu(false),160),UI.Button("音乐／音效目录",(s,e)=>OpenImportTargets(),180)),0,0);
            importKeyLabel=UI.Label("",300);c2.Controls.Add(UI.Row(UI.Label("素材导入快捷键",110),importKeyLabel,UI.Button("自定义快捷键",(s,e)=>ConfigureImportShortcut(),160)),0,1);
            xingJiangExeBox=UI.Text(300);xingJiangExeBox.ReadOnly=true;xingJiangExeBox.Text=Preferences.XingJiangExePath;
            var pickXjExe=UI.Button("选择程序",(s,e)=>{try{string path=PathPicker.ChooseFile(this,"选择星酱声幕程序（留空则自动查找）","可执行程序|*.exe|所有文件|*.*");if(path!=null){Preferences.XingJiangExePath=path;xingJiangExeBox.Text=path;Preferences.Save();SetStatus("星酱声幕程序路径已保存");}}catch(Exception error){SetStatus(error.Message);}},110);
            var resetXjExe=UI.Button("自动检测",(s,e)=>{Preferences.XingJiangExePath="";xingJiangExeBox.Text="";Preferences.Save();SetStatus("已切换为自动检测星酱声幕路径");},100);resetXjExe.Ghost=true;
            c2.Controls.Add(UI.FlexRow(new Control[]{UI.Label("星酱声幕程序",110),xingJiangExeBox,pickXjExe,resetXjExe},0,100,0,0),0,2);
            layout.Controls.Add(integCard,0,2);
            var note=new Label{Name="SettingsNote",Text="关闭窗口后在托盘运行，右键托盘可退出。星酱声幕程序留空时自动检测常见安装目录。",Dock=DockStyle.Fill,AutoSize=false,Padding=new Padding(4,10,0,0),AutoEllipsis=false,UseMnemonic=false};layout.Controls.Add(note,0,3);
        }
        void SetConnectionState(string text,BadgeTone tone){if(connectionBadge==null)return;if(connectionBadge.Text!=text)connectionBadge.Text=text;if(connectionBadge.Tone!=tone)connectionBadge.Tone=tone;}
        internal void ApplyTheme(){
            content.Finish();resolveContent.Finish();navigationRail.Palette=CurrentPalette;navigationRail.Finish();
            CurrentPalette.Apply(this);if(trayMenu!=null)trayMenu.ApplyTheme(CurrentPalette);ApplyWindowTheme(CurrentPalette);UpdateCaptureFloatingTheme();if(scriptOverlayForm!=null&&!scriptOverlayForm.IsDisposed)scriptOverlayForm.Style(CurrentPalette);UpdatePin();if(windowManager!=null&&windowManager.Options.Border)windowManager.Refresh();
            homeState.ForeColor=CurrentPalette.Muted;statusLabel.ForeColor=CurrentPalette.Muted;
            foreach(string key in new[]{"BrandVersionTag","SettingsNote"}){var c=Controls.Find(key,true).FirstOrDefault();if(c!=null)c.ForeColor=CurrentPalette.Muted;}
            if(selectionLabel!=null)selectionLabel.ForeColor=CurrentPalette.Muted;
            Invalidate(true);
        }
        internal void SetStatus(string message){statusLabel.Text=(message??"").Replace("\r\n","\n").Replace("\r","\n");statusTip.SetToolTip(statusLabel,statusLabel.Text);}
        internal async Task Pick(TextBox target,string title){try{string path=await PathPicker.ChooseFolderAsync(this,title,target.Text,Preferences.LastDirectory);if(path!=null){target.Text=path;Preferences.LastDirectory=path;Preferences.Save();}}catch(Exception error){SetStatus("无法打开文件夹选择器："+error.Message);}}
        internal async Task<object> RunCommand(string action,object args,bool refresh=true,Func<Task<object>> submit=null){
            string syncPending=action=="sync_start"?"正在启动自动同步…":action=="sync_now"?"正在请求检查文件夹…":action=="sync_stop"?"正在停止同步…":"";
            bool isSync=syncPending!="";
            if(upgradeExitRequested||exiting||(isSync&&syncPendingMessage!=""))return null;
            if(busy){SetStatus("任务正在处理中，请等待完成。");return null;}if(CurrentId==""){SetStatus("请先连接达芬奇并打开项目。");return null;}
            busy=true;syncPendingMessage=syncPending;UpdateSyncControls();
            progress.Visible=!isSync;progress.Value=0;string id=CurrentId;
            string taskId=null,commandError=null;object outcome=null;
            bool record=TaskHistory.Supports(action);
            if(isSync)SetStatus("");
            try{
                if(record){
                    string projectName=CurrentName;taskId=await Task.Run(()=>taskHistory.Begin(action,id,projectName,args));
                    CheckContext(id);
                }
                var result=await (submit==null?Backend.Call(action,id,args):submit());outcome=result;
                if(CurrentId!=id)throw new InvalidOperationException("项目已切换，请回到原项目核对本次处理结果。");
                if(isSync){
                    if(CurrentId==id)UpdateSync(Data.Get(result,"sync"));
                }else{
                    ApplyResults(Data.Get(result,"results"));
                    if(refresh)await RefreshCatalog(false);
                }
                SetStatus(Data.Text(result,"message"));
            }
            catch(Exception error){commandError=error.Message;SetStatus(error.Message);if(OperationError!=null)OperationError(error.Message);}
            try{
                if(taskId!=null)await Task.Run(()=>taskHistory.Finish(taskId,outcome,commandError));
                if(record&&!String.IsNullOrEmpty(taskHistory.Notice))SetStatus(statusLabel.Text+"　"+taskHistory.Notice);
                return commandError==null?outcome:null;
            }finally{busy=false;syncPendingMessage="";progress.Visible=false;UpdateSyncControls();}
        }
        internal event Action<string> OperationError;
        void ApplyResults(object values){
            var results=Data.Items(values);if(results.Length==0)return;
            var byId=Timelines.ToDictionary(t=>t.Id);bool changed=false;
            foreach(var result in results){
                Timeline t;if(!byId.TryGetValue(Data.Text(result,"id"),out t))continue;
                string message=Data.Text(result,"message");if(t.Result!=message){t.Result=message;changed=true;}
            }
            if(changed)BuildTimelineRows();
        }
        internal async Task RefreshCatalog(bool report){
            if(polling){if(report)SetStatus("正在刷新连接，请稍候。");return;}
            polling=true;try{
                if(!testMode && report){
                    var ready=await Task.Run(()=>resolveReadiness.EvaluateSystem());
                    if(exiting||IsDisposed||upgradeExitRequested)return;
                    if(ready.State!=ResolveLaunchState.Ready){SetStatus("请打开项目并等待达芬奇窗口稳定后再连接。");return;}
                    Backend.ManualConnectPending=false;
                    if(await ProbeResolve(ready.ActiveProcessId)){SetStatus("正在确认项目，稍后自动刷新。");return;}
                }
                var snapshot=await Backend.Call("snapshot","");ApplySnapshot(snapshot);
                pollFailures=0;nextPollUtc=DateTime.UtcNow.AddMilliseconds(1000);
                string replacement=Data.Text(snapshot,"renderOverwriteProgress");
                if(replacement!="")SetStatus(replacement);
                else if(report)SetStatus(CurrentId==""?"已连接达芬奇，请打开项目。":"时间线已刷新");
            }
            catch(Exception error){SetConnectionState("未连接达芬奇",BadgeTone.Neutral);homeState.Text=error.Message;if(report||CurrentId=="")SetStatus(error.Message);}
            finally{polling=false;}
        }
        async Task<bool> ProbeResolve(int pid){
            if(!ResolveReadinessGate.NeedsProbe(Backend.IsRunning,probedPid,pid))return false;
            if(Backend.IsRunning && probedPid!=0 && probedPid!=pid)Backend.Reset("resolve process changed");
            var watch=Stopwatch.StartNew();
            var probe=await Backend.Call("probe","");
            if(Data.Text(probe,"projectId")!="")probedPid=pid;
            nextPollUtc=DateTime.UtcNow.AddMilliseconds(ResolveReadinessGate.AfterResponseMs(2000,watch.ElapsedMilliseconds));
            return true;
        }
        async Task PollAsync(){
            if(polling||busy||exiting||upgradeExitRequested)return;
            if(DateTime.UtcNow<nextPollUtc)return;
            polling=true;
            try{
                var readiness=await Task.Run(()=>resolveReadiness.EvaluateSystem());
                if(busy||exiting||IsDisposed||upgradeExitRequested)return;
                if(readiness.State==ResolveLaunchState.NotRunning){
                    pollFailures=0;
                    probedPid=0;
                    if(Backend.IsRunning)Backend.Reset("resolve process exited");
                    if(CurrentId!=""){
                        PauseSort("达芬奇已关闭，轮询已暂停");
                        ApplySnapshot(Data.Map("connected",false,"projectId","","projectName","","timelines",new object[0],"folders",new object[0],"presets",new object[0],"sync",Data.Map("state","paused","message","达芬奇已关闭，重新打开原项目后自动恢复同步","rows",new object[0])));
                    }
                    SetConnectionState("未连接达芬奇",BadgeTone.Neutral);
                    if(timer!=null&&timer.Interval!=1000)timer.Interval=1000;
                    nextPollUtc=DateTime.UtcNow.AddMilliseconds(ResolveReadinessGate.NextPollDelayMs(readiness.State,false,false,false,false,false,0));
                    return;
                }
                if(readiness.State==ResolveLaunchState.StartingOrManager||readiness.State==ResolveLaunchState.Settling){
                    pollFailures=0;
                    if(CurrentId=="")SetConnectionState(readiness.State==ResolveLaunchState.Settling?"等待达芬奇稳定":"等待打开项目",BadgeTone.Neutral);
                    if(timer!=null&&timer.Interval!=1000)timer.Interval=1000;
                    nextPollUtc=DateTime.UtcNow.AddMilliseconds(ResolveReadinessGate.NextPollDelayMs(readiness.State,false,false,false,false,false,0));
                    return;
                }
                if(Backend.ManualConnectPending){SetConnectionState("等待手动连接",BadgeTone.Neutral);return;}
                if(await ProbeResolve(readiness.ActiveProcessId))return;
                var pollWatch=Stopwatch.StartNew();
                var state=await Backend.Call("tick","",Data.Map("omitSyncRows",!SyncGridVisible,"background",true));string id=Data.Text(state,"projectId"),replacement=Data.Text(state,"renderOverwriteProgress");
                pollWatch.Stop();
                pollFailures=0;
                if(id!=CurrentId && deferredCatalogId!=id && pollWatch.ElapsedMilliseconds>=1000){
                    deferredCatalogId=id;
                    nextPollUtc=DateTime.UtcNow.AddMilliseconds(ResolveReadinessGate.AfterResponseMs(2000,pollWatch.ElapsedMilliseconds));
                    return;
                }
                deferredCatalogId=null;
                if(id!=CurrentId){PauseSort("项目已切换，轮询已暂停");polling=false;await RefreshCatalog(false);if(id==CurrentId&&replacement!="")SetStatus(replacement);return;}
                await PollSort(id);
                UpdateCurrentTimelineFromState(state);
                UpdateStatus(state);UpdateSync(Data.Get(state,"sync"));await HandleResolveTickForXingJiang(state);string exportProgress=Data.Text(state,"exportProgress");if(exportProgress!="")SetStatus(exportProgress);
                if(replacement!="")SetStatus(replacement);
                var syncObj=Data.Get(state,"sync");
                bool checking=Data.Bool(syncObj,"checking"),syncRunning=Data.Text(syncObj,"state")=="running",rendering=Data.Bool(state,"rendering"),hasExport=Data.Text(state,"exportJob")!="";
                int normalDelay=Data.Bool(syncObj,"rowsOmitted")&&SyncGridVisible?0:ResolveReadinessGate.NextPollDelayMs(ResolveLaunchState.Ready,checking,syncRunning,rendering,hasExport,watchedBin!=null,0);
                nextPollUtc=DateTime.UtcNow.AddMilliseconds(ResolveReadinessGate.AfterResponseMs(normalDelay,pollWatch.ElapsedMilliseconds));
            }catch(Exception error){
                pollFailures=Math.Min(pollFailures+1,10);
                nextPollUtc=DateTime.UtcNow.AddMilliseconds(ResolveReadinessGate.NextPollDelayMs(ResolveLaunchState.Ready,false,false,false,false,false,pollFailures));
                if(error is TimeoutException)nextPollUtc=DateTime.UtcNow.AddSeconds(15);
                PauseSort("连接中断，轮询已暂停");
                if(error is BackendCommandException){homeState.Text=error.Message;SetStatus("达芬奇暂时无法响应，稍后重试："+error.Message);return;}
                Backend.Reset("poll failure: "+error.GetType().Name+": "+error.Message);if(CurrentId!="")ApplySnapshot(Data.Map("connected",false,"projectId","","projectName","","timelines",new object[0],"folders",new object[0],"presets",new object[0],"sync",Data.Map("state","paused","message","连接中断，等待重新连接后恢复本次自动同步","rows",new object[0])));
                SetConnectionState("未连接达芬奇",BadgeTone.Neutral);homeState.Text=error.Message;
            }
            finally{polling=false;}
        }
        void UpdateStatus(object state){
            bool connected=Data.Bool(state,"connected");SetConnectionState(connected?"达芬奇已连接":"未连接达芬奇",connected?BadgeTone.Success:BadgeTone.Neutral);
            string nextProj=CurrentId==""?"尚未打开项目":"当前项目："+CurrentName;
            string nextHome=connected&&CurrentId!=""?"当前项目共 "+Timelines.Count+" 条时间线。":"";
            if(projectLabel.Text!=nextProj)projectLabel.Text=nextProj;
            if(homeState.Text!=nextHome)homeState.Text=nextHome;
            string stateName=Data.Text(Data.Get(state,"sync"),"state");int paused=Data.Number(state,"paused");
            string nextTray=stateName=="running"?(Data.Bool(Data.Get(state,"sync"),"checking")?"小鹿的妙妙工具箱 · 正在检查文件夹":"小鹿的妙妙工具箱 · 自动监控中，等待变化"):paused>0?"小鹿的妙妙工具箱 · 原项目同步已暂停":"小鹿的妙妙工具箱 · 后台运行";
            if(tray!=null&&tray.Text!=nextTray)tray.Text=nextTray;
        }
        internal void ApplySnapshot(object state){
            string id=Data.Text(state,"projectId");bool changed=id!=CurrentId;var old=Timelines.ToDictionary(t=>t.Id,t=>t);CurrentId=id;CurrentName=Data.Text(state,"projectName");
            Timelines.Clear();foreach(var value in Data.Items(Data.Get(state,"timelines"))){Timeline previous;var t=new Timeline{Id=Data.Text(value,"id"),Name=Data.Text(value,"name"),Index=Data.Number(value,"index"),Folder=Data.Text(value,"folder"),Output=Data.Text(value,"outputName"),Tracks=Data.Number(value,"tracks")};if(!changed&&old.TryGetValue(t.Id,out previous)){t.Checked=previous.Checked;t.Result=previous.Result;}Timelines.Add(t);}
            suppressFilterBuild=true;
            try{
                string selected=changed?"":Convert.ToString(FolderFilter.SelectedItem);
                var folderNames=new List<string>{"全部文件夹"};folderNames.AddRange(Timelines.Select(t=>t.Folder).Distinct().OrderBy(f=>f));
                bool filterChanged=folderNames.Count!=FolderFilter.Items.Count||folderNames.Where((f,i)=>!String.Equals(Convert.ToString(FolderFilter.Items[i]),f,StringComparison.Ordinal)).Any();
                if(filterChanged){FolderFilter.Items.Clear();FolderFilter.Items.AddRange(folderNames.ToArray());}
                int wantedFilter=selected!=""&&FolderFilter.Items.Contains(selected)?FolderFilter.Items.IndexOf(selected):0;
                if(FolderFilter.SelectedIndex!=wantedFilter)FolderFilter.SelectedIndex=wantedFilter;
                if(changed&&Search.Text!="")Search.Text="";
            }finally{suppressFilterBuild=false;}
            Folders.Clear();foreach(var value in Data.Items(Data.Get(state,"folders")))Folders.Add(new MediaFolder{Id=Data.Text(value,"id"),Path=Data.Text(value,"path")});Presets=Data.Items(Data.Get(state,"presets")).Select(Convert.ToString).ToArray();
            string target=changed?Data.Text(Preferences.Project(id),"syncTarget"):(syncTarget.SelectedItem as MediaFolder)==null?"":((MediaFolder)syncTarget.SelectedItem).Id;
            bool targetFoldersChanged=Folders.Count!=syncTarget.Items.Count||Folders.Where((f,i)=>{var prev=syncTarget.Items[i] as MediaFolder;return prev==null||prev.Id!=f.Id||prev.Path!=f.Path;}).Any();
            if(targetFoldersChanged){syncTarget.Items.Clear();syncTarget.Items.AddRange(Folders.ToArray());}
            if(Folders.Count>0){int wantedTarget=Math.Max(0,Folders.FindIndex(f=>f.Id==target));if(syncTarget.SelectedIndex!=wantedTarget)syncTarget.SelectedIndex=wantedTarget;}
            if(changed){var saved=Preferences.Project(id);syncSourceTargets=SyncSources.ReadTargets(saved,"syncMappings");SetSyncSources(SyncSources.Read(saved,"syncSources","syncSource"));syncInterval.Value=Math.Max(2,Math.Min(300,Data.Number(saved,"syncInterval",5)));}
            BuildTimelineRows();UpdateSync(Data.Get(state,"sync"));RefreshXingJiangTargetBins();SyncXingJiangContext();HandleSnapshotXingJiangPresets(state);UpdateStatus(state);UpdateCurrentTimelineFromState(state,changed);OnResolveProjectChangedForScriptOverlay();
        }
        void OpenFolder(string path){try{FolderLauncher.Open(path);}catch(Exception error){SetStatus("无法打开目录："+error.Message);}}
        void OpenLogs(){OpenFolder(ResolveBackend.Logs);}
        internal void Restore(){Show();WindowState=FormWindowState.Normal;Activate();}
        internal async Task ExitAsync(){
            if(exitInProgress||exiting)return;
            if(busy||jianyingRunning||batchRunning){Notify("小鹿的妙妙工具箱","任务正在处理中，请完成后退出。");return;}
            exitInProgress=true;
            try{if(!await StopRecordingBeforeExit())return;timer.Stop();exiting=true;if(notification!=null)notification.Close();
                if(activeDelivery!=""&&deliveryFollowTask!=null){pauseDelivery=true;await deliveryFollowTask;}
                try{await Backend.Stop();}catch{}Close();}
            finally{exitInProgress=false;}
        }
        internal ScriptOverlayForm EnsureScriptOverlay(bool excludeCapture=true){
            if(scriptOverlayForm==null||scriptOverlayForm.IsDisposed){
                scriptOverlayForm=new ScriptOverlayForm(
                    Preferences,
                    CurrentPalette,
                    Icon,
                    excludeCapture&&!testMode,
                    SyncScriptOverlayState,
                    ()=>Restore(),
                    ()=>AutoMatchScriptForCurrentProjectAsync(true),
                    ()=>CurrentName,
                    RecordScriptSelection,
                    ()=>CurrentTimelineName,
                    String.IsNullOrEmpty(CurrentId));
                if(!testMode)scriptOverlayForm.AttachSubtitles(Backend,()=>CurrentId,()=>CurrentTimelineId);
                lastScriptAutoMatchKey="";
                OnResolveProjectChangedForScriptOverlay();
            }
            return scriptOverlayForm;
        }
        internal void ToggleScriptOverlay(){
            var form=EnsureScriptOverlay();
            if(form.Visible){
                form.HideOverlay();
            }else{
                form.ShowOverlay();
                if(!testMode&&!String.IsNullOrWhiteSpace(CurrentTimelineName)){
                    form.SyncEpisodeFromTimeline(CurrentTimelineName);
                }
                if(!testMode&&ScriptMatchTask.IsCompleted&&!String.IsNullOrWhiteSpace(CurrentName)&&(form.Document==null||form.Document.Lines.Count==0)){
                    ScriptMatchTask=AutoMatchScriptForCurrentProjectAsync(false);
                }
            }
            SyncScriptOverlayState();
        }
        void UpdateCurrentTimelineFromState(object state,bool projectChanged=false){
            string nextId=Data.Text(state,"currentTimelineId");
            string nextName=Data.Text(state,"currentTimelineName");
            bool changed=!String.Equals(nextId,CurrentTimelineId,StringComparison.Ordinal)||!String.Equals(nextName,CurrentTimelineName,StringComparison.Ordinal);
            CurrentTimelineId=nextId;CurrentTimelineName=nextName;
            if(changed&&!projectChanged&&scriptProjectId==CurrentId&&scriptOverlayForm!=null&&!scriptOverlayForm.IsDisposed){
                scriptOverlayForm.SyncEpisodeFromTimeline(CurrentTimelineName);
            }
        }
        void OnResolveProjectChangedForScriptOverlay(){
            if(scriptOverlayForm==null||scriptOverlayForm.IsDisposed)return;
            string key=(CurrentId??"")+"|"+(CurrentName??"");
            if(key==lastScriptAutoMatchKey)return;
            lastScriptAutoMatchKey=key;
            scriptAutoMatchGen++;
            if(String.IsNullOrEmpty(CurrentId))return;
            if(scriptProjectId!=CurrentId){
                scriptProjectId=CurrentId;
                scriptOverlayForm.ClearProjectScript();
            }
            if(String.IsNullOrWhiteSpace(CurrentName))return;
            ScriptMatchTask=AutoMatchScriptForCurrentProjectAsync(false);
        }
        void RecordScriptSelection(string path,string episode,bool manual){
            if(manual)scriptAutoMatchGen++;
            if(String.IsNullOrEmpty(CurrentId)||scriptProjectId!=CurrentId)return;
            if(!manual&&!String.Equals(Data.Text(Preferences.Project(CurrentId),"scriptFile"),path,StringComparison.OrdinalIgnoreCase))return;
            BindProjectScript(CurrentId,path,episode);
        }
        void BindProjectScript(string projectId,string filePath,string episode){
            if(String.IsNullOrWhiteSpace(projectId)||String.IsNullOrWhiteSpace(filePath))return;
            var proj=Data.Obj(Preferences.Project(projectId));
            proj["scriptFile"]=filePath;
            proj["scriptEpisode"]=episode??"";
            Preferences.Projects[projectId]=proj;
        }
        async Task AutoMatchScriptForCurrentProjectAsync(bool userInitiated){
            string targetId=CurrentId??"";
            string targetName=(CurrentName??"").Trim();
            int gen=++scriptAutoMatchGen;
            if(String.IsNullOrWhiteSpace(targetName)){
                if(userInitiated&&scriptOverlayForm!=null&&!scriptOverlayForm.IsDisposed){
                    scriptOverlayForm.ApplyMonitorStatus(new ScriptOcrStatus{State=ScriptWatchState.MissingScript,Message="请先在达芬奇打开项目，或直接拖入 .docx 剧本"});
                }
                return;
            }
            if(!userInitiated&&!String.IsNullOrEmpty(targetId)){
                var saved=Data.Obj(Preferences.Project(targetId));
                string boundFile=Data.Text(saved,"scriptFile");
                string boundEp=Data.Text(saved,"scriptEpisode");
                if(!String.IsNullOrWhiteSpace(boundFile)){
                    if(scriptOverlayForm!=null&&!scriptOverlayForm.IsDisposed&&scriptOverlayForm.Document!=null&&String.Equals(scriptOverlayForm.Document.FilePath,boundFile,StringComparison.OrdinalIgnoreCase)){
                        scriptOverlayForm.SyncEpisodeFromTimeline(CurrentTimelineName,true);
                        return;
                    }
                    try{
                        var boundDoc=await Task.Run(()=>ScriptParser.ParseFile(boundFile));
                        if(IsDisposed||exiting||gen!=scriptAutoMatchGen||CurrentId!=targetId)return;
                        if(boundDoc!=null&&boundDoc.Lines.Count>0){
                            ApplyAutoMatchedDocument(boundDoc,boundEp);
                            return;
                        }
                    }catch(IOException){}catch(UnauthorizedAccessException){}catch(Exception error){
                        if(gen==scriptAutoMatchGen&&CurrentId==targetId)SetStatus("已绑定剧本读取失败："+error.Message);
                    }
                }
            }
            if(testMode||IsDisposed||exiting||gen!=scriptAutoMatchGen||CurrentId!=targetId)return;
            if(userInitiated&&scriptOverlayForm!=null&&!scriptOverlayForm.IsDisposed){
                scriptOverlayForm.ApplyMonitorStatus(new ScriptOcrStatus{State=ScriptWatchState.WaitingSubtitle,Message="正在本地扫描匹配「"+targetName+"」剧本…"});
            }
            var search=new Settings{ScriptSearchDirs=Preferences.ScriptSearchDirs,XingJiangProjectsRoot=Preferences.XingJiangProjectsRoot,ScriptOverlayFile=Preferences.ScriptOverlayFile};
            ScriptAutoMatchResult matched=null;
            try{
                matched=await Task.Run(()=>ScriptAutoMatcher.FindAndParseBest(targetName,ScriptAutoMatcher.BuildSearchRoots(search),()=>gen!=scriptAutoMatchGen));
            }catch{}
            if(IsDisposed||exiting||gen!=scriptAutoMatchGen||CurrentId!=targetId)return;
            if(matched!=null&&matched.Document!=null){
                string loadedPath=scriptOverlayForm!=null&&!scriptOverlayForm.IsDisposed&&scriptOverlayForm.Document!=null?scriptOverlayForm.Document.FilePath:"";
                if(!userInitiated&&!String.IsNullOrEmpty(loadedPath)&&String.Equals(loadedPath,matched.FilePath,StringComparison.OrdinalIgnoreCase)){
                    return;
                }
                BindProjectScript(targetId,matched.FilePath,"");
                ApplyAutoMatchedDocument(matched.Document,"");
                if(userInitiated)SetStatus("已自动匹配剧本："+Path.GetFileName(matched.FilePath));
            }else if(userInitiated||scriptOverlayForm.Document==null||scriptOverlayForm.Document.Lines.Count==0){
                if(scriptOverlayForm!=null&&!scriptOverlayForm.IsDisposed){
                    scriptOverlayForm.ApplyMonitorStatus(new ScriptOcrStatus{State=ScriptWatchState.MissingScript,Message="未在扫描目录找到「"+targetName+"」剧本，可在设置中添加目录或直接拖入"});
                }
                if(userInitiated)SetStatus("未找到与「"+targetName+"」匹配的本地剧本");
            }
        }
        void ApplyAutoMatchedDocument(ScriptDocument doc,string episode){
            if(doc==null||doc.Lines.Count==0)return;
            if(scriptOverlayForm!=null&&!scriptOverlayForm.IsDisposed){
                scriptOverlayForm.LoadParsedDocument(doc,episode??"",true,false);
            }else{
                Preferences.ScriptOverlayFile=doc.FilePath;
                Preferences.ScriptOverlayEpisode=episode??"";
                try{Preferences.Save();}catch{}
            }
        }
        void ConfigureScriptOverlayTray(){
            if(trayMenu==null)return;
            scriptOverlayTrayToggle=new ToolStripMenuItem("打开剧本对照悬浮窗",null,(s,e)=>ToggleScriptOverlay());
            scriptOverlayTrayPreview=new ToolStripMenuItem("打开全集台词预览",null,(s,e)=>EnsureScriptOverlay().TogglePreviewWindow());
            scriptOverlayTrayLock=new ToolStripMenuItem("切换悬浮窗鼠标穿透",null,(s,e)=>{
                if(scriptOverlayForm!=null&&!scriptOverlayForm.IsDisposed&&scriptOverlayForm.Visible){
                    scriptOverlayForm.SetClickThrough(!scriptOverlayForm.ClickThrough);
                }
            }){Enabled=false};
            trayMenu.Items.Insert(2,scriptOverlayTrayLock);
            trayMenu.Items.Insert(2,scriptOverlayTrayPreview);
            trayMenu.Items.Insert(2,scriptOverlayTrayToggle);
            trayMenu.Opening+=(s,e)=>SyncScriptOverlayState();
        }
        void SyncScriptOverlayState(){
            bool visible=scriptOverlayForm!=null&&!scriptOverlayForm.IsDisposed&&scriptOverlayForm.Visible;
            bool pvVisible=scriptOverlayForm!=null&&!scriptOverlayForm.IsDisposed&&scriptOverlayForm.PreviewVisible;
            if(scriptOverlayBtn!=null){
                scriptOverlayBtn.Active=visible;
                scriptOverlayBtn.Text=visible?"关闭对照":"剧本对照";
                scriptOverlayBtn.Invalidate();
            }
            if(scriptOverlayTrayToggle!=null)scriptOverlayTrayToggle.Text=visible?"关闭剧本对照悬浮窗":"打开剧本对照悬浮窗";
            if(scriptOverlayTrayPreview!=null)scriptOverlayTrayPreview.Text=pvVisible?"关闭全集台词预览":"打开全集台词预览";
            if(scriptOverlayTrayLock!=null){
                scriptOverlayTrayLock.Enabled=visible;
                scriptOverlayTrayLock.Text=visible&&scriptOverlayForm.ClickThrough?"取消悬浮窗穿透":"开启悬浮窗鼠标穿透";
            }
        }
        internal void TestClose(){exiting=true;Close();}
    }
}
