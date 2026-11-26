#if RECORDING
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Management;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xiaolu.Desktop;
using Xiaolu.Obs;

namespace Xiaolu.Recording {
    // Preserve the UI contract while owning an isolated, prewarmed portable OBS.
    internal sealed class RecordingSession:IDisposable {
        readonly SynchronizationContext context;
        readonly SemaphoreSlim gate=new SemaphoreSlim(1,1),connectGate=new SemaphoreSlim(1,1);
        readonly Stopwatch clock=new Stopwatch();
        readonly System.Windows.Forms.Timer timer=new System.Windows.Forms.Timer{Interval=100};
        ObsRuntime runtime;ObsClient client;RecordingName reservedName;
        TaskCompletionSource<bool> completion;TaskCompletionSource<string> recordStopped;TimeSpan elapsedBase;
        bool disposed,disposeAfterStop,pumpBusy,previewEnabled=true,stopRequested,commandBusy,forceSoftware,backendReady;
        int previewWidth=1280;
        string sessionLog="",sessionStem="",stageFolder="",stagePath="",videoSignature="",encoder="x264";
        string encoderPreference="auto",codecPreference="h264",hardwareEncoder;int[] bootVideo;
        CaptureTarget activeTarget;
        DateTime lastStats=DateTime.MinValue;
        internal CaptureState State=CaptureState.Idle;
        internal string FilePath="",Error="",DiagnosticPath="",BackendStatus="OBS 尚未准备";
        internal int OutputWidth,OutputHeight;
        internal event Action<byte[]> PreviewFrame;
        internal event Action Changed;internal event Action<string> Saved;
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr hwnd,System.Text.StringBuilder text,int count);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetWindowText(IntPtr hwnd,System.Text.StringBuilder text,int count);
        internal RecordingSession(){context=SynchronizationContext.Current;if(context==null)throw new InvalidOperationException("录屏必须在界面线程初始化。");InitializeLog();timer.Tick+=(s,e)=>Pump();timer.Start();}
        internal bool Active{get{return State==CaptureState.Starting||State==CaptureState.Recording||State==CaptureState.Paused||State==CaptureState.Stopping;}}
        internal TimeSpan Elapsed{get{return elapsedBase+clock.Elapsed;}}
        internal string EncoderLabel{get{return encoder=="nvenc"?"NVENC "+(codecPreference=="hevc"?"HEVC":"H.264"):"CPU x264 H.264";}}
        internal bool Ready{get{return backendReady&&!disposed&&client!=null&&client.Connected&&runtime!=null&&runtime.Running;}}
        internal string PerformanceWarning="";
        void Notify(){if(!disposed&&Changed!=null)Changed();}
        void InitializeLog(){try{
            string diagnostics=Environment.GetEnvironmentVariable("XIAOLU_RECORDING_DIAGNOSTICS");string logs=String.IsNullOrEmpty(diagnostics)?Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),@"XiaoluToolbox\6.0\logs"):Path.Combine(diagnostics,"logs");Directory.CreateDirectory(logs);
            sessionStem=Path.Combine(logs,"run-recording-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff")+"-"+Guid.NewGuid().ToString("N").Substring(0,6)+"-session");sessionLog=sessionStem+".txt";DiagnosticPath=sessionLog;LogStore.Cleanup(new[]{logs},sessionLog,DateTime.Now);
        }catch{sessionStem="";}}
        void Trace(string message){try{if(sessionStem!="")sessionLog=LogStore.Append(sessionLog,sessionStem,DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")+" "+message);}catch{}}
        static string DetectEncoder(){try{using(var search=new ManagementObjectSearcher("SELECT Name FROM Win32_VideoController"))using(var devices=search.Get())foreach(ManagementObject device in devices){string name=Convert.ToString(device["Name"]);if(name.IndexOf("NVIDIA",StringComparison.OrdinalIgnoreCase)>=0)return "nvenc";}}catch{}return "x264";}
        internal Task PrepareEncoderAsync(CaptureEncodingOptions options){if(Active)return Task.FromResult(false);if(encoderPreference!=options.Encoder)forceSoftware=false;encoderPreference=options.Encoder;codecPreference=options.Codec;return WarmAsync();}
        internal async Task WarmAsync(){
            await connectGate.WaitAsync();try{
                if(disposed)throw new ObjectDisposedException("录屏");if(hardwareEncoder==null)hardwareEncoder=await Task.Run(()=>DetectEncoder());
                string desired=encoderPreference=="cpu"||forceSoftware?"x264":hardwareEncoder;if(encoderPreference=="gpu"&&desired=="x264")throw new ObsException("未检测到可用的 NVIDIA GPU，请选择 CPU 或自动编码。");
                if(codecPreference=="hevc"&&desired=="x264")throw new ObsException("HEVC 目前需要 NVIDIA GPU，请选择 GPU 或改用 H.264。");
                if(client!=null&&client.Connected&&runtime!=null&&runtime.Running&&encoder==desired&&runtime.Codec==codecPreference)return;
                Disconnect();BackendStatus="正在准备 OBS…";Notify();var watch=Stopwatch.StartNew();
                await Task.Run(()=>ObsRuntime.Extract(null));if(disposed)throw new ObjectDisposedException("录屏");
                encoder=desired;runtime=new ObsRuntime{Encoder=encoder,Codec=codecPreference,Video=bootVideo};runtime.Start("");await runtime.WaitForServerAsync(60000);if(disposed)throw new ObjectDisposedException("录屏");
                var fresh=new ObsClient();client=fresh;fresh.Trace=Trace;
                fresh.EventReceived+=(type,data)=>{if(client==fresh&&type=="RecordStateChanged"){Trace("EVENT "+type+" "+Data.Serialize(data));if(Data.Text(data,"outputState")=="OBS_WEBSOCKET_OUTPUT_STOPPED"&&recordStopped!=null)recordStopped.TrySetResult(Data.Text(data,"outputPath"));}};
                fresh.Closed+=reason=>context.Post(_=>{if(client!=fresh||disposed)return;Trace("DISCONNECTED "+reason);BackendStatus="OBS 已断开，正在重新准备";if(Active&&State!=CaptureState.Stopping)Abort(reason);else Notify();},null);
                await fresh.ConnectAsync("127.0.0.1",runtime.Port,runtime.Password,15000);
                // The socket opens before OBS finishes loading its scene collection.
                for(int attempt=0;attempt<100;attempt++){bool ready=false;try{await fresh.RequestAsync("GetSceneList",null);ready=true;}catch(ObsException error){if(error.Code!="207")throw;}if(ready)break;if(attempt==99)throw new ObsException("OBS 场景初始化超时。");await Task.Delay(200);}
                await ObsScene.PrepareAsync(fresh);await ObsScene.PrepareAudioAsync(fresh);
                var globals=await fresh.RequestAsync("GetSpecialInputs",null);foreach(var value in globals.Values){string name=value as string;if(!String.IsNullOrEmpty(name))await fresh.RequestAsync("SetInputMute",Data.Map("inputName",name,"inputMuted",true));}
                await ObsScene.ApplyDeviceAsync(fresh,ObsScene.DesktopAudio,"");await ObsScene.ApplyDeviceAsync(fresh,ObsScene.MicAudio,"");
                await Profile("SimpleOutput","ABitrate","192");await Profile("SimpleOutput","StreamAudioEncoder","aac");
                await ObsScene.SuspendAsync(fresh);
                videoSignature="";backendReady=true;BackendStatus="OBS 已就绪 · "+EncoderLabel;Trace("READY ms="+watch.ElapsedMilliseconds+" encoder="+encoder+" nativeLogs="+Path.Combine(ObsRuntime.PayloadDir,@"config\obs-studio\logs"));Notify();
            }catch(Exception error){BackendStatus="OBS 未就绪："+error.Message;Trace("WARM_FAILED "+error);Disconnect();Notify();throw;}finally{connectGate.Release();}
        }
        Task Profile(string section,string name,string value){return client.RequestAsync("SetProfileParameter",Data.Map("parameterCategory",section,"parameterName",name,"parameterValue",value));}
        internal async Task<object> DevicesAsync(){await WarmAsync();await gate.WaitAsync();try{
            Func<object[],object[]> convert=items=>items.Where(i=>Data.Text(i,"itemValue")!="default"&&!String.IsNullOrEmpty(Data.Text(i,"itemValue"))).Select(i=>Data.Map("id",Data.Text(i,"itemValue"),"name",Data.Text(i,"itemName"),"isDefault",false)).ToArray();
            return Data.Map("outputs",convert(await ObsScene.DeviceListAsync(client,ObsScene.DesktopAudio)),"inputs",convert(await ObsScene.DeviceListAsync(client,ObsScene.MicAudio)));
        }finally{gate.Release();}}
        internal async Task<object[]> ApplicationsAsync(){await WarmAsync();await gate.WaitAsync();try{return await ObsScene.ApplicationListAsync(client);}finally{gate.Release();}}
        internal void Start(CaptureRequest request){
            if(disposed)throw new ObjectDisposedException("录屏");if(Active)throw new InvalidOperationException("当前录制尚未结束。");if(request.Target==null)throw new InvalidOperationException("请选择录制目标。");
            string folder=Path.GetFullPath(request.Folder);Directory.CreateDirectory(folder);reservedName=RecordingName.Reserve(folder,request.Target.Window==IntPtr.Zero?"":request.Target.Title,DateTime.Now);FilePath=reservedName.Path;
            InitializeLog();Trace("OUTPUT "+FilePath);Trace("START backend=OBS window="+request.Target.Window+" pid="+request.Target.ProcessId+" fps="+request.Fps+" resolution="+request.Resolution+" bitrate="+request.Bitrate+" system="+request.SystemAudio+" mic="+request.Microphone+" preview="+request.Preview);
            if(encoderPreference!=request.Encoding.Encoder)forceSoftware=false;encoderPreference=request.Encoding.Encoder;codecPreference=request.Encoding.Codec;activeTarget=request.Target;
            Error="";PerformanceWarning="";timer.Interval=100;clock.Reset();elapsedBase=TimeSpan.Zero;previewEnabled=request.Preview;stopRequested=false;completion=new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);State=CaptureState.Starting;Notify();StartCore(request);
        }
        async void StartCore(CaptureRequest request){var run=completion;try{
            var startWatch=Stopwatch.StartNew();
            await WarmAsync();await gate.WaitAsync();try{
                if(disposed)throw new ObjectDisposedException("录屏");await Configure(request);
                stageFolder=Path.Combine(ObsRuntime.Root,"recordings",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(stageFolder);stagePath=Path.Combine(stageFolder,"capture.mp4");Trace("STAGING "+stagePath);
                await client.RequestAsync("SetRecordDirectory",Data.Map("recordDirectory",stageFolder));await Profile("Output","FilenameFormatting","capture");
                recordStopped=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                ObsException startFailure=null;try{await BeginRecord();}catch(ObsException error){startFailure=error;}
                if(startFailure!=null){
                    if(encoder=="x264"||encoderPreference=="gpu"||codecPreference=="hevc")throw startFailure;var status=await client.RequestAsync("GetRecordStatus",null);if(Data.Bool(status,"outputActive"))throw startFailure;
                    Trace("HARDWARE_START_FAILED "+startFailure.Message+" stage="+stageFolder+"; falling back to x264");Disconnect();forceSoftware=true;await WarmAsync();await Configure(request);
                    stageFolder=Path.Combine(ObsRuntime.Root,"recordings",Guid.NewGuid().ToString("N"));Directory.CreateDirectory(stageFolder);stagePath=Path.Combine(stageFolder,"capture.mp4");Trace("STAGING "+stagePath);recordStopped=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
                    await client.RequestAsync("SetRecordDirectory",Data.Map("recordDirectory",stageFolder));await Profile("Output","FilenameFormatting","capture");await BeginRecord();
                }
                State=CaptureState.Recording;clock.Start();lastStats=DateTime.MinValue;Trace("RECORDING startMs="+startWatch.ElapsedMilliseconds+" encoder="+EncoderLabel+" output="+OutputWidth+"x"+OutputHeight);Notify();
            }finally{gate.Release();}if(stopRequested)await Stop();
        }catch(Exception error){if(completion==run&&Active)Abort(error.Message);}}
        async Task BeginRecord(){await client.RequestAsync("StartRecord",null);var actual=await client.RequestAsync("GetRecordStatus",null);for(int wait=0;wait<100&&!Data.Bool(actual,"outputActive");wait++){await Task.Delay(100);actual=await client.RequestAsync("GetRecordStatus",null);}if(!Data.Bool(actual,"outputActive"))throw new ObsException("OBS 未确认录制启动，请查看日志。");}
        async Task Configure(CaptureRequest request){
            if(!new[]{24,25,30,50,60,120}.Contains(request.Fps))throw new ObsException("不支持该录制帧率。");if(request.Bitrate<1000000||request.Bitrate>200000000)throw new ObsException("视频码率超出范围。");
            string source;int width,height,fullWidth=0,fullHeight=0;
            if(request.Target.Window!=IntPtr.Zero){
                var current=CaptureWindowCatalog.Read(request.Target.Window);if(current==null||(request.Target.ProcessId!=0&&current.ProcessId!=request.Target.ProcessId))throw new ObsException("目标窗口已关闭、隐藏或最小化，请恢复窗口后重试。");
                var className=new System.Text.StringBuilder(256);GetClassName(request.Target.Window,className,256);string processName;using(var process=Process.GetProcessById((int)current.ProcessId))processName=process.ProcessName+".exe";
                var rawTitle=new System.Text.StringBuilder(1024);GetWindowText(request.Target.Window,rawTitle,rawTitle.Capacity);
                Func<string,string> escape=text=>text.Replace("#","#22").Replace(":","#3A");string selector=escape(rawTitle.ToString())+":"+escape(className.ToString())+":"+escape(processName);
                source=ObsScene.WindowInput;await ObsScene.ShowWindowAsync(client);
                Trace("WINDOW selector="+selector);
                await client.RequestAsync("SetInputSettings",Data.Map("inputName",source,"inputSettings",Data.Map("window",selector,"priority",0,"method",2,"cursor",request.Cursor,"client_area",false),"overlay",true));
                await ObsScene.ScreenshotAsync(client,ObsScene.SceneName,320);
                int[] size=await ObsScene.WaitSourceSizeAsync(client,source,24);width=size[0]&~1;height=size[1]&~1;if(width<16||height<16)throw new ObsException("窗口暂无画面，请恢复窗口后重试。");await ObsScene.ResetTransformAsync(client,source,width,height);
            }else{
                var screen=Screen.AllScreens.FirstOrDefault(s=>s.DeviceName==request.Target.Display);if(screen==null)throw new ObsException("未找到录制屏幕，请刷新列表。");source=ObsScene.MonitorInput;await ObsScene.ShowMonitorAsync(client);
                // OBS explicitly accepts the Windows \\.\DISPLAYn identity via its alt-id lookup.
                string id=screen.DeviceName;Trace("MONITOR "+id);
                await client.RequestAsync("SetInputSettings",Data.Map("inputName",source,"inputSettings",Data.Map("monitor_id",id,"capture_cursor",request.Cursor),"overlay",true));
                int[] full=await ObsScene.WaitSourceSizeAsync(client,source,24);width=full[0]&~1;height=full[1]&~1;fullWidth=width;fullHeight=height;if(width<16||height<16)throw new ObsException("显示器暂无画面。");
                var crop=request.Target.Crop;if(!crop.IsEmpty){if(crop.X<0||crop.Y<0||crop.Width<16||crop.Height<16||crop.Right>width||crop.Bottom>height)throw new ObsException("录制区域超出所选显示器。");await ObsScene.ApplyCropAsync(client,crop.X,crop.Y,crop.Width,crop.Height,width,height);width=crop.Width&~1;height=crop.Height&~1;}
                else await ObsScene.ResetTransformAsync(client,source,width,height);
            }
            var output=CaptureGeometry.OutputSize(width,height,request.Resolution);OutputWidth=output.Width;OutputHeight=output.Height;string signature=width+"|"+height+"|"+output.Width+"|"+output.Height+"|"+request.Fps;
            if(encoder=="nvenc"&&codecPreference=="h264"&&(output.Width>4096||output.Height>4096))throw new ObsException("该分辨率超过 NVENC H.264 范围，请在编码设置中选择 GPU HEVC，或降低分辨率。");
            if(output.Width>4096||output.Height>4096){
                var desired=new[]{width,height,output.Width,output.Height,request.Fps};
                if(bootVideo==null||!bootVideo.SequenceEqual(desired)){Trace("VIDEO_RESTART "+signature);bootVideo=desired;Disconnect();await WarmAsync();await Configure(request);return;}
                videoSignature=signature;
            }else{
                if(bootVideo!=null){Trace("VIDEO_RESET "+signature);bootVideo=null;Disconnect();await WarmAsync();await Configure(request);return;}
                if(signature!=videoSignature){await client.RequestAsync("SetVideoSettings",Data.Map("baseWidth",width,"baseHeight",height,"outputWidth",output.Width,"outputHeight",output.Height,"fpsNumerator",request.Fps,"fpsDenominator",1));videoSignature=signature;}
            }
            var video=await client.RequestAsync("GetVideoSettings",null);OutputWidth=Convert.ToInt32(Data.Get(video,"outputWidth"));OutputHeight=Convert.ToInt32(Data.Get(video,"outputHeight"));
            // Changing OBS's base canvas rescales scene items. Set the final 1:1
            // transform only after that resize, then crop in physical source pixels.
            if(request.Target.Window==IntPtr.Zero&&!request.Target.Crop.IsEmpty){var crop=request.Target.Crop;await ObsScene.ApplyCropAsync(client,crop.X,crop.Y,crop.Width,crop.Height,fullWidth,fullHeight);}
            else await ObsScene.ResetTransformAsync(client,source,width,height);
            runtime.WriteEncoderSettings(request.Bitrate,request.Encoding);
            if(request.ApplicationAudio&&String.IsNullOrEmpty(request.AudioApplication))throw new ObsException("请选择声音应用。");
            await ApplyAudio(ObsScene.DesktopAudio,request.SystemAudio&&!request.ApplicationAudio,request.OutputDevice);
            await ObsScene.ApplyApplicationAsync(client,request.ApplicationAudio?request.AudioApplication:"");
            await ApplyAudio(ObsScene.MicAudio,request.Microphone,request.InputDevice);
            Trace("AUDIO mode="+(request.ApplicationAudio?"application":"system")+" application="+request.AudioApplication);
            Trace("CONFIG "+signature+" bitrate="+request.Bitrate+" encoder="+EncoderLabel+" rateControl="+request.Encoding.RateControl+" quality="+request.Encoding.Quality+" preset="+request.Encoding.Preset+" keyframe="+request.Encoding.Keyframe+" format=hybrid_mp4");
        }
        async Task ApplyAudio(string name,bool enabled,string device){if(enabled&&!String.IsNullOrEmpty(device)){var available=await ObsScene.DeviceListAsync(client,name);if(!available.Any(i=>Data.Text(i,"itemValue")==device))throw new ObsException("已选声音设备失效，请刷新声音后重新选择。");}await ObsScene.ApplyDeviceAsync(client,name,enabled?(String.IsNullOrEmpty(device)?"default":device):"");}
        internal Task<bool> Stop(){if(!Active)return Task.FromResult(Error=="");stopRequested=true;if(State==CaptureState.Starting)return completion.Task;if(State!=CaptureState.Stopping){State=CaptureState.Stopping;clock.Stop();Notify();StopCore();}return completion.Task;}
        async void StopCore(){await gate.WaitAsync();try{
            var watch=Stopwatch.StartNew();Trace("STOP_REQUEST "+runtime.Resources());var stopped=await client.RequestAsync("StopRecord",null,60000);Trace("STOP_RESPONSE ms="+watch.ElapsedMilliseconds+" "+Data.Serialize(stopped));
            // StopRecord only acknowledges the command; STOPPED confirms muxer finalization.
            if(await Task.WhenAny(recordStopped.Task,Task.Delay(60000))!=recordStopped.Task)throw new ObsException("OBS 保存完成通知超时。");
            string completedPath=await recordStopped.Task;if(String.IsNullOrEmpty(completedPath))throw new ObsException("OBS 未返回已完成录像路径。");
            var state=await client.RequestAsync("GetRecordStatus",null);for(int wait=0;wait<50&&Data.Bool(state,"outputActive");wait++){await Task.Delay(100);state=await client.RequestAsync("GetRecordStatus",null);}Trace("STOP_CONFIRMED "+Data.Serialize(state));if(Data.Bool(state,"outputActive"))throw new ObsException("OBS 仍在录制，尚未确认保存。");string actual=Data.Text(stopped,"outputPath");
            if(!String.Equals(Path.GetFullPath(actual),Path.GetFullPath(stagePath),StringComparison.OrdinalIgnoreCase))throw new ObsException("OBS 返回的文件不属于当前录制，未移动该文件。");if(!File.Exists(stagePath)||new FileInfo(stagePath).Length==0)throw new ObsException("OBS 未生成有效录像。");
            string source=stagePath,destination=FilePath,pending=destination+".saving";
            await Task.Run(()=>{
                bool moved=false;
                if(String.Equals(Path.GetPathRoot(source),Path.GetPathRoot(destination),StringComparison.OrdinalIgnoreCase)){
                    try{File.Move(source,destination);moved=true;}catch(IOException){}
                }
                if(!moved){
                    try{File.Copy(source,pending,true);File.Move(pending,destination);}
                    catch{try{if(File.Exists(pending))File.Delete(pending);}catch{}throw;}
                }
            });
            try{if(File.Exists(source))File.Delete(source);Directory.Delete(Path.GetDirectoryName(source));}catch(Exception cleanupError){Trace("STAGING_CLEANUP_FAILED "+cleanupError.Message);}
            try{await ObsScene.SuspendAsync(client);}catch(Exception idleError){Trace("IDLE_RELEASE_FAILED "+idleError.Message);}
            Trace("PUBLISHED bytes="+new FileInfo(FilePath).Length+" saveMs="+watch.ElapsedMilliseconds);stageFolder=stagePath="";Finish("");
        }catch(Exception error){Abort("保存失败："+error.Message+"；可恢复文件目录："+stageFolder);}finally{gate.Release();}}
        internal async void PauseResume(){if(commandBusy||(State!=CaptureState.Recording&&State!=CaptureState.Paused))return;commandBusy=true;await gate.WaitAsync();try{
            if(State!=CaptureState.Recording&&State!=CaptureState.Paused)return;
            bool pause=State==CaptureState.Recording;await client.RequestAsync(pause?"PauseRecord":"ResumeRecord",null);if(State==CaptureState.Stopping)return;if(pause){clock.Stop();State=CaptureState.Paused;}else{clock.Start();State=CaptureState.Recording;}Trace(pause?"PAUSED":"RESUMED");Notify();
        }catch(Exception error){Error=error.Message;Trace("COMMAND_FAILED "+error.Message);Notify();}finally{gate.Release();commandBusy=false;}}
        internal void SetPreviewEnabled(bool enabled){previewEnabled=enabled;}
        internal void SetPreviewWidth(int width){previewWidth=Math.Max(16,Math.Min(1920,width));}
        internal void ObserveEncodingStats(object stats){
            double total=Convert.ToDouble(Data.Get(stats,"outputTotalFrames")??0),skipped=Convert.ToDouble(Data.Get(stats,"outputSkippedFrames")??0);
            if(total>=60&&skipped/total>.02&&PerformanceWarning==""){
                PerformanceWarning="编码过载 · 建议速度优先或降低帧率/分辨率";timer.Interval=200;
                Trace("ENCODING_OVERLOAD skipped="+skipped+" total="+total+" previewFps=5");Notify();
            }
        }
        async void Pump(){if(disposed||pumpBusy||State!=CaptureState.Recording&&State!=CaptureState.Paused)return;if(!await gate.WaitAsync(0))return;pumpBusy=true;var connection=client;try{
            if(activeTarget!=null&&activeTarget.Window!=IntPtr.Zero){var current=CaptureWindowCatalog.Read(activeTarget.Window);if(current==null||(activeTarget.ProcessId!=0&&current.ProcessId!=activeTarget.ProcessId)){Trace("TARGET_LOST stopping and saving original recording");context.Post(_=>{Stop();},null);return;}}
            var status=await client.RequestAsync("GetRecordStatus",null);if(!Data.Bool(status,"outputActive"))throw new ObsException("OBS 意外停止录制，未确认保存；可恢复文件目录："+stageFolder);
            double milliseconds;if(State==CaptureState.Recording&&Double.TryParse(Data.Text(status,"outputDuration"),out milliseconds)){elapsedBase=TimeSpan.FromMilliseconds(milliseconds);clock.Restart();}
            if((DateTime.UtcNow-lastStats).TotalSeconds>=5){lastStats=DateTime.UtcNow;try{var stats=await connection.RequestAsync("GetStats",null);ObserveEncodingStats(stats);Trace("HEARTBEAT "+runtime.Resources()+" outputBytes="+Data.Text(status,"outputBytes")+" elapsedMs="+Data.Text(status,"outputDuration")+" stats="+Data.Serialize(stats));}catch(Exception statsError){Trace("STATS_FAILED "+statsError.Message);}}
            if(previewEnabled&&PreviewFrame!=null){try{byte[] bytes=await ObsScene.ScreenshotAsync(connection,ObsScene.SceneName,Math.Min(previewWidth,OutputWidth),true);if(!disposed&&previewEnabled&&Active&&client==connection&&bytes!=null)PreviewFrame(bytes);}catch(Exception previewError){Trace("PREVIEW_FAILED "+previewError.Message);}}
        }catch(Exception error){if(!disposed&&client==connection&&State!=CaptureState.Stopping)Abort(error.Message);}finally{pumpBusy=false;gate.Release();}}
        void Disconnect(){backendReady=false;var old=client;client=null;if(old!=null)old.Dispose();var process=runtime;runtime=null;if(process!=null)process.Dispose();videoSignature="";}
        void Abort(string error){Trace("ABORT "+error);Disconnect();BackendStatus="OBS 已停止，下次开始时重新准备";Finish(error);}
        void Finish(string error){elapsedBase=Elapsed;clock.Reset();Error=error??"";if(reservedName!=null){reservedName.Dispose();reservedName=null;}Trace("FINISH "+(Error==""?"saved":"failed: "+Error));State=Error==""?CaptureState.Idle:CaptureState.Failed;
            var finished=completion;string path=FilePath;bool saved=Error=="";if(saved&&Saved!=null)try{Saved(path);}catch(Exception callbackError){Trace("SAVED notification failed: "+callbackError.Message);}Notify();if(finished!=null)finished.TrySetResult(saved);
            if(disposeAfterStop&&!disposed){disposed=true;timer.Stop();timer.Dispose();Disconnect();}
        }
        public void Dispose(){if(disposed)return;if(Active){disposeAfterStop=true;Stop();return;}disposed=true;timer.Stop();timer.Dispose();Disconnect();}
    }
}
#endif
