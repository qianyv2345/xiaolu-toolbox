using System;
using System.Threading.Tasks;
using Xiaolu.Jianying;

namespace Xiaolu.Desktop {
    // Only an unsubmitted duration dialog may be reacquired. Paste, freeze and
    // a possibly submitted Change click are deliberately outside this retry.
    internal sealed class DurationDialogLostException:Exception {}
    internal static class ResolveDurationRecovery {
        internal static async Task Run(Func<Task<DesktopWindow>> acquire,Func<Task> reopen,Func<DesktopWindow,Task> fillAndSubmit,Action check,Action<string> report){
            for(int attempt=0;attempt<8;attempt++){
                check();
                try{
                    var dialog=await acquire();
                    if(dialog==null){report("时长窗口已消失，正在核对片尾副本并重新打开…");await reopen();continue;}
                    await fillAndSubmit(dialog);return;
                }catch(DurationDialogLostException){report("时长窗口受到打断，等待达芬奇恢复后重新填写；不会重复粘贴或冻结。");}
            }
            throw new TimeoutException("时长窗口连续受到打断，尚未确认提交，请核对弹窗和片尾副本。");
        }
    }
}
