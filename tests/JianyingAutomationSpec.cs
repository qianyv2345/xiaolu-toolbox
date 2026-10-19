using System;
using System.Drawing;
using System.IO;
using System.Linq;
using Xiaolu.Jianying;

internal static class JianyingAutomationSpec {
    static int checks;
    static void Check(bool condition,string name){if(!condition)throw new Exception(name);checks++;}
    static void Throws(Action action,string name){bool caught=false;try{action();}catch{caught=true;}Check(caught,name);}
    static OcrWord Word(string text,int x,int y,double score=0.99){return new OcrWord{text=text,x=x,y=y,width=60,height=12,score=score};}
    static int Main(){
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
        Throws(()=>JianyingWorkspace.Checkbox(frame,Word("未知位置",130,29)),"unverified checkbox rejected");
        Console.WriteLine("PASS "+checks+" offline vision and shortcut checks (no desktop input)");return 0;
    }
}
