using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Xiaolu.Desktop {
    internal sealed class MediaSortRow {
        internal string Id,Name,NewName,Date,File,Path,Reason,Receipt;
        internal int Usage;
        internal bool Ready {get{return String.IsNullOrEmpty(Reason);}}
    }
    internal sealed class MediaSort {
        readonly Func<string,object,Task<object>> call;
        internal readonly string Project,Bin,BinPath,DirectoryPath;
        readonly string key=Guid.NewGuid().ToString("N");
        static readonly Regex Prefix=new Regex(@"^\d{4}-\d{2}-\d{2}_\d{2}-\d{2}-\d{2}__");
        internal MediaSort(string root,string project,string bin,string path,Func<string,object,Task<object>> submit){
            Project=project;Bin=bin;BinPath=path;call=submit;
            using(var sha=SHA256.Create())DirectoryPath=System.IO.Path.Combine(root,BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(project+"\n"+bin))).Replace("-",""));
        }
        Dictionary<string,object> Args(){return Data.Obj(Data.Map("bin",Bin,"path",BinPath,"key",key));}
        internal Task Confirm(){return call("sort_confirm",Args());}
        internal async Task<HashSet<string>> Ids(){
            var result=await call("sort_ids",Args());return new HashSet<string>(Data.Items(Data.Get(result,"rows")).Select(Convert.ToString),StringComparer.Ordinal);
        }
        internal static bool DateAdded(string raw,out DateTime time){
            time=default(DateTime);
            if(String.IsNullOrWhiteSpace(raw))return false;
            string text=Regex.Replace(raw.Trim(),@"(?:星期|周)[一二三四五六日天]","").Replace("上午","AM ").Replace("下午","PM ");
            text=Regex.Replace(text,@"\s+"," ");text=text.Replace(" at "," ");
            var numeric=Regex.Match(text,@"^(\d{1,2})/(\d{1,2})/");
            if(numeric.Success&&int.Parse(numeric.Groups[1].Value)<=12&&int.Parse(numeric.Groups[2].Value)<=12&&numeric.Groups[1].Value!=numeric.Groups[2].Value)return false;
            string[] dates={"yyyy年M月d日","yyyy-M-d","yyyy/M/d","M/d/yyyy","d/M/yyyy","MMM d, yyyy","MMMM d, yyyy","ddd, MMM d, yyyy","dddd, MMMM d, yyyy","ddd MMM d yyyy","d MMM yyyy","ddd, d MMM yyyy"};
            string[] clocks={"H:mm:ss","h:mm:ss tt","tt h:mm:ss"};
            return DateTime.TryParseExact(text,dates.SelectMany(d=>clocks.Select(c=>d+" "+c)).Concat(new[]{"ddd MMM d HH:mm:ss yyyy","yyyy-MM-dd'T'HH:mm:ss"}).ToArray(),CultureInfo.InvariantCulture,DateTimeStyles.AllowWhiteSpaces,out time);
        }
        internal static List<MediaSortRow> Plan(object result){
            var rows=Data.Items(Data.Get(result,"rows")).Select(d=>new MediaSortRow{Id=Data.Text(d,"id"),Name=Data.Text(d,"name"),Date=Data.Text(d,"date"),File=Data.Text(d,"file"),Path=Data.Text(d,"path"),Usage=Data.Number(d,"usage",-1),Reason=Data.Text(d,"clip")==Data.Text(d,"name")?"":"Clip Name 不一致"}).ToList();
            var names=rows.GroupBy(r=>r.Name,StringComparer.OrdinalIgnoreCase).ToDictionary(g=>g.Key,g=>g.Count(),StringComparer.OrdinalIgnoreCase);
            var ids=rows.GroupBy(r=>r.Id).ToDictionary(g=>g.Key,g=>g.Count());
            foreach(var row in rows){
                DateTime at;
                if(!String.IsNullOrEmpty(row.Reason))continue;
                if(row.Id==""||ids[row.Id]!=1)row.Reason="缺少唯一素材 ID";
                else if(row.Name==""||row.File==""||row.Path=="")row.Reason="非独立文件素材";
                else if(names[row.Name]>1)row.Reason="完全同名或大小写冲突";
                else if(row.Usage!=0)row.Reason=row.Usage<0?"引用状态未知":"已引用 "+row.Usage+" 次";
                else if(Prefix.IsMatch(row.Name))row.Reason="已有时间前缀";
                else if(!DateAdded(row.Date,out at))row.Reason="加入日期不明或含歧义";
                else{
                    row.NewName=at.ToString("yyyy-MM-dd_HH-mm-ss",CultureInfo.InvariantCulture)+"__"+row.Name;
                    if(names.ContainsKey(row.NewName))row.Reason="目标名称已存在";
                }
            }
            return rows.OrderBy(r=>r.NewName??r.Name,StringComparer.OrdinalIgnoreCase).ThenBy(r=>r.Name,StringComparer.Ordinal).ToList();
        }
        FileStream Lock(){
            Directory.CreateDirectory(DirectoryPath);
            return new FileStream(System.IO.Path.Combine(DirectoryPath,"writer.lock"),FileMode.OpenOrCreate,FileAccess.ReadWrite,FileShare.None);
        }
        IEnumerable<string> Files(){return Directory.GetFiles(DirectoryPath,"*.json").OrderBy(x=>x,StringComparer.Ordinal);}
        Dictionary<string,object> Log(string path){
            var d=Data.Obj(Data.Parse(File.ReadAllText(path,Encoding.UTF8)));
            if(Data.Text(d,"project")!=Project||Data.Text(d,"bin")!=Bin||Data.Text(d,"path")!=BinPath)throw new InvalidDataException("日志绑定已变化，写入已暂停");
            return d;
        }
        static void Save(string path,Dictionary<string,object> d,string state){
            d["state"]=state;d["updatedAt"]=DateTime.UtcNow.ToString("o");string json=Data.Serialize(d);
            SettingsFile.Write(path,json);
            if(File.ReadAllText(path,Encoding.UTF8)!=json)throw new IOException("日志落盘校验失败");
        }
        internal async Task<List<MediaSortRow>> Scan(){
            var scan=await call("sort_scan",Args());
            return await Task.Run(()=>Reconcile(Plan(scan)));
        }
        List<MediaSortRow> Reconcile(List<MediaSortRow> rows){
            using(Lock()){
                foreach(string path in Files()){
                    var d=Log(path);string state=Data.Text(d,"state");
                    if(state=="restored"||state=="unchanged")continue;
                    var matches=rows.Where(item=>item.Id==Data.Text(d,"id")).ToList();
                    if(matches.Count!=1){
                        rows.Add(new MediaSortRow{Id=Data.Text(d,"id"),Name=Data.Text(d,"original"),NewName=Data.Text(d,"written"),Date=Data.Text(d,"date"),Reason="日志所指素材已移动、缺失或不唯一"});continue;
                    }
                    var r=matches[0];string written=Data.Text(d,"written"),original=Data.Text(d,"original");
                    if(state=="prepared"&&r.Name==original){Save(path,d,"unchanged");continue;}
                    if(state=="restoring"&&r.Name==original){Save(path,d,"restored");continue;}
                    if(state=="applied"||state=="restoring"){
                        if(r.Name==written){
                            if(rows.Any(x=>x!=r&&String.Equals(x.Name,original,StringComparison.OrdinalIgnoreCase)))r.Reason="恢复原名会与当前素材冲突";
                            else if(r.Reason=="已有时间前缀"&&r.Usage==0&&r.Path==Data.Text(d,"filePath")&&r.File==Data.Text(d,"file")&&r.Date==Data.Text(d,"date")&&rows.Count(x=>String.Equals(x.Name,written,StringComparison.OrdinalIgnoreCase))==1){
                                r.Receipt=path;r.Reason="工具已改名，可恢复";r.NewName=original;
                            }
                        }else r.Reason="当前名称已被修改，跳过恢复";
                    }else r.Reason="写入结果未获回执，请核对日志";
                }
            }
            return rows;
        }
        internal async Task<int> Write(IEnumerable<MediaSortRow> selected,bool restore,Action<string> progress,Func<bool> active=null){
            int count=0;
            using(Lock()){
                var pending=new HashSet<string>(await Task.Run(()=>Files().Select(Log)
                    .Where(d=>new[]{"prepared","restoring","applied"}.Contains(Data.Text(d,"state"))).Select(d=>Data.Text(d,"id")).ToArray()));
                foreach(var r in selected){
                    if(active!=null&&!active())throw new OperationCanceledException("轮询已暂停");
                    if(restore?r.Receipt==null:!r.Ready)continue;
                    string path;Dictionary<string,object> d;
                    if(restore){
                        path=r.Receipt;d=Log(path);
                        if((Data.Text(d,"state")!="applied"&&Data.Text(d,"state")!="restoring")||Data.Text(d,"written")!=r.Name||Data.Text(d,"original")!=r.NewName)throw new InvalidDataException("恢复回执不匹配");
                    }else{
                        if(!pending.Add(r.Id))throw new InvalidOperationException("该素材已有写入记录，请刷新核对");
                        path=System.IO.Path.Combine(DirectoryPath,Guid.NewGuid().ToString("N")+".json");
                        d=Args();d.Remove("key");d["project"]=Project;d["id"]=r.Id;d["original"]=r.Name;d["written"]=r.NewName;
                        d["date"]=r.Date;d["file"]=r.File;d["filePath"]=r.Path;d["createdAt"]=DateTime.UtcNow.ToString("o");
                    }
                    await Task.Run(()=>Save(path,d,restore?"restoring":"prepared"));progress("已回读 "+count+" 项，正在处理 "+r.Name);
                    if(active!=null&&!active())throw new OperationCanceledException("轮询已暂停");
                    var args=Args();args["id"]=r.Id;args["old"]=r.Name;args["new"]=r.NewName;args["filePath"]=r.Path;args["file"]=r.File;args["date"]=r.Date;
                    var result=await call("sort_write",args);
                    if(Data.Text(result,"name")!=r.NewName||Data.Text(result,"id")!=r.Id)throw new IOException("未收到对应素材的写后回读");
                    await Task.Run(()=>Save(path,d,restore?"restored":"applied"));count++;
                }
            }
            return count;
        }
    }
}
