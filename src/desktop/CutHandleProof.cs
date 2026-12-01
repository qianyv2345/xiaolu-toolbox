using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Xml;

namespace Xiaolu.Desktop {
    internal static class CutHandleProof {
        static void Require(bool value,string reason){if(!value)throw new InvalidDataException(reason);}
        static XmlDocument Load(Stream stream,bool namespaces=true){
            var doc=new XmlDocument{XmlResolver=null};
            using(var reader=new XmlTextReader(stream){Namespaces=namespaces,XmlResolver=null,DtdProcessing=DtdProcessing.Ignore})
                doc.Load(reader);
            return doc;
        }
        static string Field(XmlNode node,string field){var n=node.SelectSingleNode(field);return n==null?"":n.InnerText;}
        static bool SameFile(string a,string b){
            return String.Equals(Path.GetFullPath(a),Path.GetFullPath(b),StringComparison.OrdinalIgnoreCase);
        }
        internal static void ValidateSource(string dir,string phase,object plan,int track){
            var rows=Data.Items(Data.Get(plan,"rows"));
            using(var zip=ZipFile.OpenRead(Path.Combine(dir,phase+".drt"))){
                var entry=zip.Entries.Single(e=>e.FullName.StartsWith("SeqContainer/",StringComparison.OrdinalIgnoreCase)&&e.Name.EndsWith(".xml",StringComparison.OrdinalIgnoreCase));
                XmlDocument doc;using(var input=entry.Open())doc=Load(input,false);
                var tracks=doc.SelectNodes("/Sm2SequenceContainer/VideoTrackVec/Element/Sm2TiTrack");
                Require(track>=1&&track<=tracks.Count,"DRT 无法匹配指定视频轨");
                foreach(var row in rows){
                    int at=Data.Number(row,"start");
                    var clip=tracks[track-1].SelectNodes("Items/Element/Sm2TiVideoClip").Cast<XmlNode>().SingleOrDefault(n=>
                        Field(n,"Start")==at.ToString(CultureInfo.InvariantCulture)&&Field(n,"Duration")==Data.Number(row,"length").ToString(CultureInfo.InvariantCulture));
                    Require(clip!=null&&SameFile(Field(clip,"MediaFilePath"),Data.Text(row,"path")),"DRT 片段与预览源不一致");
                    foreach(var tag in new[]{"EffectFiltersBA","LinkedItemSync","MarkersBA","RenderCacheBA","ImportExportMetadataBA"})
                        Require(clip.SelectSingleNode(tag)!=null&&Field(clip,tag)=="","目标含现有效果、特殊同步信息、标记或未识别元数据 · "+tag);
                    Require(Field(clip,"MixedFrameRateAlignment")=="0"&&Field(clip,"Flags")=="0","源片混合帧率或特殊状态");
                    var versions=clip.SelectNodes("pLmVerTable//*[HasCorrection]").Cast<XmlNode>().ToArray();
                    Require(clip.SelectSingleNode("pLmVerTable")==null||versions.Length>0,"无法判断调色版本");
                    Require(versions.All(v=>Field(v,"HasCorrection")=="false"&&Field(v,"VerType")=="0"),"源片带调色或远程版本");
                }
            }
            var otio=Data.Parse(File.ReadAllText(Path.Combine(dir,phase+".otio")));
            var video=Data.Items(Data.Get(Data.Get(otio,"tracks"),"children")).Where(t=>Data.Text(t,"kind")=="Video").ToArray();
            Require(track<=video.Length,"OTIO 视频轨不匹配");
            var children=Data.Items(Data.Get(video[track-1],"children"));
            int cursor=Data.Number(plan,"origin"), checkedRows=0;bool overlapAtPrevious=false;
            foreach(var c in children){
                string schema=Data.Text(c,"OTIO_SCHEMA");
                if(schema.StartsWith("Transition.")){
                    Require(!rows.Any(row=>Data.Number(row,"start")==cursor||Data.Number(row,"start")+Data.Number(row,"length")==cursor),"目标已有转场");
                    overlapAtPrevious=true;continue;
                }
                var range=Data.Get(c,"source_range");
                var durationValue=Data.Get(Data.Get(range,"duration"),"value");
                decimal ticks=Convert.ToDecimal(durationValue,CultureInfo.InvariantCulture);
                Require(durationValue!=null&&ticks==Decimal.Truncate(ticks),"轨道含不可验证的时基");
                int duration=Decimal.ToInt32(ticks);
                var match=rows.FirstOrDefault(row=>Data.Number(row,"start")==cursor);
                if(match!=null){
                    Require(!overlapAtPrevious&&schema.StartsWith("Clip.")&&duration==Data.Number(match,"length"),"目标位置含变速或嵌套效果");
                    var sourceTime=Data.Get(range,"start_time");
                    Require(Convert.ToDecimal(Data.Get(sourceTime,"value"))==Data.Number(match,"source")+Data.Number(match,"first")&&
                        Convert.ToDecimal(Data.Get(sourceTime,"rate"))==Data.Number(plan,"fps")&&
                        Convert.ToDecimal(Data.Get(Data.Get(range,"duration"),"rate"))==Data.Number(plan,"fps"),"目标源帧或 OTIO 时基不符");
                    var reference=Data.Get(Data.Get(c,"media_references"),Data.Text(c,"active_media_reference_key"));
                    Require(reference!=null&&SameFile(Data.Text(reference,"target_url"),Data.Text(match,"path")),"OTIO 原文件身份不符");
                    CheckEffects(c,Data.Number(match,"source"));checkedRows++;
                }
                overlapAtPrevious=false;cursor+=duration;
            }
            Require(checkedRows==2,"无法在 OTIO 证明两个独立、等速的相邻视频段");
        }
        static readonly HashSet<string> BuiltIns=new HashSet<string>(new[]{"Transform","Source Transform","Immersive Transform","Cropping","Source Cropping","Source Looks","Dynamic Zoom","Composite","Lens Correction","Retime and Scaling","Video Faders","Immersive Output Transform"});
        internal static void CheckEffects(object clip,int sourceOffset){
            foreach(var e in Data.Items(Data.Get(clip,"effects"))){
                var m=Data.Get(Data.Get(e,"metadata"),"Resolve_OTIO");var name=Data.Text(m,"Effect Name");
                Require(Data.Text(e,"OTIO_SCHEMA")=="Effect.1"&&BuiltIns.Contains(name),"目标已有速度映射或未支持的效果");
                if(name=="Dynamic Zoom"){
                    Require(Data.Get(m,"Enabled") is bool&&!Data.Bool(m,"Enabled"),"源片已开启动态缩放");
                    var parameters=Data.Items(Data.Get(m,"Parameters"));
                    if(parameters.Length!=0){
                        Require(parameters.Length==2&&parameters.Select(v=>Data.Text(v,"Parameter ID")).Distinct().Count()==2,"动态缩放参数无法核实");
                        foreach(var parameter in parameters){
                            string id=Data.Text(parameter,"Parameter ID");bool center=id=="dynamicZoomCenter";
                            var keys=Data.Obj(Data.Get(parameter,"Key Frames"));
                            // Resolve exports its two dormant defaults relative to the trimmed source in-point.
                            string first=(-sourceOffset).ToString(CultureInfo.InvariantCulture);
                            string last=(1000-sourceOffset).ToString(CultureInfo.InvariantCulture);
                            Require((center||id=="dynamicZoomScale")&&keys.Count==2&&keys.ContainsKey(first)&&keys.ContainsKey(last),"动态缩放存在自定义关键帧");
                            Require(DefaultZoom(Data.Get(parameter,"Parameter Value"),center,1m)&&DefaultZoom(Data.Get(parameter,"Default Parameter Value"),center,1m)&&
                                DefaultZoom(Data.Get(keys[first],"Value"),center,.8m)&&DefaultZoom(Data.Get(keys[last],"Value"),center,1m),"动态缩放存在自定义数值");
                        }
                    }
                    continue;
                }
                Require(Data.Items(Data.Get(m,"Parameters")).Length==0,"目标含有效果参数或关键帧 · "+name);
            }
        }
        static bool DefaultZoom(object value,bool center,decimal scale){
            if(!center)return value!=null&&Convert.ToDecimal(value,CultureInfo.InvariantCulture)==scale;
            var point=Data.Items(value);return point.Length==2&&point.All(n=>n!=null&&Convert.ToDecimal(n,CultureInfo.InvariantCulture)==0m);
        }
        static string Time(int frame,int rate){return frame.ToString(CultureInfo.InvariantCulture)+"/"+rate+"s";}
        static void Node(XmlWriter w,string name,params string[] attrs){
            w.WriteStartElement(name);for(int i=0;i<attrs.Length;i+=2)w.WriteAttributeString(attrs[i],attrs[i+1]);
        }
        internal static void WriteHelper(string path,object row,object plan,bool left){
            int rate=Data.Number(plan,"fps"),length=Data.Number(row,"length"),pad=Data.Number(row,"pad"),extra=Data.Number(row,"extra");
            int start=Data.Number(row,"source")+Data.Number(row,"first");
            string total=Time(length+extra,rate),name=Path.GetFileName(Data.Text(row,"path"));
            using(var file=new FileStream(path,FileMode.CreateNew,FileAccess.Write))
            using(var w=XmlWriter.Create(file,new XmlWriterSettings{Encoding=new System.Text.UTF8Encoding(false),Indent=true})){
                w.WriteDocType("fcpxml",null,null,null);Node(w,"fcpxml","version","1.9");Node(w,"resources");
                Node(w,"format","id","f","frameDuration",Time(1,rate),"width",Data.Text(plan,"width"),"height",Data.Text(plan,"height"));w.WriteEndElement();
                Node(w,"format","id","source","frameDuration",Time(1,rate),"width",Data.Text(row,"width"),"height",Data.Text(row,"height"));w.WriteEndElement();
                Node(w,"asset","id","m","name",name,"hasVideo","1","format","source","start",Time(Data.Number(row,"first"),rate),"duration",Time(Data.Number(row,"total"),rate));
                Node(w,"media-rep","kind","original-media","src",new Uri(Data.Text(row,"path")).AbsoluteUri);w.WriteEndElement();w.WriteEndElement();
                Node(w,"media","id","bounded","name",name+"_区间");
                Node(w,"sequence","format","source","tcStart","0s","tcFormat","NDF","duration",Time(length,rate));Node(w,"spine");
                Node(w,"asset-clip","ref","m","offset","0s","start",Time(start,rate),"duration",Time(length,rate),"srcEnable","video");
                w.WriteEndElement();w.WriteEndElement();w.WriteEndElement();w.WriteEndElement();w.WriteEndElement();
                Node(w,"library");Node(w,"event","name","余帧");Node(w,"project","name",Path.GetFileNameWithoutExtension(path));
                Node(w,"sequence","format","f","tcStart","0s","tcFormat","NDF","duration",total);Node(w,"spine");
                Node(w,"ref-clip","name",name,"ref","bounded","offset","0s","start","0s","duration",total,"srcEnable","video");
                Node(w,"timeMap","frameSampling","floor");
                int mid=left?length-pad:pad;
                int remainder=pad*100-(pad+extra)*Data.Number(row,"speed");
                foreach(var pair in new[]{new[]{0,left?0:remainder},new[]{mid+(left?0:extra),mid*100},new[]{length+extra,length*100-(left?remainder:0)}}){
                    Node(w,"timept","interp","linear","time",Time(pair[0],rate),"value",Time(pair[1],rate*100));w.WriteEndElement();
                }
                w.WriteEndDocument();
            }
        }
        static decimal Seconds(string value){
            var p=value.TrimEnd('s').Split('/');return Decimal.Parse(p[0],CultureInfo.InvariantCulture)/(p.Length==1?1:Decimal.Parse(p[1],CultureInfo.InvariantCulture));
        }
        static int Frames(XmlNode n,string attr,int fps){
            decimal v=Seconds(n.Attributes[attr].Value)*fps;int integer=(int)Math.Round(v);
            Require(Math.Abs(v-integer)<0.00001m,"回读时间不在整帧上");return integer;
        }
        internal static void ValidateHelper(string path,object row,int fps,bool left){
            XmlDocument d;using(var f=File.OpenRead(path))d=Load(f);
            string source=Data.Text(row,"path");
            var assets=d.SelectNodes("/fcpxml/resources/asset").Cast<XmlElement>().ToArray();
            Require(assets.Length==1&&assets[0].SelectNodes("media-rep").Cast<XmlElement>().Any(m=>SameFile(
                new Uri(m.GetAttribute("src").Replace("file://localhost/","file:///")).LocalPath,source)),"辅助时间线没有连接到唯一原文件");
            var shot=(XmlElement)d.SelectSingleNode("//project/sequence/spine/*");
            Require(shot!=null&&shot.LocalName=="ref-clip","达芬奇未生成可核对的变速复合视频");
            var media=d.SelectNodes("/fcpxml/resources/media").Cast<XmlElement>().Single(m=>m.GetAttribute("id")==shot.GetAttribute("ref"));
            var contents=media.SelectNodes("sequence/spine/*");
            Require(contents.Count==1,"辅助复合视频内的剪辑段不唯一");
            var inside=(XmlElement)contents[0];
            int mediaOffset=0;
            if(inside.LocalName=="clip"){
                // Resolve writes a video-only edit of an A/V asset as a clip with a video component.
                var refs=inside.SelectNodes(".//*[@ref]");
                Require(refs.Count==1&&refs[0].ParentNode==inside&&refs[0].LocalName=="video"&&inside.SelectSingleNode(".//audio|.//timeMap")==null,
                    "辅助视频含额外轨道或速度映射");
                var component=(XmlElement)refs[0];
                Require(component.GetAttribute("ref")==assets[0].GetAttribute("id"),"辅助视频没有连接到原素材的画面");
                int offset=Frames(component,"offset",fps),clipStart=Frames(inside,"start",fps);
                Require(clipStart>=offset&&clipStart+Frames(inside,"duration",fps)<=offset+Frames(component,"duration",fps),"辅助视频超出画面源区间");
                mediaOffset=Frames(component,"start",fps)-offset;
            }else Require(inside.LocalName=="asset-clip"&&inside.GetAttribute("ref")==assets[0].GetAttribute("id"),"辅助复合视频内源片脱机或不唯一");
            int start=Data.Number(row,"source")+Data.Number(row,"first"),len=Data.Number(row,"length"),extra=Data.Number(row,"extra"),pad=Data.Number(row,"pad"),mid=left?len-pad:pad;
            var pts=shot.SelectNodes("timeMap/timept").Cast<XmlElement>().ToArray();
            Require(pts.Length==3&&pts.All(n=>n.GetAttribute("interp")=="linear")&&shot.SelectSingleNode("timeMap").Attributes["frameSampling"].Value=="floor","回读时间映射或取样方式不符");
            // Resolve may normalize a source trim into the compound's own start.
            int sourceStart=Frames(inside,"start",fps)+mediaOffset,sourceBase=sourceStart-Frames(inside,"offset",fps);
            Require(sourceStart==start&&Frames(inside,"duration",fps)==len,"辅助复合视频的源边界不符");
            decimal remainder=(pad*100-(pad+extra)*Data.Number(row,"speed"))/100m;
            int[] times={0,mid+(left?0:extra),len+extra};
            decimal[] values={start+(left?0:remainder),start+mid,start+len-(left?remainder:0)};
            for(int i=0;i<3;i++)Require(Frames(pts[i],"time",fps)-Frames(shot,"start",fps)==times[i]&&
                Math.Abs(Seconds(pts[i].GetAttribute("value"))*fps+sourceBase-values[i])<0.00001m,"达芬奇回读的速度或源帧有舍入差异，请调整源帧数或速度再预览");
        }
    }
}
