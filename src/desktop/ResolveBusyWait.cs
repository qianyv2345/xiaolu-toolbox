using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Xiaolu.Desktop {
    internal enum ResolveInputState { Ready, Busy, Outside, Closed }
    // Wait without sending input. Only a stable return to the original target
    // permits continuation; a different application or Esc still cancels.
    internal static class ResolveBusyWait {
        internal static async Task<bool> Ready(Func<ResolveInputState> probe,Action check,Action<string> report,CancellationToken token,Func<long> clock=null,Func<int,Task> delay=null,int limit=60000){
            var watch=Stopwatch.StartNew();clock=clock??(()=>watch.ElapsedMilliseconds);delay=delay??(ms=>Task.Delay(ms,token));
            long started=clock(),stable=-1;bool waited=false;
            while(true){
                token.ThrowIfCancellationRequested();check();var state=probe();
                if(state==ResolveInputState.Outside)throw new InvalidOperationException("前台已切换到其他程序，定格操作已停止。");
                if(state==ResolveInputState.Closed)throw new InvalidOperationException("原达芬奇窗口已关闭或更换，定格操作已停止。");
                if(state==ResolveInputState.Ready){
                    if(!waited)return false;
                    if(stable<0)stable=clock();
                    if(clock()-stable>=150)return true;
                }else{
                    stable=-1;
                    if(!waited){waited=true;report("达芬奇正在忙碌或显示临时弹窗，等待恢复后继续…（Esc停止）");}
                }
                if(clock()-started>=limit)throw new TimeoutException("等待达芬奇恢复超过60秒，已停止；请检查是否有仍未关闭的弹窗。");
                await delay(75);
            }
        }
    }
}
