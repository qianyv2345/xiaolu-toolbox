using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using Xiaolu.Jianying;

internal static class JianyingRecognitionWaitSpec {
    static int checks;
    static readonly IntPtr editor=new IntPtr(51);
    static void Check(bool ok,string name){if(!ok)throw new Exception(name);checks++;}
    static async Task Throws<T>(Func<Task> action,string name) where T:Exception {try{await action();}catch(T){checks++;return;}throw new Exception(name);}
    static OcrFrame Frame(string text,bool background=false,IntPtr? window=null){
        return new OcrFrame{Window=window??editor,Bounds=new Rectangle(0,0,1000,800),Background=background,
            Words=text=="字幕"?new[]{new OcrWord{text=text,x=500,y=40,width=40,height=20,score=.99},
                new OcrWord{text="字幕列表",x=550,y=160,width=80,height=24,score=.96}}:
                new[]{new OcrWord{text=text,x=500,y=40,width=40,height=20,score=.99}}};
    }
    static Task Done(CancellationToken token){return Task.FromResult(0);}
    static async Task Run(){
        Check(RecognitionWait.Ready(Frame("字幕"),editor),"editor subtitle inspector is ready");
        var bare=Frame("字幕");bare.Words=new[]{bare.Words[0]};
        Check(!RecognitionWait.Ready(bare,editor),"lone inspector tab cannot confirm completion");
        var weak=Frame("字幕");weak.Words[1].score=.6;
        Check(!RecognitionWait.Ready(weak,editor),"weak detail is unknown");
        int reads=0,resumes=0;await RecognitionWait.Run((t,model,fresh)=>Task.FromResult(++reads<=4?bare:Frame("字幕")),editor,()=>true,Done,s=>{},false,"测试",CancellationToken.None,1,2000,
            t=>{resumes++;return Done(t);});
        Check(reads==6&&resumes==1,"four unknown samples park, manual resume requires two new confirmed frames");
        var requests=new List<string>();
        var states=new Queue<OcrFrame>(new[]{Frame("识别中"),Frame("识别中"),bare,bare,Frame("字幕"),Frame("字幕")});
        await RecognitionWait.Run((t,model,fresh)=>{requests.Add(model+(fresh?"*":""));return Task.FromResult(states.Dequeue());},editor,()=>true,Done,s=>{},false,"测试",CancellationToken.None,1,2000);
        Check(String.Join(",",requests)=="6*,6,6,6*,5*,6*","pending uses cache, two unknowns trigger v5 and completion reconfirms with fresh v6");
        using(var stop=new CancellationTokenSource()){
            int seen=0;await Throws<OperationCanceledException>(()=>RecognitionWait.Run((t,model,fresh)=>{seen++;return Task.FromResult(bare);},editor,()=>true,Done,s=>{},false,"测试",stop.Token,1,2000,
                t=>{stop.Cancel();return Task.FromCanceled(t);}),"pause can cancel");
            Check(seen==4,"cancelled pause does not observe or submit again");
        }
        Check(!RecognitionWait.Ready(Frame("字幕",false,new IntPtr(52)),editor),"dialog subtitle label never completes editor");
        Check(!RecognitionWait.Ready(Frame("识别中"),editor),"recognition progress is pending");
        Check(!RecognitionWait.Ready(Frame("匹配中"),editor),"matching progress is pending");
        foreach(var error in new[]{"识别失败","匹配失败","积分不足","网络错误","请登录","立即购买"})
            await Throws<InvalidOperationException>(()=>Task.FromResult(RecognitionWait.Ready(Frame(error),editor)),"error dialog stops: "+error);
        int observations=0,verified=0;
        var frames=new Queue<OcrFrame>(new[]{Frame("字幕"),Frame("识别中"),Frame("字幕"),null,Frame("字幕"),Frame("字幕")});
        await RecognitionWait.Run((t,model,fresh)=>{observations++;return Task.FromResult(frames.Dequeue());},editor,()=>true,t=>{verified++;return Done(t);},m=>{},false,"智能识别",CancellationToken.None,1,1000);
        Check(observations==6&&verified==1,"pending and dialog disappearance reset consecutive confirmations");
        observations=verified=0;int focusChecks=0;bool waiting=false;
        frames=new Queue<OcrFrame>(new[]{Frame("字幕",true),Frame("字幕",true),Frame("识别中"),Frame("字幕"),Frame("字幕")});
        await RecognitionWait.Run((t,model,fresh)=>{observations++;return Task.FromResult(frames.Dequeue());},editor,()=>{focusChecks++;Check(verified==0,"no verification or subsequent mutation while away");return focusChecks>=3;},t=>{verified++;return Done(t);},m=>{if(m.Contains("等待你回到剪映"))waiting=true;},true,"文稿匹配",CancellationToken.None,1,1000);
        Check(waiting&&observations==5&&verified==1,"background completion waits and rechecks actual pending screen after return");
        observations=verified=0;
        frames=new Queue<OcrFrame>(new[]{Frame("字幕",true),Frame("字幕",true),Frame("字幕",true),Frame("字幕"),Frame("字幕")});
        await RecognitionWait.Run((t,model,fresh)=>{observations++;return Task.FromResult(frames.Dequeue());},editor,()=>true,t=>{verified++;return Done(t);},m=>{},true,"智能识别",CancellationToken.None,1,1000);
        Check(observations==5&&verified==1,"focus changing after background capture still requires two visible screen frames");
        using(var cancelled=new CancellationTokenSource()){
            observations=verified=0;
            await Throws<OperationCanceledException>(()=>RecognitionWait.Run((t,model,fresh)=>{observations++;return Task.FromResult(Frame("字幕",true));},editor,()=>false,t=>{verified++;return Done(t);},m=>{if(m.Contains("等待你回到剪映"))cancelled.Cancel();},true,"智能识别",cancelled.Token,1,1000),"cancel while waiting for user return");
            Check(verified==0&&observations==2,"cancel does not verify or continue export");
        }
        await Throws<InvalidOperationException>(()=>RecognitionWait.Run((t,model,fresh)=>Task.FromResult(Frame("字幕")),editor,()=>true,t=>{throw new InvalidOperationException("draft changed");},m=>{},true,"智能识别",CancellationToken.None,1,1000),"changed draft rejects completion");
        await Throws<TimeoutException>(()=>RecognitionWait.Run((t,model,fresh)=>Task.FromResult(Frame("识别中")),editor,()=>true,Done,m=>{},true,"智能识别",CancellationToken.None,1,10),"pending recognition times out");
        await Throws<InvalidOperationException>(()=>RecognitionWait.Run((t,model,fresh)=>{throw new InvalidOperationException("capture blank");},editor,()=>true,Done,m=>{},true,"智能识别",CancellationToken.None,1,1000),"capture failure never falls back to input");
        var main=new DesktopWindow{Handle=editor,ProcessId=9};var dialog=new DesktopWindow{Handle=new IntPtr(52),ProcessId=9};var other=new DesktopWindow{Handle=new IntPtr(61),ProcessId=10};
        Check(JianyingWorkspace.RecognitionWindow(main,new[]{main,other})==main,"other application windows ignored");
        Check(JianyingWorkspace.RecognitionWindow(main,new[]{main,dialog,other})==dialog,"unique owned progress dialog observed");
        await Throws<InvalidOperationException>(()=>Task.FromResult(JianyingWorkspace.RecognitionWindow(main,new[]{dialog})),"closed editor rejects orphan progress");
        await Throws<InvalidOperationException>(()=>Task.FromResult(JianyingWorkspace.RecognitionWindow(main,new[]{main,dialog,new DesktopWindow{Handle=new IntPtr(53),ProcessId=9}})),"ambiguous owned dialogs stop");
    }
    static int Main(){try{Run().GetAwaiter().GetResult();Console.WriteLine("PASS "+checks+" recognition wait checks (simulated, no desktop input)");return 0;}catch(Exception e){Console.Error.WriteLine(e);return 1;}}
}
