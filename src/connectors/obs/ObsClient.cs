using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xiaolu.Desktop;

namespace Xiaolu.Obs {
    internal sealed class ObsException:InvalidOperationException {
        internal readonly string Code;
        internal ObsException(string message):base(message){Code="";}
        internal ObsException(string message,string code):base(message){Code=code??"";}
    }
    // 只做协议层：握手、鉴权、请求响应、事件。不启动进程，不碰文件。
    internal sealed class ObsClient:IDisposable {
        const int RequestTimeout=10000;
        readonly Dictionary<string,TaskCompletionSource<Dictionary<string,object>>> pending=new Dictionary<string,TaskCompletionSource<Dictionary<string,object>>>();
        readonly object gate=new object();
        // ClientWebSocket 同一时刻只允许一个 Send 未完成，并发请求必须排队。
        readonly SemaphoreSlim sendLock=new SemaphoreSlim(1,1);
        WebSocket socket;CancellationTokenSource lifetime;int counter,generation;
        internal string StudioVersion="",WebSocketVersion="";internal int RpcVersion=1;
        internal event Action<string,object> EventReceived;
        internal event Action<string> Closed;
        // 诊断用：设置后每次请求都会回调类型名（XIAOLU_OBS_DEBUG=1 时由界面写入运行日志）。
        internal Action<string> Trace;
        internal bool Connected{get{var value=socket;return value!=null&&value.State==WebSocketState.Open;}}

