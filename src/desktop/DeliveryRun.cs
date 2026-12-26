using System;
using System.Collections.Generic;
using System.Collections.Concurrent;
using System.Threading;
using System.Text;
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
        readonly ConcurrentQueue<string> detail=new ConcurrentQueue<string>(),errors=new ConcurrentQueue<string>();
        readonly BlockingCollection<Action> videos=new BlockingCollection<Action>(),assets=new BlockingCollection<Action>();
        readonly HashSet<string> scheduled=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string,string> approved=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        readonly ConcurrentDictionary<string,object> receipts=new ConcurrentDictionary<string,object>(StringComparer.OrdinalIgnoreCase);
        readonly string stage,log;
        readonly ConcurrentDictionary<string,bool> stageDirs=new ConcurrentDictionary<string,bool>(StringComparer.OrdinalIgnoreCase);
        void TrackStage(DeliveryItem route,string folder){
            if(stage=="")return;
            string root=DeliveryNames.Output(route,dual,stage);
            while(folder!=null&&folder.StartsWith(root+"\\",StringComparison.OrdinalIgnoreCase)){
                stageDirs[folder]=true;
                folder=Path.GetDirectoryName(folder);
            }
            stageDirs[root]=true;
        }
        void ClearEmptyStages(){
            // The copy worker can still be writing media alongside earlier DRTs.
            // Only remove known empty directories after all lanes have finished.
            foreach(string dir in stageDirs.Keys.OrderByDescending(p=>p.Length)){
                try{Directory.Delete(dir,false);}catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
        int nextTitle=1,nextMedia=1;
        volatile bool stopped;
        int firstFiles,secondFiles,reviews,skipped;
        DeliveryRun(string directory,object plan,Action<string> progress,Func<bool> pause){
            job=directory;project=Data.Text(plan,"project");dual=Data.Bool(plan,"dual");this.progress=progress;this.pause=pause;
            routes=Data.Items(Data.Get(plan,"items")).Select(DeliveryItem.Read).ToDictionary(r=>r.key);
            transferId=Guid.ParseExact(Path.GetFileName(job).Split('_').Last(),"N").ToString("N");
            stage=Data.Text(plan,"stage");
            if(stage!=""&&!System.Text.RegularExpressions.Regex.IsMatch(stage,@"^\.xiaolu-stage-[a-f0-9]{32}$"))throw new IOException("无效的交付暂存目录");
            foreach(var item in Data.Obj(Data.Get(plan,"approved")))approved[item.Key]=Convert.ToString(item.Value);
            log=Path.Combine(job,"传输记录.jsonl");
            if(File.Exists(log))foreach(string line in File.ReadLines(log)){
                if(String.IsNullOrWhiteSpace(line))continue;
                try{var item=Data.Parse(line);receipts[Data.Text(item,"target")]=item;}
                catch(ArgumentException){throw new IOException("交付记录不完整，请核对："+log);}
            }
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
        void Failed(string text){errors.Enqueue(text);detail.Enqueue("待处理　"+text);}
        string Expected(string target){
            string stamp;return approved.TryGetValue(target,out stamp)?stamp:"";
        }
        void Record(string source,string target,string stamp,string digest){
            var item=Data.Map("source",source,"target",target,"sourceStamp",stamp,"targetStamp",DeliveryNames.Stamp(target),"sha256",digest);
            lock(receipts){
                File.AppendAllText(log,Data.Serialize(item)+Environment.NewLine,new UTF8Encoding(false));
                receipts[target]=item;
            }
        }
        bool Recorded(string source,string target,string stamp){
            object item;
            return stamp!=""&&receipts.TryGetValue(target,out item)&&Data.Text(item,"source")==source&&
                Data.Text(item,"sourceStamp")==stamp&&Data.Text(item,"targetStamp")==DeliveryNames.Stamp(target);
        }
        void FileReady(DeliveryItem route,string raw,string renderStamp){
            string relative=DeliveryFiles.RelativeFile(raw,DeliveryNames.Output(route,dual,stage));
            string root=route.ExportDirectory(dual),path=Path.Combine(root,relative);
            string stamp=Stamp(raw);
            if(stage!=""){
                TrackStage(route,Path.GetDirectoryName(raw));
                if(stamp!=""){
                    if(renderStamp!=null&&stamp!=renderStamp)throw new IOException("渲染文件在完成后已变更："+raw);
                    DeliveryFiles.EnsureFolder(root,path);
                    DeliveryFiles.Commit(raw,path,Expected(path));
                    Record(raw,path,stamp,"");
                }else{
                    stamp=Stamp(path);
                    if(!Recorded(raw,path,stamp))throw new IOException("暂存文件缺失或已替换的文件发生变化："+path);
                }
            }
            if(stamp==""||(renderStamp!=null&&renderStamp!=stamp))throw new IOException("文件缺失、为空或渲染完成后已变化："+path);
            bool onlySecond=dual&&String.IsNullOrWhiteSpace(route.first);
            if(onlySecond)Interlocked.Increment(ref secondFiles);else Interlocked.Increment(ref firstFiles);
            detail.Enqueue((onlySecond?"第二地址":"第一地址")+"　"+path);
            if(!route.CopyToSecond(dual))return;
            if(!Directory.Exists(route.second))throw new IOException("第二地址无法访问："+route.second);
            string target=Path.Combine(route.second,relative);
            if(!Recorded(path,target,stamp)){
                progress("正在复制到第二地址　"+relative);
                DeliveryFiles.EnsureFolder(route.second,target);
                string digest=DeliveryFiles.Publish(path,target,transferId+(route.Render?"":"-assets"),Expected(target));
                Record(path,target,stamp,digest);
            }
            Interlocked.Increment(ref secondFiles);detail.Enqueue("第二地址　"+target);
        }
        void Consume(BlockingCollection<Action> queue){
            foreach(var action in queue.GetConsumingEnumerable()){
                if(stopped||pause()){stopped=true;break;}
                try{action();}catch(Exception e){Failed(e.Message);}
            }
        }
        void QueueFile(DeliveryItem route,string path,string renderStamp=null){
            if(!scheduled.Add(route.key+"|"+path))return;
            (route.Render?videos:assets).Add(()=>FileReady(route,path,renderStamp));
        }
        void QueueEntry(object entry,bool final){
            foreach(string key in new[]{"drt","srt"}){
                if(!routes.ContainsKey(key))continue;
                object file=Data.Get(Data.Get(entry,"exports"),key);
                string state=Data.Text(file,"status");
                if(state=="ok")QueueFile(routes[key],Data.Text(file,"path"));
                else if(final){
                    if(state=="skipped"){skipped++;detail.Enqueue(Data.Text(entry,"timeline")+"　"+Data.Text(file,"message"));}
                    else Failed(Data.Text(entry,"timeline")+" "+key+"　"+Data.Text(file,"message"));
                }
            }
            if(!routes.ContainsKey("media"))return;
            var media=routes["media"];
            foreach(var file in Data.Items(Data.Get(entry,"files"))){
                string dest=Data.Text(file,"destination");
                if(dest!=""&&Data.Text(file,"error")=="")QueueFile(media,dest);
            }
            if(final&&Data.Text(entry,"folder")!=""&&Data.Number(entry,"copied")==0){
                string relative=DeliveryFiles.RelativeFile(Data.Text(entry,"folder"),DeliveryNames.Output(media,dual,stage));
                TrackStage(media,Data.Text(entry,"folder"));
                assets.Add(()=>{
                    if(stage!="")Directory.CreateDirectory(Path.Combine(media.ExportDirectory(dual),relative));
                    if(media.CopyToSecond(dual)){
                        if(!Directory.Exists(media.second))throw new IOException("第二地址无法访问："+media.second);
                        Directory.CreateDirectory(Path.Combine(media.second,relative));
                    }
                });
            }
        }
        void ReadReady(string prefix,ref int index){
            for(;;){
                string file=Path.Combine(job,prefix+"_"+index.ToString("D6")+".json");
                if(!File.Exists(file))break;
                QueueEntry(Read(file),false);index++;
            }
        }
        void CollectExports(){
            var notice=Read(Directory.GetFiles(job,"导出结果窗口_*.json").Single());
            if(Data.Text(notice,"error")!="")Failed(Data.Text(notice,"error"));
            if(Data.Number(notice,"failed")>0)Failed(Data.Text(notice,"summary"));
            reviews+=Data.Number(notice,"review");
            detail.Enqueue("导出明细　"+Data.Text(notice,"reportPath"));
            foreach(var entry in Data.Items(Read(Directory.GetFiles(job,"结果_最终_*.json").Single())))QueueEntry(entry,true);
        }
        string Save(bool finished){
            string summary="第一地址 "+firstFiles+" 个文件"+(dual?"，第二地址 "+secondFiles+" 个文件":"");
            if(skipped>0)summary+="，跳过 "+skipped+" 项";
            if(reviews>0)summary+="，"+reviews+" 条时间线的素材依赖待核对";
            if(errors.Count>0)summary+="。"+errors.First();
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
                if(Data.Text(receipt,key)!="")detail.Enqueue(Data.Text(receipt,key));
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
            Task rendersCopy=Task.Run(()=>Consume(videos)),exportsCopy=Task.Run(()=>Consume(assets));
            try{
                while(exportsPending||jobs.Count>0){
                    if(pause()||stopped){stopped=true;break;}
                    if(exportsPending)await Task.Run(()=>{ReadReady("titles",ref nextTitle);ReadReady("ready",ref nextMedia);});
                    if(exportsPending&&(File.Exists(Path.Combine(job,"worker-ended.txt"))||
                        (File.Exists(Path.Combine(job,"finished.txt"))&&Directory.EnumerateFiles(job,"导出结果窗口_*.json").Any()))){
                        exportsPending=false;
                        await Task.Run((Action)CollectExports);
                    }
                    foreach(string id in jobs.Keys.Where(verified.ContainsKey).ToArray()){
                        var row=jobs[id];
                        jobs.Remove(id);
                        var route=routes.Values.Single(r=>r.Render&&r.preset==Data.Text(row,"preset")&&
                            String.Equals(DeliveryNames.Output(r,dual,stage),Data.Text(row,"target"),StringComparison.OrdinalIgnoreCase));
                        QueueFile(route,Data.Text(row,"outputPath"),Data.Text(verified,id));
                    }
                    if(!exportsPending&&jobs.Count==0)break;
                    progress("待渲染 "+jobs.Count+" 项 · 已处理 "+firstFiles+" 个文件"+(dual?" · 第二地址 "+secondFiles+" 个文件":"")+(exportsPending?" · 素材导出中":""));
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
            }catch(OperationCanceledException){stopped=true;}
            catch(Exception e){Failed(e.Message);}
            finally{videos.CompleteAdding();assets.CompleteAdding();}
            await Task.WhenAll(rendersCopy,exportsCopy);
            if(stopped||pause())return "已暂停跟进，可继续已有交付。";
            if(stage!=""&&errors.IsEmpty){
                foreach(var route in routes.Values)TrackStage(route,DeliveryNames.Output(route,dual,stage));
                await Task.Run((Action)ClearEmptyStages);
            }
            return await Task.Run(()=>Save(errors.IsEmpty));
        }
        static string Stamp(string path){
            var file=new FileInfo(path);
            return file.Exists&&file.Length>0?file.Length+"/"+file.LastWriteTimeUtc.Ticks:"";
        }
        static bool SameStamp(string path,string expected){return expected!=""&&Stamp(path)==expected;}
    }
}
