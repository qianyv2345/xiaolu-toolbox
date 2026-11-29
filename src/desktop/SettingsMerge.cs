using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;

namespace Xiaolu.Desktop {
    internal sealed partial class Settings {
        static readonly object saveGate=new object();
        Dictionary<string,object> baseline;
        internal string LoadWarning="";
        internal static Dictionary<string,object> ParseSettings(string text){
            var root=Data.Parse(text) as Dictionary<string,object>;
            if(root==null)throw new FormatException("设置文件需要 JSON 对象。");
            return root;
        }
        // Apply only changes made by this settings instance. Other pages and
        // versions may have added keys, including inside the same project.
        static void MergeChanges(Dictionary<string,object> disk,Dictionary<string,object> before,Dictionary<string,object> after){
            foreach(string key in before.Keys.Except(after.Keys))disk.Remove(key);
            foreach(var pair in after){
                object old,other;bool had=before.TryGetValue(pair.Key,out old);
                disk.TryGetValue(pair.Key,out other);
                var nested=pair.Value as Dictionary<string,object>;
                if(nested!=null&&other is Dictionary<string,object>){
                    MergeChanges((Dictionary<string,object>)other,Data.Obj(old),nested);
                }else if(!had||Data.Serialize(old)!=Data.Serialize(pair.Value)){
                    disk[pair.Key]=pair.Value;
                }
            }
        }
        internal void Save(){
            lock(saveGate){
                string path=FilePath,source=null;
                try{source=File.ReadAllText(path,Encoding.UTF8);}
                catch(FileNotFoundException){}catch(DirectoryNotFoundException){}
                Dictionary<string,object> values=Values(),disk=null;
                if(source!=null){
                    try{disk=ParseSettings(source);}
                    catch(Exception error){
                        if(!(error is ArgumentException||error is InvalidOperationException||error is FormatException))throw;
                        string recovery=path+"."+Guid.NewGuid().ToString("N")+".damaged";
                        File.Copy(path,recovery,false);
                        LoadWarning="原设置无法解析，已保存在 "+recovery;
                    }
                }
                if(disk==null)disk=values;
                else MergeChanges(disk,baseline??new Dictionary<string,object>(),values);
                string result=Data.Serialize(disk);
                if(result!=source)SettingsFile.Write(path,result);
                baseline=Data.Obj(Data.Parse(Data.Serialize(values)));
            }
        }
    }
}
