using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xiaolu.Desktop;

internal static class OneClickDeliverySpec {
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern bool SetProcessDPIAware();
    static int checks,sequence;
    static void Check(bool value,string name){if(!value)throw new Exception(name);checks++;}
    static T Field<T>(Form f,string name) where T:Control{return (T)f.Controls.Find(name,true).Single();}
    static async Task Wait(Func<bool> ready,string name){
        var watch=Stopwatch.StartNew();
        while(!ready()&&watch.Elapsed.TotalSeconds<45)await Task.Delay(80);
        Check(ready(),name);
    }
    static bool Same(string a,string b){return File.ReadAllBytes(a).SequenceEqual(File.ReadAllBytes(b));}
    static void Folders(string path,params string[] names){foreach(string n in names)Directory.CreateDirectory(Path.Combine(path,n));}
    static void Capture(Form form,string path){
        form.Refresh();Check(GetForegroundWindow()==form.Handle,"physical window is in foreground");
        using(var bitmap=new Bitmap(form.ClientSize.Width,form.ClientSize.Height)){
            using(var graphics=Graphics.FromImage(bitmap))graphics.CopyFromScreen(form.PointToScreen(Point.Empty),Point.Empty,bitmap.Size);
            bitmap.Save(path);
        }
    }
    static async Task Pipeline(string area,string reports){
        string first=Path.Combine(area,"pipeline1"),second=Path.Combine(area,"pipeline2");
        string stage=".xiaolu-stage-"+Guid.NewGuid().ToString("N");
        string src=Directory.CreateDirectory(Path.Combine(first,stage)).FullName;
        Directory.CreateDirectory(second);
        string movie=Path.Combine(src,"57.mp4"),srt=Path.Combine(src,"57.srt");
        var routes=new[]{new DeliveryItem("master"){first=first,second=second,preset="p"},new DeliveryItem("srt"){first=first,second=second}};
        foreach(string dir in new[]{first,second})foreach(string suffix in new[]{".mp4",".srt"})File.WriteAllText(Path.Combine(dir,"57"+suffix),"old");
        var approved=DeliveryNames.Conflicts(routes,true,false,new string[0],new[]{"57"});
        Check(approved.Count==4,"preflight checks both render and subtitle names on both sides");
        string job=DeliveryReports.NewJob(reports,Data.Map("project","test","dual",true,"items",routes,"stage",stage,"approved",approved,"ids",new[]{"57"}));
        File.WriteAllText(movie,"new movie");File.WriteAllText(srt,"new subtitle");
        var entry=Data.Map("timeline","57","exports",Data.Map("srt",Data.Map("status","ok","path",srt)));
        SettingsFile.Write(Path.Combine(job,"titles_000001.json"),Data.Serialize(entry));
        SettingsFile.Write(Path.Combine(job,DeliveryReports.Receipt),Data.Serialize(Data.Map("results",new[]{Data.Map("jobId","57","preset","p","status","ok","target",src,"outputPath",movie)},"exportStarted",true,"renderStarted",true)));
        var ready=new System.Threading.CountdownEvent(2);
        var release=new System.Threading.ManualResetEventSlim(false);
        bool both=false;
        int calls=0;
        string summary=await DeliveryRun.Continue(job,"test",async args=>{
            calls++;
            if(calls>1){
                both=await Task.Run(()=>ready.Wait(4000));
                release.Set();
                SettingsFile.Write(Path.Combine(job,"导出结果窗口_test.json"),"{}");
                SettingsFile.Write(Path.Combine(job,"结果_最终_test.json"),Data.Serialize(new[]{entry}));
                SettingsFile.Write(Path.Combine(job,"worker-ended.txt"),"ok");
            }
            return Data.Map("worker","running","rendering",true,"jobs",new[]{Data.Map("jobId","57","state","done")});
        },msg=>{
            if(msg.StartsWith("正在复制到第二地址")){ready.Signal();release.Wait(7000);}
        },()=>false,10);
        Check(both&&summary.StartsWith("交付完成"),"independent copies overlap while polling render and export: "+summary);
        foreach(string dir in new[]{first,second})Check(File.ReadAllText(Path.Combine(dir,"57.mp4"))=="new movie"&&File.ReadAllText(Path.Combine(dir,"57.srt"))=="new subtitle","staged promotion for both products");
        Check(File.ReadAllLines(Path.Combine(job,"传输记录.jsonl")).Length==4,"incremental and final reports do not transfer twice");
        File.Delete(Path.Combine(job,DeliveryReports.Done));
        using(var held=new FileStream(Path.Combine(second,"57.mp4"),FileMode.Open,FileAccess.Read,FileShare.None)){
            var resumed=await DeliveryRun.Continue(job,"test",x=>{throw new Exception("unexpected status");},x=>{},()=>false,1);
            Check(resumed.StartsWith("交付完成"),"receipt resume requires no destination read handle: "+resumed);
        }
        release.Dispose();ready.Dispose();
    }
    static void CleanupCases(string area){
        string root=Path.Combine(area,"retention");
        var cutoff=DateTime.UtcNow.AddDays(-30);
        Func<string,string,bool,string> sample=(name,marker,old)=>{
            string dir=Directory.CreateDirectory(Path.Combine(root,name)).FullName;
            if(marker!=""){string f=Path.Combine(dir,marker);File.WriteAllText(f,"test");if(old)File.SetLastWriteTimeUtc(f,cutoff.AddDays(-1));}
            return dir;
        };
        string expired=sample("_导出报告_20260101_010101_1","worker-ended.txt",true);
        string recent=sample("_导出报告_20260102_010101_1","worker-ended.txt",false);
        string pending=sample("_一键交付_20260101_010101_"+Guid.NewGuid().ToString("N"),"worker-ended.txt",true);
        string done=sample("_一键交付_20260101_010101_"+Guid.NewGuid().ToString("N"),DeliveryReports.Done,true);
        string unrelated=sample("普通目录","worker-ended.txt",true);
        string recovery=sample("_导出报告_20260103_010101_1","worker-ended.txt",true);
        File.WriteAllText(Path.Combine(recovery,"timeline_1.drt"),"only copy");
        string personal=sample("_导出报告_20260104_010101_1","worker-ended.txt",true);
        File.WriteAllText(Path.Combine(personal,"我的备注.txt"),"keep");
        DeliveryReports.Cleanup(root,cutoff);
        Check(!Directory.Exists(expired)&&!Directory.Exists(done),"expired completed reports cleaned");
        Check(new[]{recent,pending,unrelated,recovery,personal}.All(Directory.Exists),"recent reports, pending mirrors, user files and staged DRT retained");
    }
    static async Task Run(MainForm owner,Process bridge,string area,string network,string reportRoot,bool screen){
        await Pipeline(area,reportRoot);
        owner.PrepareMediaFixture();owner.Presets=new[]{"完整成片","压缩720p","无字幕有音乐","无字幕无音乐"};
        foreach(var timeline in owner.Timelines)timeline.Id="unique:"+timeline.Id;
        string primary=Path.Combine(area,"Local"),secondary=Path.Combine(network,"Secondary");
        Folders(primary,"720","成片","时间线","素材","无音乐","无字幕","字幕");
        Folders(secondary,"1成片","2压缩720p","3无字幕有音乐","4无字幕无音乐","5srt","6预告片","7海报","8时间线","9音乐音效打包","10工程图片","11分镜截图","12人物大头");
        var a=DeliveryFolders.Match(primary);var b=DeliveryFolders.Match(secondary);
        var expected1=new[]{"成片","720","无字幕","无音乐","字幕","时间线","素材"};
        var expected2=new[]{"1成片","2压缩720p","3无字幕有音乐","4无字幕无音乐","5srt","8时间线","9音乐音效打包"};
        for(int i=0;i<7;i++){string k=DeliveryFolders.Keys[i];Check(Path.GetFileName(a[k])==expected1[i],"plain "+k);Check(Path.GetFileName(b[k])==expected2[i],"numbered "+k);}
        var naming=new[]{new DeliveryItem("srt"){first=a["srt"],second=b["srt"]},new DeliveryItem("drt"){first=a["drt"],second=b["drt"]},new DeliveryItem("media"){first=a["media"],second=b["media"]}};
        foreach(var r in naming)foreach(string dir in new[]{r.first,r.second}){
            if(r.key=="media")Directory.CreateDirectory(Path.Combine(dir,"57"));
            else File.WriteAllText(Path.Combine(dir,"57."+r.key),"prior");
        }
        var conflicts=DeliveryNames.Conflicts(naming,true,false,new string[0],new[]{"57"});
        Check(conflicts.Count==6,"both addresses checked for exact subtitle, DRT and media slot conflicts");
        string oldSubtitle=Path.Combine(a["srt"],"57.srt"),fresh=Path.Combine(a["srt"],"new.tmp");
        File.WriteAllText(fresh,"updated");
        bool refused=false;
        try{DeliveryFiles.Commit(fresh,oldSubtitle,"");}catch(IOException){refused=true;}
        Check(refused&&File.ReadAllText(oldSubtitle)=="prior","unapproved overwrite preserves oldSubtitle subtitle");
        DeliveryFiles.Commit(fresh,oldSubtitle,conflicts[oldSubtitle]);
        Check(File.ReadAllText(oldSubtitle)=="updated"&&!File.Exists(fresh),"confirmed overwrite keeps the timeline basename");
        bool duplicateRejected=false;
        try{DeliveryFolders.Validate(new[]{new DeliveryItem("srt"){first=a["srt"],second=Path.Combine(network,"Local","字幕")}},true,reportRoot);}
        catch(IOException){duplicateRejected=true;}
        Check(duplicateRejected,"the same physical destination through different names cannot count as two copies");
        string nested=Path.Combine(area,"nested");Folders(Path.Combine(nested,"交付"),"01完整成片","srt","无字幕无音乐");
        Check(DeliveryFolders.Match(nested)["srt"].EndsWith("srt"),"single nested delivery template");
        Folders(nested,"完整成片","成片","无字幕无音乐");
        Check(DeliveryFolders.Best("master",new[]{"完整成片","成片"},x=>x)=="","ambiguous folder requires manual choice");
        Check(DeliveryFolders.Best("srt",new[]{"无字幕","有字幕有音乐","3无字幕有音乐"},x=>x)=="","render folders never capture subtitles");
        CleanupCases(area);
        Directory.CreateDirectory(Path.Combine(area,"source"));
        foreach(string n in new[]{"画面61.mov","画面62.mov","配乐.wav"})File.WriteAllText(Path.Combine(area,"source",n),"source data "+n);
        var log=new List<string>();string job=null;
        Func<string,object,Task<object>> submit=(action,args)=>Task.Run(()=>{
            lock(bridge){
                log.Add(action);string id=(++sequence).ToString();
                if(action=="deliver")job=Data.Text(args,"job");
                bridge.StandardInput.WriteLine(Data.Serialize(Data.Map("action",action,"id",id,"projectId","media-fixture","args",args)));
                string line;
                while((line=bridge.StandardOutput.ReadLine())!=null){
                    if(!line.StartsWith("XIAOLU:"))continue;
                    var msg=Data.Parse(line.Substring(7));if(Data.Text(msg,"type")!="response"||Data.Text(msg,"id")!=id)continue;
                    if(!Data.Bool(msg,"ok"))throw new IOException(Data.Text(msg,"error"));
                    // An already validated secondary directory becomes unavailable during transfer.
                    if(action=="deliver"&&Data.Items(Data.Get(args,"configs")).Length==4){
                        File.WriteAllText(Path.Combine(b["srt"],"61.srt"),"preserve existing different file");
                        Directory.Delete(b["720"],false);
                        string part=".xiaolu-"+Path.GetFileName(job).Split('_').Last()+".partial";
                        File.WriteAllText(Path.Combine(b["master"],part),"interrupted transfer");
                    }
                    return Data.Get(msg,"data");
                }
                throw new IOException("模拟连接进程退出："+bridge.StandardError.ReadToEnd());
            }
        });
        int picks=0;
        using(var dialog=owner.CreateDeliveryDialog(submit,(ownerForm,title,old)=>++picks==1?primary:secondary,reportRoot)){
            dialog.TopMost=true;dialog.Show(owner);dialog.Activate();
            var grid=Field<DataGridView>(dialog,"DeliveryGrid");var dual=Field<CheckBox>(dialog,"DeliveryDual");
            var start=Field<Button>(dialog,"DeliveryStart");var message=Field<TextBox>(dialog,"DeliveryMessage");
            Check(!grid.Columns["second"].Visible,"single destination is the initial mode");dual.Checked=true;
            Field<Button>(dialog,"DeliveryMatchFirst").PerformClick();await Wait(()=>Convert.ToString(grid.Rows[6].Cells[3].Value)==a["media"]&&start.Enabled,"first matched via UI");
            Field<Button>(dialog,"DeliveryMatchSecond").PerformClick();await Wait(()=>Convert.ToString(grid.Rows[6].Cells[4].Value)==b["media"]&&start.Enabled,"second matched independently via UI");
            foreach(var color in Palette.All){
                color.Apply(dialog);((ThemedForm)dialog).ApplyWindowTheme(color);
                foreach(bool minimum in new[]{false,true}){
                    dialog.Size=minimum?dialog.MinimumSize:new Size(1080,740);await Task.Delay(50);
                    Check(start.RectangleToScreen(start.ClientRectangle).Bottom<=dialog.RectangleToScreen(dialog.ClientRectangle).Bottom,"actions visible "+color.Name);
                    Check(grid.Rows.Count==7&&grid.Columns["second"].Visible,"all seven routes and both columns available "+color.Name);
                    if(screen&&(color.Name=="浅樱粉"||color.Name=="曜石黑"||color.Name=="纯净白")){
                        dialog.Activate();await Task.Delay(90);Capture(dialog,Path.Combine(area,color.Name+(minimum?"-minimum":"-normal")+".png"));
                    }
                }
            }
            grid.CurrentCell=grid.Rows[6].Cells[1];
            Check(Field<TextBox>(dialog,"DeliverySecond").Text==b["media"],"manual editor bound to selected row");
            string manual=Path.Combine(area,"手选素材");Directory.CreateDirectory(manual);
            Field<TextBox>(dialog,"DeliveryFirst").Text=manual;
            Check(Convert.ToString(grid.Rows[6].Cells[3].Value)==manual&&Convert.ToString(grid.Rows[6].Cells[4].Value)==b["media"],"manual change affects one destination only");
            Field<TextBox>(dialog,"DeliveryFirst").Text=a["media"];
            File.WriteAllText(Path.Combine(a["master"],"unrelated.mp4"),"outside this delivery");
            // Simulate a secondary file appearing after the conflict check.
            start.PerformClick();
            await Wait(()=>job!=null&&File.Exists(Path.Combine(job,DeliveryReports.Summary)),"end-to-end receipt and transfer: "+message.Text);
            Check(!File.Exists(Path.Combine(job,DeliveryReports.Done)),"conflicting secondary file keeps job pending");
            Check(File.ReadAllText(Path.Combine(b["srt"],"61.srt"))=="preserve existing different file","secondary collision never overwritten");
            Check(log.Count(x=>x=="deliver")==1,"one submission");
            Check(Data.Number(Data.Parse(File.ReadAllText(Path.Combine(job,DeliveryReports.Receipt))),"added")==8,"one render per timeline / preset for both addresses");
            Check(!File.Exists(Path.Combine(b["master"],"unrelated.mp4")),"unrelated earlier render excluded");
            dialog.Close();
        }
        File.Move(Path.Combine(b["srt"],"61.srt"),Path.Combine(b["srt"],"original.srt"));
        Directory.CreateDirectory(b["720"]);
        Check(File.ReadAllText(Path.Combine(job,DeliveryReports.Summary)).Contains("第二地址无法访问"),"unavailable destination recorded while local outputs survived");
        string paused=await DeliveryRun.Continue(job,"media-fixture",x=>{throw new Exception("paused run contacted Resolve");},x=>{},()=>true,1);
        Check(paused.Contains("暂停")&&!File.Exists(Path.Combine(job,DeliveryReports.Done)),"paused transfer stays resumable");
        string final=await DeliveryRun.Continue(job,"media-fixture",x=>{throw new Exception("resume must use verified files with no queue resubmission or status query");},x=>{},()=>false,1);
        Check(final.StartsWith("交付完成")&&File.Exists(Path.Combine(job,DeliveryReports.Done)),"retry only transfers pending material: "+final);
        foreach(string k in DeliveryFolders.Keys){
            foreach(string name in new[]{"61","62"}){
                if(k=="media")foreach(string filename in new[]{"画面"+name+".mov","配乐.wav"})
                    Check(Same(Path.Combine(a[k],name,filename),Path.Combine(b[k],name,filename)),"both media trees "+filename);
                else{
                    string file=name+(k=="srt"?".srt":k=="drt"?".drt":".mp4");
                    Check(Same(Path.Combine(a[k],file),Path.Combine(b[k],file)),"identical "+k+" "+name);
                }
            }
        }
        Check(File.ReadAllText(Path.Combine(b["srt"],"61.srt")).Contains("00:00:00,480 --> 00:00:01,720"),"native SRT timing");
        Check(!Directory.EnumerateFiles(secondary,"*.partial",SearchOption.AllDirectories).Any(),"interrupted transfer staging recovered");
        Check(!Directory.GetFiles(secondary,"*.json",SearchOption.AllDirectories).Any()&&!Directory.GetFiles(primary,"*.txt",SearchOption.AllDirectories).Any(),"reports and manifests stay out of both destinations");
        string ordinary=Directory.CreateDirectory(Path.Combine(secondary,"standalone")).FullName;
        var exported=await submit("export",Data.Map("ids",new[]{"unique:timeline-61"},"reportRoot",reportRoot,"options",Data.Map("drt",true,"drtDir",ordinary,"delivery",true)));
        string report=Data.Text(exported,"job");await Wait(()=>File.Exists(Path.Combine(report,"worker-ended.txt")),"standalone worker finished");
        Check(Path.GetDirectoryName(report)==reportRoot&&Path.GetFileName(report).StartsWith("_导出报告_")&&Directory.GetFileSystemEntries(ordinary).Length==1&&File.Exists(Path.Combine(ordinary,"61.drt")),"ordinary export from local report staging to shared DRT directory");
        var one=Data.Map("key","srt","enabled",true,"first",ordinary,"second","","preset","");
        string[] singleId={"unique:timeline-62"};
        string single=DeliveryReports.NewJob(reportRoot,Data.Map("project","media-fixture","ids",singleId,"items",new[]{one},"dual",false));
        var singleArgs=Data.Map("job",single,"ids",singleId,"configs",new object[0],"options",Data.Map("srt",true,"track",1,"srtDir",ordinary));
        await submit("deliver",singleArgs);
        string singleResult=await DeliveryRun.Continue(single,"media-fixture",x=>submit("delivery_status",x),x=>{},()=>false,100);
        Check(singleResult.StartsWith("交付完成")&&File.Exists(Path.Combine(ordinary,"62.srt")),"export-only one-click batch to one network destination");
        bool repeatBlocked=false;
        try{await submit("deliver",singleArgs);}catch(IOException error){repeatBlocked=error.Message.Contains("已提交");}
        Check(repeatBlocked&&Directory.GetFiles(ordinary,"*.srt").Length==1,"replaying the same native receipt never exports twice");
        string subset=Directory.CreateDirectory(Path.Combine(area,"subset")).FullName;
        string captions=Directory.CreateDirectory(Path.Combine(subset,"字幕")).FullName;
        Folders(subset,"时间线","素材","成片","无字幕");
        string partial=Path.Combine(area,"partial-second");
        Folders(partial,"字幕","成片","无字幕");
        foreach(var t in owner.Timelines)t.Checked=false;
        object sent=null;
        using(var dialog=owner.CreateDeliveryDialog((action,args)=>{if(action=="deliver")sent=args;return submit(action,args);},
            (f,title,old)=>title.Contains("第二")?partial:subset,reportRoot)){
            dialog.Show(owner);
            var grid=Field<DataGridView>(dialog,"DeliveryGrid");var message=Field<TextBox>(dialog,"DeliveryMessage");
            var start=Field<Button>(dialog,"DeliveryStart");Field<CheckBox>(dialog,"DeliveryDual").Checked=false;
            Field<Button>(dialog,"DeliveryMatchFirst").PerformClick();
            await Wait(()=>message.Text.Contains("待选择目录"),"missing selected directories are listed");
            foreach(DataGridViewRow row in grid.Rows)row.Cells[0].Value=new[]{"完整成片","无字幕有音乐","字幕 SRT","时间线 DRT","已用素材"}.Contains(Convert.ToString(row.Cells[1].Value));
            Check(!message.Text.Contains("待选择目录")&&start.Enabled,"removing unneeded products clears stale warnings and allows selecting a timeline");
            Field<CheckBox>(dialog,"DeliveryDual").Checked=true;
            Field<Button>(dialog,"DeliveryMatchSecond").PerformClick();
            await Wait(()=>start.Enabled&&message.Text.Contains("已填写"),"partial second address accepted");
            using(var timer=new Timer{Interval=30}){
                timer.Tick+=(s,e)=>{
                    var picker=Application.OpenForms.Cast<Form>().FirstOrDefault(f=>f.Text=="选择交付时间线");
                    if(picker==null)return;timer.Stop();
                    var timelines=Field<DataGridView>(picker,"DeliveryTimelineList");
                    timelines.Rows[0].Cells[0].Value=true;
                    Field<Button>(picker,"DeliveryUseTimelines").PerformClick();
                };
                timer.Start();start.PerformClick();
                await Wait(()=>sent!=null&&message.Text.Contains("交付完成"),"mixed routes finish in one delivery");
            }
            Check(Data.Items(Data.Get(sent,"ids")).Length==1&&Data.Items(Data.Get(sent,"configs")).Length==2&&
                Data.Bool(Data.Get(sent,"options"),"srt")&&Data.Bool(Data.Get(sent,"options"),"drt"),"only selected timeline and products sent to Resolve");
            foreach(string path in new[]{@"字幕\61.srt",@"成片\61.mp4",@"无字幕\61.mp4"})
                Check(Same(Path.Combine(subset,path),Path.Combine(partial,path)),"both addresses receive "+path);
            Check(File.Exists(Path.Combine(subset,"时间线","61.drt"))&&File.Exists(Path.Combine(subset,"素材","61","配乐.wav"))&&Directory.GetFileSystemEntries(partial).Length==3,"DRT and media exported only to first address");
            dialog.Close();
        }
        string mergeFirst=Path.Combine(area,"merge-first"),mergeSecond=Path.Combine(area,"merge-second");
        Folders(mergeFirst,"3-srt","5-工程打包");Folders(mergeSecond,"3-srt","5-工程打包");
        owner.Timelines[0].Checked=true;owner.Timelines[1].Checked=false;
        object mergeSent=null;
        using(var dialog=owner.CreateDeliveryDialog((action,args)=>{if(action=="deliver")mergeSent=args;return submit(action,args);},
            (f,title,old)=>title.Contains("第二")?mergeSecond:mergeFirst,reportRoot)){
            dialog.Show(owner);
            var grid=Field<DataGridView>(dialog,"DeliveryGrid");var message=Field<TextBox>(dialog,"DeliveryMessage");
            var start=Field<Button>(dialog,"DeliveryStart");
            foreach(DataGridViewRow row in grid.Rows)row.Cells[0].Value=new[]{"字幕 SRT","时间线 DRT","已用素材"}.Contains(Convert.ToString(row.Cells[1].Value));
            Field<CheckBox>(dialog,"DeliveryDual").Checked=true;
            Field<CheckBox>(dialog,"DeliveryMergeMode").Checked=true;
            Field<CheckBox>(dialog,"DeliveryMergeDrt").Checked=true;
            Field<CheckBox>(dialog,"DeliveryMergeSrt").Checked=false;
            Field<CheckBox>(dialog,"DeliveryMergeMedia").Checked=true;
            Field<Button>(dialog,"DeliveryMatchFirst").PerformClick();
            await Wait(()=>!message.Text.Contains("正在匹配"),"merge first match completes");
            Field<Button>(dialog,"DeliveryMatchSecond").PerformClick();
            await Wait(()=>!message.Text.Contains("正在匹配")&&message.Text.Contains("合并模式"),"merge second match syncs 工程打包");
            start.PerformClick();
            await Wait(()=>mergeSent!=null&&message.Text.Contains("交付完成"),"merged dual-address delivery finishes");
            Check(Data.Bool(Data.Get(mergeSent,"options"),"drtInFolder")&&!Data.Bool(Data.Get(mergeSent,"options"),"srtInFolder"),"drtInFolder enabled while srt stays flat");
            Check(Same(Path.Combine(mergeFirst,"5-工程打包","61","61.drt"),Path.Combine(mergeSecond,"5-工程打包","61","61.drt")),"merged DRT lands inside timeline folder on both addresses");
            Check(Same(Path.Combine(mergeFirst,"5-工程打包","61","配乐.wav"),Path.Combine(mergeSecond,"5-工程打包","61","配乐.wav")),"merged media lands alongside DRT on both addresses");
            Check(Same(Path.Combine(mergeFirst,"3-srt","61.srt"),Path.Combine(mergeSecond,"3-srt","61.srt")),"unmerged SRT stays flat on both addresses");
            dialog.Close();
        }
        if(network.StartsWith(@"\\")){
            Check(PathPicker.StartFolder(secondary,area)==secondary,"reachable shared folder is the initial directory");
            Check(PathPicker.StartFolder("",secondary)==secondary,"shared last-directory fallback survives");
            Check(PathPicker.StartFolder(captions,secondary,true)==subset&&PathPicker.StartFolder(b["srt"],area,true)==secondary,"parent matching preserves local and UNC roots");
        }
        Console.WriteLine("PASS "+checks+" delivery checks. Second address "+secondary+"; reports "+reportRoot);
    }
    [STAThread]static int Main(string[] args){
        SetProcessDPIAware();Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        string area=args[0],network=args[1],reports=args[2];int code=1;
        Settings.Folder=Path.Combine(area,"settings");Settings.FilePath=Path.Combine(Settings.Folder,"设置.json");
        var info=new ProcessStartInfo(Environment.GetEnvironmentVariable("DELIVERY_TEST_PY"),"tests/run_lua.py tests/delivery_fixture.lua"){
            UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardInput=true,RedirectStandardError=true,
            StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8};
        Console.InputEncoding=new UTF8Encoding(false);
        using(var bridge=Process.Start(info))using(var owner=new MainForm(null,true)){
            bridge.StandardInput.AutoFlush=true;
            owner.Shown+=async(s,e)=>{try{await Run(owner,bridge,area,network,reports,args.Contains("--screen"));code=0;}
                catch(Exception error){Console.WriteLine(error);}
                finally{bridge.StandardInput.Close();owner.TestClose();}};
            Application.Run(owner);if(!bridge.WaitForExit(3000))bridge.Kill();
        }
        return code;
    }
}
