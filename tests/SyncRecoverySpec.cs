using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Xiaolu.Desktop;

internal static class SyncRecoverySpec {
    static int checks;
    static void Check(bool value,string label){if(!value)throw new Exception(label);checks++;}
    sealed class Fake {
        internal int Generation=1,Starts;internal object LastArgs;
        internal string Active="a",State="stopped",Target,Source;
        internal Exception Failure;
        internal readonly List<string> Logs=new List<string>();
        internal readonly SyncRecovery Recovery;
        internal Fake(){Recovery=new SyncRecovery(Send,()=>Generation,Logs.Add);}
        internal void Restart(){Generation++;State="stopped";}
        Task<object> Send(string action,string id,object args){
            if(action=="sync_start"){
                Starts++;
                if(Failure!=null){var error=Failure;Failure=null;throw error;}
                if(id!=Active)throw new BackendCommandException("项目已切换");
                LastArgs=args;Target=Data.Text(args,"targetId");Source=Data.Text(args,"source");State="running";
            }
            if(action=="sync_stop")State="stopped";
            return Task.FromResult<object>(Data.Map("projectId",Active,"sync",Data.Map("state",State,"message",State,"rows",new object[0])));
        }
        internal Task<object> Call(string action,object args=null){return Recovery.Execute(action,Active,args??Data.Map());}
        internal Task<object> Start(){return Call("sync_start",Data.Map("source","original-source","targetId","original-target","interval",5));}
    }
    static async Task Run(){
        var f=new Fake();await f.Start();f.Restart();var restored=await f.Call("tick");
        Check(f.Starts==2&&Data.Text(Data.Get(restored,"sync"),"state")=="running","restart restores and returns running status");
        Check(f.Target=="original-target"&&f.Source=="original-source","preserves original binding");
        await f.Call("snapshot");Check(f.Starts==2,"restores once per generation");
        f.Restart();f.Active="b";await f.Call("tick");Check(f.Starts==2,"different project cannot restore original task");
        f.Active="";await f.Call("tick");Check(f.Starts==2,"no project cannot restore");
        f.Active="a";await f.Call("snapshot");Check(f.Starts==3,"original project restores on return through snapshot");
        await f.Call("sync_stop");f.Restart();await f.Call("tick");Check(f.Starts==3,"manual stop survives restart");
        f=new Fake();await f.Call("sync_now");f.Restart();await f.Call("tick");Check(f.Starts==0,"one-off does not become automatic sync");
        f=new Fake();await f.Start();f.State="error";await f.Call("tick");f.Restart();await f.Call("tick");Check(f.Starts==1,"explicit sync error requires manual restart");
        f=new Fake();await f.Start();f.Restart();f.Failure=new BackendCommandException("目标文件夹不存在");restored=await f.Call("tick");
        Check(Data.Text(Data.Get(restored,"sync"),"state")=="error","invalid target reports recovery error");
        f.Restart();await f.Call("tick");Check(f.Starts==2,"invalid target is not retried forever");
        f=new Fake();await f.Start();f.Restart();f.Failure=new System.IO.IOException("worker disconnected");
        try{await f.Call("tick");throw new Exception("missing failure");}catch(System.IO.IOException){}
        f.Restart();await f.Call("tick");Check(f.Starts==3,"transport failure retains intent for next connection");
        f=new Fake();await f.Start();f.State="paused";await f.Call("tick");f.Restart();await f.Call("tick");Check(f.Starts==2,"paused task retains recovery intent");
        f=new Fake();var args=Data.Obj(Data.Map("source","original-source","targetId","original-target","interval",5));await f.Call("sync_start",args);args["targetId"]="changed";f.Restart();await f.Call("tick");Check(f.Target=="original-target","intent is an independent copy");
        f=new Fake();await f.Start();await f.Call("exit");f.Restart();await f.Call("tick");Check(f.Starts==1,"exit clears automatic intent");
        f=new Fake();f.Failure=new BackendCommandException("bad source");try{await f.Start();}catch(BackendCommandException){}f.Restart();await f.Call("tick");Check(f.Starts==1,"rejected initial start is not remembered");
        f=new Fake();await f.Start();f.Restart();f.Recovery.Cancel("a");await f.Call("tick");Check(f.Starts==1,"stop intent cancels even before transport is available");
        f=new Fake();await f.Start();f.Restart();f.Failure=new BackendCommandException("项目已切换，操作已停止，请刷新列表");restored=await f.Call("tick");Check(Data.Text(Data.Get(restored,"sync"),"state")=="paused","project race pauses recovery");await f.Call("tick");Check(f.Starts==3,"project race retains original intent");
        f=new Fake();await f.Start();f.Active="b";await f.Start();f.Restart();await f.Call("tick");f.Active="a";f.State="stopped";await f.Call("snapshot");Check(f.Starts==4,"multiple projects independently recover");
        var paths=new[]{@"C:\素材甲",@"D:\素材乙"};f=new Fake();await f.Call("sync_start",Data.Map("sources",paths,"targetId","multi-target","interval",3));paths[0]="changed";f.Restart();await f.Call("tick");
        Check(f.Starts==2&&Data.Items(Data.Get(f.LastArgs,"sources")).Length==2,"reconnect restores every source");
        Check(Convert.ToString(Data.Items(Data.Get(f.LastArgs,"sources"))[0])==@"C:\素材甲"&&f.Target=="multi-target","reconnect keeps independent multi-source bindings");
        await f.Call("sync_stop");f.Restart();await f.Call("snapshot");Check(f.Starts==2,"multi-source stop clears whole intent");
        f=new Fake();var mappings=new[]{Data.Map("source",@"C:\素材甲","targetId","target-a"),Data.Map("source",@"D:\素材乙","targetId","target-b")};
        await f.Call("sync_start",Data.Map("sources",new[]{@"C:\素材甲",@"D:\素材乙"},"mappings",mappings,"targetId","default","interval",3));
        Data.Obj(mappings[0])["targetId"]="changed-after-start";f.Restart();await f.Call("tick");
        var recoveredMappings=Data.Items(Data.Get(f.LastArgs,"mappings"));Check(recoveredMappings.Length==2&&Data.Text(recoveredMappings[0],"targetId")=="target-a"&&Data.Text(recoveredMappings[1],"targetId")=="target-b","reconnect restores independent per-source targets");
        var fresh=new Fake();fresh.Generation=9;await fresh.Call("tick");Check(fresh.Starts==0,"new desktop lifetime never restores old tasks");
        Check(f.Logs.Contains("SYNC restored"),"restoration has diagnostic log");
        Console.WriteLine("PASS "+checks+" sync recovery checks");
    }
    static int Main(){try{Run().GetAwaiter().GetResult();return 0;}catch(Exception error){Console.Error.WriteLine(error);return 1;}}
}
