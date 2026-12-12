using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading.Tasks;
using Xiaolu.Desktop;

namespace Xiaolu.Obs {
    // 便携版 OBS 的生命周期：解压内置组件、写便携配置、启动、退出。
    // 原则：只碰自己解压出来的目录，不读改用户已经安装的 OBS 配置。
    internal sealed class ObsRuntime:IDisposable {
        internal const string PayloadVersion="32.2.2";
        // XIAOLU_OBS_ROOT 仅供自检隔离使用，正式运行使用用户数据目录。
        internal static readonly string Root=String.IsNullOrEmpty(Environment.GetEnvironmentVariable("XIAOLU_OBS_ROOT"))?Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"XiaoluToolbox","obs"):Environment.GetEnvironmentVariable("XIAOLU_OBS_ROOT");
        internal static string PayloadDir{get{return Path.Combine(Root,PayloadVersion);}}
        internal static string PayloadExe{get{return Path.Combine(PayloadDir,"bin","64bit","obs64.exe");}}
        static string Marker{get{return Path.Combine(PayloadDir,"payload.ready");}}
        Process child;int port;string password;
        internal int Port{get{return port;}}
        internal string Password{get{return password;}}
        internal bool Running{get{return child!=null&&!child.HasExited;}}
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
        // 用 0.0.0.0 独占绑定探测：只绑 127.0.0.1 时，别人已经绑了 0.0.0.0 同端口也能成功，
        // 结果会连到别的 OBS 实例上（连接探测在本机会被防火墙丢包，不能作为判据）。
        internal static int FindFreePort(int start){
            for(int candidate=start;candidate<start+40;candidate++){
                TcpListener listener=null;
                try{
                    listener=new TcpListener(IPAddress.Any,candidate);
                    listener.ExclusiveAddressUse=true;
                    listener.Start();listener.Stop();return candidate;
                }catch(SocketException){}
                finally{if(listener!=null)try{listener.Stop();}catch{}}
            }
            throw new ObsException("没有找到可用的本地端口。");
        }
        internal static string MakePassword(){return Guid.NewGuid().ToString("N");}
        // 便携模式的配置目录在 OBS 目录内。这里只确保 websocket 服务开启；
        // 不写 global.ini，让 OBS 自己完成首次初始化，否则会缺少默认场景集合。
        static void SeedConfig(int targetPort,string targetPassword){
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
            var info=new ProcessStartInfo(PayloadExe);
            info.UseShellExecute=false;info.WorkingDirectory=Path.GetDirectoryName(PayloadExe);
            info.Arguments="--portable --multi --minimize-to-tray --disable-shutdown-check --disable-missing-files-check --disable-updater"+
                " --websocket_port "+port.ToString()+" --websocket_password \""+password+"\"";
            child=Process.Start(info);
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
            if(process==null)return;
            try{
                if(!process.HasExited){
                    process.CloseMainWindow();
                    if(!process.WaitForExit(5000)){process.Kill();process.WaitForExit(3000);}
                }
            }catch{}finally{try{process.Dispose();}catch{}}
        }
        public void Dispose(){Stop();}
    }
    internal static class ObsScene {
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
            await client.RequestAsync("CreateInput",Data.Map("inputName",name,"inputKind",kind,"sceneName",SceneName,"sceneItemEnabled",visible));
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
            await EnsureInputAsync(client,DesktopAudio,"wasapi_output_capture",true);
            await EnsureInputAsync(client,MicAudio,"wasapi_input_capture",true);
            try{
                await client.RequestAsync("SetInputMute",Data.Map("inputName",MicAudio,"inputMuted",true));
                await client.RequestAsync("SetInputMute",Data.Map("inputName",DesktopAudio,"inputMuted",false));
            }catch(ObsException){}
        }
        internal static async Task<object[]> DeviceListAsync(ObsClient client,string input){
            try{
                var properties=await client.RequestAsync("GetInputPropertiesListPropertyItems",Data.Map("inputName",input,"propertyName","device_id"));
                return Data.Items(Data.Get(properties,"propertyItems"));
            }catch(ObsException){return new object[0];}
        }
        internal static async Task ApplyDeviceAsync(ObsClient client,string input,string device){
            if(String.IsNullOrEmpty(device)){await client.RequestAsync("SetInputMute",Data.Map("inputName",input,"inputMuted",true));return;}
            await client.RequestAsync("SetInputSettings",Data.Map("inputName",input,"inputSettings",Data.Map("device_id",device),"overlay",true));
            await client.RequestAsync("SetInputMute",Data.Map("inputName",input,"inputMuted",false));
        }
        static async Task<int> ItemIdAsync(ObsClient client,string source){
            var list=await client.RequestAsync("GetSceneItemList",Data.Map("sceneName",SceneName));
            foreach(var item in Data.Items(Data.Get(list,"sceneItems")))if(Data.Text(item,"sourceName")==source)return Data.Number(item,"sceneItemId");
            return 0;
        }
        static async Task SetVisibleAsync(ObsClient client,string source,bool visible){
            int id=await ItemIdAsync(client,source);if(id<=0)return;
            await client.RequestAsync("SetSceneItemEnabled",Data.Map("sceneName",SceneName,"sceneItemId",id,"sceneItemEnabled",visible));
        }
        internal static async Task ShowMonitorAsync(ObsClient client){await SetVisibleAsync(client,MonitorInput,true);await SetVisibleAsync(client,WindowInput,false);}
        internal static async Task ShowWindowAsync(ObsClient client){await SetVisibleAsync(client,MonitorInput,false);await SetVisibleAsync(client,WindowInput,true);}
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
            update["width"]=width;update["height"]=height;
            return update;
        }
        // 把采集源还原成 1:1 全幅：清空裁剪、回到左上角、尺寸等于原始画面。
        internal static async Task ResetTransformAsync(ObsClient client,string source,int width,int height){
            int id=await ItemIdAsync(client,source);if(id<=0)return;
            if(width<2||height<2)return;
            await client.RequestAsync("SetSceneItemTransform",Data.Map("sceneName",SceneName,"sceneItemId",id,"sceneItemTransform",TransformUpdate(0,0,0,0,width,height)));
        }
        // 区域录制：裁掉左/上，余量记在右/下，并把画面尺寸设为区域大小，避免拉伸。
        internal static async Task ApplyCropAsync(ObsClient client,int left,int top,int width,int height,int sourceWidth,int sourceHeight){
            int id=await ItemIdAsync(client,MonitorInput);if(id<=0)return;
            await client.RequestAsync("SetSceneItemTransform",Data.Map("sceneName",SceneName,"sceneItemId",id,
                "sceneItemTransform",TransformUpdate(left,top,Math.Max(0,sourceWidth-left-width),Math.Max(0,sourceHeight-top-height),width,height)));
        }
        static async Task<Dictionary<string,object>> TransformAsync(ObsClient client,int id){
            var result=await client.RequestAsync("GetSceneItemTransform",Data.Map("sceneName",SceneName,"sceneItemId",id));
            return Data.Obj(Data.Get(result,"sceneItemTransform"));
        }
        internal static async Task<int[]> SourceSizeAsync(ObsClient client,string source){
            int id=await ItemIdAsync(client,source);if(id<=0)return new[]{0,0};
            var transform=await TransformAsync(client,id);
            return new[]{Data.Number(transform,"sourceWidth"),Data.Number(transform,"sourceHeight")};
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
        internal static async Task<byte[]> ScreenshotAsync(ObsClient client,string source,int width){
            var result=await client.RequestAsync("GetSourceScreenshot",Data.Map("sourceName",source,"imageFormat","png","imageWidth",width));
            string data=Data.Text(result,"imageData");int comma=data.IndexOf(',');
            if(comma<0)return null;
            return Convert.FromBase64String(data.Substring(comma+1));
        }
        // 自检用：录一小段并等待文件真正写盘，返回路径与大小。
        internal static async Task<object> RecordOnceAsync(ObsClient client,string folder,int milliseconds){
            Directory.CreateDirectory(folder);
            await client.RequestAsync("SetRecordDirectory",Data.Map("recordDirectory",folder));
            await client.RequestAsync("StartRecord",null);
            System.Threading.Thread.Sleep(milliseconds);
            var stopped=await client.RequestAsync("StopRecord",null);
            string path=Data.Text(stopped,"outputPath");
            for(int wait=0;wait<24&&(!File.Exists(path)||new FileInfo(path).Length==0);wait++)System.Threading.Thread.Sleep(250);
            bool exists=File.Exists(path);
            return Data.Map("path",path,"exists",exists,"bytes",exists?new FileInfo(path).Length:0);
        }
    }
}
