using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace Xiaolu.Desktop {
    // Only the current desktop process remembers intent; restarting the EXE requires a new start.
    internal sealed class SyncRecovery {
        sealed class Session { internal object Args;internal int Generation; }
        readonly Dictionary<string,Session> sessions=new Dictionary<string,Session>();
        readonly Func<string,string,object,Task<object>> send;
        readonly Func<int> generation;
        readonly Action<string> log;
        internal SyncRecovery(Func<string,string,object,Task<object>> transport,Func<int> currentGeneration,Action<string> writeLog){send=transport;generation=currentGeneration;log=writeLog;}
        internal void Cancel(string projectId){sessions.Remove(projectId??"");}
        internal async Task<object> Execute(string action,string projectId,object args){
            if(action=="sync_stop")Cancel(projectId);
            if(action=="exit")sessions.Clear();
            var result=await send(action,projectId,args);
            if(action=="sync_start")sessions[projectId]=new Session{Args=Data.Parse(Data.Serialize(args)),Generation=generation()};
            if(action!="tick"&&action!="snapshot")return result;
            string id=Data.Text(result,"projectId");Session session;
            if(id==""||!sessions.TryGetValue(id,out session))return result;
            string state=Data.Text(Data.Get(result,"sync"),"state");
            if(session.Generation==generation()){
                if(state=="error"||state=="stopped"){Cancel(id);log("SYNC disabled by backend state="+state+" message="+Data.Text(Data.Get(result,"sync"),"message"));}
                return result;
            }
            log("SYNC restoring after connection restart; checking original project and target");
            try{
                // sync_start validates the exact project ID, source and target ID in the bridge.
                var restored=await send("sync_start",id,session.Args);
                session.Generation=generation();Data.Obj(result)["sync"]=Data.Get(restored,"sync");
                log("SYNC restored");
            }catch(BackendCommandException error){
                if(error.Message.StartsWith("项目已切换",StringComparison.Ordinal)){
                    log("SYNC recovery deferred: project changed during validation");
                    Data.Obj(result)["sync"]=Data.Map("state","paused","message","项目已切换，返回原项目后恢复自动同步","rows",new object[0]);
                    return result;
                }
                Cancel(id);log("SYNC recovery rejected: "+error.Message);
                Data.Obj(result)["sync"]=Data.Map("state","error","message","自动恢复未完成，请检查后重新启动："+error.Message,"rows",new object[0]);
            }
            return result;
        }
    }
}
