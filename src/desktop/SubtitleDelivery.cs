using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Xiaolu.Desktop {
    internal sealed class SubtitleDelivery {
        readonly string root;
        readonly Func<string,string,object,Task<object>> resolve;
        internal SubtitleDelivery(string root,Func<string,string,object,Task<object>> resolve){
            this.root=Path.GetFullPath(root);this.resolve=resolve;
        }
        string Folder(string id){
            Guid guid;
            if(!Guid.TryParseExact(id,"N",out guid))throw new InvalidDataException("字幕任务 ID 无效");
            return Path.Combine(root,id);
        }
        internal static object Read(string path){return Data.Parse(File.ReadAllText(path,Encoding.UTF8));}
        internal static void Write(string path,object data){SettingsFile.Write(path,Data.Serialize(data));}
        internal object Manifest(string id){return Read(Path.Combine(Folder(id),"request.json"));}
        static bool SamePath(string a,string b){return String.Equals(Path.GetFullPath(a),Path.GetFullPath(b),StringComparison.OrdinalIgnoreCase);}
        static void Require(bool ok,string message){if(!ok)throw new InvalidDataException(message);}
        internal async Task<object> Prepare(object context,int episode,int track,string language,string outputs,int port,bool reviewWav=false){
            Require(episode>0&&track>0&&(language=="zh"||language=="en"||language=="auto"),"集数、语种或字幕轨无效");
            var id=Guid.NewGuid().ToString("N");
            var dir=Path.Combine(Path.GetFullPath(outputs),id);
            var rough=Path.Combine(dir,"粗剪");
            Directory.CreateDirectory(rough);
            string project=Data.Text(context,"project_id"), timeline=Data.Text(context,"timeline_id");
            Require(project!=""&&timeline!="","请先确认项目及时间线身份");
            var args=Data.Map("timeline_id",timeline,"bin_id",Data.Text(context,"bin_id"),"track",track,
                "target",rough,"name","第"+episode.ToString("00")+"集_粗剪");
            var request=Data.Obj(await resolve("subtitle_job_queue",project,args).ConfigureAwait(false));
            Require(Data.Text(request,"project_id")==project&&Data.Text(request,"timeline_id")==timeline,"入队身份不匹配");
            request["protocol"]=2;request["job_id"]=id;request["resolve_project_id"]=project;
            request["episode"]=episode;request["language"]=language;request["mode"]="asr_generate";
            request["alignment"]=Data.Map("resource_mode","low");request["return_to_toolbox"]=true;
            request["toolbox_port"]=port;request["output_dir"]=Path.Combine(dir,"输出");
            request["export"]=Data.Map("export_srt",true,"export_wav",reviewWav,"export_muxed_mp4",false);
            Write(Path.Combine(Folder(id),"request.json"),request);
            return request;
        }
        internal async Task Render(object request){
            string project=Data.Text(request,"project_id");
            var status=await resolve("subtitle_job_status",project,request).ConfigureAwait(false);
            if(Data.Text(status,"state")=="Ready"||Data.Text(status,"state")=="就绪")
                await resolve("subtitle_job_start",project,request).ConfigureAwait(false);
            var timeout=Stopwatch.StartNew();
            while(timeout.Elapsed<TimeSpan.FromHours(6)){
                status=await resolve("subtitle_job_status",project,request).ConfigureAwait(false);
                string state=Data.Text(status,"state");
                if(state=="Complete"||state=="Completed"||state=="完成"){
                    Require(Data.Number(status,"percent")==100,"渲染进度尚未达到 100%");
                    Require(File.Exists(Data.Text(request,"video")),"渲染显示完成但没有粗剪文件");
                    return;
                }
                Require(state=="Ready"||state=="就绪"||state=="Rendering"||state=="Running"||state=="In Progress"||
                    state=="渲染"||state=="渲染中"||state=="正在渲染"||state=="进行中"||state=="处理中",
                    "渲染任务未完成："+state);
                await Task.Delay(1250).ConfigureAwait(false);
            }
            throw new TimeoutException("等待粗剪超时，任务已保存");
        }
        // An explicit verified peer, or its checkout's ordinary --jobs CLI.
        internal async Task<object> Peer(string peer,string action,string id){
            string dir=action=="capabilities"?root:Folder(id);
            Directory.CreateDirectory(dir);
            var response=Path.Combine(dir,"peer-"+Guid.NewGuid().ToString("N")+".json");
            string exe=peer, prefix="", cwd=Path.GetDirectoryName(Path.GetFullPath(peer));
            if(String.Equals(Path.GetExtension(peer),".py",StringComparison.OrdinalIgnoreCase)){
                var src=Directory.GetParent(cwd).FullName;cwd=Directory.GetParent(src).FullName;
                Require(File.Exists(Path.Combine(src,"drama_studio","app.py")),"请选择星酱源码中的 app.py");
                exe=Path.Combine(cwd,".venv","Scripts","python.exe");prefix="-m drama_studio.app ";
            }
            Require(File.Exists(exe),"未找到支持字幕绑定协议的星酱 EXE 或源码环境");
            string arg=action=="submit"?Path.Combine(dir,"request.json"):id;
            var start=new ProcessStartInfo(exe,prefix+"--jobs --response "+Quote(response)+" "+action+
                (action=="capabilities"?"":" "+Quote(arg))){WorkingDirectory=cwd,UseShellExecute=false,CreateNoWindow=true};
            if(prefix!="")start.EnvironmentVariables["PYTHONPATH"]=Path.Combine(cwd,"src");
            try{
                using(var process=Process.Start(start)){
                    await Task.Run(()=>process.WaitForExit()).ConfigureAwait(false);
                    Require(File.Exists(response),"星酱未响应 "+action+"，请核对所选版本");
                    var reply=Read(response);
                    Require(process.ExitCode==0,"星酱 "+action+"："+(Data.Text(reply,"error")+Data.Text(reply,"message")));
                    return reply;
                }
            }finally{if(File.Exists(response))File.Delete(response);}
        }
        static string Quote(string value){return "\""+value+"\"";}
        internal async Task CheckPeer(string peer){
            var reply=await Peer(peer,"capabilities","").ConfigureAwait(false);
            Require(Data.Number(reply,"bound_subtitle_return")==1,"当前星酱未支持绑定字幕回传，请选择联调版");
        }
        internal async Task<object> ProcessEpisode(object request,string peer){
            string id=Data.Text(request,"job_id");
            if(File.Exists(Path.Combine(Data.Text(request,"output_dir"),id,"result.json"))){
                var job=await Peer(peer,"status",id).ConfigureAwait(false);
                if(Data.Text(job,"state")=="done")return await Peer(peer,"return",id).ConfigureAwait(false);
            }
            await Render(request).ConfigureAwait(false);
            await Peer(peer,"submit",id).ConfigureAwait(false);
            var result=await Peer(peer,"run",id).ConfigureAwait(false);
            Require(Data.Text(result,"state")=="done","星酱未完成字幕处理："+Data.Text(result,"error"));
            var receipt=Data.Get(Data.Get(result,"result"),"toolbox_return");
            Require(Data.Bool(receipt,"ok"),"SRT 已交付，等待回传："+Data.Text(receipt,"message"));
            return receipt;
        }
        static int Millis(string value){
            var m=Regex.Match(value,@"^(\d{2,3}):([0-5]\d):([0-5]\d),(\d{3})$");
            Require(m.Success,"SRT 时间字段无效");
            int[] v=m.Groups.Cast<Group>().Skip(1).Select(g=>Int32.Parse(g.Value,CultureInfo.InvariantCulture)).ToArray();
            return checked(((v[0]*60+v[1])*60+v[2])*1000+v[3]);
        }
        internal static object[] Cues(string text){
            text=text.TrimStart('\ufeff').Replace("\r\n","\n").Replace('\r','\n').TrimEnd('\n');
            var cues=new List<object>();int prior=0;
            foreach(string block in Regex.Split(text,@"\n[ \t]*\n")){
                var lines=block.Split('\n');int index;
                Require(lines.Length>=3&&Int32.TryParse(lines[0].Trim(),out index),"SRT 序号或正文缺失");
                var times=lines[1].Split(new[]{" --> "},StringSplitOptions.None);
                Require(times.Length==2,"SRT 起止时间格式无效");
                int first=Millis(times[0].Trim()),last=Millis(times[1].Trim());
                string caption=String.Join("\n",lines.Skip(2));
                Require(first>=prior&&last>first&&!String.IsNullOrWhiteSpace(caption),"SRT 有重叠、空白或倒序字幕");
                cues.Add(Data.Map("start_ms",first,"end_ms",last,"text",caption));prior=last;
            }
            return cues.ToArray();
        }
        internal object PublishedReturn(string id){
            object request=Manifest(id);
            string dir=Path.Combine(Data.Text(request,"output_dir"),id);
            var result=Data.Obj(Read(Path.Combine(dir,"result.json")));
            var payload=new Dictionary<string,object>();
            foreach(string key in new[]{"protocol","job_id","project_id","timeline_id","episode","render_binding","timeline_start","frame_rate","subtitle_time_base"})
                payload[key]=Data.Get(result,key);
            payload["path"]=Data.Text(Data.Get(result,"files"),"srt");payload["sha256"]=Data.Text(Data.Get(result,"sha256"),"srt");
            Require(SamePath(Path.GetDirectoryName(Data.Text(payload,"path")),dir)&&Path.GetExtension(Data.Text(payload,"path")).ToLowerInvariant()==".srt","字幕文件不在任务交付目录");
            return payload;
        }
        internal async Task<object> Locate(string id){
            var receipt=await Receive(PublishedReturn(id)).ConfigureAwait(false);
            Require(Data.Text(receipt,"state")=="waiting_manual","该任务已经核对落位");
            var request=new Dictionary<string,object>(Data.Obj(Manifest(id)));
            request["clip_id"]=Data.Text(receipt,"clip_id");request["path"]=Data.Text(receipt,"path");
            return await resolve("subtitle_job_locate",Data.Text(request,"project_id"),request).ConfigureAwait(false);
        }
        internal async Task<object> Receive(object payload){
            string id=Data.Text(payload,"job_id"),dir=Folder(id);
            using(var lease=new FileStream(Path.Combine(dir,"return.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None)){
                var req=Manifest(id);var published=PublishedReturn(id);
                foreach(string key in new[]{"job_id","project_id","timeline_id","episode","timeline_start","frame_rate"})
                    Require(Data.Text(req,key)!=""&&Data.Text(payload,key)==Data.Text(req,key)&&Data.Text(published,key)==Data.Text(req,key),"回执与原任务不匹配："+key);
                foreach(string key in new[]{"render_job_id","origin","timeline_end","render_start","render_end","bin_id","track","track_name","picture_signature"}){
                    var expected=Data.Text(Data.Get(req,"render_binding"),key);
                    Require(expected!=""&&Data.Text(Data.Get(payload,"render_binding"),key)==expected&&Data.Text(Data.Get(published,"render_binding"),key)==expected,"渲染绑定已变化："+key);
                }
                string path=Data.Text(published,"path"),digest=Data.Text(published,"sha256");
                Require(Data.Number(payload,"protocol")==2&&Data.Text(payload,"subtitle_time_base")=="milliseconds_from_first_video_frame"&&
                    Data.Text(published,"subtitle_time_base")==Data.Text(payload,"subtitle_time_base")&&SamePath(path,Data.Text(payload,"path"))&&digest==Data.Text(payload,"sha256"),"回传文件、摘要或字幕时间基准不符");
                using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
                    Require(file.Length>0&&file.Length<=8*1024*1024,"SRT 大小无效");
                    using(var sha=SHA256.Create())Require(BitConverter.ToString(sha.ComputeHash(file)).Replace("-","").ToLowerInvariant()==digest,"SRT 已被修改");
                    file.Position=0;object[] cues;
                    using(var reader=new StreamReader(file,new UTF8Encoding(false,true),true,4096,true))cues=Cues(reader.ReadToEnd());
                    var args=new Dictionary<string,object>(Data.Obj(req));args["path"]=path;args["cues"]=cues;
                    string project=Data.Text(req,"project_id"),record=Path.Combine(dir,"receipt.json");
                    object old=File.Exists(record)?Read(record):null;
                    if(old!=null){
                        Require(Data.Text(old,"sha256")==digest&&SamePath(Data.Text(old,"path"),path),"此任务已有不同文件版本的回执");
                        args["clip_id"]=Data.Text(old,"clip_id");
                    }
                    var view=await resolve("subtitle_job_inspect",project,args).ConfigureAwait(false);
                    if(old==null)Require(!Data.Bool(view,"aligned"),"绑定字幕轨已有内容，需人工核对归属");
                    if(Data.Text(view,"clip_id")==""){
                        Require(old==null,"此前已尝试导入，素材池缺少唯一回读，请人工核对后重试");
                        Write(record,Data.Map("path",path,"sha256",digest,"state","import_pending"));
                        view=await resolve("subtitle_job_import",project,args).ConfigureAwait(false);
                    }
                    Require(Data.Text(view,"clip_id")!="","尚未确认 SRT 已导入素材箱");
                    bool aligned=Data.Bool(view,"aligned");
                    var bind=Data.Get(req,"render_binding");
                    string msg=aligned?"已逐条核对字幕轨的文字和起止帧":"已导入「"+Data.Text(bind,"bin_name")+"」。锁定其他有内容的轨道，选中 ST"+Data.Text(bind,"track")+" 并点「定位粗剪首帧」。插入后首条字幕应在 "+Data.Text(view,"first")+"，再点「核对字幕落位」。";
                    string plan=Path.Combine(dir,"落帧表.json");
                    Write(plan,Data.Map("job_id",id,"render_origin_tc",Data.Text(view,"anchor"),"frame_rate",Data.Text(req,"frame_rate"),"cues",Data.Get(view,"plan")));
                    var receipt=Data.Map("protocol",2,"ok",true,"job_id",id,"sha256",digest,"path",path,"clip_id",Data.Text(view,"clip_id"),
                        "state",aligned?"aligned_verified":"waiting_manual","message",msg,"plan",plan);
                    Write(record,receipt);
                    return receipt;
                }
            }
        }
    }
}
