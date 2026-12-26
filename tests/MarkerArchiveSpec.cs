using System;
using System.IO;
using System.IO.Compression;
using System.Linq;
using Xiaolu.Desktop;

class MarkerArchiveSpec {
    static void Put(ZipArchive z,string name,string xml){
        using(var w=new StreamWriter(z.CreateEntry(name).Open()))w.Write(xml);
    }
    static string Track(int start,string style){
        return "<Element><Sm2TiTrack><Items><Element><Sm2TiGenerator><FieldsBlob>99</FieldsBlob><PrettyType>Rich</PrettyType><Flags>0</Flags><Start>"+start+"</Start><Duration>72</Duration><EffectFiltersBA>"+style+"</EffectFiltersBA></Sm2TiGenerator></Element></Items></Sm2TiTrack></Element>";
    }
    static void Main(){
        string dir=Directory.CreateDirectory(Path.Combine(Path.GetTempPath(),Guid.NewGuid().ToString("N"))).FullName;
        string input=Path.Combine(dir,"source.drt"),output=Path.Combine(dir,"out.drt");
        try{
            using(var z=ZipFile.Open(input,ZipArchiveMode.Create)){
                Put(z,"project.xml","<Project/>");
                Put(z,"MediaPool/Master/MpFolder.xml","<Sm2MpFolder><MediaVec><Element><Sm2MpTimelineClip><Name>A</Name><CurPlayheadPosition>5</CurPlayheadPosition><Sm2Timeline><Name>A</Name></Sm2Timeline></Sm2MpTimelineClip></Element><Element><Sm2MpVideoClip/></Element></MediaVec></Sm2MpFolder>");
                Put(z,"SeqContainer/1.xml","<Sm2SequenceContainer><VideoTrackVec>"+Track(5,"11")+Track(5,"22")+Track(6,"33")+"</VideoTrackVec><AudioTrackVec>"+Track(5,"44")+"</AudioTrackVec></Sm2SequenceContainer>");
            }
            var a=new MarkerArchive(input);
            var combo=a.Choices.Single(x=>x.Tracks.Length==2);
            if(a.Choices.Count()!=4||!combo.Tracks.SequenceEqual(new[]{1,2}))throw new Exception("grouping");
            try{a.Build("stale",output,1301);throw new Exception("accepted stale template");}catch(InvalidDataException){}
            a.Build(combo.Key,output,1301);
            var b=new MarkerArchive(output);
            if(b.Choices.Count()!=3||!b.Choices.Any(x=>x.Key==combo.Key))throw new Exception("style changed");
            using(var z=ZipFile.OpenRead(output))
            using(var reader=new StreamReader(z.GetEntry("SeqContainer/1.xml").Open())){
                string xml=reader.ReadToEnd();
                if(xml.Contains(">33<")||xml.Contains(">44<")||xml.Split(new[]{"<Start>0</Start><Duration>1301</Duration>"},StringSplitOptions.None).Length!=3)throw new Exception("isolation or duration");
            }
            Console.WriteLine("PASS MarkerArchive");
        }finally{File.Delete(input);File.Delete(output);Directory.Delete(dir);}
    }
}
