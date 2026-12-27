using System;
using System.IO;
using System.Drawing;
using System.Diagnostics;
using System.Reflection;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xiaolu.Desktop;
[assembly:AssemblyProduct("小鹿的妙妙工具箱")]
#if OLD
[assembly:AssemblyVersion("1.0.0.0")]
#else
[assembly:AssemblyVersion("2.0.0.0")]
#endif
internal static class InstanceHandoffSpec {
    static int checks;
    static void Check(bool value,string reason){checks++;if(!value)throw new Exception(reason);}
    static void Set(MainForm form, string name, bool value) {
        const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
        var property = typeof(MainForm).GetProperty(name, flags);
        if (property != null) property.SetValue(form, value, null);
        else typeof(MainForm).GetField(name, flags).SetValue(form, value);
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool PrintWindow(IntPtr handle, IntPtr dc, int flags);
    static HandoffReply Request(MainForm form){var result=Task.Run(()=>form.RequestVersionExit());var clock=Stopwatch.StartNew();while(!result.IsCompleted){Application.DoEvents();Thread.Sleep(5);Check(clock.ElapsedMilliseconds<4000,"UI request completes");}return result.Result;}
    [STAThread]static int Main(string[] args){
        try{
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            string root=Path.GetFullPath(args[1]);Directory.CreateDirectory(root);Settings.Folder=Path.Combine(root,"settings");Settings.FilePath=Path.Combine(Settings.Folder,"设置.json");
            if(args[0]=="request"){Console.WriteLine(InstanceHandoff.Request(args[3]=="replace",args[2]));return 0;}
            if(args[0]=="host"||args[0]=="upgrade"||args[0]=="cancel-upgrade"){
                string pipe=args[2],mutexName=args[3];bool primary=false;
                using(var mutex=new Mutex(false,mutexName))using(var wake=new EventWaitHandle(false,EventResetMode.AutoReset)){
                    primary=InstanceHandoff.TryOwn(mutex);
                    if(!primary&&args[0]!="host")using(var cancel=new System.Windows.Forms.Timer{Interval=100}){
                        if(args[0]=="cancel-upgrade"){cancel.Tick+=(s,e)=>{foreach(Form dialog in Application.OpenForms){var button=dialog.Controls.Find("HandoffCancel",true).OfType<Button>().FirstOrDefault();if(button!=null&&button.Enabled){button.PerformClick();break;}}};cancel.Start();}
                        primary=InstanceHandoff.WaitForPrimary(mutex,wake,pipe);
                    }
                    if(!primary){File.WriteAllText(Path.Combine(root,"secondary"),"wake");return 0;}
                    try{using(var form=new MainForm(wake,true))using(var server=new InstanceHandoff(form.RequestVersionExit,pipe))using(var timer=new System.Windows.Forms.Timer{Interval=100}){
                        if(args.Length>4&&args[4]=="busy")Set(form,"busy",true);
                        form.Shown+=(s,e)=>File.WriteAllText(Path.Combine(root,"ready"),Process.GetCurrentProcess().Id.ToString());
                        timer.Tick+=(s,e)=>{if(File.Exists(Path.Combine(root,"release")))Set(form,"busy",false);if(File.Exists(Path.Combine(root,"finish")))form.TestClose();};timer.Start();
                        Application.Run(form);File.WriteAllText(Path.Combine(root,"normal-exit"),"graceful");
                    }}finally{mutex.ReleaseMutex();}
                }
                return 0;
            }
            Check(!InstanceHandoff.IsUpgrade(new Version(2,0),new Version(1,0)),"older executable cannot replace newer");
            Check(!InstanceHandoff.IsUpgrade(new Version(2,0),new Version(2,0)),"same version activates existing");
            Check(InstanceHandoff.IsUpgrade(new Version(1,0),new Version(2,0)),"higher version may request handoff");
            using(var mutex=new Mutex(false,@"Local\HandoffMutexSpec_"+Guid.NewGuid().ToString("N"))){Check(InstanceHandoff.TryOwn(mutex),"fresh primary acquired");mutex.ReleaseMutex();}
            foreach(var flag in new[]{"busy","polling","jianyingRunning","batchRunning","exitInProgress"}){
                using(var form=new MainForm(null,true)){form.Show();Set(form,flag,true);Check(Request(form)==HandoffReply.Busy&&!form.IsDisposed,"busy state retained: "+flag);Set(form,flag,false);form.TestClose();}
            }
            using(var form=new MainForm(null,true)){
                form.Show();var request=Task.Run(()=>form.RequestVersionExit());Thread.Sleep(1750);
                Check(request.Result==HandoffReply.Busy,"unresponsive UI request times out without accepting");Application.DoEvents();
                Check(!form.IsDisposed&&!(bool)typeof(MainForm).GetField("upgradeExitRequested",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form),"expired UI callback cannot cause a late exit");form.TestClose();
            }
            using(var form=new MainForm(null,true)){
                form.Show();Set(form,"upgradeExitFailed",true);Check(Request(form)==HandoffReply.Failed,"save failure is reported");
                Check(Request(form)==HandoffReply.Accepted,"next request may retry after failure");
                Application.DoEvents();Check(form.IsDisposed,"accepted handoff follows normal MainForm exit");
            }
            foreach(var palette in Palette.All)using(var dialog=InstanceHandoff.CreateWaitingForm(palette)){
                dialog.Show();Application.DoEvents();dialog.Size=dialog.MinimumSize;Application.DoEvents();
                var cancel=dialog.Controls.Find("HandoffCancel",true)[0];
                Check(cancel.Right<=cancel.Parent.ClientSize.Width&&cancel.Bottom<=cancel.Parent.ClientSize.Height,"minimum wait dialog fits cancel: "+palette.Name);
                Check(dialog.BackColor==palette.Background,"wait dialog follows theme: "+palette.Name);
                using(var bitmap=new Bitmap(dialog.Width,dialog.Height)){dialog.DrawToBitmap(bitmap,dialog.ClientRectangle);bitmap.Save(Path.Combine(root,"wait-"+palette.Name+".png"));}
                if(palette.Name=="浅樱粉"||palette.Name=="曜石黑"||palette.Name=="纯净白"){
                    Application.DoEvents();
                    dialog.Refresh();
                    using (var bitmap = new Bitmap(dialog.Width, dialog.Height)) {
                        using (var graphics = Graphics.FromImage(bitmap)) {
                            var dc = graphics.GetHdc();
                            try { Check(PrintWindow(dialog.Handle, dc, 2), "render only the test dialog"); }
                            finally { graphics.ReleaseHdc(dc); }
                        }
                        bitmap.Save(Path.Combine(root, "screen-" + palette.Name + ".png"));
                    }
                }
                dialog.Close();
            }
            Console.WriteLine("PASS "+checks+" instance policy, UI task gates and five-theme wait dialog checks");return 0;
        }catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
}
