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
        readonly Action<string,string> receive;
        readonly object gate=new object();
        readonly System.Collections.Generic.List<NamedPipeServerStream> pending=new System.Collections.Generic.List<NamedPipeServerStream>();bool disposed;
        internal ExplorerImport(Action<string> handler):this((path,kind)=>handler(path)){}
        internal ExplorerImport(Action<string,string> handler){receive=handler;foreach(bool categorized in new[]{false,true}){bool mode=categorized;var thread=new Thread(()=>Listen(mode)){IsBackground=true,Name="Explorer media import"};thread.Start();}}
        internal static string Category(string value){if(value==""||value=="music"||value=="sfx")return value;throw new ArgumentException("未知素材导入类型。");}
        internal static string Validate(string path){
            if(String.IsNullOrWhiteSpace(path)||!Path.IsPathRooted(path))throw new ArgumentException("请选择一个素材文件。");
            path=Path.GetFullPath(path);
            if(!File.Exists(path)||Directory.Exists(path))throw new ArgumentException("素材文件不存在或无法访问："+path);
            if(String.Equals(Path.GetExtension(path),".mp3",StringComparison.OrdinalIgnoreCase)){
                var header=new byte[12];int count;
                using(var input=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))count=input.Read(header,0,header.Length);
                if(count==12&&System.Text.Encoding.ASCII.GetString(header,4,4)=="ftyp"&&System.Text.Encoding.ASCII.GetString(header,8,4)=="M4A ")
                    throw new ArgumentException("文件扩展名为 .mp3，实际格式是 M4A。请将文件副本的扩展名改为 .m4a 后再导入；无需重复导入原文件。");
            }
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
        internal static void Forward(string path,string category=""){
            Category(category);
            using(var client=new NamedPipeClientStream(".",PipeName+(category==""?"":"_categorized_v2"),PipeDirection.InOut)){
                try{client.Connect(4000);}catch(TimeoutException){throw new InvalidOperationException("当前运行的工具箱尚不支持右键导入。请从托盘退出旧版，再启动新版重试。");}
                using(var writer=new BinaryWriter(client)){writer.Write(path);if(category!="")writer.Write(category);writer.Flush();
                    var ack=System.Threading.Tasks.Task.Factory.StartNew(()=>new BinaryReader(client).ReadBoolean());
                    if(!ack.Wait(4000)||!ack.Result)throw new IOException("工具箱未确认接收，请检查后重试。");}
            }
        }
        void Listen(bool categorized){
            while(true){
                NamedPipeServerStream listening=null;
                try{
                    var security=new PipeSecurity();security.SetAccessRuleProtection(true,false);security.AddAccessRule(new PipeAccessRule(WindowsIdentity.GetCurrent().User,PipeAccessRights.FullControl,AccessControlType.Allow));
                    using(var server=new NamedPipeServerStream(PipeName+(categorized?"_categorized_v2":""),PipeDirection.InOut,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous,4096,4096,security)){
                        listening=server;
                        lock(gate){if(disposed)return;pending.Add(server);}
                        server.WaitForConnection();
                        // Bound stalled clients so one incomplete request cannot block future imports.
                        var read=System.Threading.Tasks.Task.Factory.StartNew(()=>{var reader=new BinaryReader(server);string path=reader.ReadString(),kind=categorized?Category(reader.ReadString()):"";return Tuple.Create(path,kind);});
                        if(!read.Wait(3000))continue;
                        receive(read.Result.Item1,read.Result.Item2);
                        var reply=new BinaryWriter(server);reply.Write(true);reply.Flush();
                    }
                }catch(Exception){lock(gate){if(disposed)return;}}
                finally{lock(gate){pending.Remove(listening);}}
            }
        }
        public void Dispose(){lock(gate){disposed=true;foreach(var server in pending)server.Dispose();pending.Clear();}}
    }
}
