using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Xiaolu.Desktop;
using Xiaolu.Recording;

namespace Xiaolu.Obs {
    // 便携版 OBS 的生命周期：解压内置组件、写便携配置、启动、退出。
    // 原则：只碰自己解压出来的目录，不读改用户已经安装的 OBS 配置。
    internal sealed class ObsRuntime:IDisposable {
        internal const string PayloadVersion="32.2.2";
        // XIAOLU_OBS_ROOT 仅供自检隔离使用，正式运行使用用户数据目录。
        internal static readonly string Root=String.IsNullOrEmpty(Environment.GetEnvironmentVariable("XIAOLU_OBS_ROOT"))?Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"XiaoluToolbox","obs-recording"):Environment.GetEnvironmentVariable("XIAOLU_OBS_ROOT");
        internal static string PayloadDir{get{return Path.Combine(Root,PayloadVersion);}}
        internal static string PayloadExe{get{return Path.Combine(PayloadDir,"bin","64bit","obs64.exe");}}
        static string Marker{get{return Path.Combine(PayloadDir,"payload.ready");}}
        Process child;int port;string password;
        ObsProcessJob processJob;
        internal string Encoder="x264";
        internal string Codec="h264";
        internal int[] Video;
        internal int Port{get{return port;}}
        internal string Password{get{return password;}}
        internal bool Running{get{return child!=null&&!child.HasExited;}}
        internal string Resources(){try{child.Refresh();return "pid="+child.Id+" privateMB="+(child.PrivateMemorySize64/1048576)+" workingMB="+(child.WorkingSet64/1048576)+" cpuSeconds="+child.TotalProcessorTime.TotalSeconds;}catch{return "process unavailable";}}
        internal static bool Available{get{return File.Exists(PayloadExe)&&File.Exists(Marker);}}

