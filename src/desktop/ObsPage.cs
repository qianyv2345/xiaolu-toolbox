using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xiaolu.Obs;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        const string ModeScreen="整个显示器",ModeWindow="指定窗口",ModeRegion="屏幕区域";
        ObsRuntime obs;ObsClient obsClient;object[] obsMonitors=new object[0],obsWindows=new object[0],obsOutputs=new object[0],obsMics=new object[0];
        string obsState="idle",obsFile="";DateTime obsStarted;bool obsBusy;
        // 所有会改动 OBS 画面的操作串行执行：并发下发 SetVideoSettings / 源设置会让 OBS 崩溃。
        readonly System.Threading.SemaphoreSlim obsGate=new System.Threading.SemaphoreSlim(1,1);
        // 只允许一个连接流程：两个客户端同时准备场景会重复建场景，导致 OBS 图形线程崩溃。
        readonly System.Threading.SemaphoreSlim connectLock=new System.Threading.SemaphoreSlim(1,1);
        bool obsFilling;int canvasWidth,canvasHeight;
        string obsSelectionSignature="",obsAudioSignature="";
        TextBox obsFolder;ComboBox obsMode,obsMonitor,obsWindow,obsOutput,obsMic;NumericUpDown obsX,obsY,obsW,obsH;
        Label obsStateText,obsHint;SoftButton obsStart,obsStop;Panel obsMonitorRow,obsWindowRow,obsRegionRow;
        PictureBox obsPreview;Label obsPreviewTip;Point shotStart;Rectangle shotSelection;bool shotDragging;int obsShotTick;
        [DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr window);

        void BuildObsPage(){
            var layout=UI.Stack(Page("录屏"),56,46,46,46,46,46,56,0);            layout.Controls.Add(new Label{Text="录屏",Dock=DockStyle.Fill,Font=new Font(Font.FontFamily,18,FontStyle.Bold)},0,0);
            obsFolder=UI.Text(470);obsFolder.Text=String.IsNullOrEmpty(Preferences.ObsFolder)?DefaultRecordFolder():Preferences.ObsFolder;
            layout.Controls.Add(UI.Row(UI.Label("保存位置",90),obsFolder,UI.Button("选择文件夹",(s,e)=>PickObsFolder(),130),UI.Button("打开目录",(s,e)=>OpenFolder(obsFolder.Text),110)),0,1);
            obsMode=UI.Combo(150,ModeScreen,ModeWindow,ModeRegion);
            string savedMode=Preferences.ObsMode;if(savedMode==ModeWindow||savedMode==ModeRegion)obsMode.SelectedItem=savedMode;
            obsMode.SelectedIndexChanged+=(s,e)=>ChangeMode();
            layout.Controls.Add(UI.Row(UI.Label("采集方式",90),obsMode,UI.Button("重新检测",async(s,e)=>await ReconnectObsAsync(),120)),0,2);
            var host=new Panel{Dock=DockStyle.Fill,Margin=Padding.Empty};
            obsMonitor=UI.Combo(400);obsMonitor.SelectedIndexChanged+=(s,e)=>{if(!obsBusy&&!obsFilling)ApplySelectionAsync();};
            obsMonitorRow=UI.Row(UI.Label("显示器",60),obsMonitor,UI.Button("刷新列表",(s,e)=>RefreshMonitors(),110));
            obsWindow=UI.Combo(400);obsWindow.SelectedIndexChanged+=(s,e)=>{if(!obsBusy&&!obsFilling&&obsState!="recording")ApplySelectionAsync();};
            obsWindowRow=UI.Row(UI.Label("窗口",60),obsWindow,UI.Button("刷新列表",async(s,e)=>await RefreshWindowsAsync(),110));
            obsX=UI.Number(0,0,20000,70);obsY=UI.Number(0,0,20000,70);obsW=UI.Number(1280,16,20000,80);obsH=UI.Number(720,16,20000,80);
            LoadRegion();
            obsRegionRow=UI.Row(UI.Label("左",26),obsX,UI.Label("上",26),obsY,UI.Label("宽",26),obsW,UI.Label("高",26),obsH,UI.Button("框选区域",(s,e)=>PickRegion(),110));
            host.Controls.Add(obsMonitorRow);host.Controls.Add(obsWindowRow);host.Controls.Add(obsRegionRow);
            layout.Controls.Add(host,0,3);
            obsOutput=UI.Combo(260);obsMic=UI.Combo(260);
            obsOutput.SelectedIndexChanged+=(s,e)=>{if(!obsBusy&&obsState!="recording")ApplyAudioAsync();};
            obsMic.SelectedIndexChanged+=(s,e)=>{if(!obsBusy&&obsState!="recording")ApplyAudioAsync();};
            layout.Controls.Add(UI.Row(UI.Label("系统声音",90),obsOutput,UI.Label("麦克风",60),obsMic,UI.Button("刷新声音",async(s,e)=>await RefreshAudioAsync(),110)),0,4);
            obsStart=UI.Button("开始录制",async(s,e)=>await StartRecordingAsync(),140,true);
            obsStop=UI.Button("停止录制",async(s,e)=>await StopRecordingAsync(),140);
            layout.Controls.Add(UI.Row(obsStart,obsStop,UI.Button("打开文件夹",(s,e)=>OpenRecordingFolder(),120),UI.Button("显示 OBS 窗口",(s,e)=>ShowObsWindow(),150)),0,5);
            obsStateText=UI.Label("OBS 未启动，开始录制时会自动准备。",900);layout.Controls.Add(obsStateText,0,6);
            var previewHost=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Margin=Padding.Empty,Padding=Padding.Empty};
            previewHost.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            previewHost.RowStyles.Add(new RowStyle(SizeType.Absolute,22));
            previewHost.RowStyles.Add(new RowStyle(SizeType.Absolute,24));
            previewHost.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            obsHint=new Label{Text="首次启动会把内置 OBS 解压到本机（约 160MB），只发生一次；使用独立便携配置，不影响你自己安装的 OBS。",Dock=DockStyle.Fill,AutoEllipsis=true};
            obsPreviewTip=new Label{Text="实时预览：在画面上拖动即可框选录制区域",Dock=DockStyle.Fill,AutoEllipsis=true};
            obsPreview=new PictureBox{Dock=DockStyle.Fill,SizeMode=PictureBoxSizeMode.Zoom,BackColor=SystemColors.Control,Cursor=Cursors.Cross,Margin=Padding.Empty};
            obsPreview.MouseDown+=(s,e)=>{shotDragging=true;shotStart=e.Location;shotSelection=Rectangle.Empty;obsPreview.Invalidate();};
            obsPreview.MouseMove+=(s,e)=>{if(!shotDragging)return;shotSelection=Rectangle.FromLTRB(Math.Min(shotStart.X,e.X),Math.Min(shotStart.Y,e.Y),Math.Max(shotStart.X,e.X),Math.Max(shotStart.Y,e.Y));obsPreview.Invalidate();};
            obsPreview.MouseUp+=(s,e)=>{if(!shotDragging)return;shotDragging=false;ApplyPreviewSelection();};
            obsPreview.Paint+=(s,e)=>{if(shotSelection.Width<=0)return;using(var fill=new SolidBrush(Color.FromArgb(40,252,108,133)))e.Graphics.FillRectangle(fill,shotSelection);using(var pen=new Pen(Color.FromArgb(252,108,133),2))e.Graphics.DrawRectangle(pen,shotSelection);};
            previewHost.Controls.Add(obsHint,0,0);previewHost.Controls.Add(obsPreviewTip,0,1);previewHost.Controls.Add(obsPreview,0,2);
            layout.Controls.Add(previewHost,0,7);
            UpdateObsRows();UpdateObsUi();
        }
        static string DefaultRecordFolder(){return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),"小鹿录屏");}
        string CurrentMode(){string value=Convert.ToString(obsMode.SelectedItem);return String.IsNullOrEmpty(value)?ModeScreen:value;}
        void ChangeMode(){
            Preferences.ObsMode=CurrentMode();Preferences.Save();UpdateObsRows();
            if(obsState=="recording"||obsBusy)return;
            ApplySelectionAsync();
        }
        void UpdateObsRows(){
            if(obsMonitorRow==null)return;
            string mode=CurrentMode();
            obsMonitorRow.Visible=mode!=ModeWindow;
            obsWindowRow.Visible=mode==ModeWindow;
            obsRegionRow.Visible=mode==ModeRegion;
            if(mode==ModeWindow&&obsWindows.Length==0&&obsClient!=null&&obsClient.Connected)LoadWindowsGated();
            UpdateObsUi();
        }
        void UpdateObsUi(){
            if(obsStart==null)return;
            bool recording=obsState=="recording";
            obsStart.Enabled=!obsBusy&&!recording;
            obsStop.Enabled=!obsBusy&&recording;
            obsFolder.Enabled=!obsBusy&&!recording;
            obsMode.Enabled=!obsBusy&&!recording;
            obsMonitor.Enabled=!obsBusy&&!recording&&obsMonitors.Length>0;
            obsWindow.Enabled=!obsBusy&&!recording&&obsWindows.Length>0;
            obsOutput.Enabled=!obsBusy&&!recording&&obsOutput.Items.Count>0;
            obsMic.Enabled=!obsBusy&&!recording&&obsMic.Items.Count>0;
            obsX.Enabled=obsY.Enabled=obsW.Enabled=obsH.Enabled=!obsBusy&&!recording;
            string text;
            if(obsState=="starting")text="正在准备 OBS…";
            else if(obsState=="stopping")text="正在停止并保存…";
            else if(recording)text="正在录制 "+Elapsed(DateTime.Now-obsStarted)+"　"+CurrentMode();
            else if(obsState=="ready")text="OBS 已就绪　"+CurrentMode()+(obsClient==null?"":"　WebSocket "+obsClient.WebSocketVersion);
            else text="OBS 未启动，开始录制时会自动准备。";
            if(!String.IsNullOrEmpty(obsFile))text+="　最近文件："+obsFile;
            obsStateText.Text=text;
        }
        internal void ObsTick(){if(obsState=="recording")UpdateObsUi();if(++obsShotTick%3==0)RefreshPreview();}
        // 预览每 3 秒刷新一次；录制中不抓图，减少额外开销。
        void RefreshPreview(){
            var connection=obsClient;if(connection==null||!connection.Connected||obsBusy||obsState=="starting"||obsState=="recording")return;
            string source=CurrentMode()==ModeWindow?ObsScene.WindowInput:ObsScene.MonitorInput;
            Task.Run(async()=>{
                try{var bytes=await ObsScene.ScreenshotAsync(connection,source,720);if(bytes!=null&&bytes.Length>0)Dispatch(()=>ShowPreview(bytes));}
                catch(Exception error){LogObs("preview: "+error.Message);}
            });
        }
        void ShowPreview(byte[] bytes){
            try{
                using(var stream=new MemoryStream(bytes)){
                    var image=Image.FromStream(stream);var old=obsPreview.Image;obsPreview.Image=image;
                    if(old!=null)old.Dispose();
                }
            }catch(Exception error){LogObs("preview decode: "+error.Message);}
        }
        Rectangle PreviewImageRect(){
            var image=obsPreview.Image;if(image==null)return Rectangle.Empty;
            double scale=Math.Min((double)obsPreview.ClientSize.Width/image.Width,(double)obsPreview.ClientSize.Height/image.Height);
            int width=(int)Math.Round(image.Width*scale),height=(int)Math.Round(image.Height*scale);
            return new Rectangle((obsPreview.ClientSize.Width-width)/2,(obsPreview.ClientSize.Height-height)/2,width,height);
        }
        // 预览里拖出的矩形换算回源画面坐标，直接作为录制区域。
        void ApplyPreviewSelection(){
            var image=obsPreview.Image;var rect=PreviewImageRect();
            if(image==null||rect.Width<8||shotSelection.Width<8){shotSelection=Rectangle.Empty;obsPreview.Invalidate();return;}
            var area=Rectangle.Intersect(rect,shotSelection);
            shotSelection=Rectangle.Empty;obsPreview.Invalidate();
            if(area.Width<8||area.Height<8){SetStatus("选区太小，请在预览上拖出更大的范围。");return;}
            double scaleX=(double)image.Width/rect.Width,scaleY=(double)image.Height/rect.Height;
            int left=(int)Math.Round((area.Left-rect.Left)*scaleX),top=(int)Math.Round((area.Top-rect.Top)*scaleY);
            int width=(int)Math.Round(area.Width*scaleX),height=(int)Math.Round(area.Height*scaleY);
            left=Math.Max(0,Math.Min(left,image.Width-16));top=Math.Max(0,Math.Min(top,image.Height-16));
            width=Math.Max(16,Math.Min(width,image.Width-left));height=Math.Max(16,Math.Min(height,image.Height-top));
            obsX.Value=left;obsY.Value=top;obsW.Value=width;obsH.Value=height;
            if(CurrentMode()!=ModeRegion)obsMode.SelectedItem=ModeRegion;
            SaveRegion();SetStatus("已按预览框选："+width+"×"+height);
            ApplySelectionAsync();
        }
        static string Elapsed(TimeSpan span){return ((int)span.TotalHours).ToString("00")+":"+span.Minutes.ToString("00")+":"+span.Seconds.ToString("00");}
        void PickObsFolder(){
            Pick(obsFolder,"选择录屏保存位置");
            if(Directory.Exists(obsFolder.Text)){Preferences.ObsFolder=obsFolder.Text;Preferences.Save();}
        }

        // 单飞：同一时刻只允许一次连接/启动，避免重复启动 OBS 或重复建场景。
        // 打开工具后就把 OBS 拉起来（后台准备，不阻塞界面），不用等到点开始录制。
        async Task PrepareObsInBackground(){
            try{
                await Task.Delay(1200);
                if(exiting||obsBusy||obsState=="recording")return;
                if(obsClient!=null&&obsClient.Connected)return;
                SetStatus("正在准备 OBS…");
                await EnsureObsAsync();
                if(obsClient!=null&&obsClient.Connected)SetStatus("OBS 已就绪，可以直接开始录制。");
            }catch(Exception error){SetStatus("OBS 未就绪："+error.Message);}
        }
        async Task<ObsClient> EnsureObsAsync(){
            if(obsClient!=null&&obsClient.Connected)return obsClient;
            await connectLock.WaitAsync();
            try{
                if(obsClient!=null&&obsClient.Connected)return obsClient;
                return await ConnectCoreAsync();
            }finally{connectLock.Release();}
        }
        async Task<ObsClient> ConnectCoreAsync(){
            obsState="starting";UpdateObsUi();
            if(!ObsRuntime.Available){
                SetStatus("首次使用，正在准备 OBS 组件，请稍候…");
                progress.Visible=true;
                await Task.Run(()=>ObsRuntime.Extract((percent,message)=>Dispatch(()=>{progress.Value=Math.Max(0,Math.Min(100,percent));SetStatus(message);})));
                progress.Visible=false;
            }
            if(obs==null)obs=new ObsRuntime();
            Exception failure=null;
            for(int attempt=0;attempt<2;attempt++){
                bool retry=false;
                try{
                    if(!obs.Running){obs.Start(obsFolder.Text);SetStatus("正在启动 OBS…");}
                    await obs.WaitForServerAsync(60000);
                    var fresh=new ObsClient();
                    await fresh.ConnectAsync("127.0.0.1",obs.Port,obs.Password,20000);
                    fresh.EventReceived+=OnObsEvent;fresh.Closed+=OnObsClosed;obsClient=fresh;
                    if(!String.IsNullOrEmpty(Environment.GetEnvironmentVariable("XIAOLU_OBS_DEBUG")))fresh.Trace=type=>LogObs("request "+type);
                    canvasWidth=canvasHeight=0;obsSelectionSignature="";obsAudioSignature="";
                    try{await fresh.RequestAsync("SetRecordDirectory",Data.Map("recordDirectory",obsFolder.Text));}catch(ObsException){}
                    await ObsScene.PrepareProfileAsync(fresh);
                    var monitors=await ObsScene.PrepareAsync(fresh);
                    FillMonitors(monitors);
                    await ObsScene.PrepareAudioAsync(fresh);
                    FillAudio(await ObsScene.DeviceListAsync(fresh,ObsScene.DesktopAudio),await ObsScene.DeviceListAsync(fresh,ObsScene.MicAudio));
                    if(CurrentMode()==ModeWindow)await LoadWindowsAsync(fresh);
                    await ApplySelectionCore(fresh);
                    await ApplyAudioCore(fresh);
                    obsState="ready";UpdateObsUi();
                    return fresh;
                }catch(Exception error){
                    failure=error;retry=attempt==0;
                    // 进程还在（例如崩溃对话框卡住）但端口不通：结束它，下一轮重新拉起。
                    if(obs!=null)obs.Stop();
                }
                if(!retry)break;
                await Task.Delay(800);
            }
            obsState="idle";UpdateObsUi();
            throw failure??new ObsException("无法连接 OBS。");
        }
        async Task LoadWindowsAsync(ObsClient connection){
            var windows=await ObsScene.WindowListAsync(connection);
            Dispatch(()=>FillWindows(windows));
        }
        // 窗口列表也要排队，避免和正在下发的场景/分辨率设置撞在一起。
        async void LoadWindowsGated(){
            await obsGate.WaitAsync();
            try{if(obsClient!=null&&obsClient.Connected)await LoadWindowsAsync(obsClient);}
            catch(Exception error){LogObs("window list: "+error.Message);}
            finally{obsGate.Release();}
        }
        // OBS 的显示器列表含 itemValue=DUMMY 的占位项；窗口列表含空值项，都需要过滤。
        static object[] ValidItems(object[] items){
            var valid=new List<object>();
            foreach(var item in items){
                string value=Data.Text(item,"itemValue");
                if(String.IsNullOrEmpty(value)||value=="DUMMY")continue;
                valid.Add(item);
            }
            return valid.ToArray();
        }
        void FillMonitors(object[] items){
            obsFilling=true;
            obsMonitors=ValidItems(items);obsMonitor.Items.Clear();
            if(obsMonitors.Length==0){obsMonitor.Items.Add("默认显示器");obsMonitor.SelectedIndex=0;obsFilling=false;return;}
            foreach(var item in obsMonitors)obsMonitor.Items.Add(Data.Text(item,"itemName"));
            int index=0;
            for(int i=0;i<obsMonitors.Length;i++)if(Data.Text(obsMonitors[i],"itemValue")==Preferences.ObsMonitor){index=i;break;}
            obsMonitor.SelectedIndex=index;obsFilling=false;
        }
        void FillWindows(object[] items){
            obsFilling=true;
            obsWindows=ValidItems(items);obsWindow.Items.Clear();
            if(obsWindows.Length==0){obsWindow.Items.Add("未找到可采集的窗口");obsWindow.SelectedIndex=0;obsFilling=false;UpdateObsUi();return;}
            foreach(var item in obsWindows)obsWindow.Items.Add(Data.Text(item,"itemName"));
            int index=0;
            for(int i=0;i<obsWindows.Length;i++)if(Data.Text(obsWindows[i],"itemValue")==Preferences.ObsWindow){index=i;break;}
            obsWindow.SelectedIndex=index;obsFilling=false;UpdateObsUi();
        }
        // 声音：第一项是“不录制”，其余是设备；默认系统声音用默认设备，麦克风默认关闭。
        bool obsAudioReady;
        void FillAudio(object[] outputs,object[] mics){
            obsAudioReady=false;
            obsOutputs=ValidItems(outputs);obsMics=ValidItems(mics);
            FillDevices(obsOutput,obsOutputs,Preferences.ObsAudioOut,true);
            FillDevices(obsMic,obsMics,Preferences.ObsAudioMic,false);
            obsAudioReady=true;UpdateObsUi();
        }
        static void FillDevices(ComboBox box,object[] devices,string saved,bool preferDefault){
            box.Items.Clear();box.Items.Add("不录制");
            foreach(var item in devices)box.Items.Add(Data.Text(item,"itemName"));
            if(devices.Length==0){box.SelectedIndex=0;return;}
            int index=-1;
            for(int i=0;i<devices.Length;i++)if(Data.Text(devices[i],"itemValue")==saved){index=i;break;}
            if(index<0&&preferDefault)for(int i=0;i<devices.Length;i++)if(Data.Text(devices[i],"itemValue")=="default"){index=i;break;}
            box.SelectedIndex=index<0?(preferDefault?1:0):index+1;
        }
        static string SelectedDeviceValue(ComboBox box,object[] devices){
            int index=box.SelectedIndex;
            return index<=0||index-1>=devices.Length?"":Data.Text(devices[index-1],"itemValue");
        }
        async Task ApplyAudioCore(ObsClient connection){
            string output=SelectedDeviceValue(obsOutput,obsOutputs),mic=SelectedDeviceValue(obsMic,obsMics);
            string signature=output+"|"+mic;
            if(signature==obsAudioSignature)return;
            await ObsScene.ApplyDeviceAsync(connection,ObsScene.DesktopAudio,output);
            await ObsScene.ApplyDeviceAsync(connection,ObsScene.MicAudio,mic);
            Preferences.ObsAudioOut=output;Preferences.ObsAudioMic=mic;Preferences.Save();
            obsAudioSignature=signature;
        }
        async Task ApplyAudioAsync(){
            if(obsClient==null||!obsClient.Connected||obsState=="recording"||!obsAudioReady)return;
            await obsGate.WaitAsync();
            try{
                if(obsClient==null||!obsClient.Connected||obsState=="recording"||!obsAudioReady)return;
                await ApplyAudioCore(obsClient);
            }catch(Exception error){SetStatus(error.Message);}
            finally{obsGate.Release();}
        }
        async Task RefreshAudioAsync(){
            if(obsBusy)return;obsBusy=true;UpdateObsUi();
            try{
                var connection=await EnsureObsAsync();
                FillAudio(await ObsScene.DeviceListAsync(connection,ObsScene.DesktopAudio),await ObsScene.DeviceListAsync(connection,ObsScene.MicAudio));
                await ApplyAudioCore(connection);
                SetStatus("已刷新声音设备。");
            }catch(Exception error){SetStatus(error.Message);}
            finally{obsBusy=false;UpdateObsUi();}
        }
        string SelectedMonitorValue(){
            int index=obsMonitor.SelectedIndex;
            return index<0||index>=obsMonitors.Length?"":Data.Text(obsMonitors[index],"itemValue");
        }
        string SelectedWindowValue(){
            int index=obsWindow.SelectedIndex;
            return index<0||index>=obsWindows.Length?"":Data.Text(obsWindows[index],"itemValue");
        }
        Screen SelectedScreen(){
            var screens=Screen.AllScreens;if(screens.Length==0)return null;
            int index=obsMonitor.SelectedIndex;
            return screens[Math.Max(0,Math.Min(index,screens.Length-1))];
        }
        async Task RefreshMonitors(){
            try{
                if(obsClient==null||!obsClient.Connected){await EnsureObsAsync();return;}
                FillMonitors(await ObsScene.MonitorListAsync(obsClient));
                await ApplySelectionAsync();
                SetStatus("已刷新显示器列表。");
            }catch(Exception error){SetStatus(error.Message);}
        }
        async Task RefreshWindowsAsync(){
            if(obsBusy)return;obsBusy=true;UpdateObsUi();
            try{
                var connection=await EnsureObsAsync();
                FillWindows(await ObsScene.WindowListAsync(connection));
                await ApplySelectionAsync();
                SetStatus("已刷新窗口列表，共 "+obsWindows.Length+" 个。");
            }catch(Exception error){SetStatus(error.Message);}
            finally{obsBusy=false;UpdateObsUi();}
        }
        async Task ApplySelectionAsync(){
            if(obsClient==null||!obsClient.Connected||obsState=="recording")return;
            await obsGate.WaitAsync();
            try{
                if(obsClient==null||!obsClient.Connected||obsState=="recording")return;
                await ApplySelectionCore(obsClient);
            }
            catch(Exception error){SetStatus(error.Message);LogObs("apply selection: "+error.Message);}
            finally{obsGate.Release();}
        }
        // 选择参数没变就不重复下发：每次 SetVideoSettings 都会重建视频管线，代价大且易出问题。
        string SelectionSignature(){
            return CurrentMode()+"|"+SelectedMonitorValue()+"|"+SelectedWindowValue()+"|"+(int)obsX.Value+","+(int)obsY.Value+","+(int)obsW.Value+","+(int)obsH.Value;
        }
        async Task ApplySelectionCore(ObsClient connection){
            string mode=CurrentMode();string signature=SelectionSignature();
            if(signature==obsSelectionSignature)return;
            if(mode==ModeWindow){
                await ObsScene.ShowWindowAsync(connection);
                string window=SelectedWindowValue();
                if(String.IsNullOrEmpty(window))return;
                await ObsScene.ApplyWindowAsync(connection,window);
                int[] size=await ObsScene.WaitSourceSizeAsync(connection,ObsScene.WindowInput,8);
                if(size[0]>1&&size[1]>1){
                    int width=size[0]&~1,height=size[1]&~1;
                    await ObsScene.ResetTransformAsync(connection,ObsScene.WindowInput,width,height);
                    await SetCanvasAsync(connection,width,height);
                }
                Preferences.ObsWindow=window;Preferences.Save();
                obsSelectionSignature=signature;
                return;
            }
            await ObsScene.ShowMonitorAsync(connection);
            string monitorId=SelectedMonitorValue();
            if(!String.IsNullOrEmpty(monitorId)){
                await ObsScene.ApplyMonitorAsync(connection,monitorId);
                Preferences.ObsMonitor=monitorId;Preferences.Save();
            }
            var screen=SelectedScreen();
            if(mode==ModeRegion){
                int left=(int)obsX.Value,top=(int)obsY.Value,width=(int)obsW.Value,height=(int)obsH.Value;
                int screenWidth=screen==null?left+width:screen.Bounds.Width,screenHeight=screen==null?top+height:screen.Bounds.Height;
                left=Math.Max(0,Math.Min(left,screenWidth-16));top=Math.Max(0,Math.Min(top,screenHeight-16));
                width=Math.Max(16,Math.Min(width,screenWidth-left));height=Math.Max(16,Math.Min(height,screenHeight-top));
                width&=~1;height&=~1;
                await ObsScene.ApplyCropAsync(connection,left,top,width,height,screenWidth,screenHeight);
                await SetCanvasAsync(connection,width,height);
                SaveRegion();obsSelectionSignature=signature;return;
            }
            int[] full=await ObsScene.SourceSizeAsync(connection,ObsScene.MonitorInput);
            int fullWidth=screen==null?full[0]:screen.Bounds.Width&~1,fullHeight=screen==null?full[1]:screen.Bounds.Height&~1;
            if(fullWidth<2||fullHeight<2)return;
            await ObsScene.ResetTransformAsync(connection,ObsScene.MonitorInput,fullWidth,fullHeight);
            await SetCanvasAsync(connection,fullWidth,fullHeight);
            obsSelectionSignature=signature;
        }
        // 画布尺寸只在变化时提交：重复 SetVideoSettings 会反复重置视频管线，是崩溃诱因之一。
        async Task SetCanvasAsync(ObsClient connection,int width,int height){
            if(width<16||height<16)return;
            if(width==canvasWidth&&height==canvasHeight)return;
            await connection.RequestAsync("SetVideoSettings",Data.Map("baseWidth",width,"baseHeight",height,"outputWidth",width,"outputHeight",height,"fpsNumerator",60,"fpsDenominator",1));
            canvasWidth=width;canvasHeight=height;
        }
        void SaveRegion(){Preferences.ObsRegion=(int)obsX.Value+","+(int)obsY.Value+","+(int)obsW.Value+","+(int)obsH.Value;Preferences.Save();}
        void LoadRegion(){
            string value=Preferences.ObsRegion;if(String.IsNullOrEmpty(value))return;
            string[] parts=value.Split(',');
            if(parts.Length!=4)return;
            int number;
            if(Int32.TryParse(parts[0],out number))obsX.Value=Math.Max(0,Math.Min(20000,number));
            if(Int32.TryParse(parts[1],out number))obsY.Value=Math.Max(0,Math.Min(20000,number));
            if(Int32.TryParse(parts[2],out number))obsW.Value=Math.Max(16,Math.Min(20000,number));
            if(Int32.TryParse(parts[3],out number))obsH.Value=Math.Max(16,Math.Min(20000,number));
        }
        void PickRegion(){
            var screens=Screen.AllScreens;if(screens.Length==0){SetStatus("未检测到显示器。");return;}
            // 覆盖整个虚拟桌面：多显示器时在任意一块屏上拖选都能用。
            using(var picker=new RegionPicker(SystemInformation.VirtualScreen)){
                if(picker.ShowDialog(this)!=DialogResult.OK||!picker.Chosen)return;
                var rect=picker.Result;Screen target=screens[0];int index=0;
                for(int i=0;i<screens.Length;i++)if(screens[i].Bounds.Contains(rect.X+rect.Width/2,rect.Y+rect.Height/2)){target=screens[i];index=i;break;}
                if(obsMonitors.Length>0&&index<obsMonitors.Length){obsFilling=true;obsMonitor.SelectedIndex=index;obsFilling=false;}
                rect.Offset(-target.Bounds.X,-target.Bounds.Y);
                int left=Math.Max(0,Math.Min(rect.X,target.Bounds.Width-16)),top=Math.Max(0,Math.Min(rect.Y,target.Bounds.Height-16));
                obsX.Value=left;obsY.Value=top;
                obsW.Value=Math.Max(16,Math.Min(rect.Width,target.Bounds.Width-left));
                obsH.Value=Math.Max(16,Math.Min(rect.Height,target.Bounds.Height-top));
                if(CurrentMode()!=ModeRegion)obsMode.SelectedItem=ModeRegion;
                SaveRegion();ApplySelectionAsync();
            }
        }
        async Task ReconnectObsAsync(){
            if(obsBusy)return;obsBusy=true;UpdateObsUi();
            await obsGate.WaitAsync();
            try{
                if(obsClient!=null){obsClient.Reset();obsClient=null;}
                canvasWidth=canvasHeight=0;
                if(obs!=null&&obs.Running)obs.Stop();
                obsState="idle";
                await EnsureObsAsync();
                SetStatus("已重新检测 OBS。");
            }catch(Exception error){SetStatus(error.Message);}
            finally{obsGate.Release();obsBusy=false;UpdateObsUi();}
        }
        async Task StartRecordingAsync(){
            if(obsBusy)return;obsBusy=true;UpdateObsUi();
            await obsGate.WaitAsync();
            try{
                var connection=await EnsureObsAsync();
                EnsureRecordFolder();
                await ApplySelectionCore(connection);
                await ApplyAudioCore(connection);
                var status=await connection.RequestAsync("GetRecordStatus",null);
                if(!Data.Bool(status,"outputActive"))await connection.RequestAsync("StartRecord",null);
                obsStarted=DateTime.Now;obsState="recording";
                SetStatus("已开始录制（"+CurrentMode()+"），保存在 "+obsFolder.Text);
            }catch(Exception error){
                SetStatus(error.Message);obsState=obsClient!=null&&obsClient.Connected?"ready":"idle";
                if(!(error is ObsException))LogObs(error.ToString());
            }finally{obsGate.Release();obsBusy=false;UpdateObsUi();}
        }
        async Task StopRecordingAsync(){
            if(obsBusy)return;obsBusy=true;obsState="stopping";UpdateObsUi();
            await obsGate.WaitAsync();
            try{
                var result=await obsClient.RequestAsync("StopRecord",null);
                string path=Data.Text(result,"outputPath");
                if(!String.IsNullOrEmpty(path))obsFile=path;
                SetStatus(String.IsNullOrEmpty(obsFile)?"录制已停止。":"已保存："+obsFile);
            }catch(Exception error){SetStatus(error.Message);}
            finally{obsGate.Release();obsBusy=false;obsState=obsClient!=null&&obsClient.Connected?"ready":"idle";UpdateObsUi();}
        }
        void EnsureRecordFolder(){
            string folder=obsFolder.Text.Trim();
            if(String.IsNullOrEmpty(folder))throw new ObsException("请先选择录屏保存位置。");
            Directory.CreateDirectory(folder);
            Preferences.ObsFolder=folder;Preferences.Save();
        }
        void OnObsEvent(string type,object data){
            if(type!="RecordStateChanged")return;
            Dispatch(()=>{
                bool active=Data.Bool(data,"outputActive");string path=Data.Text(data,"outputPath");
                if(active){if(obsState!="recording"){obsStarted=DateTime.Now;obsState="recording";}}
                else{
                    if(!String.IsNullOrEmpty(path))obsFile=path;
                    if(obsState=="recording"||obsState=="stopping"){
                        obsState="ready";
                        if(!String.IsNullOrEmpty(obsFile))SetStatus("已保存："+obsFile);
                    }
                }
                UpdateObsUi();
            });
        }
        void OnObsClosed(string reason){
            Dispatch(()=>{obsClient=null;canvasWidth=canvasHeight=0;if(obsState=="recording"||obsState=="stopping")SetStatus("OBS 已退出，录制可能未正常保存。");obsState="idle";UpdateObsUi();});
        }
        // 打开最近一次录制所在的文件夹，并选中该文件；没有录制记录时打开保存位置。
        void OpenRecordingFolder(){
            string file=obsFile;
            try{
                if(!String.IsNullOrEmpty(file)&&File.Exists(file)){Process.Start("explorer.exe","/select,\""+file+"\"");return;}
            }catch(Exception error){LogObs("open folder: "+error.Message);}
            string folder=String.IsNullOrEmpty(file)?obsFolder.Text:Path.GetDirectoryName(file);
            if(!String.IsNullOrEmpty(folder)&&Directory.Exists(folder))OpenFolder(folder);
            else SetStatus("保存位置还不存在，先录一段吧。");
        }
        void ShowObsWindow(){
            if(obs==null||!obs.Running){SetStatus("OBS 尚未启动，先开始一次录制或点重新检测。");return;}
            foreach(var process in Process.GetProcessesByName("obs64")){
                try{if(process.MainWindowHandle!=IntPtr.Zero)SetForegroundWindow(process.MainWindowHandle);}finally{process.Dispose();}
            }
        }
        void LogObs(string line){try{Directory.CreateDirectory(ResolveBackend.Logs);File.AppendAllText(Path.Combine(ResolveBackend.Logs,"obs-"+DateTime.Now.ToString("yyyyMMdd")+".txt"),DateTime.Now.ToString("HH:mm:ss")+" "+line+Environment.NewLine);}catch{}}
    }
    // 全屏半透明框选，返回屏幕坐标下的矩形；用于“屏幕区域”。
    internal sealed class RegionPicker:Form {
        readonly Rectangle screen;Point start;bool dragging;Rectangle selection;string hint="在该屏幕上拖动鼠标框选录制区域　右键或 Esc 取消";
        internal Rectangle Result;internal bool Chosen;
        internal RegionPicker(Rectangle bounds){
            screen=bounds;FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.Manual;Bounds=bounds;
            AutoScaleMode=AutoScaleMode.None;
            BackColor=Color.Black;Opacity=0.45;TopMost=true;ShowInTaskbar=false;Cursor=Cursors.Cross;DoubleBuffered=true;KeyPreview=true;Text="框选录制区域";
        }
        // 高 DPI 下构造时设置的 Bounds 可能被缩放/限制到单屏，显示后再校正一次。
        protected override void OnShown(EventArgs e){
            base.OnShown(e);
            Bounds=screen;Activate();Focus();
        }
        protected override void OnMouseDown(MouseEventArgs e){
            if(e.Button==MouseButtons.Right){Chosen=false;DialogResult=DialogResult.Cancel;Close();return;}
            if(e.Button!=MouseButtons.Left)return;
            dragging=true;start=e.Location;selection=Rectangle.Empty;Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e){
            if(!dragging)return;
            selection=Rectangle.FromLTRB(Math.Min(start.X,e.X),Math.Min(start.Y,e.Y),Math.Max(start.X,e.X),Math.Max(start.Y,e.Y));
            hint="松开鼠标确认　右键或 Esc 取消";Invalidate();
        }
        protected override void OnMouseUp(MouseEventArgs e){
            if(!dragging)return;dragging=false;
            // 只是点一下不当作有效选区，提示后继续等待，避免“点了没反应”。
            if(selection.Width<16||selection.Height<16){selection=Rectangle.Empty;hint="选区太小：按住左键拖出一个矩形，右键或 Esc 取消";Invalidate();return;}
            Result=new Rectangle(screen.X+selection.X,screen.Y+selection.Y,selection.Width,selection.Height);Chosen=true;DialogResult=DialogResult.OK;Close();
        }
        protected override void OnKeyDown(KeyEventArgs e){if(e.KeyCode==Keys.Escape){Chosen=false;DialogResult=DialogResult.Cancel;Close();}}
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);
            using(var font=new Font("Microsoft YaHei UI",12f))
            using(var brush=new SolidBrush(Color.White))
            using(var format=new StringFormat{Alignment=StringAlignment.Center}){
                e.Graphics.DrawString(hint,font,brush,new RectangleF(0,24,Width,40),format);
            }
            if(selection.Width<=0)return;
            using(var fill=new SolidBrush(Color.FromArgb(48,252,108,133)))e.Graphics.FillRectangle(fill,selection);
            using(var pen=new Pen(Color.FromArgb(252,108,133),2))e.Graphics.DrawRectangle(pen,selection);
            using(var font=new Font("Microsoft YaHei UI",10f))using(var brush=new SolidBrush(Color.White)){
                e.Graphics.DrawString(selection.Width+" × "+selection.Height,font,brush,new PointF(selection.Left+6,selection.Top+6));
            }
        }
    }
}
