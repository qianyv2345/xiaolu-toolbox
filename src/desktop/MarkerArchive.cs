using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Xml;

namespace Xiaolu.Desktop {
    // Resolve exposes ordinary titles only in the exported timeline. Keep their
    // opaque style data intact and build a separate, video-only nested source.
    internal sealed class MarkerArchive {
        internal sealed class Choice {
            internal string Key,Label;
            internal int[] Tracks;
            internal XmlNode[] Layers;
        }
        readonly XmlDocument sequence,folder;
        readonly string sequencePath;
        readonly byte[] project;
        readonly List<Choice> choices=new List<Choice>();
        internal IEnumerable<Choice> Choices {get{return choices;}}
        static XmlDocument Read(ZipArchiveEntry e){
            if(e.Length>128*1024*1024)throw new InvalidDataException("模板时间线过大，请将文字复制到单独的模板时间线。");
            var doc=new XmlDocument{XmlResolver=null};
            using(var s=e.Open())
            using(var reader=new XmlTextReader(s){Namespaces=false,XmlResolver=null,DtdProcessing=DtdProcessing.Prohibit})doc.Load(reader);
            return doc;
        }
        static IEnumerable<XmlNode> Nodes(XmlNode n,string xpath){return n.SelectNodes(xpath).Cast<XmlNode>();}
        internal MarkerArchive(string path){
            using(var z=ZipFile.OpenRead(path)){
                var seq=z.Entries.Where(e=>e.FullName.StartsWith("SeqContainer/")&&e.Name.EndsWith(".xml")).ToArray();
                if(seq.Length!=1)throw new InvalidDataException("组合标记需要独立模板，请将文字复制到不含嵌套时间线的新时间线。");
                sequencePath=seq[0].FullName;
                sequence=Read(seq[0]);
                folder=Read(z.GetEntry("MediaPool/Master/MpFolder.xml"));
                using(var s=z.GetEntry("project.xml").Open())using(var ms=new MemoryStream()){s.CopyTo(ms);project=ms.ToArray();}
            }
            var tracks=Nodes(sequence,"/Sm2SequenceContainer/VideoTrackVec/Element/Sm2TiTrack");
            var layers=tracks.SelectMany((tr,i)=>Nodes(tr,"Items/Element/Sm2TiGenerator[PrettyType='Rich' and Flags='0' and EffectFiltersBA!='']")
                .Select(n=>new{Track=i+1,Node=n,Start=int.Parse(n["Start"].InnerText),Length=int.Parse(n["Duration"].InnerText)}));
            foreach(var group in layers.GroupBy(x=>new{x.Start,x.Length}).OrderBy(g=>g.Key.Start)){
                var all=group.ToArray();
                if(all.Select(x=>x.Track).Distinct().Count()!=all.Length)continue;
                for(int i=0;i<all.Length;i++){
                    for(int j=i;j<all.Length && (j==i||all[j].Track==all[j-1].Track+1);j++){
                        var set=all.Skip(i).Take(j-i+1).ToArray();
                        var ids=set.Select(x=>x.Track).ToArray();
                        string signature=String.Join("|",set.Select(x=>x.Track+"/"+x.Node["EffectFiltersBA"].InnerText+"/"+x.Node["FieldsBlob"].InnerText));
                        string key;
                        using(var hash=SHA256.Create())key=BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(signature)),0,10).Replace("-","");
                        string label="V"+ids.First()+(ids.Length>1?"–V"+ids.Last()+" 组合":" 文本")+" · 起点 "+group.Key.Start+" 帧 · "+group.Key.Length+" 帧";
                        choices.Add(new Choice{Key=key,Label=label,Tracks=ids,Layers=set.Select(x=>x.Node).ToArray()});
                    }
                }
            }
            choices.Sort((a,b)=>b.Tracks.Length!=a.Tracks.Length?b.Tracks.Length.CompareTo(a.Tracks.Length):Int32.Parse(a.Layers[0]["Start"].InnerText).CompareTo(Int32.Parse(b.Layers[0]["Start"].InnerText)));
        }
        static void Write(ZipArchive zip,string name,XmlDocument doc){
            using(var s=zip.CreateEntry(name).Open())
            using(var writer=new XmlTextWriter(s,new UTF8Encoding(false)){Namespaces=false})doc.Save(writer);
        }
        internal void Build(string key,string path,int frames){
            var choice=choices.FirstOrDefault(x=>x.Key==key);
            if(choice==null||frames<=0)throw new InvalidDataException("文字或样式已变更，请重新读取模板。");
            foreach(var item in Nodes(sequence,"/Sm2SequenceContainer/*/Element/Sm2TiTrack/Items/Element").ToArray()){
                var clip=item.FirstChild;
                if(!choice.Layers.Contains(clip)){item.ParentNode.RemoveChild(item);continue;}
                clip["Start"].InnerText="0";clip["Duration"].InnerText=frames.ToString();
            }
            var media=folder.DocumentElement["MediaVec"];
            var root=Nodes(media,"Element/Sm2MpTimelineClip").Single();
            foreach(var e in Nodes(media,"Element").ToArray())if(e!=root.ParentNode)media.RemoveChild(e);
            root["Name"].InnerText=root.SelectSingleNode(".//Sm2Timeline/Name").InnerText=Path.GetFileNameWithoutExtension(path);
            root["CurPlayheadPosition"].InnerText="0";
            foreach(var n in Nodes(root,"*[starts-with(name(),'MarkIn') or starts-with(name(),'MarkOut')]"))n.InnerText="";
            using(var zip=ZipFile.Open(path,ZipArchiveMode.Create)){
                using(var s=zip.CreateEntry("project.xml").Open())s.Write(project,0,project.Length);
                Write(zip,"MediaPool/Master/MpFolder.xml",folder);
                Write(zip,sequencePath,sequence);
            }
        }
    }
}
