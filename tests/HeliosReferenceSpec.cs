using System;
using System.IO;
using System.Text;
namespace Xiaolu.Desktop {
    static class HeliosReferenceSpec {
        static int Main(string[] args){try{
            string root=Path.GetFullPath(args[0]),project="c0a24d83-1de0-49da-8745-327693e6a61f",other="d0a24d83-1de0-49da-8745-327693e6a61f";
            Directory.CreateDirectory(root);var store=new HeliosReferenceStore(root);
            Action<bool,string> check=(ok,message)=>{if(!ok)throw new Exception(message);Console.WriteLine("PASS "+message);};
            Func<string,object> record=p=>Data.Get(store.Load(p),"record");
            check(Data.Text(record(project),"version")=="","empty library does not invent backup");
            string source=Path.Combine(root,"测试顺场表.csv");File.WriteAllText(source,"道具名称,出现集数\n杯子,1-1",Encoding.UTF8);
            store.Import(project,"测试剧",source);File.Delete(source);
            var first=record(project);string revision=Data.Text(Data.Get(first,"source"),"revision");
            var chunk=store.Chunk(Data.Map("project",project,"revision",revision,"offset",0));
            check(Encoding.UTF8.GetString(Convert.FromBase64String(Data.Text(chunk,"base64"))).Contains("杯子"),"original file copied independently of source location");
            var table=Data.Map("file","测试顺场表.csv","boundProject",project,"data",Data.Map("rules",new object[]{Data.Map("name","杯子")}));
            store.Save(Data.Map("project",project,"version",Data.Text(first,"version"),"state",Data.Map("table",table,"names",Data.Map("杯子","1"))));
            check(Data.Bool(store.Save(Data.Map("project",project,"version",Data.Text(first,"version"),"state",Data.Map("names",Data.Map("杯子","stale")))),"conflict"),"stale writes rejected without replacing latest choices");
            var restarted=new HeliosReferenceStore(root);check(Data.Text(Data.Get(Data.Get(record(project),"state"),"names"),"杯子")=="1","backup survives reopening store");
            check(Data.Text(Data.Get(restarted.Load(other),"record"),"version")=="","project libraries isolated");
            bool rejected=false;try{store.Load("../outside");}catch(InvalidOperationException){rejected=true;}check(rejected,"path traversal project rejected");
            rejected=false;try{store.Chunk(Data.Map("project",project,"revision","old","offset",0));}catch(InvalidOperationException){rejected=true;}check(rejected,"old source revision cannot read new file");
            var current=record(project);table=Data.Obj(table);Data.Obj(table)["boundProject"]=other;
            rejected=false;try{store.Save(Data.Map("project",project,"version",Data.Text(current,"version"),"state",Data.Map("table",table)));}catch(InvalidOperationException){rejected=true;}check(rejected,"wrong project table rejected");
            File.WriteAllText(source,"道具名称,出现集数\n药瓶,2-1");store.Import(project,"测试剧",source);
            current=record(project);check(Data.Get(Data.Get(current,"state"),"table")==null&&Data.Text(Data.Get(Data.Get(current,"state"),"names"),"杯子")=="1","replacement invalidates compiled table and preserves selections");
            using(var server=new HeliosDownloads(Path.Combine(root,"pair"),(url,path)=>{})){
                server.PairRequested+=pair=>server.CompletePair(pair,true);
                string origin="chrome-extension://"+new string('a',32),challenge=new string('a',64);
                server.BeginPair(origin,project,challenge,true);var paired=server.PollPair(origin,challenge);
                check(Data.Text(paired,"token")!=""&&Data.Bool(paired,"referenceOnly")&&!server.Enabled&&server.Project=="","table-only pairing needs no video directory and never enables downloads");
            }
            Console.WriteLine("PASS Helios reference persistence and pairing checks");return 0;
        }catch(Exception error){Console.Error.WriteLine(error);return 1;}}
    }
}
