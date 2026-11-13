using System;
using System.IO;
using System.Linq;
using System.Text;
using Xiaolu.Desktop;

internal static class AudioStemRenameSpec {
    static int checks,serial;static string root;
    static void Check(bool value,string message){checks++;if(!value)throw new Exception(message);}
    static void Reject(Action action,string message){bool rejected=false;try{action();}catch(InvalidOperationException){rejected=true;}Check(rejected,message);}
    sealed class Fixture {
        internal string output,source,target,report;internal object item;internal byte[] bytes;
        internal AudioStemRenamer Read(){return new AudioStemRenamer(report);}
        internal object States(bool done=true){return Data.Map("projectId","test-project","results",new[]{Data.Map("jobId","job1","complete",done)});}
        internal void Save(object[] items=null){File.WriteAllText(report,Data.Serialize(Data.Map("schema",2,"projectId","test-project","folder","分轨WAV_test","output",output,"results",items??new[]{item})),new UTF8Encoding(false));}
    }
    static Fixture Create(){
        string folder=Path.Combine(root,(++serial).ToString());Directory.CreateDirectory(folder);
        var f=new Fixture{output=Path.Combine(folder,"audio"),report=Path.Combine(folder,"结果.json")};Directory.CreateDirectory(Path.Combine(f.output,"对白"));
        f.source=Path.Combine(f.output,"对白","分轨WAV_test_第27集_对白.wav");f.target=Path.Combine(f.output,"对白","第27集.wav");
        using(var memory=new MemoryStream()){
            using(var w=new BinaryWriter(memory,Encoding.ASCII,true)){w.Write(Encoding.ASCII.GetBytes("RIFF"));w.Write(132);w.Write(Encoding.ASCII.GetBytes("WAVEfmt "));w.Write(16);w.Write((short)1);w.Write((short)2);w.Write(48000);w.Write(288000);w.Write((short)6);w.Write((short)24);w.Write(Encoding.ASCII.GetBytes("data"));w.Write(96);w.Write(new byte[96]);}f.bytes=memory.ToArray();
        }
        File.WriteAllBytes(f.source,f.bytes);f.item=Data.Map("status","ok","jobId","job1","group","对白","renderedPath",f.source,"path",f.target,"actualFileName",Path.GetFileName(f.source),"actualTargetDir",Path.GetDirectoryName(f.source));f.Save();return f;
    }
    static int Main(){try{
        root=Path.GetFullPath("work/audio-stem-renamer-"+Guid.NewGuid().ToString("N").Substring(0,8));Directory.CreateDirectory(root);
        var f=Create();var result=f.Read().Rename(f.States());Check(Data.Number(result,"renamed")==1&&!File.Exists(f.source)&&File.ReadAllBytes(f.target).SequenceEqual(f.bytes),"completed WAV is renamed without changing audio bytes");
        result=f.Read().Rename(f.States());Check(Data.Number(result,"renamed")==0&&File.ReadAllBytes(f.target).SequenceEqual(f.bytes),"repeat organize never overwrites the target");
        f=Create();result=f.Read().Rename(f.States(false));Check(Data.Number(result,"renamed")==0&&File.Exists(f.source)&&!File.Exists(f.target),"pending task is untouched");
        f=Create();File.WriteAllText(f.target,"existing");result=f.Read().Rename(f.States());Check(File.ReadAllText(f.target)=="existing"&&File.Exists(f.source),"existing target never overwritten");
        f=Create();using(var held=new FileStream(f.source,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){result=f.Read().Rename(f.States());Check(Data.Number(result,"failed")==1&&File.Exists(f.source)&&!File.Exists(f.target),"open render output cannot be renamed");}
        f=Create();Reject(()=>f.Read().Rename(Data.Map("projectId","different","results",new object[0])),"wrong project rejected");Check(File.Exists(f.source),"wrong project leaves file untouched");
        f=Create();Reject(()=>f.Read().Rename(Data.Map("projectId","test-project","rendering",true)),"active rendering rejected");
        f=Create();Data.Obj(f.item)["path"]=Path.Combine(root,"outside.wav");f.Save();Reject(()=>f.Read(),"path outside category rejected");Check(File.Exists(f.source),"bad record never moves original");
        f=Create();Data.Obj(f.item)["actualFileName"]="another.wav";f.Save();Reject(()=>f.Read(),"inconsistent actual file record rejected");
        f=Create();f.Save(new[]{f.item,f.item});Reject(()=>f.Read(),"duplicate records rejected before moves");
        f=Create();Data.Obj(f.item)["status"]="failed";f.Save();Reject(()=>f.Read(),"batch with no confirmed queued jobs cannot organize files");
        f=Create();Data.Obj(f.item)["path"]=f.source;f.Save();result=f.Read().Rename(f.States());Check(Data.Number(result,"renamed")==0&&File.Exists(f.source),"already correct queue name is left unchanged");
        f=Create();string batches=Path.Combine(root,"records");string batch=Path.Combine(batches,"分轨WAV_reopen");Directory.CreateDirectory(batch);File.Copy(f.report,Path.Combine(batch,"结果.json"));
        Check(AudioStemRenamer.FindReports(batches,"test-project",f.output).Length==1,"reopened dialog discovers report by project and output");
        Check(AudioStemRenamer.FindReports(batches,"wrong-project",f.output).Length==0,"discovery excludes other project");
        Check(AudioStemRenamer.FindReports(batches,"test-project",root).Length==0,"discovery excludes other output");
        Check(AudioStemRenamer.FindReports(batches,"test-project","").Length==1,"empty output recovers current project report");
        string batch2=Path.Combine(batches,"分轨WAV_second");Directory.CreateDirectory(batch2);File.Copy(f.report,Path.Combine(batch2,"结果.json"));
        Check(AudioStemRenamer.FindReports(batches,"test-project",f.output).Length==2,"multiple reports preserved for explicit selection");
        string bad=Path.Combine(batches,"分轨WAV_bad");Directory.CreateDirectory(bad);File.WriteAllText(Path.Combine(bad,"结果.json"),"invalid");
        Check(AudioStemRenamer.FindReports(batches,"test-project",f.output).Length==2,"corrupt report does not hide valid batches");
        Check(f.Read().OutputDirectory==f.output,"selected report restores its output directory");
        Console.WriteLine("PASS "+checks+" actual-file rename safety checks; "+root);return 0;
    }catch(Exception error){Console.Error.WriteLine(error);return 1;}}
}