        internal static void Extract(Action<int,string> progress){
            if(Available)return;
            Directory.CreateDirectory(PayloadDir);
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Payload.obs.zip")){
                if(stream==null)throw new ObsException("当前程序没有内置 OBS 组件，请使用完整安装包。");
                using(var archive=new ZipArchive(stream,ZipArchiveMode.Read)){
                    long total=0;foreach(var entry in archive.Entries)total+=entry.Length;
                    long done=0;int reported=-1;
                    foreach(var entry in archive.Entries){
                        string name=entry.FullName.Replace('/','\\');
                        if(name.Contains(".."))continue;
                        if(name.EndsWith("\\")){Directory.CreateDirectory(Path.Combine(PayloadDir,name.TrimEnd('\\')));continue;}
                        string target=Path.Combine(PayloadDir,name);string folder=Path.GetDirectoryName(target);
                        if(!String.IsNullOrEmpty(folder))Directory.CreateDirectory(folder);
                        entry.ExtractToFile(target,true);done+=entry.Length;
                        int percent=total<=0?0:(int)(done*100/total);
                        if(percent!=reported){reported=percent;if(progress!=null)progress(percent,"正在准备 OBS 组件 "+percent+"%");}
                    }
                }
            }
            File.WriteAllText(Marker,PayloadVersion+" "+DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        }
        // 先排除所有网卡与 IPv6 监听，再在回环接口独占探测。
        // 不临时监听外部网络，避免工具箱本身触发入站防火墙提示。
        internal static int FindFreePort(int start){
            for(int candidate=start;candidate<start+40;candidate++){
                // A dual-stack IPv6 OBS listener can still let an IPv4-only probe bind.
                if(IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e=>e.Port==candidate))continue;
                TcpListener listener=null;
                try{
                    listener=new TcpListener(IPAddress.Loopback,candidate);
                    listener.ExclusiveAddressUse=true;
                    listener.Start();listener.Stop();return candidate;
                }catch(SocketException){}
                finally{if(listener!=null)try{listener.Stop();}catch{}}
            }
            throw new ObsException("没有找到可用的本地端口。");
        }
        internal static string MakePassword(){return Guid.NewGuid().ToString("N");}
        // 便携模式的配置目录在 OBS 目录内，不写 global.ini。
        // OBSBasic 初始化会排队打开首次自动配置向导，期间禁止输出；私有后台已
        // 由工具箱配置，预置 FirstRun 避免隐藏向导偶发阻止首次 StartRecord。
        static void SeedConfig(int targetPort,string targetPassword){
            string userConfig=Path.Combine(PayloadDir,"config","obs-studio","user.ini");
            Directory.CreateDirectory(Path.GetDirectoryName(userConfig));
            if(!File.Exists(userConfig))File.WriteAllText(userConfig,"[General]\nFirstRun=true\n",new UTF8Encoding(false));
            string config=Path.Combine(PayloadDir,"config","obs-studio","plugin_config","obs-websocket");
            Directory.CreateDirectory(config);
            string file=Path.Combine(config,"config.json");
            if(!File.Exists(file))WriteWebSocketConfig(file,targetPort,targetPassword);
        }
        static void WriteWebSocketConfig(string file,int targetPort,string targetPassword){
            File.WriteAllText(file,Data.Serialize(Data.Map("alerts_enabled",false,"auth_required",true,"first_load",false,"server_enabled",true,"server_password",targetPassword,"server_port",targetPort)),new UTF8Encoding(false));
        }
        internal void Start(string recordDirectory){
            if(!Available)throw new ObsException("OBS 组件尚未准备完成。");
            if(Running)return;
            port=FindFreePort(4457);password=MakePassword();
            SeedConfig(port,password);
            string scenes=Path.Combine(PayloadDir,"config","obs-studio","basic","scenes");Directory.CreateDirectory(scenes);
            string collection=Path.Combine(scenes,"Xiaolu.json");
            if(!File.Exists(collection))File.WriteAllText(collection,Data.Serialize(Data.Map("name","Xiaolu","current_scene",ObsScene.SceneName,"current_program_scene",ObsScene.SceneName,"sources",new[]{Data.Map("name",ObsScene.SceneName,"id","scene","versioned_id","scene","settings",Data.Map("items",new object[0]))},"scene_order",new[]{Data.Map("name",ObsScene.SceneName)})),new UTF8Encoding(false));
            string profile=Path.Combine(PayloadDir,"config","obs-studio","basic","profiles","Xiaolu");
            string profileFile=Path.Combine(profile,"basic.ini");
            {
                Directory.CreateDirectory(profile);
                string encoderId=Encoder=="nvenc"?(Codec=="hevc"?"obs_nvenc_hevc_tex":"obs_nvenc_h264_tex"):"obs_x264";
                File.WriteAllText(profileFile,"[General]\nName=Xiaolu\n[Output]\nMode=Advanced\n[AdvOut]\nRecType=Standard\nRecFormat2=hybrid_mp4\nRecEncoder="+encoderId+"\nEncoder=obs_x264\nAudioEncoder=ffmpeg_aac\nRecAudioEncoder=ffmpeg_aac\nRecTracks=1\nTrackIndex=1\nTrack1Bitrate=192\n[Audio]\nSampleRate=48000\nChannelSetup=Stereo\n",new UTF8Encoding(false));
                if(Video!=null)File.AppendAllText(profileFile,"[Video]\nBaseCX="+Video[0]+"\nBaseCY="+Video[1]+"\nOutputCX="+Video[2]+"\nOutputCY="+Video[3]+"\nFPSType=1\nFPSInt="+Video[4]+"\nFPSNum="+Video[4]+"\nFPSDen=1\n",new UTF8Encoding(false));
                WriteEncoderSettings(8000000);
            }
            var info=new ProcessStartInfo(PayloadExe);
            info.UseShellExecute=false;info.WindowStyle=ProcessWindowStyle.Hidden;info.WorkingDirectory=Path.GetDirectoryName(PayloadExe);
            info.Arguments="--portable --profile Xiaolu --collection Xiaolu --multi --minimize-to-tray --disable-shutdown-check --disable-missing-files-check --disable-updater"+
                " --websocket_ipv4_only --websocket_port "+port.ToString()+" --websocket_password \""+password+"\"";
            processJob=new ObsProcessJob();
            try{child=Process.Start(info);processJob.Attach(child);}catch{if(child!=null&&!child.HasExited)child.Kill();processJob.Dispose();processJob=null;throw;}
        }
        internal void WriteEncoderSettings(int bitrate,CaptureEncodingOptions options=null){
            options=options??new CaptureEncodingOptions();bool quality=options.RateControl=="QUALITY";
            string preset=options.Preset=="speed"?"veryfast":options.Preset=="quality"?"medium":"fast";
            string gpuPreset=options.Preset=="speed"?"p3":options.Preset=="quality"?"p6":"p5";
            string file=Path.Combine(PayloadDir,"config","obs-studio","basic","profiles","Xiaolu","recordEncoder.json");
            File.WriteAllText(file,Data.Serialize(Data.Map("rate_control",quality?(Encoder=="x264"?"CRF":"CQP"):"CBR","bitrate",bitrate/1000,"cqp",options.Quality,"crf",options.Quality,"keyint_sec",options.Keyframe,"preset",Encoder=="x264"?preset:gpuPreset,"multipass",options.Preset=="speed"?"disabled":"qres","profile",Codec=="hevc"?"main":"high","lookahead",false,"adaptive_quantization",options.Preset!="speed","bf",2)),new UTF8Encoding(false));
        }
        internal async Task WaitForServerAsync(int timeoutMs){
            var watch=Stopwatch.StartNew();
            while(watch.ElapsedMilliseconds<timeoutMs){
                if(child!=null&&child.HasExited)throw new ObsException("OBS 启动后立即退出了，可能是显卡驱动或运行库缺失。");
                try{
                    using(var probe=new TcpClient()){
                        var connect=probe.ConnectAsync(IPAddress.Loopback,port);
                        if(await Task.WhenAny(connect,Task.Delay(500))==connect&&probe.Connected)return;
                    }
                }catch{}
                await Task.Delay(350);
            }
            throw new ObsException("OBS 启动超时，请检查是否被安全软件拦截。");
        }
        internal void Stop(){
            var process=child;child=null;
            if(process==null){if(processJob!=null){processJob.Dispose();processJob=null;}return;}
            try{
                if(!process.HasExited){
                    // The tray-hidden OBS has no closable main window. Recordings are
                    // finalized by RecordingSession before normal disposal reaches here.
                    bool closing=process.CloseMainWindow();
                    if(!closing||!process.WaitForExit(150)){if(processJob!=null){processJob.Dispose();processJob=null;}else process.Kill();process.WaitForExit(200);}
                }
            }catch{}finally{try{process.Dispose();}catch{}if(processJob!=null){processJob.Dispose();processJob=null;}}
        }
        public void Dispose(){Stop();}
    }
    internal static class ObsScene {
        internal const string AppAudio="小鹿应用声音",AppAudioKind="wasapi_process_output_capture";
        internal static string ApplicationExe(string selector){int split=(selector??"").LastIndexOf(':');return split<0?"":selector.Substring(split+1);}
        internal static string MatchApplication(object[] items,string selector){
            if(String.IsNullOrEmpty(selector)||String.IsNullOrEmpty(ApplicationExe(selector)))return "";
            foreach(var item in items)if(Data.Text(item,"itemValue")==selector&&!(Data.Get(item,"itemEnabled")==null||Data.Bool(item,"itemEnabled")))return "";
            foreach(var item in items)if(Data.Text(item,"itemValue")==selector&&(Data.Get(item,"itemEnabled")==null||Data.Bool(item,"itemEnabled")))return selector;
            foreach(var item in items){string value=Data.Text(item,"itemValue");if((Data.Get(item,"itemEnabled")==null||Data.Bool(item,"itemEnabled"))&&String.Equals(ApplicationExe(value),ApplicationExe(selector),StringComparison.OrdinalIgnoreCase))return value;}
            return "";
        }
        internal static async Task<object[]> ApplicationListAsync(ObsClient client){
            var kinds=await client.RequestAsync("GetInputKindList",null);
            if(!Data.Items(Data.Get(kinds,"inputKinds")).Any(k=>Convert.ToString(k)==AppAudioKind))throw new ObsException("当前 Windows 不支持指定应用声音，请更新系统或选择系统声音。");
            string name=AppAudio+" · list-"+Guid.NewGuid().ToString("N");
            await client.RequestAsync("CreateInput",Data.Map("inputName",name,"inputKind",AppAudioKind,"sceneName",SceneName,"sceneItemEnabled",false,"inputSettings",Data.Map()));
            object[] items=null;Exception failure=null;
            try{var result=await client.RequestAsync("GetInputPropertiesListPropertyItems",Data.Map("inputName",name,"propertyName","window"));items=Data.Items(Data.Get(result,"propertyItems"));}
            catch(Exception error){failure=error;}
            try{await client.RequestAsync("RemoveInput",Data.Map("inputName",name));}catch{}
            if(failure!=null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            return items;
        }
        internal static async Task ApplyApplicationAsync(ObsClient client,string selector){
            var inputs=await client.RequestAsync("GetInputList",null);
            foreach(var item in Data.Items(Data.Get(inputs,"inputs"))){string name=Data.Text(item,"inputName");if(name==AppAudio||name.StartsWith(AppAudio+" · ",StringComparison.Ordinal))await client.RequestAsync("RemoveInput",Data.Map("inputName",name));}
            if(String.IsNullOrEmpty(selector))return;
            string selected=MatchApplication(await ApplicationListAsync(client),selector);
            if(selected=="")throw new ObsException("声音应用未运行或窗口不可用，请打开应用并刷新声音后重新选择。");
            string source=AppAudio+" · "+Guid.NewGuid().ToString("N");
            await client.RequestAsync("CreateInput",Data.Map("inputName",source,"inputKind",AppAudioKind,"sceneName",SceneName,"sceneItemEnabled",true,"inputSettings",Data.Map("window",selected,"priority",2)));
            await client.RequestAsync("SetInputAudioTracks",Data.Map("inputName",source,"inputAudioTracks",Data.Map("1",true,"2",false,"3",false,"4",false,"5",false,"6",false)));
            await client.RequestAsync("SetInputMute",Data.Map("inputName",source,"inputMuted",false));
        }
        internal const string SceneName="小鹿录屏",MonitorInput="小鹿显示器采集",WindowInput="小鹿窗口采集",DesktopAudio="小鹿系统声音",MicAudio="小鹿麦克风";
        // 统一录制格式为 mkv：异常退出不会损坏整段文件。高级输出模式不改动用户设置。
        internal static async Task PrepareProfileAsync(ObsClient client){
            try{
                var mode=await client.RequestAsync("GetProfileParameter",Data.Map("parameterCategory","Output","parameterName","Mode"));
                if(Data.Text(mode,"parameterValue")=="Advanced")return;
                await client.RequestAsync("SetProfileParameter",Data.Map("parameterCategory","SimpleOutput","parameterName","RecFormat2","parameterValue","mkv"));
            }catch(ObsException){}
        }
        // 保证有「小鹿录屏」场景，并同时准备显示器采集与窗口采集两个源，按需切换显隐。
        // 场景只在确实不存在时创建；创建失败（并发下已存在）按成功处理，绝不重复建场景，
        // 否则 OBS 会替换掉正在渲染的旧场景，图形线程会崩。
        internal static async Task<object[]> PrepareAsync(ObsClient client){
            if(!await EnsureSceneAsync(client))throw new ObsException("无法创建录屏场景，请重启 OBS 后重试。");
            try{await client.RequestAsync("SetCurrentProgramScene",Data.Map("sceneName",SceneName));}catch(ObsException){}
            await EnsureInputAsync(client,MonitorInput,"monitor_capture",true);
            await EnsureInputAsync(client,WindowInput,"window_capture",false);
            return await MonitorListAsync(client);
        }
        static async Task<bool> EnsureSceneAsync(ObsClient client){
            var names=await SceneNamesAsync(client);
            if(names.Contains(SceneName))return true;
            try{await client.RequestAsync("CreateScene",Data.Map("sceneName",SceneName));}
            catch(ObsException){}
            names=await SceneNamesAsync(client);
            return names.Contains(SceneName);
        }
        static async Task<List<string>> SceneNamesAsync(ObsClient client){
            var list=await client.RequestAsync("GetSceneList",null);
            var names=new List<string>();
            foreach(var scene in Data.Items(Data.Get(list,"scenes")))names.Add(Data.Text(scene,"sceneName"));
            return names;
        }
        internal static async Task EnsureInputAsync(ObsClient client,string name,string kind,bool visible){
            var inputs=await client.RequestAsync("GetInputList",null);
            foreach(var input in Data.Items(Data.Get(inputs,"inputs")))if(Data.Text(input,"inputName")==name)return;
            bool audio=kind.StartsWith("wasapi_",StringComparison.Ordinal);
            await client.RequestAsync("CreateInput",Data.Map("inputName",name,"inputKind",kind,"sceneName",SceneName,"sceneItemEnabled",audio?false:visible,"inputSettings",audio?Data.Map("device_id","disabled"):Data.Map()));
        }
        internal static async Task<object[]> MonitorListAsync(ObsClient client){
            try{
                var properties=await client.RequestAsync("GetInputPropertiesListPropertyItems",Data.Map("inputName",MonitorInput,"propertyName","monitor_id"));
                return Data.Items(Data.Get(properties,"propertyItems"));
            }catch(ObsException){return new object[0];}
        }
        internal static async Task<object[]> WindowListAsync(ObsClient client){
            await EnsureInputAsync(client,WindowInput,"window_capture",false);
            try{
                var properties=await client.RequestAsync("GetInputPropertiesListPropertyItems",Data.Map("inputName",WindowInput,"propertyName","window"));
                return Data.Items(Data.Get(properties,"propertyItems"));
            }catch(ObsException){return new object[0];}
        }
        // 音频：系统声音（桌面输出回采）与麦克风（输入采集）各一个源，可单独静音。
        internal static async Task PrepareAudioAsync(ObsClient client){
            await ApplyDeviceAsync(client,DesktopAudio,"");await ApplyDeviceAsync(client,MicAudio,"");
        }
        internal static async Task<object[]> DeviceListAsync(ObsClient client,string input){
            string catalog=input+" · devices-"+Guid.NewGuid().ToString("N");
            await client.RequestAsync("CreateInput",Data.Map("inputName",catalog,"inputKind",input==MicAudio?"wasapi_input_capture":"wasapi_output_capture","sceneName",SceneName,"sceneItemEnabled",false,"inputSettings",Data.Map("device_id","disabled")));
            object[] result=new object[0];Exception failure=null;
            try{
                var properties=await client.RequestAsync("GetInputPropertiesListPropertyItems",Data.Map("inputName",catalog,"propertyName","device_id"));
                result=Data.Items(Data.Get(properties,"propertyItems"));
            }catch(ObsException){}
            catch(Exception error){failure=error;}
            try{await client.RequestAsync("RemoveInput",Data.Map("inputName",catalog));}catch{}
            if(failure!=null)System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
            return result;
        }
        internal static async Task ApplyDeviceAsync(ObsClient client,string input,string device){
            var inputs=await client.RequestAsync("GetInputList",null);
            // Never reuse a removed name: OBS destroys audio sources asynchronously.
            foreach(var item in Data.Items(Data.Get(inputs,"inputs"))){string name=Data.Text(item,"inputName");if(name==input||name.StartsWith(input+" · ",StringComparison.Ordinal))await client.RequestAsync("RemoveInput",Data.Map("inputName",name));}
            if(String.IsNullOrEmpty(device))return;
            // Recreate with the actual endpoint: changing a disabled WASAPI source otherwise
            // waits through its reconnect interval, losing audio at the start of short clips.
            string recordInput=input+" · "+Guid.NewGuid().ToString("N");if(client.Trace!=null)client.Trace("AUDIO_INPUT "+recordInput+" device="+device);
            await client.RequestAsync("CreateInput",Data.Map("inputName",recordInput,"inputKind",input==MicAudio?"wasapi_input_capture":"wasapi_output_capture","sceneName",SceneName,"sceneItemEnabled",true,"inputSettings",Data.Map("device_id",device)));
            await client.RequestAsync("SetInputAudioTracks",Data.Map("inputName",recordInput,"inputAudioTracks",Data.Map("1",true,"2",false,"3",false,"4",false,"5",false,"6",false)));
            await client.RequestAsync("SetInputMute",Data.Map("inputName",recordInput,"inputMuted",false));
        }
        static async Task<int> ItemIdAsync(ObsClient client,string source){
            var list=await client.RequestAsync("GetSceneItemList",Data.Map("sceneName",SceneName));
            foreach(var item in Data.Items(Data.Get(list,"sceneItems")))if(Data.Text(item,"sourceName")==source)return Data.Number(item,"sceneItemId");
            return -1;
        }
        static async Task SetVisibleAsync(ObsClient client,string source,bool visible){
            int id=await ItemIdAsync(client,source);if(id<0)return;
            await client.RequestAsync("SetSceneItemEnabled",Data.Map("sceneName",SceneName,"sceneItemId",id,"sceneItemEnabled",visible));
        }
        internal static async Task ShowMonitorAsync(ObsClient client){await SetVisibleAsync(client,MonitorInput,true);await SetVisibleAsync(client,WindowInput,false);}
        internal static async Task ShowWindowAsync(ObsClient client){await SetVisibleAsync(client,MonitorInput,false);await SetVisibleAsync(client,WindowInput,true);}
        internal static async Task SuspendAsync(ObsClient client){await SetVisibleAsync(client,MonitorInput,false);await SetVisibleAsync(client,WindowInput,false);await ApplyDeviceAsync(client,DesktopAudio,"");await ApplyDeviceAsync(client,MicAudio,"");await ApplyApplicationAsync(client,"");}
        internal static async Task ApplyMonitorAsync(ObsClient client,string monitorId){
            if(String.IsNullOrEmpty(monitorId))return;
            await client.RequestAsync("SetInputSettings",Data.Map("inputName",MonitorInput,"inputSettings",Data.Map("monitor_id",monitorId),"overlay",true));
        }
        internal static async Task ApplyWindowAsync(ObsClient client,string window){
            if(String.IsNullOrEmpty(window))return;
            await client.RequestAsync("SetInputSettings",Data.Map("inputName",WindowInput,"inputSettings",Data.Map("window",window),"overlay",true));
        }
        // 只提交需要改的字段：整份回传会把 boundsWidth=0 这类默认值带回去，OBS 会校验失败。
        static Dictionary<string,object> TransformUpdate(int left,int top,int right,int bottom,int width,int height){
            var update=new Dictionary<string,object>();
            update["cropLeft"]=left;update["cropTop"]=top;update["cropRight"]=right;update["cropBottom"]=bottom;
            update["positionX"]=0.0;update["positionY"]=0.0;update["alignment"]=5;
            update["scaleX"]=1.0;update["scaleY"]=1.0;
            return update;
        }
        // 把采集源还原成 1:1 全幅：清空裁剪、回到左上角、尺寸等于原始画面。
        internal static async Task ResetTransformAsync(ObsClient client,string source,int width,int height){
            int id=await ItemIdAsync(client,source);if(id<0)return;
            if(width<2||height<2)return;
            await client.RequestAsync("SetSceneItemTransform",Data.Map("sceneName",SceneName,"sceneItemId",id,"sceneItemTransform",TransformUpdate(0,0,0,0,width,height)));
        }
        // 区域录制：裁掉左/上，余量记在右/下，并把画面尺寸设为区域大小，避免拉伸。
        internal static async Task ApplyCropAsync(ObsClient client,int left,int top,int width,int height,int sourceWidth,int sourceHeight){
            int id=await ItemIdAsync(client,MonitorInput);if(id<0)return;
            await client.RequestAsync("SetSceneItemTransform",Data.Map("sceneName",SceneName,"sceneItemId",id,
                "sceneItemTransform",TransformUpdate(left,top,Math.Max(0,sourceWidth-left-width),Math.Max(0,sourceHeight-top-height),width,height)));
        }
        static async Task<Dictionary<string,object>> TransformAsync(ObsClient client,int id){
            var result=await client.RequestAsync("GetSceneItemTransform",Data.Map("sceneName",SceneName,"sceneItemId",id));
            return Data.Obj(Data.Get(result,"sceneItemTransform"));
        }
        internal static async Task<int[]> SourceSizeAsync(ObsClient client,string source){
            int id=await ItemIdAsync(client,source);if(id<0)return new[]{0,0};
            var transform=await TransformAsync(client,id);
            return new[]{Convert.ToInt32(Data.Get(transform,"sourceWidth")),Convert.ToInt32(Data.Get(transform,"sourceHeight"))};
        }
        // 刚切到窗口源时画面还没初始化，尺寸会读到 0，需要等它真正出画。
        internal static async Task<int[]> WaitSourceSizeAsync(ObsClient client,string source,int attempts){
            for(int index=0;index<attempts;index++){
                var size=await SourceSizeAsync(client,source);
                if(size[0]>1&&size[1]>1)return size;
                await Task.Delay(250);
            }
            return new[]{0,0};
        }
        // 取源画面截图做预览（返回 png 字节），用于界面上的实时预览与拖选。
        internal static async Task<byte[]> ScreenshotAsync(ObsClient client,string source,int width,bool jpeg=false){
            var result=await client.RequestAsync("GetSourceScreenshot",Data.Map("sourceName",source,"imageFormat",jpeg?"jpg":"png","imageCompressionQuality",75,"imageWidth",width));
            string data=Data.Text(result,"imageData");int comma=data.IndexOf(',');
            if(comma<0)return null;
            return Convert.FromBase64String(data.Substring(comma+1));
        }
        // 自检用：录一小段并等待文件真正写盘，返回路径与大小。
        internal static async Task<object> RecordOnceAsync(ObsClient client,string folder,int milliseconds){
            Directory.CreateDirectory(folder);
            await client.RequestAsync("SetRecordDirectory",Data.Map("recordDirectory",folder));
            await client.RequestAsync("StartRecord",null);
            await Task.Delay(milliseconds);
            var stopped=await client.RequestAsync("StopRecord",null);
            string path=Data.Text(stopped,"outputPath");
            for(int wait=0;wait<24&&(!File.Exists(path)||new FileInfo(path).Length==0);wait++)await Task.Delay(250);
            bool exists=File.Exists(path);
            return Data.Map("path",path,"exists",exists,"bytes",exists?new FileInfo(path).Length:0);
        }
    }
}
