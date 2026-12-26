using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Reflection;
using System.Windows.Forms;
using System.Runtime.InteropServices;

[assembly:AssemblyTitle("小鹿的妙妙工具箱")]
[assembly:AssemblyProduct("小鹿的妙妙工具箱")]
[assembly:AssemblyVersion("7.5.9.0")]
[assembly:AssemblyInformationalVersion("7.5.9")]
namespace Xiaolu.Desktop {
    internal static class Program {
        [DllImport("user32.dll")]static extern bool SetProcessDPIAware();
        [DllImport("shell32.dll", CharSet=CharSet.Unicode, ExactSpelling=true)]
        static extern int SetCurrentProcessExplicitAppUserModelID(string appId);
        [STAThread]static int Main(string[] args){
            try{
                if(args.Length==3&&args[0]=="--subtitle-job")return SubtitleJobCommand.Run(args[1],args[2]);
                // Keep the portable EXE grouped independently of its versioned path.
                SetCurrentProcessExplicitAppUserModelID("Xiaolu.Toolbox.Desktop");
                SetProcessDPIAware();Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
                if(args.Length==3&&args[0]=="--editing-qa")return EditingQa.Run(args[1],args[2]);
                if(args.Length>1&&args[0]=="--workflow-self-test"){
                    string dir=Path.GetFullPath(args[1]);Directory.CreateDirectory(dir);
                    Settings.Folder=Path.Combine(dir,"settings");Settings.FilePath=Path.Combine(Settings.Folder,"设置.json");
                    using(var form=new MainForm(null,true)){int code=1;form.Shown+=async(s,e)=>{
                        try{await form.RunWorkflowReviewSmoke(dir,args.Length>2&&args[2]=="--screen");code=0;}
                        catch(Exception error){File.WriteAllText(Path.Combine(dir,"error.txt"),error.ToString());}
                        finally{form.TestClose();}
                    };Application.Run(form);return code;}
                }
                if(args.Length>1&&(args[0]=="--audio-stems-self-test"||args[0]=="--audio-stems-workbench")){
                    string folder=Path.GetFullPath(args[1]);Directory.CreateDirectory(folder);Settings.Folder=Path.Combine(folder,"settings");Settings.FilePath=Path.Combine(Settings.Folder,"设置.json");
                    File.Delete(Path.Combine(folder,"result.txt"));File.Delete(Path.Combine(folder,"error.txt"));
                    using(var form=new MainForm(null,true)){form.Shown+=(s,e)=>{
                        if(args[0]=="--audio-stems-workbench"){form.PrepareMediaFixture();var dialog=form.CreateAudioStemsDialog();dialog.Show(form);return;}
                        try{form.RunAudioStemsSmoke(folder,args.Length>2&&args[2]=="--skip-screen-capture");}catch(Exception error){File.WriteAllText(Path.Combine(folder,"error.txt"),error.ToString());}finally{form.TestClose();}
                    };Application.Run(form);}return args[0]=="--audio-stems-workbench"||File.Exists(Path.Combine(folder,"result.txt"))?0:1;
                }
                if(args.Length>1&&(args[0]=="--input-workbench"||args[0]=="--input-self-test")){
                    string folder=Path.GetFullPath(args[1]);Directory.CreateDirectory(folder);Settings.Folder=Path.Combine(folder,"settings");Settings.FilePath=Path.Combine(Settings.Folder,"设置.json");
                    if(args[0]=="--input-self-test"){File.Delete(Path.Combine(folder,"result.txt"));File.Delete(Path.Combine(folder,"error.txt"));}
                    using(var form=new MainForm(null,true)){form.Shown+=(s,e)=>{if(args[0]=="--input-workbench"){form.PrepareInputWorkbench();return;}try{form.CheckThemedInputs(folder);File.WriteAllText(Path.Combine(folder,"result.txt"),"PASS: five themes, multiline scroll, caret, selection, read-only, resize and short content");}catch(Exception error){File.WriteAllText(Path.Combine(folder,"error.txt"),error.ToString());}finally{form.TestClose();}};Application.Run(form);}return args[0]=="--input-workbench"||File.Exists(Path.Combine(folder,"result.txt"))?0:1;
                }
                if(args.Length==2&&args[0]=="--export-result"){
                    string path=Path.GetFullPath(args[1]);if(new FileInfo(path).Length>1048576)throw new IOException("导出结果文件过大。");
                    using(var dialog=ExportResultForm.Create(Data.Parse(File.ReadAllText(path,Encoding.UTF8)),Palette.Find(Settings.Load().Theme)))Application.Run(dialog);return 0;
                }
                if(args.Length>1&&(args[0]=="--media-self-test"||args[0]=="--media-workbench")){
                    string folder=Path.GetFullPath(args[1]);Directory.CreateDirectory(folder);Settings.Folder=Path.Combine(folder,"settings");Settings.FilePath=Path.Combine(Settings.Folder,"设置.json");
                    File.Delete(Path.Combine(folder,"result.txt"));File.Delete(Path.Combine(folder,"error.txt"));
                    using(var form=new MainForm(null,true)){form.Shown+=(s,e)=>{if(args[0]=="--media-workbench"){form.PrepareMediaFixture();WindowChrome.ShowWindow(form.Handle,5);if(args.Length>2&&args[2]=="--overlay"){var dialog=form.CreateVideoOverlayDialog();dialog.Show(form);}else if(args.Length>2&&args[2]=="--targets"){var dialog=form.CreateImportTargetsDialog();dialog.Show(form);}else if(args.Length>2&&args[2]=="--rates"){var dialog=form.CreateOverlayRateConfirmation(Data.Map("rateMismatch",Data.Map("name","53","path",@"D:\示例\cq-1.mov","sourceFps",30,"timelineFps",24),"completed",0));dialog.Show(form);}else form.PreviewNotification(true);return;}try{form.RunMediaSmoke(folder);}catch(Exception error){File.WriteAllText(Path.Combine(folder,"error.txt"),error.ToString());}finally{form.TestClose();}};Application.Run(form);}return args[0]=="--media-workbench"||File.Exists(Path.Combine(folder,"result.txt"))?0:1;
                }
#if RECORDING
                if(args.Length>1&&(args[0]=="--handoff-recording-self-test"||args[0]=="--recording-application-audio-self-test"||args[0]=="--recording-self-test"||args[0]=="--recording-workbench"||args[0]=="--recording-encoding-self-test"||args[0]=="--recording-preview-self-test"||args[0]=="--recording-lifecycle-self-test")){
                    string folder=Path.GetFullPath(args[1]);Directory.CreateDirectory(folder);Settings.Folder=Path.Combine(folder,"settings");Settings.FilePath=Path.Combine(Settings.Folder,"设置.json");
                    bool smoke=args[0]!="--recording-workbench",encodingSmoke=args[0]=="--recording-encoding-self-test";
                    if(smoke){File.Delete(Path.Combine(folder,"result.txt"));File.Delete(Path.Combine(folder,"error.txt"));}
                    Environment.SetEnvironmentVariable("XIAOLU_RECORDING_DIAGNOSTICS",folder);
                    if(String.IsNullOrEmpty(Environment.GetEnvironmentVariable("XIAOLU_OBS_ROOT")))Environment.SetEnvironmentVariable("XIAOLU_OBS_ROOT",Path.Combine(folder,"obs-runtime"));
                    using(var form=new MainForm(null,true)){
                        form.Shown+=async(s,e)=>{form.Navigate("录屏");if(!smoke){form.ShowRecordingWorkbench();return;}try{if(args[0]=="--handoff-recording-self-test")await form.RunHandoffRecordingSmoke(folder);else if(args[0]=="--recording-application-audio-self-test")await form.RunApplicationAudioSmoke(folder);else if(args[0]=="--recording-lifecycle-self-test")await form.RunLifecycleSmoke(folder);else if(args[0]=="--recording-preview-self-test")await form.RunPreviewSmoke(folder);else if(encodingSmoke)await form.RunEncodingSmoke(folder);else await form.RunRecordingSmoke(folder);}catch(Exception error){File.WriteAllText(Path.Combine(folder,"error.txt"),error.ToString());form.TestClose();}};
                        Application.Run(form);
                    }
                    return !smoke||File.Exists(Path.Combine(folder,"result.txt"))?0:1;
                }
#endif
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
                if(args.Length>1&&args[0]=="--xingjiang-self-test"){
                    string output=Path.GetFullPath(args[1]);Directory.CreateDirectory(output);Settings.Folder=Path.Combine(output,"settings");Settings.FilePath=Path.Combine(Settings.Folder,"设置.json");
                    File.Delete(Path.Combine(output,"result.txt"));File.Delete(Path.Combine(output,"error.txt"));
                    using(var form=new MainForm(null,true)){
                        form.Shown+=async(s,e)=>{try{await form.RunXingJiangSmoke(output);}catch(Exception error){File.WriteAllText(Path.Combine(output,"error.txt"),error.ToString());}finally{form.TestClose();}};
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
                        form.Shown+=async(s,e)=>{try{await form.RunUiSmoke(output,args.Length>2&&args[2]=="--skip-screen-capture");File.WriteAllText(Path.Combine(output,"result.txt"),"PASS: standalone pages, five themes, checkbox state, numeric sort, rename/copy live preview, management dialogs, project refresh and settings persistence");}catch(Exception error){File.WriteAllText(Path.Combine(output,"error.txt"),error.ToString());}finally{form.TestClose();}};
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
                string importPath=null,importCategory="";
                if(args.Length>0&&(args[0]=="--import-media"||args[0]=="--import-music"||args[0]=="--import-sfx")){if(args.Length!=2)throw new ArgumentException("每次只能添加一个素材文件。");importPath=ExplorerImport.Validate(args[1]);importCategory=args[0]=="--import-music"?"music":args[0]=="--import-sfx"?"sfx":"";}
                using(var mutex=new Mutex(false,InstanceHandoff.MutexName))using(var wake=new EventWaitHandle(false,EventResetMode.AutoReset,InstanceHandoff.WakeName)){
                    bool owned=InstanceHandoff.TryOwn(mutex);
                    if(!owned&&importPath!=null){ExplorerImport.Forward(importPath,importCategory);return 0;}
                    if(!owned)owned=InstanceHandoff.WaitForPrimary(mutex,wake);
                    if(!owned)return 0;
                    try{using(var form=new MainForm(wake))using(var handoff=new InstanceHandoff(form.RequestVersionExit)){form.EnableExplorerImport(importPath,importCategory);Application.Run(form);}}
                    finally{mutex.ReleaseMutex();}
                }
                return 0;
            }catch(Exception error){MessageBox.Show(error.Message,"小鹿的妙妙工具箱",MessageBoxButtons.OK,MessageBoxIcon.Error);return 2;}
        }
    }
}
