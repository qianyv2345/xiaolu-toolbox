using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Collections.Generic;
using System.Threading.Tasks;
using Xiaolu.Desktop;
using Xiaolu.Recording;
internal static class UpdateSpec {
    static int checks;static void Check(bool value,string message){checks++;if(!value)throw new Exception(message);}
    // Stop at request creation so this test never contacts GitHub or reads a token.
    sealed class ReleaseRequestProbe : IWebRequestCreate {
        internal SecurityProtocolType? Observed;
        public WebRequest Create(Uri uri){
            Observed=ServicePointManager.SecurityProtocol;
            throw new OperationCanceledException();
        }
    }
    static void ReviewFirstUpdateRequest(){
        var probe=new ReleaseRequestProbe();
        Check(WebRequest.RegisterPrefix("https://api.github.com/repos/"+ReleaseUpdate.Repository+"/releases/latest",probe),"register offline update probe");
        var saved=ServicePointManager.SecurityProtocol;
        try{
            foreach(var initial in new[]{SecurityProtocolType.Tls,SecurityProtocolType.Tls12,(SecurityProtocolType)0}){
                ServicePointManager.SecurityProtocol=initial;
                probe.Observed=null;
                try{ReleaseUpdate.Latest();}catch(OperationCanceledException){}
                var expected=initial==0?initial:initial|SecurityProtocolType.Tls12;
                Check(probe.Observed==expected,"first update request with "+initial+" should use "+expected+", observed "+probe.Observed);
            }
        }finally{ServicePointManager.SecurityProtocol=saved;}
    }
    static void ReviewHistory(string root){
        string file=Path.Combine(root,"history","任务记录.json");var history=new TaskHistory(file);
        string qc=history.Begin("timeline_qc","p1","项目",Data.Map("current",true,"rules",Data.Map("gaps",true),"ids",new[]{"old-selection"}));
        history.Finish(qc,Data.Map("timelines",new[]{Data.Map("id","t1")},"findings",new[]{Data.Map("level","警告")},"message","1 条记录"),null);
        string render=history.Begin("render","p1","项目",Data.Map("ids",new[]{"t1"}));
        history.Finish(render,Data.Map("failed",1,"results",new[]{Data.Map("name","1","jobId","j1","status","unverified","message","未能确认")},"message","入队需核对"),null);
        history.Begin("copy","p2","另一个项目",Data.Map());
        var restored=new TaskHistory(file);var list=restored.Read("p1");
        Check(list.Length==2&&Data.Text(list[0],"state")=="需要核对"&&Data.Text(list[0],"detail").Contains("j1"),"partial render preserves native job identifier");
        Check(Data.Text(list[1],"state")=="有复核记录"&&Data.Bool(Data.Get(list[1],"rules"),"gaps")&&Data.Items(Data.Get(list[1],"ids")).Single().ToString()=="t1","QC retry scope is the checked timeline, not stale UI selection");
        Check(Data.Text(restored.Read("p2").Single(),"state")=="中断待核对"&&Data.Get(list[0],"ids")==null,"interrupted writes kept for review; no replay payload");
        Check(!TaskHistory.Supports("tick")&&!TaskHistory.Supports("media_bin_select"),"polling and navigation stay out of batch history");
        string bad=Path.Combine(root,"损坏记录.json");File.WriteAllText(bad,"broken");
        var damaged=new TaskHistory(bad);Check(damaged.Begin("render","p","项目",Data.Map())==null&&File.ReadAllText(bad)=="broken"&&damaged.Notice!="","unreadable history preserved and surfaced");
    }
    static void ReviewSettingsAndUpdates(string root){
        Settings.Folder=Path.Combine(root,"settings");Directory.CreateDirectory(Settings.Folder);
        Settings.FilePath=Path.Combine(Settings.Folder,"设置.json");
        File.WriteAllText(Settings.FilePath,Data.Serialize(Data.Map("futureField",17,"projects",Data.Map("p",Data.Map("external","first")))));
        var early=Settings.Load();var late=Settings.Load();
        Data.Obj(early.Project("p"))["qualityRules"]=Data.Map("gaps",false);early.Save();
        Data.Obj(late.Project("p"))["audioRoles"]=Data.Map("2","对白");late.Save();
        var disk=Settings.ParseSettings(File.ReadAllText(Settings.FilePath));
        Check(Data.Number(disk,"futureField")==17,"unrecognized global field retained");
        var p=Data.Get(Data.Get(disk,"projects"),"p");
        Check(Data.Text(p,"external")=="first"&&Data.Get(p,"qualityRules")!=null&&Data.Text(Data.Get(p,"audioRoles"),"2")=="对白","independent changes to same project merged");
        late.RememberXingJiangProject("p","相同剧名");
        Check(!late.AmbiguousXingJiangName("p","相同剧名"),"single known project remains compatible with protocol 1");
        late.RememberXingJiangProject("p2","相同剧名");
        Check(Settings.Load().AmbiguousXingJiangName("p","相同剧名"),"known name collision persists across restarts");
        File.WriteAllText(Settings.FilePath,"{损坏");
        var damaged=Settings.Load();Check(damaged.LoadWarning!=""&&damaged.Theme=="浅樱粉","damaged configuration gets a recovery message and defaults");
        damaged.AlwaysOnTop=true;damaged.Save();
        Check(File.ReadAllText(Directory.GetFiles(Settings.Folder,"*.damaged").Single())=="{损坏"&&Settings.Load().AlwaysOnTop,"damaged original saved byte-for-byte before replacement");
        var version=new Version(6,6,7,0);
        Func<string,bool,bool,ReleaseUpdate> rel=(v,draft,pre)=>ReleaseUpdate.Newer(Data.Map("draft",draft,"prerelease",pre,"tag_name",v,"body","更新说明"),version);
        Check(rel("v6.6.7",false,false)==null&&rel("6.6.7.0",false,false)==null,"equal-length and omitted zero components");
        Check(rel("v6.6.10",false,false).Notes=="更新说明"&&rel("v6.7",false,false)!=null,"numeric release and notes");
        Check(rel("v6.6.12-beta.1",false,false)==null&&rel("v7.0",true,false)==null&&rel("v7.0",false,true)==null,"drafts, tagged candidates and prereleases excluded");
        string output=Path.Combine(root,"55.wav");File.WriteAllText(output,"fixture");
        Check(XingJiangBridgeService.OutputFiles(root,new[]{output,output.ToUpperInvariant()},true).Length==1,"duplicate callback output removed");
        bool failed=false;try{XingJiangBridgeService.OutputFiles(root,new[]{Path.Combine(root,"missing.wav")},true);}catch(FileNotFoundException){failed=true;}Check(failed,"missing explicit output must not scan the directory");
        failed=false;try{XingJiangBridgeService.OutputFiles(root,new string[0],true);}catch(IOException){failed=true;}Check(failed,"empty external callback cannot import unrelated files");
        string oldScope=XingJiangBridgeService.ProjectOutputDirectory(root,"old"),newScope=XingJiangBridgeService.ProjectOutputDirectory(root,"new");
        Check(Path.GetFileName(newScope)=="resolve-11507a0e2f5e69d5dfa40a62a1bd7b6ee57e6bcd85c67c9b8431b36fff21c437","project scope agrees with the Python sender");
        Directory.CreateDirectory(oldScope);
        string oldOutput=Path.Combine(oldScope,"55.wav");File.WriteAllText(oldOutput,"old");
        failed=false;try{XingJiangBridgeService.OutputFiles(root,new string[0],false,"new");}catch(IOException){failed=true;}Check(failed,"manual return never falls back to mixed or other project files");
        Directory.CreateDirectory(newScope);
        string newOutput=Path.Combine(newScope,"55.wav");File.WriteAllText(newOutput,"new");
        Check(XingJiangBridgeService.OutputFiles(root,new string[0],false,"new").Single()==newOutput,"manual return imports only the current project scope");
        failed=false;try{XingJiangBridgeService.OutputFiles(newScope,new[]{newOutput,oldOutput},true,"new");}catch(IOException){failed=true;}Check(failed,"automatic return rejects the whole list if a file is scoped to another project");
        string mixed=Path.Combine(root,"智能修正输出");Directory.CreateDirectory(mixed);
        string mixedOutput=Path.Combine(mixed,"55.wav");File.WriteAllText(mixedOutput,"legacy");
        failed=false;try{XingJiangBridgeService.OutputFiles(mixed,new[]{mixedOutput},true,"new");}catch(IOException){failed=true;}Check(failed,"explicit legacy mixed output is not imported automatically");
        Check(XingJiangBridgeService.ResolveProjectDirectory(root,"..")==""&&Path.GetDirectoryName(XingJiangBridgeService.ResolveProjectDirectory(root,@"A\B"))==root,"project directory is a single child of configured root");
        Directory.CreateDirectory(Path.Combine(root,"《项目》"));
        Check(XingJiangBridgeService.ResolveProjectDirectory(root,"项目")==Path.Combine(root,"《项目》"),"existing bracketed workspace preserved");
        using(var svc=new XingJiangBridgeService(19822,Path.Combine(root,"context","context.json"))){
            string context=Path.Combine(root,"context","context.json");
            svc.UpdateContext(true,"p","test",root,"",new object[]{"A"});
            svc.UpdateContext(true,"p","test",root,"",new object[]{"B"});
            Check(Data.Items(Data.Get(Data.Parse(File.ReadAllText(context)),"presets")).Single().ToString()=="B","preset-only context change published to disk");
        }
        var dates=new[]{BinClip.Read(Data.Map("id","1","name","a","added","无日期")),BinClip.Read(Data.Map("id","2","name","b","added","2026-11-29 08:00:00"))};
        Check(dates[0].AddedTime==null&&dates[1].AddedTime.HasValue,"unknown import dates stay unknown");
    }
    static int PeerRoundTrip(int port,string root){
        var listener=new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback,0);listener.Start();
        int local=((System.Net.IPEndPoint)listener.LocalEndpoint).Port;listener.Stop();
        using(var bridge=new XingJiangBridgeService(local,Path.Combine(root,"context.json"))){
            bool accepted=false;
            bridge.StartHttp((name,id,dir,files)=>{
                if(name!="互通测试"||id!="isolated-p"||dir!=root)throw new IOException("项目或输出目录不一致");
                var outputs=XingJiangBridgeService.OutputFiles(dir,files,true);
                accepted=outputs.Length==1&&outputs[0]==Path.Combine(root,"12.srt");
                if(!accepted)throw new IOException("输出清单不一致");
                return Task.FromResult(Data.Map("message","夹具已收到字幕回调"));
            });
            Check(bridge.HttpListening,"local receiver available");
            bridge.UpdateContext(true,"isolated-p","互通测试",root,"",new object[0]);
            var json=XingJiangBridgeService.HandoffJson("isolated-p","互通测试",root,root,"16:9",new[]{Path.Combine(root,"12.mp4")},false);
            var sent=XingJiangBridgeService.SendToPeer(port,json);
            Check(sent.Item1&&accepted,"peer callback and native sender round trip: "+sent.Item2);
        }
        Console.WriteLine("PASS C# to Python handoff and Python to C# output callback");return 0;
    }
    static int Main(string[] args){try{
        if(args.Length==2&&args[0]=="--subtitle-receipts"){SubtitleDeliverySpec.Run(args[1]);return 0;}
        if(args.Length==3&&args[0]=="--peer-roundtrip")return PeerRoundTrip(Int32.Parse(args[1]),args[2]);
        string root=Path.Combine(Path.GetTempPath(),"XiaoluUpdateSpec-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
        string a=Path.Combine(root,"素材甲"),b=Path.Combine(root,"素材乙");Directory.CreateDirectory(a);Directory.CreateDirectory(b);Directory.CreateDirectory(Path.Combine(a,"子目录"));
        Check(SyncSources.Validated(new[]{a,a.ToUpperInvariant()+"\\",b},true).Length==2,"duplicate paths normalize without losing other roots");
        Check(SyncSources.Read(Data.Map("syncSource",a),"syncSources","syncSource").SequenceEqual(new[]{a}),"legacy single-folder settings load");
        Check(SyncSources.Read(Data.Map("syncSources",new[]{a,b},"syncSource",a),"syncSources","syncSource").Length==2,"multi-folder settings take precedence");
        bool rejected=false;try{SyncSources.Validated(new[]{a,Path.Combine(a,"子目录")},true);}catch(InvalidOperationException){rejected=true;}Check(rejected,"nested source paths reject duplicate scans");
        rejected=false;string same=Path.Combine(root,"另外","素材甲");Directory.CreateDirectory(same);try{SyncSources.Validated(new[]{a,same},true);}catch(InvalidOperationException){rejected=true;}Check(rejected,"same-name roots reject ambiguous media-pool destination");
        rejected=false;try{SyncSources.Validated(new[]{a,Path.Combine(root,"不存在")},true);}catch(InvalidOperationException){rejected=true;}Check(rejected,"missing source rejects the complete selection");
        var targets=SyncSources.ReadTargets(Data.Map("mappings",new[]{Data.Map("source",same+"\\","targetId","other-bin")}),"mappings");
        Check(SyncSources.Validated(new[]{a,same},true,targets,"default-bin").Length==2,"same-name roots can target different bins");
        rejected=false;try{SyncSources.Validated(new[]{a,same},true,targets,"other-bin");}catch(InvalidOperationException){rejected=true;}Check(rejected,"explicit and default targets still detect name collisions");
        var mapping=SyncSources.Mappings(new[]{same.ToUpperInvariant(),b},targets);Check(mapping.Length==1&&Data.Text(mapping[0],"targetId")=="other-bin","mapping lookup normalizes source and retains only selected roots");
        Check(SyncSources.ReadTargets(Data.Map(),"syncMappings").Count==0,"old settings keep common target");
        var restoredTargets=SyncSources.ReadTargets(Data.Parse(Data.Serialize(Data.Map("syncMappings",mapping))),"syncMappings");Check(restoredTargets[SyncSources.Key(same)]=="other-bin","per-source target survives settings serialization");
        var time=new DateTime(2026,10,19,14,30,40);string name;using(var entry=RecordingName.Reserve(root,"",time)){name=entry.Path;Check(Path.GetFileName(name)=="2026-10-19 14-30.mp4","screen recordings use readable local minute");File.WriteAllText(name,"existing recording");}
        using(var next=RecordingName.Reserve(root,"",time)){Check(Path.GetFileName(next.Path)=="2026-10-19 14-30 (2).mp4","same-minute duplicates use a suffix");Check(File.ReadAllText(name)=="existing recording","old recordings are preserved");}
        using(var window=RecordingName.Reserve(root,"文稿:标题/测试*?",time)){Check(Path.GetFileName(window.Path)=="文稿_标题_测试__ 2026-10-19 14-30.mp4","window titles are included with invalid filename characters removed");}
        var parallel=Enumerable.Range(0,8).Select(i=>Task.Run(()=>RecordingName.Reserve(root,"同时录制",time))).ToArray();Task.WaitAll(parallel);var entries=parallel.Select(task=>task.Result).ToArray();
        Check(entries.Select(entry=>entry.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count()==8,"simultaneous reservations cannot pick the same filename");foreach(var entry in entries)entry.Dispose();
        Check(!Directory.GetFiles(root,"*.recording").Any(),"temporary name reservations are removed after completion");
        ReviewSettingsAndUpdates(root);
        ReviewHistory(root);
        ReviewFirstUpdateRequest();
        Console.WriteLine("PASS "+checks+" settings, release, bridge output, multi-folder and recording-name checks");return 0;
    }catch(Exception error){Console.Error.WriteLine(error);return 1;}}
}
