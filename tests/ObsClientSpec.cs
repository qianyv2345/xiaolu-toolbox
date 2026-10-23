using System;
using System.Collections.Generic;
using System.Net.WebSockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xiaolu.Desktop;
using Xiaolu.Obs;

internal static class ObsClientSpec {
    static int checks;
    static void Check(bool value,string name){if(!value)throw new Exception(name);checks++;}
    const BindingFlags Private=BindingFlags.Instance|BindingFlags.NonPublic;
    static void Set(ObsClient client,string field,object value){typeof(ObsClient).GetField(field,Private).SetValue(client,value);}
    static void Attach(ObsClient client,DelayedSocket socket){
        var source=new CancellationTokenSource();Set(client,"socket",socket);Set(client,"lifetime",source);
        int version=(int)typeof(ObsClient).GetField("generation",Private).GetValue(client);
        typeof(ObsClient).GetMethod("ReceiveLoopAsync",Private).Invoke(client,new object[]{socket,version,source.Token});
    }
    static async Task ExpectFailure(Task task,string name){
        Check(await Task.WhenAny(task,Task.Delay(1000))==task,name+" completes promptly");
        try{await task;throw new Exception(name+" unexpectedly succeeded");}catch(ObsException){checks++;}
    }
    static async Task Scenario(bool lateClose){
        using(var client=new ObsClient()){
            var old=new DelayedSocket();Attach(client,old);int events=0,closed=0;
            client.EventReceived+=(type,data)=>events++;client.Closed+=reason=>closed++;
            var abandoned=client.RequestAsync("OldRequest",null);client.Reset();
            await ExpectFailure(abandoned,"reset fails old request");
            var current=new DelayedSocket();Attach(client,current);
            var pending=client.RequestAsync("NewRequest",null);
            if(lateClose)old.Deliver(null);else old.Deliver(Data.Serialize(Data.Map("op",5,"d",Data.Map("eventType","StaleEvent","eventData",Data.Map()))));
            await Task.Delay(40);
            Check(!pending.IsCompleted,"late old callback preserves new pending request");
            Check(events==0&&closed==0,"late old callback emits no event or disconnect");
            Check(client.Connected,"new connection stays available");
            current.Deliver(Data.Serialize(Data.Map("op",7,"d",Data.Map("requestId",current.RequestId,"requestStatus",Data.Map("result",true),"responseData",Data.Map("value","new")))));
            Check(await Task.WhenAny(pending,Task.Delay(1000))==pending,"current response delivered");
            Check(Data.Text(await pending,"value")=="new","current response is intact");
            current.Deliver(Data.Serialize(Data.Map("op",5,"d",Data.Map("eventType","CurrentEvent","eventData",Data.Map()))));
            await Task.Delay(20);Check(events==1,"current events remain functional");
            var interrupted=client.RequestAsync("PendingAtClose",null);current.Deliver(null);
            await ExpectFailure(interrupted,"current close fails its request");
            Check(closed==1,"current close reported once");
        }
    }
    static int Main(){try{Scenario(true).GetAwaiter().GetResult();Scenario(false).GetAwaiter().GetResult();Console.WriteLine("PASS "+checks+" OBS connection isolation checks (in-memory sockets; no recording)");return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}

    // Deliberately allows a receive to finish after Abort/Dispose, like an already queued callback.
    sealed class DelayedSocket:WebSocket {
        readonly Queue<string> queued=new Queue<string>();readonly object gate=new object();
        TaskCompletionSource<string> waiter;WebSocketState state=WebSocketState.Open;
        internal string RequestId;
        internal void Deliver(string text){TaskCompletionSource<string> waiting;lock(gate){waiting=waiter;waiter=null;if(waiting==null){queued.Enqueue(text);return;}}waiting.TrySetResult(text);}
        public override async Task<WebSocketReceiveResult> ReceiveAsync(ArraySegment<byte> buffer,CancellationToken token){
            Task<string> next;lock(gate){if(queued.Count>0)next=Task.FromResult(queued.Dequeue());else {waiter=new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);next=waiter.Task;}}
            string text=await next;if(text==null){state=WebSocketState.CloseReceived;return new WebSocketReceiveResult(0,WebSocketMessageType.Close,true);}
            byte[] bytes=Encoding.UTF8.GetBytes(text);Array.Copy(bytes,0,buffer.Array,buffer.Offset,bytes.Length);return new WebSocketReceiveResult(bytes.Length,WebSocketMessageType.Text,true);
        }
        public override Task SendAsync(ArraySegment<byte> buffer,WebSocketMessageType type,bool end,CancellationToken token){token.ThrowIfCancellationRequested();RequestId=Data.Text(Data.Get(Data.Parse(Encoding.UTF8.GetString(buffer.Array,buffer.Offset,buffer.Count)),"d"),"requestId");return Task.FromResult(0);}
        public override WebSocketState State{get{return state;}}
        public override WebSocketCloseStatus? CloseStatus{get{return null;}}
        public override string CloseStatusDescription{get{return "";}}
        public override string SubProtocol{get{return "";}}
        public override void Abort(){state=WebSocketState.Aborted;}
        public override void Dispose(){state=WebSocketState.Closed;}
        public override Task CloseAsync(WebSocketCloseStatus status,string description,CancellationToken token){Deliver(null);return Task.FromResult(0);}
        public override Task CloseOutputAsync(WebSocketCloseStatus status,string description,CancellationToken token){return CloseAsync(status,description,token);}
    }
}
