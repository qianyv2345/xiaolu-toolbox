using System;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Xiaolu.Jianying {
    // This loop only observes. It never activates a window or injects input.
    internal static class RecognitionWait {
        internal enum State { Unknown, Pending, Ready }
        internal static State Classify(OcrFrame frame,IntPtr editor){
            if(frame==null)return State.Unknown;
            foreach(string error in new[]{"识别失败","匹配失败","生成失败","积分不足","网络错误","请登录","立即购买"})
                if(frame.Has(error,null,true))throw new InvalidOperationException("剪映提示："+error);
            foreach(string pending in new[]{"识别中","匹配中","正在识别","正在匹配","生成中","正在生成"})if(frame.Has(pending,null,true))return State.Pending;
            if(frame.Window!=editor)return State.Unknown;
            var inspector=frame.Area(0.45,0.035,0.3,0.11);
            if(new[]{"开始识别","开始匹配","取消","重试","确定","输入文稿"}.Any(s=>frame.Has(s)))return State.Unknown;
            Func<string,System.Drawing.Rectangle,bool> strong=(s,area)=>frame.Match(s,area).Any(w=>w.score>=0.72);
            var details=frame.Area(.45,.10,.54,.5);
            bool complete=strong("字幕",inspector)&&new[]{"字幕列表","批量编辑","文本","样式"}.Any(s=>strong(s,details));
            return complete||new[]{"文本","动画","朗读","数字人"}.All(s=>strong(s,inspector))?State.Ready:State.Unknown;
        }
        internal static bool Ready(OcrFrame frame,IntPtr editor){return Classify(frame,editor)==State.Ready;}

        internal static async Task Run(Func<CancellationToken,int,bool,Task<OcrFrame>> observe,IntPtr editor,
            Func<bool> foreground,Func<CancellationToken,Task> verifyOwned,Action<string> report,
            bool background,string mode,CancellationToken token,int pollMilliseconds=1000,int timeoutMilliseconds=600000,
            Func<CancellationToken,Task> resume=null){
            var elapsed=Stopwatch.StartNew();long nextReport=0;int stable=0,foregroundStable=0,unknown=0;bool refresh=true;
            while(elapsed.ElapsedMilliseconds<timeoutMilliseconds){
                await Task.Delay(pollMilliseconds*(1<<Math.Min(unknown,2)),token);token.ThrowIfCancellationRequested();
                OcrFrame frame=null;
                try{frame=await observe(token,LocalOcr.ModelForMisses(unknown),refresh||unknown>0||stable>0);}catch(OcrSampleException){ }
                refresh=false;
                token.ThrowIfCancellationRequested();
                var state=Classify(frame,editor);
                if(state==State.Unknown){
                    stable=foregroundStable=0;unknown++;
                    if(unknown<4){report("画面尚未确认，正在重新采样 "+unknown+" / 3");continue;}
                    if(resume==null)throw new InvalidOperationException("连续四次未能确认剪映画面，已暂停核对");
                    report("画面未确认。请检查剪映，然后点「重试当前步骤」。");
                    elapsed.Stop();await resume(token);token.ThrowIfCancellationRequested();
                    while(!foreground()){await Task.Delay(Math.Max(20,Math.Min(250,pollMilliseconds)),token);}
                    unknown=0;refresh=true;elapsed.Start();continue;
                }
                unknown=0;
                if(elapsed.ElapsedMilliseconds>=nextReport){
                    report("等待剪映"+mode+"完成（已等待 "+elapsed.ElapsedMilliseconds/1000+" 秒）"+(background?"；现在可切出，勿最小化或锁屏":""));
                    nextReport=elapsed.ElapsedMilliseconds+5000;
                }
                bool ready=state==State.Ready;
                stable=ready?stable+1:0;
                foregroundStable=ready&&!frame.Background?foregroundStable+1:0;
                if(stable<2)continue;
                if(background&&!foreground()){
                    report("后台画面显示识别可能完成，等待你回到剪映核对；此时不发送鼠标键盘操作");
                    elapsed.Stop();
                    // Completion is not permission to take focus from the user's other app.
                    while(!foreground()){token.ThrowIfCancellationRequested();await Task.Delay(Math.Max(20,Math.Min(250,pollMilliseconds)),token);}
                    elapsed.Start();stable=foregroundStable=0;refresh=true;
                    report("已回到剪映，正在只读核对当前字幕画面");
                    continue; // Require two fresh observations after returning, not cached completion.
                }
                if(background&&foregroundStable<2)continue;
                token.ThrowIfCancellationRequested();
                await verifyOwned(token);
                token.ThrowIfCancellationRequested();
                report("字幕已生成");return;
            }
            throw new TimeoutException("等待字幕识别超过10分钟，已停止。");
        }
    }
}