        internal async Task ConnectAsync(string host,int port,string password,int timeoutMs){
            Reset();
            var client=new ClientWebSocket();client.Options.KeepAliveInterval=TimeSpan.FromSeconds(10);
            var source=new CancellationTokenSource();int version;
            lock(gate){socket=client;lifetime=source;version=generation;}
            try{
                using(var attempt=CancellationTokenSource.CreateLinkedTokenSource(source.Token)){
                    attempt.CancelAfter(timeoutMs);
                    await client.ConnectAsync(new Uri("ws://"+host+":"+port+"/"),attempt.Token);
                    string helloText=await ReceiveTextAsync(client,attempt.Token);
                    if(helloText==null)throw new ObsException("OBS 未返回握手信息。");
                    var hello=Data.Obj(Data.Parse(helloText));
                    if(Data.Number(hello,"op")!=0)throw new ObsException("OBS 握手消息格式不正确。");
                    var info=Data.Obj(Data.Get(hello,"d"));
                    StudioVersion=Data.Text(info,"obsStudioVersion");WebSocketVersion=Data.Text(info,"obsWebSocketVersion");
                    RpcVersion=Math.Min(1,Math.Max(1,Data.Number(info,"rpcVersion",1)));
                    var identity=new Dictionary<string,object>();identity["rpcVersion"]=RpcVersion;
                    var authentication=Data.Obj(Data.Get(info,"authentication"));
                    string salt=Data.Text(authentication,"salt");
                    if(!String.IsNullOrEmpty(salt))identity["authentication"]=Authenticate(password,salt,Data.Text(authentication,"challenge"));
                    await SendTextAsync(client,Data.Serialize(Data.Map("op",1,"d",identity)),attempt.Token);
                    string identifiedText=await ReceiveTextAsync(client,attempt.Token);
                    if(identifiedText==null)throw new ObsException("OBS 拒绝了连接：端口可能被其他 OBS 实例占用，或密码不匹配。");
                    if(Data.Number(Data.Obj(Data.Parse(identifiedText)),"op")!=2)throw new ObsException("OBS 拒绝了连接：端口可能被其他 OBS 实例占用，或密码不匹配。");
                }
                if(!IsCurrent(client,version))throw new ObsException("OBS 连接已被替换。");
                ReceiveLoopAsync(client,version,source.Token);
            }catch(Exception error){
                ResetConnection(client,version);
                if(error is ObsException)throw;
                throw new ObsException("无法连接 OBS："+error.Message);
            }
        }
        // 端口和密码正确但服务端未开启时，这里给出可读的失败原因。
        internal static string Authenticate(string password,string salt,string challenge){return Hash(Hash(password+salt)+challenge);}
        static string Hash(string value){using(var sha=SHA256.Create())return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(value)));}

        internal async Task<Dictionary<string,object>> RequestAsync(string type,object data,int timeoutMs=RequestTimeout){
            string id=Interlocked.Increment(ref counter).ToString();
            var completion=new TaskCompletionSource<Dictionary<string,object>>(TaskCreationOptions.RunContinuationsAsynchronously);
            WebSocket connection;CancellationToken token;
            lock(gate){
                connection=socket;
                if(connection==null||connection.State!=WebSocketState.Open||lifetime==null)throw new ObsException("OBS 尚未连接。");
                token=lifetime.Token;pending[id]=completion;
            }
            var request=new Dictionary<string,object>();request["requestType"]=type;request["requestId"]=id;if(data!=null)request["requestData"]=data;
            var watch=Stopwatch.StartNew();if(Trace!=null&&type!="GetSourceScreenshot"&&type!="GetRecordStatus")Trace("REQUEST "+type);
            try{await SendTextAsync(connection,Data.Serialize(Data.Map("op",6,"d",request)),token);}
            catch(Exception error){lock(gate)pending.Remove(id);throw new ObsException("向 OBS 发送请求失败："+error.Message);}
            Task finished;
            using(var delayCts=CancellationTokenSource.CreateLinkedTokenSource(token)){
                finished=await Task.WhenAny(completion.Task,Task.Delay(timeoutMs,delayCts.Token));
                delayCts.Cancel();
            }
            if(finished!=completion.Task){
                lock(gate)pending.Remove(id);
                if(token.IsCancellationRequested)throw new ObsException("OBS 连接已关闭。");
                throw new ObsException("OBS 请求超时："+type);
            }
            try{var response=await completion.Task;if(Trace!=null&&type!="GetSourceScreenshot"&&type!="GetRecordStatus")Trace("RESPONSE "+type+" ms="+watch.ElapsedMilliseconds);return response;}
            catch(Exception error){if(Trace!=null)Trace("FAILED "+type+" ms="+watch.ElapsedMilliseconds+" "+error.Message);throw;}
        }

        async Task SendTextAsync(WebSocket client,string text,CancellationToken token){
            byte[] bytes=Encoding.UTF8.GetBytes(text);
            await sendLock.WaitAsync(token);
            try{await client.SendAsync(new ArraySegment<byte>(bytes),WebSocketMessageType.Text,true,token);}
            finally{sendLock.Release();}
        }
        async Task<string> ReceiveTextAsync(WebSocket client,CancellationToken token){
            var buffer=new byte[16384];using(var collected=new MemoryStream()){
            while(true){
                var result=await client.ReceiveAsync(new ArraySegment<byte>(buffer),token);
                if(result.MessageType==WebSocketMessageType.Close)return null;
                if(result.Count>0)collected.Write(buffer,0,result.Count);
                if(collected.Length>32*1024*1024)throw new ObsException("OBS 消息超过大小限制。");
                if(result.EndOfMessage)break;
            }
            return Encoding.UTF8.GetString(collected.ToArray());
            }
        }
        // 重连后旧接收操作仍可能完成；固定连接与代次，避免把旧消息/关闭回调交给新会话。
        bool IsCurrent(WebSocket connection,int version){lock(gate)return socket==connection&&generation==version;}
        async void ReceiveLoopAsync(WebSocket connection,int version,CancellationToken token){
            string reason="OBS 连接已断开。";
            try{
                while(!token.IsCancellationRequested){
                    string text=await ReceiveTextAsync(connection,token);
                    if(text==null){reason="OBS 已关闭连接。";break;}
                    Dispatch(Data.Obj(Data.Parse(text)),connection,version);
                }
            }catch(Exception error){if(!token.IsCancellationRequested)reason="OBS 连接中断："+error.Message;}
            TaskCompletionSource<Dictionary<string,object>>[] waiting=null;Action<string> closedHandler=null;
            lock(gate){
                if(socket!=connection||generation!=version||token.IsCancellationRequested)return;
                waiting=TakeAllPendingLocked();
                closedHandler=Closed;
            }
            NotifyFailed(waiting,reason);
            if(closedHandler!=null)closedHandler(reason);
        }
        void Dispatch(Dictionary<string,object> message,WebSocket connection,int version){
            TaskCompletionSource<Dictionary<string,object>> completion=null;bool okResult=false;Dictionary<string,object> responseData=null;ObsException responseError=null;
            Action<string,object> eventHandler=null;string eventType=null;object eventData=null;
            lock(gate){
                if(socket!=connection||generation!=version)return;
                int operation=Data.Number(message,"op");var body=Data.Obj(Data.Get(message,"d"));
                if(operation==7){
                    string id=Data.Text(body,"requestId");
                    if(!pending.TryGetValue(id,out completion))return;pending.Remove(id);
                    var status=Data.Obj(Data.Get(body,"requestStatus"));
                    okResult=Data.Bool(status,"result");
                    if(okResult)responseData=Data.Obj(Data.Get(body,"responseData"));
                    else responseError=new ObsException(Describe(status),Data.Text(status,"code"));
                }else if(operation==5){
                    eventHandler=EventReceived;
                    if(eventHandler!=null){eventType=Data.Text(body,"eventType");eventData=Data.Get(body,"eventData");}
                }
            }
            if(completion!=null){
                if(okResult)completion.TrySetResult(responseData);
                else completion.TrySetException(responseError);
            }else if(eventHandler!=null){
                eventHandler(eventType,eventData);
            }
        }
        static string Describe(Dictionary<string,object> status){
            string comment=Data.Text(status,"comment");string code=Data.Text(status,"code");
            if(String.IsNullOrEmpty(comment))comment="OBS 拒绝了本次操作";
            return String.IsNullOrEmpty(code)?comment:comment+"（代码 "+code+"）";
        }
        TaskCompletionSource<Dictionary<string,object>>[] TakeAllPendingLocked(){
            var waiting=new TaskCompletionSource<Dictionary<string,object>>[pending.Count];
            pending.Values.CopyTo(waiting,0);pending.Clear();
            return waiting;
        }
        static void NotifyFailed(TaskCompletionSource<Dictionary<string,object>>[] waiting,string reason){
            if(waiting==null)return;
            foreach(var item in waiting)item.TrySetException(new ObsException(reason));
        }
        void ResetConnection(WebSocket connection,int version){
            CancellationTokenSource source;WebSocket client;TaskCompletionSource<Dictionary<string,object>>[] waiting;
            lock(gate){
                if(connection!=null&&(socket!=connection||generation!=version))return;
                generation++;source=lifetime;lifetime=null;client=socket;socket=null;
                waiting=TakeAllPendingLocked();
            }
            NotifyFailed(waiting,"OBS 连接已关闭。");
            if(source!=null){try{source.Cancel();}catch{}source.Dispose();}
            if(client!=null){try{client.Abort();}catch{}client.Dispose();}
        }
        internal void Reset(){ResetConnection(null,0);}
        public void Dispose(){Reset();}
    }
}
