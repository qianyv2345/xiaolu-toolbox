using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;

namespace Xiaolu.Desktop {
    // A continuation consumes the saved receipt. It never submits an export or a render job.
    internal sealed class DeliveryRun {
        readonly string job,project,transferId;
        readonly int expectedRenders;
        readonly Dictionary<string,DeliveryItem> routes;
        readonly bool dual;
        readonly Action<string> progress;
        readonly Func<bool> pause;
        readonly List<string> detail=new List<string>(),errors=new List<string>();
        int firstFiles,secondFiles,reviews,skipped;
        DeliveryRun(string directory,object plan,Action<string> progress,Func<bool> pause){
            job=directory;project=Data.Text(plan,"project");dual=Data.Bool(plan,"dual");this.progress=progress;this.pause=pause;
            routes=Data.Items(Data.Get(plan,"items")).Select(DeliveryItem.Read).ToDictionary(r=>r.key);
            transferId=Guid.ParseExact(Path.GetFileName(job).Split('_').Last(),"N").ToString("N");
            expectedRenders=Data.Items(Data.Get(plan,"ids")).Length*routes.Values.Count(r=>r.Render);
        }
        static object Read(string path){return Data.Parse(File.ReadAllText(path));}
        internal static async Task<string> Continue(string job,string project,Func<object,Task<object>> status,Action<string> progress,Func<bool> pause,int interval=1500){
            var run=new DeliveryRun(job,Read(Path.Combine(job,DeliveryReports.Plan)),progress,pause);
            if(run.project!=project)throw new IOException("此任务属于另一个达芬奇项目。");
            using(var lease=new FileStream(Path.Combine(job,"跟进.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None,1,FileOptions.DeleteOnClose)){
                if(File.Exists(Path.Combine(job,DeliveryReports.Done)))return File.ReadAllText(Path.Combine(job,DeliveryReports.Done));
                return await run.Monitor(status,interval);
            }
        }
        void Failed(string text){errors.Add(text);detail.Add("待处理　"+text);}
        void FileReady(DeliveryItem route,string path){
            string relative=DeliveryFiles.RelativeFile(path,route.ExportDirectory(dual));
            var info=new FileInfo(path);
            bool onlySecond=dual&&String.IsNullOrWhiteSpace(route.first);
            string address=onlySecond?"第二地址":"第一地址";
            if(!info.Exists||info.Length==0)throw new IOException(address+"缺少已完成文件或文件为空："+path);
            if(onlySecond)secondFiles++;else firstFiles++;
            detail.Add(address+"　"+path);
            if(!route.CopyToSecond(dual))return;
            if(!Directory.Exists(route.second))throw new IOException("第二地址无法访问："+route.second);
            string target=Path.Combine(route.second,relative);
            progress("正在核对并复制到第二地址　"+relative);
            DeliveryFiles.Publish(path,target,transferId);
            secondFiles++;detail.Add("第二地址　"+target);
        }
        void TryFile(DeliveryItem route,string path){
            if(pause())throw new OperationCanceledException();
            try{FileReady(route,path);}catch(Exception e){Failed(e.Message);}
        }
        void CollectExports(){
            var notice=Read(Directory.GetFiles(job,"导出结果窗口_*.json").Single());
            if(Data.Text(notice,"error")!="")Failed(Data.Text(notice,"error"));
            if(Data.Number(notice,"failed")>0)Failed(Data.Text(notice,"summary"));
            reviews+=Data.Number(notice,"review");
            detail.Add("导出明细　"+Data.Text(notice,"reportPath"));
            foreach(var entry in Data.Items(Read(Directory.GetFiles(job,"结果_最终_*.json").Single()))){
                foreach(string key in new[]{"drt","srt"}){
                    if(!routes.ContainsKey(key))continue;
                    object file=Data.Get(Data.Get(entry,"exports"),key);
                    string state=Data.Text(file,"status");
                    if(state=="ok")TryFile(routes[key],Data.Text(file,"path"));
                    else if(state=="skipped"){skipped++;detail.Add(Data.Text(entry,"timeline")+"　"+Data.Text(file,"message"));}
                    else Failed(Data.Text(entry,"timeline")+" "+key+"　"+Data.Text(file,"message"));
                }
                if(!routes.ContainsKey("media"))continue;
                var media=routes["media"];
                if(media.CopyToSecond(dual)&&Data.Text(entry,"folder")!=""){
                    try{
                        string relative=DeliveryFiles.RelativeFile(Data.Text(entry,"folder"),media.first);
                        if(!Directory.Exists(media.second))throw new IOException("第二地址无法访问："+media.second);
                        Directory.CreateDirectory(Path.Combine(media.second,relative));
                    }catch(Exception e){Failed(e.Message);}
                }
                foreach(var file in Data.Items(Data.Get(entry,"files"))){
                    string dest=Data.Text(file,"destination");
                    if(dest!=""&&Data.Text(file,"error")=="")TryFile(media,dest);
                }
            }
        }
        string Save(bool finished){
            string summary="第一地址 "+firstFiles+" 个文件"+(dual?"，第二地址 "+secondFiles+" 个文件":"");
            if(skipped>0)summary+="，跳过 "+skipped+" 项";
            if(reviews>0)summary+="，"+reviews+" 条时间线的素材依赖待核对";
            if(errors.Count>0)summary+="。"+errors[0];
            string text=(finished?"交付完成　":"交付待核对　")+summary;
            SettingsFile.Write(Path.Combine(job,DeliveryReports.Summary),text+Environment.NewLine+String.Join(Environment.NewLine,detail));
            if(finished)SettingsFile.Write(Path.Combine(job,DeliveryReports.Done),text);
            return text;
        }
        async Task<string> Monitor(Func<object,Task<object>> status,int interval){
            string receiptFile=Path.Combine(job,DeliveryReports.Receipt);
            if(!File.Exists(receiptFile))throw new IOException("尚未取得提交结果，请核对达芬奇队列和本地报告："+job);
            var receipt=Read(receiptFile);
            foreach(string key in new[]{"exportError","renderStartError","restoreWarning"}){
                if(Data.Text(receipt,key)!="")detail.Add(Data.Text(receipt,key));
            }
            if(Data.Text(receipt,"exportError")!="")Failed(Data.Text(receipt,"exportError"));
            var renders=Data.Items(Data.Get(receipt,"results"));
            var jobs=new Dictionary<string,object>();
            foreach(var row in renders){
                string id=Data.Text(row,"jobId");
                if(Data.Text(row,"status")=="ok"&&id!=""&&Data.Text(row,"outputPath")!="")jobs.Add(id,row);
                else Failed(Data.Text(row,"name")+" "+Data.Text(row,"preset")+"　"+Data.Text(row,"message"));
            }
            if(renders.Length<expectedRenders)Failed("有 "+(expectedRenders-renders.Length)+" 个渲染任务未确认入队。"+Data.Text(receipt,"renderStartError"));
            bool exportsPending=Data.Bool(receipt,"exportStarted");
            // Record native completion before a network transfer. A removed queue entry cannot invalidate that receipt.
            string verifiedFile=Path.Combine(job,"已渲染.json");
            var verified=File.Exists(verifiedFile)?Data.Obj(Read(verifiedFile)):Data.Obj(Data.Map());
            int idle=0;
            try{
                while(exportsPending||jobs.Count>0){
                    if(pause())return "已暂停跟进，可继续上次交付。";
                    if(exportsPending&&(File.Exists(Path.Combine(job,"worker-ended.txt"))||
                        (File.Exists(Path.Combine(job,"finished.txt"))&&Directory.EnumerateFiles(job,"导出结果窗口_*.json").Any()))){
                        exportsPending=false;
                        await Task.Run((Action)CollectExports);
                    }
                    foreach(string id in jobs.Keys.Where(verified.ContainsKey).ToArray()){
                        var row=jobs[id];
                        jobs.Remove(id);
                        await Task.Run(()=>{
                            string path=Data.Text(row,"outputPath");
                            if(!SameStamp(path,Data.Text(verified,id))){Failed("渲染文件在完成后已变更，请核对："+path);return;}
                            var route=routes.Values.Single(r=>r.Render&&r.preset==Data.Text(row,"preset")&&
                                String.Equals(r.ExportDirectory(dual),Data.Text(row,"target"),StringComparison.OrdinalIgnoreCase));
                            TryFile(route,path);
                        });
                    }
                    if(!exportsPending&&jobs.Count==0)break;
                    progress(exportsPending?"正在等待字幕、时间线及素材的导出结果…":"等待达芬奇渲染，剩余 "+jobs.Count+" 个任务…");
                    var snapshot=await status(Data.Map("jobs",jobs.Values.Select(r=>Data.Map("jobId",Data.Text(r,"jobId"),"outputPath",Data.Text(r,"outputPath"))).ToArray(),"job",job,"checkWorker",exportsPending));
                    string worker=Data.Text(snapshot,"worker");
                    if(exportsPending&&(worker=="interrupted"||worker=="unknown")&&!File.Exists(Path.Combine(job,"worker-ended.txt"))){
                        Failed(worker=="interrupted"?"素材复制进程中断，请检查导出明细。":"无法确认原复制进程状态，可在原任务结束后继续交付。");exportsPending=false;
                    }
                    bool changed=false;
                    var states=Data.Items(Data.Get(snapshot,"jobs"));
                    foreach(var state in states){
                        string id=Data.Text(state,"jobId");object row;
                        if(!jobs.TryGetValue(id,out row))continue;
                        if(Data.Text(state,"state")=="done"){
                            string path=Data.Text(row,"outputPath");
                            string stamp=await Task.Run(()=>Stamp(path));
                            if(stamp==""){Failed("渲染返回完成，文件尚不可读："+path);jobs.Remove(id);}
                            else{verified[id]=stamp;changed=true;}
                        }else if(Data.Text(state,"state")=="error"){
                            Failed(Data.Text(row,"name")+" "+Data.Text(row,"preset")+"　"+Data.Text(state,"message"));jobs.Remove(id);
                        }
                    }
                    if(changed)SettingsFile.Write(verifiedFile,Data.Serialize(verified));
                    idle=Data.Bool(snapshot,"rendering")||changed?0:idle+1;
                    if(idle>=(Data.Bool(receipt,"renderStarted")?40:4)&&jobs.Count>0){
                        foreach(string id in jobs.Keys.Where(k=>!verified.ContainsKey(k)).ToArray()){
                            Failed("达芬奇未在渲染，请核对已有队列任务后继续交付："+Data.Text(jobs[id],"preset")+" / "+Data.Text(jobs[id],"name"));jobs.Remove(id);
                        }
                    }
                    if(!changed&&(exportsPending||jobs.Count>0))await Task.Delay(interval);
                }
            }catch(OperationCanceledException){return "已暂停跟进，可继续已有交付。";}
            catch(Exception e){Failed(e.Message);}
            return Save(errors.Count==0);
        }
        static string Stamp(string path){
            var file=new FileInfo(path);
            return file.Exists&&file.Length>0?file.Length+"/"+file.LastWriteTimeUtc.Ticks:"";
        }
        static bool SameStamp(string path,string expected){return expected!=""&&Stamp(path)==expected;}
    }
}
