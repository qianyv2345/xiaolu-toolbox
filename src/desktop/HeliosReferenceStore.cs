using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;

namespace Xiaolu.Desktop {
    // Versioned local records are independent of extension IDs and install folders.
    internal sealed class HeliosReferenceStore {
        readonly object gate=new object();
        internal readonly string Folder;
        internal HeliosReferenceStore(string settingsFolder){Folder=Path.Combine(settingsFolder,"Helios顺场表");}
        static string Id(string project){Guid id;if(!Guid.TryParseExact(project,"D",out id))throw new InvalidOperationException("请输入完整的 Helios 项目 ID。");return id.ToString("D");}
        string RecordPath(string project){return Path.Combine(Folder,Id(project)+".json");}
        Dictionary<string,object> Read(string project){string path=RecordPath(project);return File.Exists(path)?Data.Obj(Data.Parse(File.ReadAllText(path))):Data.Obj(Data.Map("project",Id(project),"version","","source",null,"state",Data.Map()));}
        void Write(Dictionary<string,object> record){record["version"]=Guid.NewGuid().ToString("N");record["updated"]=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");SettingsFile.Write(RecordPath(Data.Text(record,"project")),Data.Serialize(record));}
        internal object Load(string project){lock(gate)return Data.Map("ok",true,"record",Read(project));}
        internal object[] Rows(){lock(gate)return Directory.Exists(Folder)?Directory.GetFiles(Folder,"*.json").Select(p=>(object)Data.Parse(File.ReadAllText(p))).ToArray():new object[0];}
        internal void Import(string project,string name,string path){
            project=Id(project);string ext=Path.GetExtension(path).ToLowerInvariant();
            if(!new[]{".xlsx",".csv",".tsv"}.Contains(ext))throw new InvalidOperationException("请选择 XLSX、CSV 或 TSV 表格。");
            lock(gate){
                Directory.CreateDirectory(Folder);string revision=Guid.NewGuid().ToString("N"),target=Path.Combine(Folder,project+"-"+revision+ext);
                // Immutable source files: a failed import never damages the previous table.
                File.Copy(path,target,false);
                var record=Read(project);record["name"]=name;record["source"]=Data.Map("revision",revision,"file",Path.GetFileName(path),"bytes",new FileInfo(target).Length,"extension",ext);
                var state=Data.Obj(Data.Get(record,"state"));state.Remove("table");record["state"]=state;Write(record);
            }
        }
        internal object Chunk(object request){lock(gate){
            string project=Data.Text(request,"project");var record=Read(project);var source=Data.Get(record,"source");
            if(source==null||Data.Text(source,"revision")!=Data.Text(request,"revision"))throw new InvalidOperationException("表格已替换，请刷新后重试。");
            long offset; if(!Int64.TryParse(Data.Text(request,"offset"),out offset)||offset<0)throw new InvalidOperationException("表格读取位置无效。");
            string path=Path.Combine(Folder,Id(project)+"-"+Data.Text(source,"revision")+Data.Text(source,"extension"));
            using(var input=File.OpenRead(path)){if(offset>input.Length)throw new InvalidOperationException("表格读取位置越界。");input.Position=offset;byte[] bytes=new byte[(int)Math.Min(512*1024,input.Length-offset)];int read=0;while(read<bytes.Length){int count=input.Read(bytes,read,bytes.Length-read);if(count==0)throw new IOException("表格读取不完整。");read+=count;}return Data.Map("ok",true,"base64",Convert.ToBase64String(bytes));}
        }}
        internal object Save(object request){lock(gate){
            string project=Data.Text(request,"project");var record=Read(project);
            if(Data.Text(request,"version")!=Data.Text(record,"version"))return Data.Map("ok",true,"conflict",true,"record",record);
            var incoming=Data.Obj(Data.Get(request,"state"));
            if(incoming.Keys.Any(k=>k!="table"&&k!="names"&&k!="selections"&&k!="mapping"))throw new InvalidOperationException("顺场表备份字段无效。");
            var table=Data.Get(incoming,"table");
            if(table!=null&&(Data.Text(table,"boundProject")!=Id(project)||Data.Get(Data.Get(table,"data"),"rules")==null))throw new InvalidOperationException("表格绑定项目或规则无效。");
            if(Data.Serialize(incoming).Length>12*1024*1024)throw new InvalidOperationException("顺场表规则超过12MB，未写入备份。");
            var state=Data.Obj(Data.Get(record,"state"));foreach(var entry in incoming)state[entry.Key]=entry.Value;record["state"]=state;
            if(Data.Text(record,"name")=="")record["name"]=Data.Text(request,"name");Write(record);return Data.Map("ok",true,"record",record);
        }}
    }
}
