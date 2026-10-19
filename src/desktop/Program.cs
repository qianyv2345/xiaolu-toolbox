using System;
using System.IO;
using System.Text;
using System.Threading;
using System.Reflection;
using System.Windows.Forms;
using System.Runtime.InteropServices;

[assembly:AssemblyTitle("小鹿的妙妙工具箱")]
[assembly:AssemblyProduct("小鹿的妙妙工具箱")]
[assembly:AssemblyVersion("6.1.6.0")]
namespace Xiaolu.Desktop {
    internal static class Program {
        [DllImport("user32.dll")]static extern bool SetProcessDPIAware();
        [STAThread]static int Main(string[] args){
            try{
                SetProcessDPIAware();Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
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
                bool created;using(var mutex=new Mutex(true,@"Local\XiaoluToolbox_Independent",out created))using(var wake=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\XiaoluToolbox_Independent_Wake")){
                    if(!created){wake.Set();return 0;}Application.Run(new MainForm(wake));
                }
                return 0;
            }catch(Exception error){MessageBox.Show(error.Message,"小鹿的妙妙工具箱",MessageBoxButtons.OK,MessageBoxIcon.Error);return 2;}
        }
    }
}
