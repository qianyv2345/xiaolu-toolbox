using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Reflection;
using System.Windows.Forms;
using System.Runtime.InteropServices;

[assembly:AssemblyTitle("小鹿的妙妙工具箱")]
[assembly:AssemblyProduct("小鹿的妙妙工具箱")]
[assembly:AssemblyVersion("6.4.12.0")]
namespace Xiaolu.Desktop {
    internal static class Program {
        [DllImport("user32.dll")]static extern bool SetProcessDPIAware();
        [STAThread]static int Main(string[] args){
            try{
                SetProcessDPIAware();Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
#if RECORDING
                if(args.Length>1&&(args[0]=="--recording-application-audio-self-test"||args[0]=="--recording-self-test"||args[0]=="--recording-workbench"||args[0]=="--recording-encoding-self-test"||args[0]=="--recording-preview-self-test"||args[0]=="--recording-lifecycle-self-test")){
                    string folder=Path.GetFullPath(args[1]);Directory.CreateDirectory(folder);Settings.Folder=Path.Combine(folder,"settings");Settings.FilePath=Path.Combine(Settings.Folder,"设置.json");
                    bool smoke=args[0]!="--recording-workbench",encodingSmoke=args[0]=="--recording-encoding-self-test";
                    if(smoke){File.Delete(Path.Combine(folder,"result.txt"));File.Delete(Path.Combine(folder,"error.txt"));}
                    Environment.SetEnvironmentVariable("XIAOLU_RECORDING_DIAGNOSTICS",folder);
                    if(String.IsNullOrEmpty(Environment.GetEnvironmentVariable("XIAOLU_OBS_ROOT")))Environment.SetEnvironmentVariable("XIAOLU_OBS_ROOT",Path.Combine(folder,"obs-runtime"));
                    using(var form=new MainForm(null,true)){
                        form.Shown+=async(s,e)=>{form.Navigate("录屏");if(!smoke){form.ShowRecordingWorkbench();return;}try{if(args[0]=="--recording-application-audio-self-test")await form.RunApplicationAudioSmoke(folder);else if(args[0]=="--recording-lifecycle-self-test")await form.RunLifecycleSmoke(folder);else if(args[0]=="--recording-preview-self-test")await form.RunPreviewSmoke(folder);else if(encodingSmoke)await form.RunEncodingSmoke(folder);else await form.RunRecordingSmoke(folder);}catch(Exception error){File.WriteAllText(Path.Combine(folder,"error.txt"),error.ToString());form.TestClose();}};
                        Application.Run(form);
                    }
                    return !smoke||File.Exists(Path.Combine(folder,"result.txt"))?0:1;
                }
#endif
                if(args.Length>1&&args[0]=="--helios-workbench"){
                    string folder=Path.GetFullPath(args[1]);Settings.Folder=Path.Combine(folder,"settings");Settings.FilePath=Path.Combine(Settings.Folder,"设置.json");
                    using(var form=new MainForm(null,true)){if(args.Length>2&&args[2]=="--pair")form.PrepareHeliosPairTest(folder);form.Shown+=(s,e)=>{form.Navigate("Helios");form.BeginInvoke(new Action(()=>WindowChrome.ShowWindow(form.Handle,5)));};Application.Run(form);}return 0;
                }
                if(args.Length>1&&args[0]=="--jianying-workbench"){
                    string config=Path.GetFullPath(args[1]);Settings.Folder=Path.Combine(Path.GetDirectoryName(config),"workbench-settings");Settings.FilePath=Path.Combine(Settings.Folder,"设置.json");
                    using(var form=new MainForm(null,true)){
                        form.Shown+=(s,e)=>form.LoadJianyingWorkbench(Data.Parse(File.ReadAllText(config,Encoding.UTF8)));
                        Application.Run(form);
                    }
                    return 0;
                }
                if(args.Length>1&&args[0]=="--probe"){
                    using(var backend=new ResolveBackend(Settings.Load())){
                        try{var result=backend.Call("snapshot","").GetAwaiter().GetResult();File.WriteAllText(args[1],Data.Serialize(Data.Map("ok",true,"snapshot",result)),new UTF8Encoding(false));backend.Stop().GetAwaiter().GetResult();return 0;}
                        catch(Exception error){File.WriteAllText(args[1],Data.Serialize(Data.Map("ok",false,"error",error.ToString())),new UTF8Encoding(false));return 1;}
                    }
                }
                if(args.Length>1&&args[0]=="--folder-batch-smoke-test"){
                    string output=Path.GetFullPath(args[1]);Directory.CreateDirectory(output);Settings.Folder=Path.Combine(output,"settings");Settings.FilePath=Path.Combine(Settings.Folder,"设置.json");
                    File.Delete(Path.Combine(output,"result.txt"));File.Delete(Path.Combine(output,"error.txt"));
                    using(var form=new MainForm(null,true)){
                        form.Shown+=async(s,e)=>{try{await form.RunFolderBatchSmoke(output);}catch(Exception error){File.WriteAllText(Path.Combine(output,"error.txt"),error.ToString());}finally{form.TestClose();}};
                        Application.Run(form);
                    }
                    return File.Exists(Path.Combine(output,"result.txt"))?0:1;
                }
                if(args.Length>1&&args[0]=="--navigation-smoke-test"){
                    string output=Path.GetFullPath(args[1]);Directory.CreateDirectory(output);Settings.Folder=Path.Combine(output,"settings");Settings.FilePath=Path.Combine(Settings.Folder,"设置.json");
                    File.Delete(Path.Combine(output,"result.txt"));File.Delete(Path.Combine(output,"error.txt"));
                    using(var form=new MainForm(null,true)){
                        form.Shown+=async(s,e)=>{try{await form.RunNavigationSmoke(output);}catch(Exception error){File.WriteAllText(Path.Combine(output,"error.txt"),error.ToString());}finally{form.TestClose();}};
                        Application.Run(form);
                    }
                    return File.Exists(Path.Combine(output,"result.txt"))?0:1;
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
                if(args.Length>1&&args[0]=="--live-ui-smoke-test"){
                    string output=Path.GetFullPath(args[1]);Directory.CreateDirectory(output);Settings.Folder=Path.Combine(output,"settings");Settings.FilePath=Path.Combine(Settings.Folder,"设置.json");
                    File.Delete(Path.Combine(output,"result.txt"));File.Delete(Path.Combine(output,"error.txt"));
                    using(var form=new MainForm(null,true)){
                        form.Shown+=async(s,e)=>{try{await form.RunLiveReadOnlySmoke(output);if(args.Length>2&&args[2]=="--hold")await System.Threading.Tasks.Task.Delay(55000);File.WriteAllText(Path.Combine(output,"result.txt"),"PASS: independent native window connected and rendered the real project without modifying it");}catch(Exception error){File.WriteAllText(Path.Combine(output,"error.txt"),error.ToString());}finally{form.TestClose();}};
                        Application.Run(form);
                    }
                    return File.Exists(Path.Combine(output,"result.txt"))?0:1;
                }
                string importPath=null;
                if(args.Length>0&&args[0]=="--import-media"){if(args.Length!=2)throw new ArgumentException("每次只能添加一个素材文件。");importPath=ExplorerImport.Validate(args[1]);}
                bool created;using(var mutex=new Mutex(true,@"Local\XiaoluToolbox_Independent",out created))using(var wake=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\XiaoluToolbox_Independent_Wake")){
                    if(!created){if(importPath!=null)ExplorerImport.Forward(importPath);else wake.Set();return 0;}
                    using(var form=new MainForm(wake)){form.EnableExplorerImport(importPath);Application.Run(form);}
                }
                return 0;
            }catch(Exception error){MessageBox.Show(error.Message,"小鹿的妙妙工具箱",MessageBoxButtons.OK,MessageBoxIcon.Error);return 2;}
        }
    }
}
