using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using Xiaolu.Desktop;

internal static class SubtitleDeliverySpec {
    internal static void Run(string dir){
        string id=Guid.NewGuid().ToString("N"), source=Path.Combine(dir,"out",id);
        Directory.CreateDirectory(source);
        string srt=Path.Combine(source,"本集.srt");
        File.WriteAllText(srt,"1\n00:00:02,000 --> 00:00:03,000\n测试\n",new UTF8Encoding(false));
        string digest;
        using(var sha=SHA256.Create())digest=BitConverter.ToString(sha.ComputeHash(File.ReadAllBytes(srt))).Replace("-","").ToLowerInvariant();
        var binding=Data.Map("render_job_id","native","origin",90250,"timeline_end",90500,"render_start",90250,"render_end",90500,
            "track",1,"track_name","字幕","bin_id","bin1","bin_name","目标","picture_signature","picture");
        var req=Data.Obj(Data.Map("protocol",2,"job_id",id,"project_id","p","timeline_id","tl","episode",1,"timeline_start","01:00:10:00",
            "frame_rate","25","render_binding",binding,"output_dir",Path.GetDirectoryName(source)));
        var result=new Dictionary<string,object>(req);
        result["subtitle_time_base"]="milliseconds_from_first_video_frame";result["files"]=Data.Map("srt",srt);
        result["sha256"]=Data.Map("srt",digest);
        SubtitleDelivery.Write(Path.Combine(source,"result.json"),result);
        SubtitleDelivery.Write(Path.Combine(dir,id,"request.json"),req);
        int imports=0,calls=0;string clip="";bool aligned=false;
        Func<string,string,object,Task<object>> resolve=(action,project,args)=>{
            calls++;
            if(action=="subtitle_job_import"){
                clip="clip-uuid";imports++;
                throw new IOException("模拟 Resolve 已导入，回复在返回前丢失");
            }
            if(project!="p"||action!="subtitle_job_inspect"||Data.Text(args,"timeline_id")!="tl")throw new Exception("意外的调用");
            return Task.FromResult(Data.Map("clip_id",clip,"aligned",aligned,"anchor","01:00:10:00","first","01:00:12:00","plan",new object[0]));
        };
        var service=new SubtitleDelivery(dir,resolve);
        var payload=service.PublishedReturn(id);
        try{service.Receive(payload).GetAwaiter().GetResult();throw new Exception("必须报告初次导入后的连接中断");}catch(IOException){}
        var restarted=new SubtitleDelivery(dir,resolve);
        if(Data.Text(restarted.Receive(payload).GetAwaiter().GetResult(),"state")!="waiting_manual"||imports!=1)throw new Exception("重启后不能重复导入");
        aligned=true;
        if(Data.Text(restarted.Receive(payload).GetAwaiter().GetResult(),"state")!="aligned_verified"||imports!=1)throw new Exception("缺少逐条复核回执");
        int before=calls;
        var wrong=new Dictionary<string,object>(Data.Obj(payload));wrong["timeline_id"]="other";
        try{restarted.Receive(wrong).GetAwaiter().GetResult();throw new Exception("错误时间线未被拒绝");}catch(InvalidDataException){}
        File.AppendAllText(srt,"变更");
        try{restarted.Receive(payload).GetAwaiter().GetResult();throw new Exception("内容变化未被拒绝");}catch(InvalidDataException){}
        if(calls!=before)throw new Exception("身份和摘要校验必须先于 Resolve 操作");
        Console.WriteLine("PASS subtitle receiver: lost reply, process restart, one import, alignment, wrong timeline and altered SRT");
    }
}
