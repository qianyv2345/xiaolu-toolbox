using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Xiaolu.Desktop {
    // Record outcomes from the existing serialized command path. Native writes are never replayed from history.
    internal sealed class TaskHistory {
        static readonly Dictionary<string,string> titles=new Dictionary<string,string>{
            {"timeline_qc","时间线质检"},{"render","批量渲染入队"},{"export","批量导出"},{"deliver","一键交付提交"},{"audio_stems","分轨渲染入队"},
            {"rename","批量改名"},{"copy","时间线复制"},{"episode_split","按拆集表处理"},
            {"track_set","轨道开关"},{"track_set_mixed","轨道分组开关"},{"track_add","插入轨道"},{"import_to_bin","导回素材箱"}
        };
        readonly object gate=new object();
        readonly string file;
        List<Dictionary<string,object>> entries;
        internal string Notice {get;private set;}
        internal TaskHistory(string path){file=path;}
        internal static bool Supports(string action){return titles.ContainsKey(action);}
        static string Short(string value,int limit){return value.Length<=limit?value:value.Substring(0,limit)+"…";}
        void Load(){
            if(entries!=null)return;
            string source;
            try{source=File.ReadAllText(file);}catch(FileNotFoundException){source=null;}catch(DirectoryNotFoundException){source=null;}
            var loaded=new List<Dictionary<string,object>>();
            if(source!=null){
                var data=Data.Parse(source);
                if(Data.Number(data,"schema")!=1||!(Data.Get(data,"tasks") is object[]))throw new IOException("任务历史格式无法读取，原记录保存在 "+file);
                foreach(var row in Data.Items(Data.Get(data,"tasks"))){
                    if(!(row is Dictionary<string,object>)||Data.Text(row,"id")=="")throw new IOException("任务历史条目无效，原记录保存在 "+file);
                    var entry=Data.Obj(row);
                    if(Data.Text(entry,"state")=="执行中"){
                        entry["state"]="中断待核对";entry["message"]="上次退出时尚未收到最终结果，请核对原项目。";
                    }
                    loaded.Add(entry);
                }
            }
            entries=loaded;
        }
        void Write(List<Dictionary<string,object>> rows) {
            SettingsFile.Write(file, Data.Serialize(Data.Map("schema", 1, "tasks", rows)));
        }
        internal string Begin(string action,string project,string projectName,object args){
            if(!Supports(action))return null;
            lock(gate){
                try{
                    Load();string key=Guid.NewGuid().ToString("N");
                    string[] ids=Data.Items(Data.Get(args,"ids")).OfType<string>().Distinct().ToArray();
                    var row=Data.Obj(Data.Map("id",key,"projectId",project,"projectName",projectName,"title",titles[action],"action",action,
                        "started",DateTime.Now.ToString("o"),"state","执行中","count",ids.Length,"message","正在等待达芬奇返回结果。"));
                    if(action=="timeline_qc"){
                        row["ids"]=ids;row["rules"]=Data.Parse(Data.Serialize(Data.Get(args,"rules")??Data.Map()));
                        if(Data.Bool(args,"current")||Data.Bool(args,"all"))row["ids"]=new string[0];
                    }
                    // Only commit the eviction and the new running record if
                    // the write succeeds. A locked history file must be retryable.
                    var next = new List<Dictionary<string,object>>(100) { row };
                    next.AddRange(entries.Take(99));
                    Write(next);
                    entries = next;
                    Notice = "";
                    return key;
                }catch(Exception ex){Notice="任务历史未能保存。"+ex.Message;return null;}
            }
        }
        internal void Finish(string key,object result,string error){
            if(key==null)return;
            lock(gate){
                try{
                    var row=entries.FirstOrDefault(t=>Data.Text(t,"id")==key);if(row==null)return;
                    string state="已返回",message=Data.Text(result,"message");
                    if(error!=null){state=Data.Text(row,"action")=="timeline_qc"?"失败":"结果待核对";message=error;}
                    else if(Data.Bool(result,"stopped"))state="已停止";
                    else if(Data.Text(result,"gateStatus")!="")state="等待复核";
                    else if(Data.Number(result,"failed")>0||Data.Text(result,"renderStartError")!=""||Data.Text(result,"restoreWarning")!="")state="需要核对";
                    else if(Data.Text(row,"action")=="timeline_qc"){
                        var scanned=Data.Items(Data.Get(result,"timelines"));
                        row["ids"]=scanned.Select(t=>Data.Text(t,"id")).Where(id=>id!="").Distinct().ToArray();row["count"]=scanned.Length;
                        state=Data.Items(Data.Get(result,"findings")).Length>0?"有复核记录":"检查完成";
                    }
                    var results=Data.Items(Data.Get(result,"results"));
                    var details=results.OrderBy(r=>Data.Text(r,"status")=="ok"?1:0).Take(30).Select(r=>Short(
                        String.Join(" · ",new[]{Data.Text(r,"name"),Data.Text(r,"message"),Data.Text(r,"jobId")}.Where(s=>s!="")),360)).Where(s=>s!="").ToArray();
                    row["detail"]=String.Join(Environment.NewLine,details);row["resultCount"]=results.Length;
                    row["finished"]=DateTime.Now.ToString("o");row["state"]=state;row["message"]=Short(message,1600);
                    Write(entries);Notice="";
                }catch(Exception ex){Notice="任务结果未能写入历史。"+ex.Message;}
            }
        }
        internal object[] Read(string projectId){
            lock(gate){
                Load();
                var matches=entries.Where(t=>Data.Text(t,"projectId")==projectId).ToArray();
                return Data.Items(Data.Parse(Data.Serialize(matches)));
            }
        }
    }
}
