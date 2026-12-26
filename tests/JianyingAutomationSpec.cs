using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Xiaolu.Jianying;

internal static class JianyingAutomationSpec {
    static int checks;
    static void Check(bool condition,string name){if(!condition)throw new Exception(name);checks++;}
    static void Throws(Action action,string name){bool caught=false;try{action();}catch{caught=true;}Check(caught,name);}
    static OcrWord Word(string text,int x,int y,double score=0.99){return new OcrWord{text=text,x=x,y=y,width=60,height=12,score=score};}
    static void CheckAutoStart(){
        int launches=0,reads=0;
        var editor=new DesktopWindow();
        Action start=()=>launches++;
        Action<string> report=message=>{};
        var token=CancellationToken.None;
        var result=JianyingLauncher.OpenWindow(true,report,token,()=>editor,()=>false,start,1000,1).GetAwaiter().GetResult();
        Check(result==editor&&launches==0,"reuse existing editor");
        result=JianyingLauncher.OpenWindow(true,report,token,()=>++reads==3?editor:null,()=>false,start,1000,1).GetAwaiter().GetResult();
        Check(result==editor&&launches==1,"cold start launches once and waits through empty polls");
        reads=0;
        result=JianyingLauncher.OpenWindow(true,report,token,()=>++reads==2?editor:null,()=>true,start,1000,1).GetAwaiter().GetResult();
        Check(result==editor&&launches==1,"already starting process supplies its own window");
        Throws(()=>JianyingLauncher.OpenWindow(false,report,token,()=>null,()=>false,start,1000,1).GetAwaiter().GetResult(),"opt out requires manual launch");
        Throws(()=>JianyingLauncher.OpenWindow(true,report,token,()=>{throw new InvalidOperationException("multiple windows");},()=>false,start,1000,1).GetAwaiter().GetResult(),"ambiguous windows stop setup");
        try{
            JianyingLauncher.OpenWindow(true,report,token,()=>null,()=>true,start,5,1).GetAwaiter().GetResult();
            throw new Exception("expected timeout");
        }catch(TimeoutException){}
        using(var cancel=new CancellationTokenSource()){
            try{
                JianyingLauncher.OpenWindow(true,message=>cancel.Cancel(),cancel.Token,()=>null,()=>true,start,1000,1).GetAwaiter().GetResult();
                throw new Exception("expected cancellation");
            }catch(OperationCanceledException){}
        }
        Check(launches==1,"opt out, ambiguity, timeout and stop do not relaunch");
        int processChecks=0;
        result=JianyingLauncher.OpenWindow(true,report,token,()=>launches==2?editor:null,()=>++processChecks==1,start,1000,1).GetAwaiter().GetResult();
        Check(result==editor&&launches==2,"an exiting process without a window allows one fresh launch");
    }
    static void CheckObservationRetry(){
        int reads=0,manual=0;
        var result=JianyingWorkspace.RetryObservation((fresh,model)=>{
            Check(fresh==(reads>0),"retries bypass cached OCR");
            Check(model==(reads<2?6:5),"two v6 misses use v5 for one reading");
            if(++reads<3)throw new OcrSampleException("filename not read");
            return Task.FromResult("49");
        },message=>{},token=>{manual++;return Task.FromResult(0);},CancellationToken.None,0).GetAwaiter().GetResult();
        Check(result=="49"&&reads==3&&manual==0,"transient OCR miss recovers without intervention");
        reads=0;
        result=JianyingWorkspace.RetryObservation((fresh,model)=>{
            Check(model==(reads==2?5:6),"v5 does not carry into the next sample or manual review");
            if(++reads<=4)throw new OcrSampleException("filename not read");
            return Task.FromResult("49");
        },message=>{},token=>{Check(reads==4,"manual gate follows three automated retries");manual++;return Task.FromResult(0);},CancellationToken.None,0).GetAwaiter().GetResult();
        Check(result=="49"&&reads==5&&manual==1,"manual retry resumes the same observation");
        reads=0;
        Throws(()=>JianyingWorkspace.RetryObservation<string>((fresh,model)=>{reads++;throw new InvalidOperationException("wrong draft");},message=>{},null,CancellationToken.None,0).GetAwaiter().GetResult(),"unsafe state propagates immediately");
        Check(reads==1,"unsafe state never retries");
        using(var cancel=new CancellationTokenSource()){
            reads=0;
            Throws(()=>JianyingWorkspace.RetryObservation<string>((fresh,model)=>{reads++;throw new OcrSampleException("no reading");},message=>{},token=>{cancel.Cancel();return Task.FromResult(0);},cancel.Token,0).GetAwaiter().GetResult(),"stopping while paused cancels retry");
            Check(reads==4,"cancelled pause never resamples");
        }
    }
    static void CheckStartupFocus(){
        var old=new DesktopWindow{Handle=(IntPtr)11};var editor=new DesktopWindow{Handle=(IntPtr)22};
        int polls=0,reads=0,activations=0;
        Func<DesktopWindow> find=()=>++polls<=2?old:editor;
        var frame=JianyingLauncher.WaitForMainFrame(find,()=>polls<4?(IntPtr)33:editor.Handle,h=>true,h=>activations++,
            (w,m)=>{reads++;Check(w==editor&&m==(reads==3?5:6),"startup reads only the stable main window with bounded fallback");
                return Task.FromResult(new OcrFrame{Window=w.Handle,Words=reads<3?new OcrWord[0]:new[]{Word("开始创作",20,20)}});},
            f=>f.Has("开始创作"),CancellationToken.None,1500,1).GetAwaiter().GetResult();
        Check(reads==3&&frame.Window==editor.Handle&&activations==2,"same-app splash and replacement handle settle before input");
        Throws(()=>JianyingLauncher.WaitForMainFrame(()=>editor,()=>(IntPtr)44,h=>false,h=>{throw new Exception("activated third party");},
            (w,m)=>Task.FromResult(frame),f=>true,CancellationToken.None,100,1).GetAwaiter().GetResult(),"external app switch stops startup");
    }
    static void CheckSubtitleFormatScroll(string path){
        using(var image=new Bitmap(640,720))using(var g=Graphics.FromImage(image)){
            g.Clear(Color.FromArgb(37,37,37));
            using(var brush=new SolidBrush(Color.FromArgb(0,190,195))){
                g.FillRectangle(brush,360,628,12,12);
                g.FillRectangle(brush,360,526,12,12);
            }
            g.FillRectangle(Brushes.Gray,360,468,12,12);
            image.Save(path);
        }
        var clipped=Word("字幕导出",378,628);
        var shown=Word("字幕导出",378,526);
        var format=Word("格式",350,566);
        var frame=new OcrFrame{Bounds=new Rectangle(0,0,640,720),SnapshotFile=path,
            Words=new[]{Word("音频导出",378,468),Word("格式",350,497),Word("MP3",450,497),clipped,Word("导出",480,688)}};
        Check(JianyingWorkspace.NeedsSubtitleFormatScroll(frame),"checked subtitle heading at the bottom triggers a scroll");
        Throws(()=>JianyingWorkspace.SubtitleFormatLabel(frame),"audio format and footer cannot prove subtitle format");
        frame.Words=new[]{Word("字幕导出",378,468)};
        Check(!JianyingWorkspace.NeedsSubtitleFormatScroll(frame),"unchecked subtitle heading does not authorize format search");
        frame.Words=new[]{shown,format,Word("SRT",450,566)};
        Check(!JianyingWorkspace.NeedsSubtitleFormatScroll(frame),"visible format needs no scroll");
        Check(JianyingWorkspace.HasSrtFormat(frame,JianyingWorkspace.SubtitleFormatLabel(frame)),"scrolled frame verifies the subtitle SRT row");
        frame.Words=new[]{shown,Word("音频导出",378,550),format,Word("SRT",450,566)};
        Throws(()=>JianyingWorkspace.SubtitleFormatLabel(frame),"the next export section ends the subtitle format search");
    }
    static int Main(string[] args){
        if(args.Length>=3&&args[0].StartsWith("--library-")){
            using(var source=new Bitmap(args[1])){
                var saved=new OcrFrame{Bounds=new Rectangle(Point.Empty,source.Size)};var area=JianyingWorkspace.LibraryDetailArea(saved);
                if(args[0]=="--library-crop"){LocalOcr.SaveDetailImage(args[1],args[2],area);return 0;}
                var reply=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<OcrReply>(File.ReadAllText(args[2]));LocalOcr.MapWords(reply.items,area,2);saved.Words=reply.items;
                var matches=JianyingWorkspace.MediaLibraryEntries(saved,args[3]);Check(matches.Length==1,"saved third-card screenshot finds exactly the requested filename");
                Check(matches[0].x>350&&matches[0].x<500,"third card position recovered without selecting first two cards");
                Console.WriteLine("PASS saved third-card screenshot: "+matches[0].text+" at "+matches[0].Center);return 0;
            }
        }
        CheckAutoStart();
        CheckStartupFocus();
        CheckObservationRetry();
        if(args.Length==3&&args[0]=="--subtitle-export-snapshot"){
            using(var source=new Bitmap(args[1])){
                var reply=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<OcrReply>(File.ReadAllText(args[2]));
                var sample=new OcrFrame{Bounds=new Rectangle(Point.Empty,source.Size),SnapshotFile=args[1],Words=reply.items};
                var word=JianyingWorkspace.ExportLabels(sample,"字幕导出").Single();
                Check(JianyingWorkspace.Checkbox(sample,word),"caption checkbox confirmed at the recognized heading");
                Check(JianyingWorkspace.HasSrtFormat(sample,JianyingWorkspace.SubtitleFormatLabel(sample)),"SRT confirmed on the caption format row");
                Check(!JianyingWorkspace.Checkbox(sample,JianyingWorkspace.ExportLabels(sample,"音频导出").Single()),"audio export remains off");
                Console.WriteLine("PASS export screenshot: "+word.text+", checked, SRT");return 0;
            }
        }
        Check(JianyingWorkspace.SameDirectory(@"D:\字幕\xiaolu-export-abbf0f96b7",@"d:\字幕\xiaolu-export-abbf0f96b7\"),"full address accepts case and trailing slash");
        Check(!JianyingWorkspace.SameDirectory(@"D:\字幕\xiaolu-export-abbfof96b7",@"D:\字幕\xiaolu-export-abbf0f96b7"),"0 and o must remain distinct");
        Check(!JianyingWorkspace.SameDirectory(@"E:\字幕\same",@"D:\字幕\same"),"same folder name on wrong drive rejected");
        Check(!JianyingWorkspace.SameDirectory("same",@"D:\字幕\same"),"leaf alone is not directory proof");
        Check(JianyingWorkspace.CanRetryRecognitionFocus(123,123),"same process progress transition allows read-only retry");
        Check(!JianyingWorkspace.CanRetryRecognitionFocus(123,456),"other application remains blocked");
        Check(!JianyingWorkspace.CanRetryRecognitionFocus(0,0),"missing process remains blocked");
        var occupied=new OcrFrame{Bounds=new Rectangle(0,0,1000,700),Words=new[]{Word("73101234",400,8),Word("53.mp4",100,500)}};
        var cleared=new OcrFrame{Bounds=occupied.Bounds,Words=new[]{Word("73101234",400,8),Word("素材拖到这里",400,500)}};
        var observations=new System.Collections.Generic.Queue<OcrFrame>(new[]{occupied,occupied,cleared,occupied,cleared,cleared});int polls=0;
        JianyingWorkspace.WaitForEmptyTimeline(()=>{polls++;return System.Threading.Tasks.Task.FromResult(observations.Dequeue());},"73101234",m=>{},System.Threading.CancellationToken.None).GetAwaiter().GetResult();
        Check(polls==6,"cleanup tolerates delayed UI and requires two consecutive empty observations");
        Throws(()=>JianyingWorkspace.WaitForEmptyTimeline(()=>System.Threading.Tasks.Task.FromResult(occupied),"73101234",m=>{},System.Threading.CancellationToken.None,1).GetAwaiter().GetResult(),"cleanup timeout never advances while occupied");
        Throws(()=>JianyingWorkspace.WaitForEmptyTimeline(()=>System.Threading.Tasks.Task.FromResult(cleared),"wrong draft",m=>{},System.Threading.CancellationToken.None).GetAwaiter().GetResult(),"cleanup stops on draft change");
        var cancelled=new System.Threading.CancellationTokenSource();cancelled.Cancel();
        Throws(()=>JianyingWorkspace.WaitForEmptyTimeline(()=>System.Threading.Tasks.Task.FromResult(cleared),"73101234",m=>{},cancelled.Token).GetAwaiter().GetResult(),"cleanup wait can be cancelled");
        var library=new OcrFrame{Bounds=new Rectangle(0,0,1936,1040),Words=new[]{Word("54.mp4",122,241),Word("55.mp4",262,241),Word("56.mp4",402,241),Word("56.mp4",1054,241)}};
        Check(JianyingWorkspace.MediaLibraryEntries(library,"56.mp4").Single().x==402,"library matches requested third file and excludes inspector");
        Check(JianyingWorkspace.MediaLibraryEntries(library,"156.mp4").Length==0,"library does not guess by episode suffix");
        library.Words=new[]{Word("56.mp4",402,241),Word("56.mp4",542,241)};Check(JianyingWorkspace.MediaLibraryEntries(library,"56.mp4").Length==2,"duplicate library cards stay ambiguous");
        if(args.Length==3&&args[0]=="--export-snapshot"){
            using(var source=new Bitmap(args[1])){
                var reply=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<OcrReply>(File.ReadAllText(args[2]));
                var saved=new OcrFrame{Bounds=new Rectangle(Point.Empty,source.Size),SnapshotFile=args[1],Words=reply.items};
                var video=JianyingWorkspace.FindCheckbox(saved,saved.Need("视频导出",null,true));var audio=JianyingWorkspace.FindCheckbox(saved,saved.Need("音频导出",null,true));
                Check(video.Selected&&Math.Abs(video.Center.X-366)<=2&&Math.Abs(video.Center.Y-193)<=2,"real screenshot merged icon checkbox position and checked state");
                Check(!audio.Selected&&Math.Abs(audio.Center.X-366)<=2&&Math.Abs(audio.Center.Y-563)<=2,"real screenshot audio checkbox position and unchecked state");
                Console.WriteLine("PASS actual failed export screenshot: video checked at "+video.Center+", audio unchecked at "+audio.Center);return 0;
            }
        }
        if(args.Length>=3&&args[0].StartsWith("--timeline-")){
            using(var source=new Bitmap(args[1])){
                var saved=new OcrFrame{Bounds=new Rectangle(Point.Empty,source.Size)};var area=JianyingWorkspace.TimelineDetailArea(saved);
                if(args[0]=="--timeline-crop"){LocalOcr.SaveDetailImage(args[1],args[2],area);return 0;}
                var reply=new System.Web.Script.Serialization.JavaScriptSerializer().Deserialize<OcrReply>(File.ReadAllText(args[2]));
                LocalOcr.MapWords(reply.items,area,2);saved.Words=reply.items;
                Check(reply.ok&&JianyingWorkspace.HasMediaOnTimeline(saved,args[3]),"saved failure screenshot proves expected timeline media");
                Check(!JianyingWorkspace.HasMediaOnTimeline(saved,"153.mp4"),"saved screenshot does not prove another episode");
                Console.WriteLine("PASS saved screenshot through production crop, OCR mapping and media guard");return 0;
            }
        }
        ManuscriptInput.Verify("第一句\r\n\r\n 第二句 ","第一句\n\n 第二句 ");checks++;
        ManuscriptInput.Verify("第一句\n第二句","第一句\u2029第二句");checks++;
        Throws(()=>ManuscriptInput.Verify("完整文稿","完整"),"truncated input rejected");
        Throws(()=>ManuscriptInput.Verify("甲乙丙丁","甲乙丙戊"),"same length wrong content rejected");
        Throws(()=>ManuscriptInput.Verify("甲\n\n乙","甲\n乙"),"missing blank line rejected");
        Throws(()=>ManuscriptInput.Verify(" 甲 ","甲"),"whitespace preserved");
        var timeline=new OcrFrame{Bounds=new Rectangle(0,0,1936,1040),Words=new[]{Word("53.mp400:01:13:03",98,797)}};
        Check(JianyingWorkspace.HasMediaOnTimeline(timeline,"53.mp4"),"timeline filename joined to duration accepted");
        timeline.Words=new[]{Word("50.m\u03c14 00:00:56:19",90,786,0.96)};
        Check(JianyingWorkspace.HasMediaOnTimeline(timeline,"50.mp4"),"recorded 50.mp4 OCR reads lowercase rho in extension");
        Check(!JianyingWorkspace.HasMediaOnTimeline(timeline,"5.mp4")&&!JianyingWorkspace.HasMediaOnTimeline(timeline,"150.mp4"),"extension correction preserves exact episode number");
        timeline.Words=new[]{Word("150.m\u03c14",90,786),Word("50.m\u03c140",90,825),Word("50.m\u03c14extra",90,860)};
        Check(!JianyingWorkspace.HasMediaOnTimeline(timeline,"50.mp4"),"extension correction rejects wrong prefixes and suffixes");
        timeline.Words=new[]{Word("sho\u03c1.mp4",90,786)};
        Check(!JianyingWorkspace.HasMediaOnTimeline(timeline,"shop.mp4"),"never normalizes filename stem");
        timeline.Words=new[]{Word("153.mp4",98,797)};Check(!JianyingWorkspace.HasMediaOnTimeline(timeline,"53.mp4"),"different episode suffix rejected");
        timeline.Words=new[]{Word("53.mp4",98,120)};Check(!JianyingWorkspace.HasMediaOnTimeline(timeline,"53.mp4"),"media library label is not timeline proof");
        timeline.Words=new[]{Word("53.mp4",98,797,0.2)};Check(!JianyingWorkspace.HasMediaOnTimeline(timeline,"53.mp4"),"low confidence filename rejected");
        timeline.Words=new[]{Word("字幕已经生成",98,760)};Check(!JianyingWorkspace.HasMediaOnTimeline(timeline,"53.mp4"),"subtitles alone never prove correct media");
        var mapped=new[]{Word("53.mp4",63,648)};LocalOcr.MapWords(mapped,new Rectangle(67,468,774,551),2);Check(mapped[0].x==98&&mapped[0].y==792&&mapped[0].width==30,"detail coordinates mapped to full window");
        var frame=new OcrFrame{Bounds=new Rectangle(0,0,1000,700),Words=new[]{Word(" 文稿匹配 ",20,200),Word("导出",900,10),Word("导出",500,650),Word("素材",20,50,0.2)}};
        Check(frame.Has("文稿匹配"),"whitespace normalization");Check(!frame.Has("素材"),"low confidence excluded");
        Throws(()=>frame.Need("导出"),"ambiguous text blocked");Check(frame.Need("导出",frame.Area(.8,0,.2,.1)).x==900,"region chooses actual button");
        Check(frame.Has("匹配",null,true),"explicit contains match");Throws(()=>frame.Need("开始识别"),"missing button blocked");
        var menu=new OcrFrame{Bounds=new Rectangle(0,0,1470,768),Words=new[]{Word("文箱匹配",20,360),Word("文稿匹配",145,125),Word("智能字慕",20,296)}};
        var nav=new Rectangle(0,70,110,384);
        Check(JianyingWorkspace.RecognitionEntries(menu,SubtitleMode.Manuscript,nav).Single().y==360,"known OCR variant stays in navigation and excludes pane heading");
        Check(JianyingWorkspace.RecognitionEntries(menu,SubtitleMode.Speech,nav).Single().y==296,"speech menu OCR variant");
        var key=JianyingWorkspace.ParseShortcut("Ctrl+Shift+K");Check(key.Key==75&&key.Modifiers.SequenceEqual(new ushort[]{17,16}),"configured key parsed");
        Check(JianyingWorkspace.ParseShortcut("D").Key==68,"custom delete binding");Check(JianyingWorkspace.ParseShortcut("Backspace").Key==8,"PR delete binding");
        Throws(()=>JianyingWorkspace.ParseShortcut("Alt+LeftMouseButton"),"mouse shortcut rejected");Throws(()=>JianyingWorkspace.ParseShortcut("Ctrl"),"modifier only rejected");
        Throws(()=>JianyingWorkspace.ParseShortcut("Ctrl+A+B"),"multiple primary keys rejected");Throws(()=>JianyingWorkspace.ParseShortcut("Ctrl+Ctrl+I"),"duplicate modifier rejected");
        string root=Path.Combine(Environment.CurrentDirectory,"work","jianying-vision-tests-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);string path=Path.Combine(root,"fixture.png");
        using(var image=new Bitmap(300,200))using(var g=Graphics.FromImage(image)){
            g.Clear(Color.FromArgb(30,30,30));using(var brush=new SolidBrush(Color.FromArgb(0,190,195)))g.FillEllipse(brush,140,140,20,20);
            g.FillRectangle(Brushes.White,148,145,4,10);g.FillRectangle(Brushes.White,145,148,10,4);image.Save(path);
        }
        frame=new OcrFrame{Window=IntPtr.Zero,Bounds=new Rectangle(0,0,300,200),SnapshotFile=path,Words=new OcrWord[0]};
        var add=JianyingWorkspace.FindAddIcon(frame,Word("167.mp4",50,175));Check(Math.Abs(add.X-150)<4&&Math.Abs(add.Y-150)<4,"visible add icon verified");
        Throws(()=>JianyingWorkspace.FindAddIcon(frame,Word("wrong.mp4",180,175)),"no add icon fails closed");
        using(var image=new Bitmap(200,100))using(var g=Graphics.FromImage(image)){
            g.Clear(Color.FromArgb(30,30,30));g.FillRectangle(Brushes.Gray,52,30,10,10);using(var b=new SolidBrush(Color.FromArgb(0,190,195)))g.FillRectangle(b,52,60,10,10);image.Save(path);
        }
        frame.SnapshotFile=path;
        Check(!JianyingWorkspace.Checkbox(frame,Word("视频导出",70,29)),"gray checkbox is off");Check(JianyingWorkspace.Checkbox(frame,Word("字幕导出",70,59)),"cyan checkbox is on");
        Check(JianyingWorkspace.Checkbox(frame,Word("✅字幕导出",52,59)),"OCR merged checked icon is located from pixels");
        Check(!JianyingWorkspace.Checkbox(frame,Word("□视频导出",52,29)),"OCR merged unchecked icon is located from pixels");
        Throws(()=>JianyingWorkspace.Checkbox(frame,Word("未知位置",130,29)),"unverified checkbox rejected");
        CheckSubtitleFormatScroll(Path.Combine(root,"export.png"));
        Console.WriteLine("PASS "+checks+" offline vision and shortcut checks (no desktop input)");return 0;
    }
}
