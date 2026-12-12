using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;
using System.Reflection;
using System.Windows.Forms;
using System.Runtime.InteropServices;

[assembly:AssemblyTitle("小鹿的妙妙工具箱")]
[assembly:AssemblyProduct("小鹿的妙妙工具箱")]
[assembly:AssemblyVersion("6.2.1.0")]
namespace Xiaolu.Desktop {
    internal static class Program {
        [DllImport("user32.dll")]static extern bool SetProcessDPIAware();
        [STAThread]static int Main(string[] args){
            try{
                SetProcessDPIAware();Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
                if(args.Length>1&&args[0]=="--probe"){
                    using(var backend=new ResolveBackend(Settings.Load())){
                        try{var result=backend.Call("snapshot","").GetAwaiter().GetResult();File.WriteAllText(args[1],Data.Serialize(Data.Map("ok",true,"snapshot",result)),new UTF8Encoding(false));backend.Stop().GetAwaiter().GetResult();return 0;}
                        catch(Exception error){File.WriteAllText(args[1],Data.Serialize(Data.Map("ok",false,"error",error.ToString())),new UTF8Encoding(false));return 1;}
                    }
                }
                if(args.Length>1&&args[0]=="--obs-selftest"){
                    string output=args[1];var steps=new System.Collections.Generic.List<object>();Xiaolu.Obs.ObsRuntime runtime=null;
                    try{
                        var watch=Stopwatch.StartNew();
                        if(!Xiaolu.Obs.ObsRuntime.Available)Xiaolu.Obs.ObsRuntime.Extract((percent,message)=>steps.Add(Data.Map("step","extract","percent",percent)));
                        steps.Add(Data.Map("step","payload","milliseconds",watch.ElapsedMilliseconds,"available",Xiaolu.Obs.ObsRuntime.Available));
                        runtime=new Xiaolu.Obs.ObsRuntime();runtime.Start(Path.Combine(Path.GetTempPath(),"xiaolu-obs-record"));watch.Restart();
                        runtime.WaitForServerAsync(90000).GetAwaiter().GetResult();
                        steps.Add(Data.Map("step","launch","milliseconds",watch.ElapsedMilliseconds,"port",runtime.Port));
                        using(var client=new Xiaolu.Obs.ObsClient()){
                            client.ConnectAsync("127.0.0.1",runtime.Port,runtime.Password,20000).GetAwaiter().GetResult();
                            steps.Add(Data.Map("step","hello","studio",client.StudioVersion,"websocket",client.WebSocketVersion,"rpc",client.RpcVersion));
                            var version=client.RequestAsync("GetVersion",null).GetAwaiter().GetResult();
                            steps.Add(Data.Map("step","version","studio",Data.Text(version,"obsVersion"),"websocket",Data.Text(version,"obsWebSocketVersion")));
                            Xiaolu.Obs.ObsScene.PrepareProfileAsync(client).GetAwaiter().GetResult();
                            var monitors=Xiaolu.Obs.ObsScene.PrepareAsync(client).GetAwaiter().GetResult();
                            steps.Add(Data.Map("step","scene","monitors",monitors.Length));
                            var listed=new System.Collections.Generic.List<object>();
                            foreach(var monitor in monitors)listed.Add(Data.Map("name",Data.Text(monitor,"itemName"),"value",Data.Text(monitor,"itemValue")));
                            steps.Add(Data.Map("step","monitorList","items",listed.ToArray()));
                            string folder=Path.Combine(Path.GetTempPath(),"xiaolu-obs-record");Directory.CreateDirectory(folder);
                            // 三种采集方式各录一段，验证画面源切换、裁剪与画布尺寸。
                            string monitorId="";
                            foreach(var monitor in monitors){string value=Data.Text(monitor,"itemValue");if(!String.IsNullOrEmpty(value)&&value!="DUMMY"){monitorId=value;break;}}
                            Xiaolu.Obs.ObsScene.ShowMonitorAsync(client).GetAwaiter().GetResult();
                            if(monitorId!="")Xiaolu.Obs.ObsScene.ApplyMonitorAsync(client,monitorId).GetAwaiter().GetResult();
                            Xiaolu.Obs.ObsScene.ResetTransformAsync(client,Xiaolu.Obs.ObsScene.MonitorInput,1920,1080).GetAwaiter().GetResult();
                            client.RequestAsync("SetVideoSettings",Data.Map("baseWidth",1920,"baseHeight",1080,"outputWidth",1920,"outputHeight",1080,"fpsNumerator",60,"fpsDenominator",1)).GetAwaiter().GetResult();
                            steps.Add(Data.Map("step","screenRecord","result",Xiaolu.Obs.ObsScene.RecordOnceAsync(client,folder,2000).GetAwaiter().GetResult()));
                            var windows=Xiaolu.Obs.ObsScene.WindowListAsync(client).GetAwaiter().GetResult();
                            string windowValue="";var windowNames=new System.Collections.Generic.List<object>();
                            foreach(var window in windows){string value=Data.Text(window,"itemValue");if(String.IsNullOrEmpty(value)||value=="DUMMY")continue;windowNames.Add(Data.Text(window,"itemName"));if(windowValue=="")windowValue=value;}
                            steps.Add(Data.Map("step","windowList","count",windowNames.Count,"items",windowNames.ToArray()));
                            if(windowValue!=""){
                                Xiaolu.Obs.ObsScene.ShowWindowAsync(client).GetAwaiter().GetResult();
                                Xiaolu.Obs.ObsScene.ApplyWindowAsync(client,windowValue).GetAwaiter().GetResult();
                                int[] size=Xiaolu.Obs.ObsScene.WaitSourceSizeAsync(client,Xiaolu.Obs.ObsScene.WindowInput,8).GetAwaiter().GetResult();
                                steps.Add(Data.Map("step","windowSize","width",size[0],"height",size[1]));
                                int width=size[0]>1?size[0]&~1:1280,height=size[1]>1?size[1]&~1:720;
                                Xiaolu.Obs.ObsScene.ResetTransformAsync(client,Xiaolu.Obs.ObsScene.WindowInput,width,height).GetAwaiter().GetResult();
                                client.RequestAsync("SetVideoSettings",Data.Map("baseWidth",width,"baseHeight",height,"outputWidth",width,"outputHeight",height,"fpsNumerator",60,"fpsDenominator",1)).GetAwaiter().GetResult();
                                steps.Add(Data.Map("step","windowRecord","result",Xiaolu.Obs.ObsScene.RecordOnceAsync(client,folder,1500).GetAwaiter().GetResult()));
                            }
                            Xiaolu.Obs.ObsScene.ShowMonitorAsync(client).GetAwaiter().GetResult();
                            Xiaolu.Obs.ObsScene.ApplyCropAsync(client,100,100,640,360,1920,1080).GetAwaiter().GetResult();
                            client.RequestAsync("SetVideoSettings",Data.Map("baseWidth",640,"baseHeight",360,"outputWidth",640,"outputHeight",360,"fpsNumerator",60,"fpsDenominator",1)).GetAwaiter().GetResult();
                            steps.Add(Data.Map("step","regionRecord","result",Xiaolu.Obs.ObsScene.RecordOnceAsync(client,folder,1500).GetAwaiter().GetResult()));
                            Xiaolu.Obs.ObsScene.ResetTransformAsync(client,Xiaolu.Obs.ObsScene.MonitorInput,1920,1080).GetAwaiter().GetResult();
                        }
                        runtime.Stop();steps.Add(Data.Map("step","stopped","ok",true));
                        File.WriteAllText(output,Data.Serialize(Data.Map("ok",true,"steps",steps)),new UTF8Encoding(false));return 0;
                    }catch(Exception error){
                        if(runtime!=null)runtime.Stop();steps.Add(Data.Map("step","error","message",error.Message));
                        File.WriteAllText(output,Data.Serialize(Data.Map("ok",false,"error",error.ToString(),"steps",steps)),new UTF8Encoding(false));return 1;
                    }
                }
                if(args.Length>1&&args[0]=="--obs-probe"){
                    string output=args[1];var steps=new System.Collections.Generic.List<object>();
                    try{
                        int port=args.Length>2?Int32.Parse(args[2]):4457;string password=args.Length>3?args[3]:"";
                        using(var client=new Xiaolu.Obs.ObsClient()){
                            client.ConnectAsync("127.0.0.1",port,password,10000).GetAwaiter().GetResult();
                            steps.Add(Data.Map("step","connect","ok",true));
                            var version=client.RequestAsync("GetVersion",null).GetAwaiter().GetResult();
                            steps.Add(Data.Map("step","version","studio",Data.Text(version,"obsVersion"),"websocket",Data.Text(version,"obsWebSocketVersion"),"rpc",Data.Number(version,"rpcVersion")));
                            string folder=Path.Combine(Path.GetTempPath(),"xiaolu-obs-probe");Directory.CreateDirectory(folder);
                            client.RequestAsync("SetRecordDirectory",Data.Map("recordDirectory",folder)).GetAwaiter().GetResult();
                            var monitors=Xiaolu.Obs.ObsScene.PrepareAsync(client).GetAwaiter().GetResult();
                            steps.Add(Data.Map("step","scene","monitors",monitors.Length));
                            client.RequestAsync("StartRecord",null).GetAwaiter().GetResult();
                            Thread.Sleep(1200);
                            var status=client.RequestAsync("GetRecordStatus",null).GetAwaiter().GetResult();
                            steps.Add(Data.Map("step","recording","active",Data.Bool(status,"outputActive"),"duration",Data.Number(status,"outputDuration")));
                            var stopped=client.RequestAsync("StopRecord",null).GetAwaiter().GetResult();
                            steps.Add(Data.Map("step","stop","path",Data.Text(stopped,"outputPath")));
                        }
                        File.WriteAllText(output,Data.Serialize(Data.Map("ok",true,"steps",steps)),new UTF8Encoding(false));return 0;
                    }catch(Exception error){
                        steps.Add(Data.Map("step","error","message",error.Message));
                        File.WriteAllText(output,Data.Serialize(Data.Map("ok",false,"error",error.ToString(),"steps",steps)),new UTF8Encoding(false));return 1;
                    }
                }
                if(args.Length>1&&args[0]=="--ui-smoke-test"){
                    string output=Path.GetFullPath(args[1]);Directory.CreateDirectory(output);Settings.Folder=Path.Combine(output,"settings");Settings.FilePath=Path.Combine(Settings.Folder,"设置.json");
                    File.Delete(Path.Combine(output,"result.txt"));File.Delete(Path.Combine(output,"error.txt"));
                    using(var form=new MainForm(null,true)){
                        form.Shown+=(s,e)=>{try{form.RunUiSmoke(output);File.WriteAllText(Path.Combine(output,"result.txt"),"PASS: standalone pages, seven themes, checkbox state, numeric sort, rename/copy live preview, management dialogs, project refresh and settings persistence");}catch(Exception error){File.WriteAllText(Path.Combine(output,"error.txt"),error.ToString());}finally{form.TestClose();}};
                        Application.Run(form);
                    }
                    return File.Exists(Path.Combine(output,"result.txt"))?0:1;
                }
                if(args.Length>1&&args[0]=="--obs-autostart-test"){
                    string output=Path.GetFullPath(args[1]);Directory.CreateDirectory(output);Settings.Folder=Path.Combine(output,"settings");Settings.FilePath=Path.Combine(Settings.Folder,"设置.json");
                    File.Delete(Path.Combine(output,"result.txt"));File.Delete(Path.Combine(output,"error.txt"));
                    using(var form=new MainForm(null,true)){
                        form.Shown+=async(s,e)=>{try{await form.RunObsAutostartSmoke(output);File.WriteAllText(Path.Combine(output,"result.txt"),"PASS: OBS started automatically on launch");}catch(Exception error){File.WriteAllText(Path.Combine(output,"error.txt"),error.ToString());}finally{form.TestClose();}};
                        Application.Run(form);
                    }
                    return File.Exists(Path.Combine(output,"result.txt"))?0:1;
                }
                if(args.Length>1&&args[0]=="--obs-region-test"){
                    string output=Path.GetFullPath(args[1]);Directory.CreateDirectory(output);Settings.Folder=Path.Combine(output,"settings");Settings.FilePath=Path.Combine(Settings.Folder,"设置.json");
                    File.Delete(Path.Combine(output,"result.txt"));File.Delete(Path.Combine(output,"error.txt"));
                    using(var form=new MainForm(null,true)){
                        form.Shown+=(s,e)=>{try{form.RunRegionPickerSmoke(output);File.WriteAllText(Path.Combine(output,"result.txt"),"PASS: region overlay shown and drag applied");}catch(Exception error){File.WriteAllText(Path.Combine(output,"error.txt"),error.ToString());}finally{form.TestClose();}};
                        Application.Run(form);
                    }
                    return File.Exists(Path.Combine(output,"result.txt"))?0:1;
                }
                if(args.Length>1&&args[0]=="--obs-ui-smoke-test"){
                    string output=Path.GetFullPath(args[1]);Directory.CreateDirectory(output);Settings.Folder=Path.Combine(output,"settings");Settings.FilePath=Path.Combine(Settings.Folder,"设置.json");
                    File.Delete(Path.Combine(output,"result.txt"));File.Delete(Path.Combine(output,"error.txt"));
                    using(var form=new MainForm(null,true)){
                        form.Shown+=async(s,e)=>{try{await form.RunObsUiSmoke(output);File.WriteAllText(Path.Combine(output,"result.txt"),"PASS: record page started and stopped a real OBS recording");}catch(Exception error){File.WriteAllText(Path.Combine(output,"error.txt"),error.ToString());}finally{form.TestClose();}};
                        Application.Run(form);
                    }
                    return File.Exists(Path.Combine(output,"result.txt"))?0:1;
                }
                if(args.Length>1&&args[0]=="--live-ui-smoke-test"){
                    string output=Path.GetFullPath(args[1]);Directory.CreateDirectory(output);Settings.Folder=Path.Combine(output,"settings");Settings.FilePath=Path.Combine(Settings.Folder,"设置.json");
                    File.Delete(Path.Combine(output,"result.txt"));File.Delete(Path.Combine(output,"error.txt"));
                    using(var form=new MainForm(null,true)){
                        form.Shown+=async(s,e)=>{try{await form.RunLiveReadOnlySmoke(output);if(args.Length>2&&args[2]=="--hold")await System.Threading.Tasks.Task.Delay(55000);File.WriteAllText(Path.Combine(output,"result.txt"),"PASS: independent native window connected and rendered the real project without modifying it");}catch(Exception error){File.WriteAllText(Path.Combine(output,"error.txt"),error.ToString());}finally{form.TestClose();}};
                        Application.Run(form);
                    }
                    return File.Exists(Path.Combine(output,"result.txt"))?0:1;
                }
                bool created;using(var mutex=new Mutex(true,@"Local\XiaoluToolbox_Independent",out created))using(var wake=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\XiaoluToolbox_Independent_Wake")){
                    if(!created){wake.Set();return 0;}Application.Run(new MainForm(wake));
                }
                return 0;
            }catch(Exception error){MessageBox.Show(error.Message,"小鹿的妙妙工具箱",MessageBoxButtons.OK,MessageBoxIcon.Error);return 2;}
        }
    }
}
