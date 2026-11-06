using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Threading.Tasks;
using Xiaolu.Desktop;
using Xiaolu.Recording;
internal static class UpdateSpec {
    static int checks;static void Check(bool value,string message){checks++;if(!value)throw new Exception(message);}
    static int Main(){try{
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
        Console.WriteLine("PASS "+checks+" multi-folder and recording-name checks");return 0;
    }catch(Exception error){Console.Error.WriteLine(error);return 1;}}
}
