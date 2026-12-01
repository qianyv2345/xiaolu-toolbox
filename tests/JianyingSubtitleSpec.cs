using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Xiaolu.Jianying;

internal static class JianyingSubtitleSpec {
    static int checks;static string root;
    const string Good="1\n00:00:00,000 --> 00:00:01,500\n测试字幕\n\n2\n00:00:01,500 --> 00:00:02,000\n下一句\n";
    static void Check(bool value,string message){if(!value)throw new Exception(message);checks++;}
    static string Folder(string name){string p=Path.Combine(root,name);Directory.CreateDirectory(p);return p;}
    static void Put(string path,string text){File.WriteAllText(path,text,new UTF8Encoding(false));}
    static void Throws(Action action,string name){bool caught=false;try{action();}catch{caught=true;}Check(caught,name);}
    sealed class FakeWorkspace:ISubtitleWorkspace {
        internal int Imports,Clear,Guards,Recognitions,Exports;internal bool Invalid,WrongDraft,FailCleanup,CancelAfterExport;
        internal string Manuscript,TemporaryPath;internal CancellationTokenSource Source;
        public Task CheckOwnedDraft(CancellationToken t){Guards++;if(WrongDraft)throw new InvalidOperationException("草稿已切换");return Task.FromResult(0);}
        public Task ImportSingle(SubtitleJob j,CancellationToken t){Imports++;return Task.FromResult(0);}
        public Task Recognize(SubtitleJob j,SubtitleMode m,string text,CancellationToken t){Recognitions++;Manuscript=text;return Task.FromResult(0);}
        public Task ExportSrt(SubtitleJob j,string path,CancellationToken t){Exports++;TemporaryPath=path;Put(path,Invalid?"1\n00:00:00,000 --> 00:00:01,000\n":Good);if(CancelAfterExport)Source.Cancel();return Task.FromResult(0);}
        public Task ClearOwnedTimeline(CancellationToken t){Clear++;if(FailCleanup)throw new IOException("清理失败");return Task.FromResult(0);}
    }
    static void Run(){
        string media=Folder("素材"),texts=Folder("文稿"),output=Folder("输出");
        foreach(string name in new[]{"10.mp4","2.mp4","167.mp4","293.mp4"})Put(Path.Combine(media,name),"fake media");
        Put(Path.Combine(media,"ignore.png"),"image");Put(Path.Combine(texts,"第167集.md"),"第一句\n\n第二句");
        var speech=SubtitlePlan.Scan(media,"",output,SubtitleMode.Speech);
        Check(speech.Count==4,"filter only media");Check(Path.GetFileName(speech[0].MediaPath)=="2.mp4","natural order");Check(speech.All(j=>j.Ready),"speech needs no manuscript");
        var plan=SubtitlePlan.Scan(media,texts,output,SubtitleMode.Manuscript);
        Check(plan.Count(j=>j.Ready)==1,"only exact episode alias paired");
        Check(plan.Single(j=>j.Ready).ManuscriptPath.EndsWith("第167集.md"),"167 maps to 第167集");
        Check(plan.Single(j=>j.MediaPath.EndsWith("293.mp4")).Problem=="缺少对应文稿","missing is explicit");
        Check(SubtitlePlan.Episode("00167")=="167"&&SubtitlePlan.Episode("第00167集")=="167","leading zero alias");
        Check(SubtitlePlan.Episode("167预告")=="","no substring episode guess");
        Put(Path.Combine(texts,"167.txt"),"重复");Check(SubtitlePlan.Scan(media,texts,output,SubtitleMode.Manuscript).Single(j=>j.MediaPath.EndsWith("167.mp4")).Problem=="对应文稿不唯一","duplicate manuscript blocked");
        Put(Path.Combine(media,"2.mov"),"fake");Check(SubtitlePlan.Scan(media,"",output,SubtitleMode.Speech).Count(j=>j.Problem.Contains("重名"))==2,"duplicate output blocked");
        Put(Path.Combine(output,"167.srt"),Good);Check(SubtitlePlan.Scan(media,"",output,SubtitleMode.Speech).Single(j=>j.MediaPath.EndsWith("167.mp4")).Problem.Contains("已存在"),"existing output blocked");
        string empty=Path.Combine(texts,"empty.md");Put(empty,"");Throws(()=>SubtitlePlan.ReadManuscript(empty),"empty manuscript");Put(empty,new string('字',5001));Throws(()=>SubtitlePlan.ReadManuscript(empty),"long manuscript");
        string srt=Path.Combine(root,"check.srt");Put(srt,Good);Check(SrtCheck.Validate(srt)==2,"valid SRT");
        Put(srt,"1\n00:00:01,000 --> 00:00:00,000\n字幕");Throws(()=>SrtCheck.Validate(srt),"reverse time rejected");
        Put(srt,"1\n00:00:00,000 --> 00:00:01,000\n");Throws(()=>SrtCheck.Validate(srt),"blank text rejected");
        Put(srt,Good.Replace("2\n00:","3\n00:"));Throws(()=>SrtCheck.Validate(srt),"broken index rejected");
        string single=Folder("单条素材"),manuscripts=Folder("单条文稿");Put(Path.Combine(single,"167.mp4"),"sample");Put(Path.Combine(manuscripts,"第167集.md"),"台词原文\n\n下一句");
        var jobs=SubtitlePlan.Scan(single,manuscripts,Folder("成功"),SubtitleMode.Manuscript);var fake=new FakeWorkspace();
        new SubtitleBatch(fake).Run(jobs,SubtitleMode.Manuscript,j=>{},CancellationToken.None).GetAwaiter().GetResult();
        Check(fake.Imports==1&&fake.Clear==1&&fake.Guards==4,"owned guard at every stage");Check(fake.Manuscript=="台词原文\n\n下一句","manuscript preserved");Check(jobs[0].State.StartsWith("完成")&&SrtCheck.Validate(jobs[0].OutputPath)==2,"success only after valid export and cleanup");
        Check(Path.GetFileName(fake.TemporaryPath)=="167.srt"&&fake.TemporaryPath!=jobs[0].OutputPath,"Jianying export title matches media while staging stays isolated");
        Check(!Directory.Exists(Path.GetDirectoryName(fake.TemporaryPath)),"successful staging folder removed");
        jobs=SubtitlePlan.Scan(single,"",Folder("无效导出"),SubtitleMode.Speech);fake=new FakeWorkspace{Invalid=true};var invalid=fake;
        Throws(()=>new SubtitleBatch(invalid).Run(jobs,SubtitleMode.Speech,j=>{},CancellationToken.None).GetAwaiter().GetResult(),"invalid export fails");Check(fake.Clear==0&&!File.Exists(jobs[0].OutputPath),"invalid export never clears or publishes");
        Check(File.Exists(fake.TemporaryPath),"invalid staged export retained for diagnosis");
        jobs=SubtitlePlan.Scan(single,"",Folder("切换草稿"),SubtitleMode.Speech);fake=new FakeWorkspace{WrongDraft=true};var wrong=fake;
        Throws(()=>new SubtitleBatch(wrong).Run(jobs,SubtitleMode.Speech,j=>{},CancellationToken.None).GetAwaiter().GetResult(),"wrong draft fails");Check(fake.Imports==0,"wrong draft never imports");
        jobs=SubtitlePlan.Scan(single,"",Folder("中止"),SubtitleMode.Speech);var source=new CancellationTokenSource();fake=new FakeWorkspace{Source=source,CancelAfterExport=true};var cancelled=fake;
        Throws(()=>new SubtitleBatch(cancelled).Run(jobs,SubtitleMode.Speech,j=>{},source.Token).GetAwaiter().GetResult(),"cancel export wait");Check(fake.Clear==0&&!File.Exists(jobs[0].OutputPath),"cancel never publishes or clears");
        jobs=SubtitlePlan.Scan(single,"",Folder("清理失败"),SubtitleMode.Speech);fake=new FakeWorkspace{FailCleanup=true};var cleanup=fake;
        Throws(()=>new SubtitleBatch(cleanup).Run(jobs,SubtitleMode.Speech,j=>{},CancellationToken.None).GetAwaiter().GetResult(),"cleanup fails");Check(jobs[0].Published&&File.Exists(jobs[0].OutputPath)&&jobs[0].State.StartsWith("已保存，清理未完成"),"published file retained on cleanup failure");
        Put(Path.Combine(single,"168.mp4"),"sample");jobs=SubtitlePlan.Scan(single,"",Folder("重试未保存项"),SubtitleMode.Speech);
        Throws(()=>new SubtitleBatch(cleanup).Run(jobs,SubtitleMode.Speech,jobsChanged=>{},CancellationToken.None).GetAwaiter().GetResult(),"batch pauses after first output");
        fake=new FakeWorkspace();new SubtitleBatch(fake).Run(jobs.Where(job=>!job.Published).ToList(),SubtitleMode.Speech,jobsChanged=>{},CancellationToken.None).GetAwaiter().GetResult();
        Check(fake.Imports==1&&fake.Exports==1&&jobs.All(job=>job.Published&&File.Exists(job.OutputPath)),"manual batch retry leaves published output untouched and processes the remainder");
        jobs=SubtitlePlan.Scan(single,"",Folder("素材变更"),SubtitleMode.Speech);Put(Path.Combine(single,"167.mp4"),"changed media");Throws(()=>SubtitlePlan.CheckSource(jobs[0]),"source changes rejected");
    }
    static int Main(string[] args){
        if(args.Length==4&&args[0]=="--audit"){
            var jobs=SubtitlePlan.Scan(args[1],args[2],args[3],SubtitleMode.Manuscript);
            foreach(var j in jobs)Console.WriteLine(Path.GetFileName(j.MediaPath)+" -> "+(j.ManuscriptPath==null?"无文稿":Path.GetFileName(j.ManuscriptPath))+" : "+(j.Ready?"可处理":j.Problem));
            Console.WriteLine("TOTAL="+jobs.Count+" READY="+jobs.Count(j=>j.Ready));return 0;
        }
        if(args.Length==2&&args[0]=="--srt"){Console.WriteLine("VALID_CUES="+SrtCheck.Validate(args[1]));return 0;}
        root=Path.Combine(Environment.CurrentDirectory,"work","jianying-tests-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);Run();Console.WriteLine("PASS "+checks+" Jianying planner and batch simulation checks");return 0;
    }
}
