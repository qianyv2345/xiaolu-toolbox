using System;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;

namespace Xiaolu.Jianying {
    // This loop only observes. It never activates a window or injects input.
    internal static class RecognitionWait {
        internal static bool Ready(OcrFrame frame,IntPtr editor){
            foreach(string error in new[]{"识别失败","匹配失败","积分不足","网络错误","请登录","立即购买"})
                if(frame.Has(error,null,true))throw new InvalidOperationException("剪映提示："+error);
            if(frame.Window!=editor)return false;
            foreach(string pending in new[]{"识别中","匹配中","正在识别","正在匹配","生成中","正在生成"})if(frame.Has(pending,null,true))return false;
            var inspector=frame.Area(0.45,0.035,0.3,0.11);
            return frame.Has("字幕",inspector)||(frame.Has("文本",inspector)&&frame.Has("动画",inspector)&&frame.Has("朗读",inspector)&&frame.Has("数字人",inspector));
        }

        internal static async Task Run(Func<CancellationToken,Task<OcrFrame>> observe,IntPtr editor,
            Func<bool> foreground,Func<CancellationToken,Task> verifyOwned,Action<string> report,
            bool background,string mode,CancellationToken token,int pollMilliseconds=1000,int timeoutMilliseconds=600000){
            var elapsed=Stopwatch.StartNew();long nextReport=0;int stable=0,foregroundStable=0;
            while(elapsed.ElapsedMilliseconds<timeoutMilliseconds){
                await Task.Delay(pollMilliseconds,token);token.ThrowIfCancellationRequested();
                OcrFrame frame=await observe(token);
                if(frame==null){stable=foregroundStable=0;continue;} // A disappearing same-process progress dialog may be retried.
                if(elapsed.ElapsedMilliseconds>=nextReport){
                    report("等待剪映"+mode+"完成（已等待 "+elapsed.ElapsedMilliseconds/1000+" 秒）"+(background?"；现在可切出，勿最小化或锁屏":""));
                    nextReport=elapsed.ElapsedMilliseconds+5000;
                }
                bool ready=Ready(frame,editor);
                stable=ready?stable+1:0;
                foregroundStable=ready&&!frame.Background?foregroundStable+1:0;
                if(stable<2)continue;
                if(background&&!foreground()){
                    report("后台画面显示识别可能完成，等待你回到剪映核对；此时不发送鼠标键盘操作");
                    elapsed.Stop();
                    // Completion is not permission to take focus from the user's other app.
                    while(!foreground()){token.ThrowIfCancellationRequested();await Task.Delay(Math.Max(20,Math.Min(250,pollMilliseconds)),token);}
                    elapsed.Start();stable=foregroundStable=0;
                    report("已回到剪映，正在只读核对当前字幕画面");
                    continue; // Require two fresh observations after returning, not cached completion.
                }
                if(background&&foregroundStable<2)continue;
                token.ThrowIfCancellationRequested();
                await verifyOwned(token);
                report("字幕已生成");return;
            }
            throw new TimeoutException("等待字幕识别超过10分钟，已停止。");
        }
    }
}
