using System;
using System.IO;
using System.Threading.Tasks;

namespace Xiaolu.Desktop {
    internal static class SubtitleJobCommand {
        internal static int Run(string input,string response){
            try{return Execute(SubtitleDelivery.Read(input),response).GetAwaiter().GetResult();}
            catch(Exception ex){SubtitleDelivery.Write(response,Data.Map("ok",false,"error",ex.Message));return 1;}
        }
        static async Task<int> Execute(object options,string response){
            string root=Data.Text(options,"state_dir"),project=Data.Text(options,"project_id");
            string timeline=Data.Text(options,"timeline_id"),action=Data.Text(options,"action");
            if(!Path.IsPathRooted(root)||project==""||timeline=="")throw new InvalidDataException("请指定任务目录、目标项目和时间线 UUID");
            var preferences=new Settings{RuntimePath=Data.Text(options,"runtime")};
            using(var backend=new ResolveBackend(preferences)){
                var delivery=new SubtitleDelivery(root,backend.Call);
                var context=await backend.Call("subtitle_job_context",project,Data.Map("timeline_id",timeline));
                string id=Data.Text(options,"job_id");
                if(action=="verify"||action=="locate"){
                    var task=delivery.Manifest(id);
                    if(Data.Text(task,"project_id")!=project||Data.Text(task,"timeline_id")!=timeline)throw new InvalidDataException("选定任务与当前项目或时间线不一致");
                    var ack=action=="locate"?await delivery.Locate(id):await delivery.Receive(delivery.PublishedReturn(id));
                    SubtitleDelivery.Write(response,ack);return 0;
                }
                if(action!="create"&&action!="resume")throw new InvalidDataException("未知字幕任务动作");
                string peer=Data.Text(options,"peer"),outputs=Data.Text(options,"output_dir");
                if(!Path.IsPathRooted(peer)||!Path.IsPathRooted(outputs))throw new InvalidDataException("请指定星酱和输出目录的绝对路径");
                int port=Data.Number(options,"port");
                if(port<1||port>65535)throw new InvalidDataException("请指定本机回传端口");
                using(var bridge=new XingJiangBridgeService(port,Path.Combine(root,"context.json"))){
                    bridge.StartHttp(null,delivery.Receive);
                    if(!bridge.HttpListening)throw new IOException("该回传端口已在使用");
                    await delivery.CheckPeer(peer);
                    object task;
                    if(action=="create"){
                        if(Data.Text(options,"bin_id")!=Data.Text(context,"bin_id"))throw new InvalidDataException("请先选择绑定素材箱");
                        task=await delivery.Prepare(context,Data.Number(options,"episode"),Data.Number(options,"track"),Data.Text(options,"language"),outputs,port,Data.Bool(options,"review_wav"));
                        id=Data.Text(task,"job_id");
                    }else{
                        task=delivery.Manifest(id);
                        if(Data.Text(task,"project_id")!=project||Data.Text(task,"timeline_id")!=timeline||Data.Number(task,"toolbox_port")!=port)
                            throw new InvalidDataException("恢复请求与任务原始绑定不符");
                    }
                    try{SubtitleDelivery.Write(response,await delivery.ProcessEpisode(task,peer));return 0;}
                    catch(Exception ex){SubtitleDelivery.Write(response,Data.Map("ok",false,"job_id",id,"error",ex.Message));return 1;}
                }
            }
        }
    }
}
