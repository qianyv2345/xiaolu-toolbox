using System;
using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;
using Microsoft.Win32;

namespace Xiaolu.Desktop {
    internal sealed class ExplorerImport : IDisposable {
        internal const string Verb = @"Software\Classes\*\shell\XiaoluToolbox.AddToResolve";
        internal static string PipeName { get { return "XiaoluToolbox_Import_v1_"+WindowsIdentity.GetCurrent().User.Value; } }
        readonly Action<string> receive;
        readonly object gate=new object();
        NamedPipeServerStream pending;bool disposed;
        internal ExplorerImport(Action<string> handler){receive=handler;var thread=new Thread(Listen){IsBackground=true,Name="Explorer media import"};thread.Start();}
        internal static string Validate(string path){
            if(String.IsNullOrWhiteSpace(path)||!Path.IsPathRooted(path))throw new ArgumentException("请选择一个素材文件。");
            path=Path.GetFullPath(path);
            if(!File.Exists(path)||Directory.Exists(path))throw new ArgumentException("素材文件不存在或无法访问："+path);
            return path;
        }
        internal static void Register(string executable,string verb=Verb){
            using(var key=Registry.CurrentUser.CreateSubKey(verb)){
                key.SetValue("","添加到达芬奇");key.SetValue("Icon","\""+executable+"\",0");key.SetValue("MultiSelectModel","Single");
                key.SetValue("AppliesTo","System.Kind:=video OR System.Kind:=music OR System.Kind:=picture");
                using(var command=key.CreateSubKey("command"))command.SetValue("","\""+executable+"\" --import-media \"%1\"");
            }
        }
        internal static void Unregister(string verb=Verb){Registry.CurrentUser.DeleteSubKeyTree(verb,false);}
        internal static void Forward(string path){
            using(var client=new NamedPipeClientStream(".",PipeName,PipeDirection.InOut)){
                try{client.Connect(4000);}catch(TimeoutException){throw new InvalidOperationException("当前运行的工具箱尚不支持右键导入。请从托盘退出旧版，再启动新版重试。");}
                using(var writer=new BinaryWriter(client)){writer.Write(path);writer.Flush();
                    var ack=System.Threading.Tasks.Task.Factory.StartNew(()=>new BinaryReader(client).ReadBoolean());
                    if(!ack.Wait(4000)||!ack.Result)throw new IOException("工具箱未确认接收，请检查后重试。");}
            }
        }
        void Listen(){
            while(true){
                try{
                    var security=new PipeSecurity();security.SetAccessRuleProtection(true,false);security.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User,PipeAccessRights.FullControl,AccessControlType.Allow));
                    using(var server=new NamedPipeServerStream(PipeName,PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous,4096,4096,security)){
                        lock(gate){if(disposed)return;pending=server;}
                        server.WaitForConnection();
                        // Bound stalled clients so one incomplete request cannot block future imports.
                        var read=System.Threading.Tasks.Task.Factory.StartNew(()=>new BinaryReader(server).ReadString());
                        if(!read.Wait(3000))continue;
                        receive(read.Result);var reply=new BinaryWriter(server);reply.Write(true);reply.Flush();
                    }
                }catch(Exception){lock(gate){if(disposed)return;}}
                finally{lock(gate){pending=null;}}
            }
        }
        public void Dispose(){lock(gate){disposed=true;if(pending!=null)pending.Dispose();}}
    }
}
