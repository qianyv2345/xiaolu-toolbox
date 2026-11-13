using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal enum HandoffReply { Unavailable=0,Ready=1,Busy=2,Accepted=3,Failed=4,Wake=5,Denied=6 }
    // Local, current-user IPC. Neither a title match nor a supplied version is
    // authority to exit: both peers inspect the actual connected process.
    internal sealed class InstanceHandoff:IDisposable {
        internal const string MutexName=@"Local\XiaoluToolbox_Independent";
        internal const string WakeName=@"Local\XiaoluToolbox_Independent_Wake";
        internal static string PipeName {get{return "XiaoluToolbox_Handoff_v1_"+WindowsIdentity.GetCurrent().User.Value+"_"+Process.GetCurrentProcess().SessionId;}}
        [DllImport("kernel32.dll",SetLastError=true)]static extern bool GetNamedPipeClientProcessId(IntPtr pipe,out uint pid);
        [DllImport("kernel32.dll",SetLastError=true)]static extern bool GetNamedPipeServerProcessId(IntPtr pipe,out uint pid);
        readonly string name;readonly Version version;readonly Func<HandoffReply> replace;
        readonly object gate=new object();NamedPipeServerStream pending;bool disposed;
        internal InstanceHandoff(Func<HandoffReply> request,string pipeName=null){
            name=pipeName??PipeName;version=typeof(InstanceHandoff).Assembly.GetName().Version;replace=request;
            new Thread(Listen){IsBackground=true,Name="Toolbox version handoff"}.Start();
        }
        internal static bool IsUpgrade(Version running,Version incoming){return running!=null&&incoming!=null&&incoming.CompareTo(running)>0;}
        static Version PeerVersion(uint pid){
            using(var peer=Process.GetProcessById(checked((int)pid))){
                if(peer.SessionId!=Process.GetCurrentProcess().SessionId)throw new IOException("工具箱不在当前会话。");
                var info=FileVersionInfo.GetVersionInfo(peer.MainModule.FileName);
                Version value;if(info.ProductName!="小鹿的妙妙工具箱"||!Version.TryParse(info.FileVersion,out value))throw new IOException("无法验证工具箱进程。");
                return value;
            }
        }
        internal static bool TryOwn(Mutex mutex){try{return mutex.WaitOne(0);}catch(AbandonedMutexException){return true;}}
        internal static HandoffReply Request(bool apply,string pipeName=null){
            using(var pipe=new NamedPipeClientStream(".",pipeName??PipeName,PipeDirection.InOut,PipeOptions.Asynchronous)){
                try{
                    pipe.Connect(500);uint pid;
                    if(!GetNamedPipeServerProcessId(pipe.SafePipeHandle.DangerousGetHandle(),out pid))return HandoffReply.Denied;
                    var old=PeerVersion(pid);var own=typeof(InstanceHandoff).Assembly.GetName().Version;
                    var writer=new BinaryWriter(pipe);writer.Write(apply&&IsUpgrade(old,own)?2:1);writer.Flush();
                    var read=Task.Run(()=>new BinaryReader(pipe).ReadInt32());
                    if(!read.Wait(2500))return HandoffReply.Unavailable;
                    int code=read.Result;if(code<1||code>6)return HandoffReply.Denied;
                    var reply=(HandoffReply)code;
                    if(!IsUpgrade(old,own))return HandoffReply.Wake;
                    return reply;
                }catch(UnauthorizedAccessException){return HandoffReply.Denied;}
                catch{return HandoffReply.Unavailable;}
            }
        }
        void Listen(){
            while(true){
                try{
                    var acl=new PipeSecurity();acl.SetAccessRuleProtection(true,false);
                    acl.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User,PipeAccessRights.FullControl,AccessControlType.Allow));
                    using(var pipe=new NamedPipeServerStream(name,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous,1024,1024,acl)){
                        lock(gate){if(disposed)return;pending=pipe;}pipe.WaitForConnection();uint pid;
                        HandoffReply result=HandoffReply.Denied;
                        if(GetNamedPipeClientProcessId(pipe.SafePipeHandle.DangerousGetHandle(),out pid)){
                            Version incoming=PeerVersion(pid);
                            var read=Task.Run(()=>new BinaryReader(pipe).ReadInt32());
                            if(!read.Wait(2000))continue;
                            int command=read.Result;
                            if(command==1||command==2)result=!IsUpgrade(version,incoming)?HandoffReply.Wake:command==1?HandoffReply.Ready:replace();
                        }
                        var writer=new BinaryWriter(pipe);writer.Write((int)result);writer.Flush();
                    }
                }catch{lock(gate){if(disposed)return;}Thread.Sleep(100);}
                finally{lock(gate){pending=null;}}
            }
        }
        public void Dispose(){lock(gate){disposed=true;if(pending!=null)pending.Dispose();}}

        internal static Form CreateWaitingForm(Palette palette){
            var dialog=new ThemedForm{Text="正在切换工具箱版本",Font=new Font("Microsoft YaHei UI",10),
                Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath),StartPosition=FormStartPosition.CenterScreen,
                Size=new Size(600,260),MinimumSize=new Size(500,240),MinimizeBox=false,MaximizeBox=false};
            var area=Screen.FromPoint(Cursor.Position).WorkingArea;dialog.MaximumSize=area.Size;
            var layout=UI.Stack(dialog,0,42,48);
            layout.Controls.Add(new Label{Name="HandoffStatus",Text="正在联系旧版本……",Dock=DockStyle.Fill,UseMnemonic=false,Padding=new Padding(0,8,0,0)},0,0);
            layout.Controls.Add(new SoftProgressBar{Name="HandoffProgress",Dock=DockStyle.Fill,Style=ProgressBarStyle.Marquee},0,1);
            var cancel=UI.Button("取消切换",null,120);cancel.Name="HandoffCancel";layout.Controls.Add(UI.Row(cancel),0,2);
            palette.Apply(dialog);dialog.ApplyWindowTheme(palette);return dialog;
        }
        internal static bool WaitForPrimary(Mutex mutex,EventWaitHandle wake,string pipeName=null){
            if(TryOwn(mutex))return true;
            // A just-started primary may still be constructing its window/pipe.
            var startup=Stopwatch.StartNew();HandoffReply first;
            do{
                if(TryOwn(mutex))return true;
                first=Request(false,pipeName);if(first!=HandoffReply.Unavailable)break;
                Thread.Sleep(100);
            }while(startup.ElapsedMilliseconds<3000);
            if(first==HandoffReply.Wake){wake.Set();return false;}
            if(TryOwn(mutex))return true;
            if(first==HandoffReply.Unavailable){
                wake.Set();MessageBox.Show("当前旧版还不支持自动交接，请从托盘退出旧版后再打开本版本。\n这是首次升级所需的操作；安装本版本后，后续新版将自动切换。","切换工具箱版本",MessageBoxButtons.OK,MessageBoxIcon.Information);return false;
            }
            if(first==HandoffReply.Denied){MessageBox.Show("无法验证旧版工具箱，请从托盘退出旧版后重试。","切换工具箱版本");return false;}
            bool owned=false,finished=false,cancelled=false,accepted=false,activated=false,inFlight=false;
            using(var dialog=CreateWaitingForm(Palette.Find(Settings.Load().Theme))){
                var status=(Label)dialog.Controls.Find("HandoffStatus",true)[0];
                var cancel=(Button)dialog.Controls.Find("HandoffCancel",true)[0];
                cancel.Click+=(s,e)=>{cancelled=true;};
                dialog.FormClosing+=(s,e)=>{if(!finished){if(!accepted&&!inFlight&&cancel.Enabled)cancelled=true;e.Cancel=true;}};
                dialog.Shown+=async(s,e)=>{
                    var elapsed=Stopwatch.StartNew();string error=null;
                    try{
                        while(elapsed.ElapsedMilliseconds<90000){
                            if(TryOwn(mutex)){owned=true;break;}
                            if(cancelled&&!accepted)break;
                            // Finish an in-flight request before honoring cancel:
                            // it may already have been accepted by the old process.
                            cancel.Enabled=false;inFlight=true;
                            HandoffReply reply;
                            try{reply=await Task.Run(()=>Request(true,pipeName));}finally{inFlight=false;}
                            if(reply==HandoffReply.Accepted){accepted=true;cancel.Enabled=false;status.Text="旧版正在保存录屏并退出，完成后自动打开新版……";}
                            else if(reply==HandoffReply.Busy){cancel.Enabled=!accepted;status.Text="旧版正在执行任务，完成后将自动切换。可取消本次等待。";}
                            else if(reply==HandoffReply.Unavailable)status.Text="正在确认旧版是否已完成退出……";
                            else if(reply==HandoffReply.Failed){error="旧版尚未完成保存，已保留旧版运行；请查看旧版提示后重试。";break;}
                            else if(reply==HandoffReply.Wake){wake.Set();activated=true;break;}
                            else if(reply==HandoffReply.Denied){error="无法验证运行中的工具箱，本次未切换。";break;}
                            await Task.Delay(400);
                        }
                        if(!owned&&!cancelled&&!activated&&error==null)error="旧版仍未退出，本次没有启动第二个工具箱。请待原任务或保存完成后重新打开新版。";
                    }finally{finished=true;dialog.Close();}
                    if(error!=null)MessageBox.Show(error,"切换工具箱版本",MessageBoxButtons.OK,MessageBoxIcon.Information);
                };
                Application.Run(dialog);
            }
            return owned;
        }
    }
}
