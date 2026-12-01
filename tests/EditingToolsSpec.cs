using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Xml;
using Xiaolu.Desktop;

internal static class EditingToolsSpec {
    static int checks;
    static void Check(bool v,string reason){if(!v)throw new Exception(reason);checks++;}
    static async Task Blocks(Func<Task> fn,string reason){try{await fn();}catch{checks++;return;}throw new Exception(reason);}
    static object Clip(string id,string name,string date,int usage=0){
        return Data.Map("id",id,"name",name,"clip",name,"file","sample.mov","path",@"C:\QA\sample.mov","date",date,"usage",usage);
    }
    static async Task Test(string root){
        var row=Data.Map("path",Path.Combine(root,"双声道.mov"),"length",48,"pad",3,"speed",25,"extra",9,"source",96,"first",0,"total",168,"width",640,"height",360);
        var sequence=Data.Map("fps",24,"width",1280,"height",720);
        string helper=Path.Combine(root,"linked.fcpxml");
        CutHandleProof.WriteHelper(helper,row,sequence,false);
        CutHandleProof.ValidateHelper(helper,row,24,false);checks++;
        var xml=new XmlDocument{XmlResolver=null};xml.Load(helper);
        var spine=xml.SelectSingleNode("//resources/media/sequence/spine");
        var component=xml.CreateElement("clip");component.SetAttribute("offset","0s");component.SetAttribute("start","96/24s");component.SetAttribute("duration","48/24s");
        var picture=xml.CreateElement("video");picture.SetAttribute("ref","m");picture.SetAttribute("offset","0s");picture.SetAttribute("start","0s");picture.SetAttribute("duration","168/24s");
        component.AppendChild(picture);spine.ReplaceChild(component,spine.FirstChild);xml.Save(helper);
        CutHandleProof.ValidateHelper(helper,row,24,false);checks++;
        var sound=xml.CreateElement("audio");sound.SetAttribute("ref","m");component.AppendChild(sound);xml.Save(helper);
        await Blocks(()=>{CutHandleProof.ValidateHelper(helper,row,24,false);return Task.FromResult(0);},"helper must contain just the picture component");
        component.RemoveChild(sound);picture.SetAttribute("duration","100/24s");xml.Save(helper);
        await Blocks(()=>{CutHandleProof.ValidateHelper(helper,row,24,false);return Task.FromResult(0);},"trim must be covered by source video");
        var zoom=new Func<object,object>(meta=>Data.Map("effects",new[]{Data.Map("OTIO_SCHEMA","Effect.1","metadata",Data.Map("Resolve_OTIO",meta))}));
        var enabled=Data.Map("Effect Name","Dynamic Zoom","Enabled",true,"Parameters",new object[0]);
        await Blocks(()=>{CutHandleProof.CheckEffects(zoom(enabled),0);return Task.FromResult(0);},"enabled dynamic zoom");
        var off=Data.Map("Effect Name","Dynamic Zoom","Enabled",false,"Parameters",new object[0]);
        CutHandleProof.CheckEffects(zoom(off),0);checks++;
        var center=Data.Map("Parameter ID","dynamicZoomCenter","Parameter Value",new object[]{0,0},"Default Parameter Value",new object[]{0,0},"Key Frames",Data.Map("0",Data.Map("Value",new object[]{0,0}),"1000",Data.Map("Value",new object[]{0,0})));
        var scale=Data.Map("Parameter ID","dynamicZoomScale","Parameter Value",1,"Default Parameter Value",1,"Key Frames",Data.Map("0",Data.Map("Value",.8m),"1000",Data.Map("Value",1)));
        Data.Obj(off)["Parameters"]=new[]{center,scale};CutHandleProof.CheckEffects(zoom(off),0);checks++;
        foreach(var parameter in new[]{center,scale}){
            var keys=Data.Obj(Data.Get(parameter,"Key Frames"));
            Data.Obj(parameter)["Key Frames"]=Data.Map("-96",keys["0"],"904",keys["1000"]);
        }
        CutHandleProof.CheckEffects(zoom(off),96);checks++;
        Data.Obj(Data.Get(scale,"Key Frames"))["500"]=Data.Map("Value",.9m);
        await Blocks(()=>{CutHandleProof.CheckEffects(zoom(off),96);return Task.FromResult(0);},"disabled dynamic zoom with hidden keyframe");
        const string zh="2026年11月29日星期日 12:08:07",en="Sunday, November 29, 2026 12:08:07 PM";
        DateTime dt;Check(MediaSort.DateAdded(zh,out dt)&&dt.Hour==12,"Chinese");Check(MediaSort.DateAdded(en,out dt)&&dt.Day==29,"English");
        foreach(string s in new[]{"","明天","03/04/2026 15:32:11","2026-13-09 01:02:03","11:30:15","2026-01-01"})Check(!MediaSort.DateAdded(s,out dt),"unknown "+s);
        var fixture=new[]{Clip("1","b",zh),Clip("2","a",en),Clip("3","dup",zh),Clip("4","Dup",zh),Clip("","noid",en),
            Clip("5","unknown","?"),Clip("6","alreadyUsed",zh,1),Clip("7","maybeUsed",zh,-1),Clip("8","taken",zh),Clip("9","2026-11-29_12-08-07__taken",zh)};
        var plan=MediaSort.Plan(Data.Map("rows",fixture));
        Check(String.Join(",",plan.Where(r=>r.Ready).Select(r=>r.Name))=="a,b","only unique, unreferenced, stable second");
        string clipName="one.mov";int writes=0;bool lose=false;
        Func<string,object,Task<object>> call=(action,args)=>{
            if(action=="sort_scan")return Task.FromResult(Data.Map("rows",new[]{Clip("qa",clipName,zh)}));
            if(action=="sort_confirm")return Task.FromResult(Data.Map());
            Check(action=="sort_write"&&Data.Text(args,"old")==clipName,"expected old value");
            var journal=Directory.GetFiles(root,"*.json",SearchOption.AllDirectories).Select(p=>File.ReadAllText(p)).Any(t=>t.Contains("prepared")||t.Contains("restoring"));
            Check(journal,"durable intent before write");writes++;clipName=Data.Text(args,"new");
            if(lose)throw new IOException("disconnect after SetName");
            return Task.FromResult(Data.Map("id","qa","name",clipName));
        };
        Func<MediaSort> open=()=>new MediaSort(root,"project","unique:bin","Master / 录屏",call);
        var s1=open();var rows=await s1.Scan();Check(writes==0,"preview only");await s1.Confirm();await s1.Write(rows,false,x=>{});
        var s2=open();rows=await s2.Scan();Check(rows.Single().Receipt!=null&&!rows.Single().Ready,"resume durable ownership");
        clipName="人工名称";rows=await s2.Scan();Check(rows.Single().Receipt==null,"manual name protected");
        clipName="2026-11-29_12-08-07__one.mov";rows=await s2.Scan();await s2.Confirm();await s2.Write(rows,true,x=>{});Check(clipName=="one.mov","single restore");
        lose=true;rows=await s2.Scan();await Blocks(()=>s2.Write(rows,false,x=>{}),"lost readback");rows=await open().Scan();
        Check(rows.Single().Receipt==null&&!rows.Single().Ready&&rows.Single().Reason.Contains("回执"),"ambiguous write never grants restore ownership");
        var broken=Path.Combine(root,"broken");File.WriteAllText(broken,"occupied");
        var bad=new MediaSort(broken,"p","unique:bin","Master / 录屏",call);int n=writes;
        await Blocks(()=>bad.Write(new[]{new MediaSortRow{Id="x",Name="x",NewName="y"}},false,x=>{}),"journal failure");
        Check(n==writes,"zero writes on persistence failure");
    }
    static int Main(string[] args){try{string d=Path.Combine(Path.GetFullPath(args[0]),Guid.NewGuid().ToString("N"));Directory.CreateDirectory(d);
        Test(d).GetAwaiter().GetResult();Console.WriteLine("PASS "+checks+" editing tool checks");return 0;}catch(Exception e){Console.WriteLine(e);return 1;}}
}
