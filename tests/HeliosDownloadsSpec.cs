using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Collections;
using System.Collections.Generic;
using System.Web.Script.Serialization;
namespace Xiaolu.Desktop {
    internal static class Data {
        static readonly JavaScriptSerializer json=new JavaScriptSerializer();
        internal static Dictionary<string,object> Obj(object o){return o as Dictionary<string,object>??new Dictionary<string,object>();}
        internal static object Get(object o,string key){object value;return Obj(o).TryGetValue(key,out value)?value:null;}
        internal static string Text(object o,string key){return Convert.ToString(Get(o,key))??"";}
        internal static int Number(object o,string key,int fallback=0){int n;return Int32.TryParse(Text(o,key),out n)?n:fallback;}
        internal static bool Bool(object o,string key){return Get(o,key) is bool&&(bool)Get(o,key);}
        internal static object[] Items(object o){return o as object[]??(o is ArrayList?((ArrayList)o).ToArray():new object[0]);}
        internal static object Map(params object[] pairs){var d=new Dictionary<string,object>();for(int i=0;i<pairs.Length;i+=2)d[(string)pairs[i]]=pairs[i+1];return d;}
        internal static object Parse(string s){lock(json)return json.DeserializeObject(s);}
        internal static string Serialize(object o){lock(json)return json.Serialize(o);}
    }
    static class HeliosDownloadsSpec {
        const string project="c0a24d83-1de0-49da-8745-327693e6a61f";static int checks;
        static object Clip(int id,int order,string video,string number=null){return Data.Map("shotNumber",number??("60-"+id),"id",id,"order",order,"status",video==""?"generating":"completed","url",video==""?"":Url(video));}
        static string Url(string name){return "https://helios.tos-cn-beijing.volces.com/projects/"+project+"/videos/task/"+name+".mp4?signature=private";}
        static object Scan(params object[] clips){return Data.Map("namingVersion",2,"project",project,"chapter",60,"episode",60,"clips",clips);}
        static object Existing(params object[] clips){var data=Data.Obj(Scan(clips));data["includeExisting"]=true;return data;}
        static void Check(bool ok,string name){if(!ok)throw new Exception(name);checks++;Console.WriteLine("PASS "+name);}
        static void Reject(Action action,string name){try{action();}catch(InvalidOperationException){Check(true,name);return;}throw new Exception("Expected rejection: "+name);}
        static void Wait(HeliosDownloads service){for(int i=0;i<600&&Data.Number(service.Status(),"queued")>0;i++)Thread.Sleep(10);Check(Data.Number(service.Status(),"queued")==0,"queue drained");}
        static void Mp4(string url,string path){var data=new byte[32];Encoding.ASCII.GetBytes("ftyp").CopyTo(data,4);File.WriteAllBytes(path,data);}
        static int Main(string[] args){
            try{string root=Path.GetFullPath(args[0]);Directory.CreateDirectory(root);string folder=Path.Combine(root,"state"),downloads=Path.Combine(root,"videos");Directory.CreateDirectory(downloads);
                if(args.Length>1&&args[1]=="--serve"){
                    using(var server=new HeliosDownloads(folder,Mp4)){
                        server.PairRequested+=pair=>{if(pair.Project==project)server.CompletePair(pair,true);else server.CompletePair(pair,false);};
                        server.Configure(downloads,true);server.Start(18801);if(server.ListenerError!="")throw new Exception(server.ListenerError);Console.WriteLine(Data.Serialize(Data.Map("token",server.Token)));Console.ReadLine();}return 0;
                }
                if(args.Length>2&&args[1]=="--real-smoke"){
                    using(var server=new HeliosDownloads(folder)){server.Configure(downloads,true);server.Bind(project);var request=Data.Obj(Data.Parse(File.ReadAllText(args[2],Encoding.UTF8)));request["includeExisting"]=true;server.Scan(request);
                        for(int i=0;i<1200&&Data.Number(server.Status(),"queued")>0;i++)Thread.Sleep(100);
                        var result=server.Rows();Check(result.Length==1&&Data.Text(result[0],"status")=="已完成","real read-only video download completed");Console.WriteLine(Data.Text(result[0],"path"));}return 0;
                }
                using(var service=new HeliosDownloads(folder,Mp4)){
                    service.Configure(downloads,true);service.Bind(project);
                    var challenge=new string('a',64);HeliosDownloads.PairRequest pending=null;service.PairRequested+=request=>pending=request;
                    service.BeginPair("chrome-extension://"+new string('a',32),project,challenge);
                    Check(Data.Text(service.PollPair(pending.Origin,challenge),"token")=="","unconfirmed connection cannot read access credential");
                    Reject(()=>service.PollPair("chrome-extension://"+new string('b',32),challenge),"another extension cannot poll pending connection");
                    service.CompletePair(pending,false);Check(Data.Text(service.PollPair(pending.Origin,challenge),"state")=="denied","denied connection stays unauthorized");
                    service.BeginPair(pending.Origin,project,new string('b',64));service.CompletePair(pending,true);
                    Check(Data.Text(service.PollPair(pending.Origin,pending.Challenge),"token")==service.Token&&service.Enabled,"explicit allow binds project and enables receiver");
                    service.BeginPair(pending.Origin,project,new string('c',64));pending.Expires=DateTime.UtcNow.AddSeconds(-1);
                    Reject(()=>service.PollPair(pending.Origin,pending.Challenge),"expired pairing cannot disclose credentials");
                    service.Scan(Scan(Clip(1,0,"old1"),Clip(2,10,"old2"),Clip(3,20,"")));
                    Check(service.Rows().Length==0,"initial completed videos only establish baseline");
                    service.Scan(Existing(Clip(1,0,"old1"),Clip(2,10,"old2"),Clip(3,20,"")));Wait(service);
                    var rows=service.Rows();Check(rows.Length==2,"explicit backfill downloads existing videos");
                    Check(rows.Any(r=>Data.Text(r,"name").StartsWith("60-01-01-"))&&rows.Any(r=>Data.Text(r,"name").StartsWith("60-02-01-")),"explicit prompt numbers determine filenames");
                    Check(rows.All(r=>File.Exists(Data.Text(r,"path"))&&Path.GetDirectoryName(Data.Text(r,"path"))==Path.Combine(downloads,"60")),"numeric episode folders sit directly under selected root");
                    service.Scan(Scan(Clip(1,0,"old1"),Clip(9,5,"insert","60-01"),Clip(2,10,"old2"),Clip(3,20,"")));Wait(service);
                    Check(service.Rows().Any(r=>Data.Number(r,"clip")==9&&Data.Text(r,"name").StartsWith("60-01-02-")),"new clip with same explicit number advances shared version");
                    service.Scan(Scan(Clip(1,0,"regenerated"),Clip(9,5,"insert","60-01"),Clip(2,10,"old2"),Clip(3,20,"new3")));Wait(service);
                    Check(service.Rows().Any(r=>Data.Text(r,"name").StartsWith("60-01-03-"))&&service.Rows().Any(r=>Data.Text(r,"name").StartsWith("60-03-01-")),"regeneration and first new completion numbered independently");
                    int count=service.Rows().Length;var signed=Data.Obj(Clip(1,0,"regenerated"));signed["url"]=Url("regenerated")+"changed";
                    service.Scan(Scan(signed));Wait(service);Check(service.Rows().Length==count,"rotating signed query does not duplicate video");
                    var other=Data.Obj(Scan(Clip(1,0,"x")));other["project"]=Guid.NewGuid().ToString();Reject(()=>service.Scan(other),"different project rejected");
                    var bad=Data.Obj(Clip(1,0,"x"));bad["url"]="http://127.0.0.1/private.mp4";Reject(()=>service.Scan(Scan(bad)),"local or foreign download URLs rejected");
                    Reject(()=>service.Scan(Scan(Clip(1,0,"x"),Clip(1,1,"y"))),"duplicate clip snapshot rejected before writes");
                    service.Configure(downloads,false);Reject(()=>service.Scan(Scan(Clip(1,0,"x"))),"pause blocks new tasks");service.Configure(downloads,true);
                    Check(!File.ReadAllText(Path.Combine(folder,"Helios下载记录.json")).Contains("signature"),"signed URL is never persisted in download ledger");
                }
                using(var restored=new HeliosDownloads(folder,Mp4)){
                    int count=restored.Rows().Length;restored.Scan(Existing(Clip(1,0,"regenerated")));Wait(restored);Check(restored.Rows().Length==count,"restart preserves numbering and completed dedup");
                    restored.Scan(Scan(Clip(1,0,"afterrestart")));Wait(restored);Check(restored.Rows().Any(r=>Data.Text(r,"name").StartsWith("60-01-04-")),"restart continues video sequence");
                }
                using(var clean=new HeliosDownloads(Path.Combine(root,"clean"),Mp4)){
                    Directory.CreateDirectory(Path.Combine(root,"clean-videos"));clean.Configure(Path.Combine(root,"clean-videos"),true);clean.Bind(project);
                    clean.Scan(Existing(Clip(1,0,"old1")));Wait(clean);
                    string saved=Data.Text(clean.Rows()[0],"path");clean.ClearRecords(false);
                    Check(clean.Rows().Length==0&&File.Exists(saved),"clear history retains file and removes visible row");
                    clean.Scan(Existing(Clip(1,0,"old1")));Wait(clean);Check(clean.Rows().Length==0,"cleared download remains deduplicated");
                    clean.Scan(Scan(Clip(2,0,"bad","")));Check(clean.Rows().Length==1,"new skip visible");
                    clean.ClearRecords(true);clean.Scan(Scan(Clip(2,0,"bad","")));Check(clean.Rows().Length==0,"dismissed skip stays cleared on poll");
                    clean.Scan(Scan(Clip(2,0,"newbad","")));Check(clean.Rows().Length==1,"new video can report fresh skip");
                    clean.ClearRecords(true);
                }
                using(var clean=new HeliosDownloads(Path.Combine(root,"clean"),Mp4)){
                    Check(clean.Rows().Length==0,"history cleanup survives restart");
                    clean.Scan(Existing(Clip(1,0,"old1")));Wait(clean);Check(clean.Rows().Length==0,"restart retains completed dedup");
                    clean.Scan(Scan(Clip(1,0,"new1")));Wait(clean);Check(Data.Text(clean.Rows()[0],"name").StartsWith("60-01-02-"),"cleanup retains version sequence");
                }
                Check(HeliosDownloads.ParseShotNumber("060-3a",60)=="03A","padding and lowercase supplement normalize");
                Reject(()=>HeliosDownloads.ParseShotNumber("59-03",60),"episode mismatch rejected");
                Reject(()=>HeliosDownloads.ParseShotNumber("60-00",60),"zero shot rejected");
                foreach(string number in new[]{"60-../x","60-03/evil","60-03AA","60-03\n","60-100000","60-3.5"})Reject(()=>HeliosDownloads.ParseShotNumber(number,60),"invalid shot rejected: "+number.Trim());
                using(var manual=new HeliosDownloads(Path.Combine(root,"manual"),Mp4)){
                    manual.Configure(downloads,true);manual.Bind(project);
                    var oldClient=Data.Obj(Scan());oldClient.Remove("namingVersion");Reject(()=>manual.Scan(oldClient),"old extension cannot silently use completion-order numbering");
                    manual.Scan(Scan(Clip(100,0,"","60-01"),Clip(101,1,"","60-02"),Clip(102,2,"","60-03")));
                    manual.Scan(Scan(Clip(100,0,"","60-01"),Clip(101,1,"","60-02"),Clip(102,2,"late-order-3","60-03")));Wait(manual);
                    manual.Scan(Scan(Clip(100,0,"late-order-1","60-01"),Clip(102,2,"late-order-3","60-03")));Wait(manual);
                    Check(manual.Rows().Any(r=>Data.Number(r,"clip")==102&&Data.Text(r,"name").StartsWith("60-03-01-"))&&manual.Rows().Any(r=>Data.Number(r,"clip")==100&&Data.Text(r,"name").StartsWith("60-01-01-")),"third clip finishing before first keeps explicit numbers");
                    manual.Scan(Scan(Clip(110,0,"unnumbered","")));Wait(manual);
                    Check(manual.Rows().Any(r=>Data.Number(r,"clip")==110&&Data.Text(r,"status")=="已跳过"&&Data.Text(r,"error").Contains("未设置编号")),"unmarked autogenerated clip shows skip reason");
                    Check(Data.Number(manual.Status(),"completed")==2,"unmarked video not downloaded");
                    manual.Scan(Scan(Clip(110,0,"unnumbered","60-04")));Wait(manual);
                    Check(manual.Rows().Any(r=>Data.Number(r,"clip")==110&&Data.Text(r,"name").StartsWith("60-04-01-"))&&Data.Number(manual.Status(),"skipped")==0,"adding missing number allows same video on next poll and clears notice");
                    manual.Scan(Scan(Clip(111,1,"wrong-episode","59-05"),Clip(112,2,"malformed","60-../x")));Wait(manual);
                    Check(Data.Number(manual.Status(),"skipped")==2&&Data.Number(manual.Status(),"completed")==3,"bad format and wrong episode skip without blocking valid jobs");
                    manual.Scan(Scan(Clip(111,0,"supplement","60-03a"),Clip(113,1,"new-version","060-3")));Wait(manual);
                    Check(manual.Rows().Any(r=>Data.Text(r,"name").StartsWith("60-03A-01-"))&&manual.Rows().Any(r=>Data.Text(r,"name").StartsWith("60-03-02-")),"supplement independent and new clip shares normalized version counter");
                    int count=manual.Rows().Length;manual.Scan(Existing(Clip(102,0,"late-order-3","60-99"),Clip(100,10,"late-order-1","")));Wait(manual);
                    Check(manual.Rows().Length==count&&manual.Rows().Any(r=>Data.Number(r,"clip")==102&&Data.Text(r,"name").StartsWith("60-03-01-")),"moving and editing downloaded clips never renames or redownloads existing video");
                    Check(!File.ReadAllText(Path.Combine(root,"manual","Helios下载记录.json")).Contains("wrong-episode"),"skipped signed video metadata not stored");
                }
                // A pre-upgrade ledger reserves the old filename and sequence.
                string legacyFolder=Path.Combine(root,"legacy");Directory.CreateDirectory(legacyFolder);
                string legacyName="60-3-7-12345678.mp4",legacyPath=Path.Combine(downloads,"60",legacyName);Mp4("",legacyPath);
                string legacyIdentity=Url("legacy").Split('?')[0],legacyKey;
                using(var sha=System.Security.Cryptography.SHA256.Create())legacyKey=BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(project+":60:120:"+legacyIdentity))).Replace("-","").ToLowerInvariant();
                File.WriteAllText(Path.Combine(legacyFolder,"Helios下载记录.json"),Data.Serialize(Data.Map("groups",Data.Map(project+":60",Data.Map("initialized",true,"shots",Data.Map("120",3),"observed",Data.Map("120",legacyIdentity))),"jobs",Data.Map(legacyKey,Data.Map("project",project,"chapter",60,"episode",60,"clip",120,"shot",3,"sequence",7,"status","已完成","name",legacyName,"path",legacyPath)))));
                using(var legacy=new HeliosDownloads(legacyFolder,Mp4)){
                    legacy.Configure(downloads,true);legacy.Bind(project);legacy.Scan(Existing(Clip(120,0,"legacy","60-03")));Wait(legacy);
                    Check(legacy.Rows().Length==1&&Data.Text(legacy.Rows()[0],"name")==legacyName,"legacy completed file and record retained");
                    legacy.Scan(Scan(Clip(121,0,"legacy-next","60-03")));Wait(legacy);
                    Check(legacy.Rows().Any(r=>Data.Text(r,"name").StartsWith("60-03-08-")),"new numbering continues legacy numeric sequence without collision");
                }
                using(var foreign=new HeliosDownloads(Path.Combine(root,"foreign"),Mp4)){
                    foreign.Configure(downloads,true);Reject(()=>foreign.Bind(Guid.NewGuid().ToString()),"selected folder cannot mix different projects");
                }
                using(var broken=new HeliosDownloads(Path.Combine(root,"broken"),(url,path)=>File.WriteAllText(path,"not a video"))){
                    broken.Configure(downloads,true);broken.Bind(project);broken.Scan(Existing(Clip(1,0,"bad")));Wait(broken);
                    Check(broken.Rows().All(r=>Data.Text(r,"status")=="失败"&&!File.Exists(Data.Text(r,"path"))),"invalid payload is not exposed to Resolve as MP4");
                    Check(!Directory.GetFiles(downloads,"*.xiaolu-part",SearchOption.AllDirectories).Any(),"failed transfer removes only its own temporary file");
                }
                using(var retry=new HeliosDownloads(Path.Combine(root,"broken"),Mp4)){
                    string name=Data.Text(retry.Rows()[0],"name");retry.Scan(Scan(Clip(1,0,"bad")));Check(Data.Text(retry.Rows()[0],"status")=="失败","failed transfers do not retry on ordinary polls");
                    retry.Scan(Existing(Clip(1,0,"bad")));Wait(retry);Check(retry.Rows().Length==1&&Data.Text(retry.Rows()[0],"status")=="已完成"&&Data.Text(retry.Rows()[0],"name")==name,"explicit retry keeps reserved filename and sequence");
                }
                var entered=new ManualResetEvent(false);var release=new ManualResetEvent(false);
                using(var atomic=new HeliosDownloads(Path.Combine(root,"atomic"),(url,path)=>{Mp4(url,path);entered.Set();release.WaitOne(3000);})){atomic.Configure(downloads,true);atomic.Bind(project);atomic.Scan(Existing(Clip(8,0,"atomic")));
                    Check(entered.WaitOne(3000),"download entered temporary stage");string final=Data.Text(atomic.Rows()[0],"path");Check(!File.Exists(final)&&File.Exists(final+".xiaolu-part"),"in-progress transfer has no importable MP4 path");
                    atomic.ClearRecords(false);Check(atomic.Rows().Length==1,"cleanup retains in-progress row");
                    Reject(()=>atomic.Configure(Path.GetTempPath(),true),"directory changes blocked while queued");
                    Check(!atomic.TryPrepareUpgrade(),"active transfer prevents version handoff");
                    release.Set();Wait(atomic);Check(File.Exists(final)&&!File.Exists(final+".xiaolu-part"),"completed transfer atomically becomes visible");
                    Check(atomic.TryPrepareUpgrade(),"idle downloads can prepare version handoff");
                    Reject(()=>atomic.Scan(Existing(Clip(9,0,"during-upgrade"))),"version handoff blocks new download acceptance");
                    atomic.CancelUpgrade();atomic.Scan(Existing(Clip(9,0,"after-upgrade")));Wait(atomic);
                    Check(atomic.Rows().Any(r=>Data.Number(r,"clip")==9&&Data.Text(r,"status")=="已完成"),"cancelled handoff restores download acceptance");
                }
                Console.WriteLine("PASS "+checks+" Helios download checks (simulated transfers)");return 0;
            }catch(Exception e){Console.Error.WriteLine(e);return 1;}
        }
    }
}
