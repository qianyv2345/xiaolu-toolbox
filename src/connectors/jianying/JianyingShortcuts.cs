using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Xiaolu.Jianying {
    internal sealed class JianyingShortcuts {
        internal string Name,Root,Fingerprint;internal readonly Dictionary<string,string> Bindings=new Dictionary<string,string>();
        internal static readonly string[] Actions={"newProject","importMedia","exportVideo","selectAll","del"};
        internal static string DefaultRoot {get{return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"JianyingPro","User Data","Config");}}
        internal static string[] Profiles(string root){string folder=Path.Combine(root,"Shortcut");return Directory.Exists(folder)?Directory.GetFiles(folder,"*.json").Where(f=>Path.GetFileName(f)!="combined.json").Select(Path.GetFileNameWithoutExtension).OrderBy(n=>n).ToArray():new string[0];}
        internal static string ActiveHint(string root){
            string file=Path.Combine(root,"keymapSettings");if(!File.Exists(file))return "未找到当前方案记录，请核对剪映中的方案名称。";
            var match=Regex.Match(File.ReadAllText(file),@"(?m)^currentKeymapIndex\s*=\s*(\d+)\s*$");
            return match.Success?"剪映记录的方案索引为 "+match.Groups[1].Value+"；请按剪映中显示的名称选择方案。":"当前方案记录无法识别，请按名称选择。";
        }
        internal static JianyingShortcuts Read(string root,string name){
            if(String.IsNullOrWhiteSpace(name)||Path.GetFileName(name)!=name||name=="combined")throw new InvalidOperationException("请选择有效的剪映快捷键方案。");
            string file=Path.Combine(root,"Shortcut",name+".json");var bytes=File.ReadAllBytes(file);if(bytes.Length>1024*1024)throw new InvalidDataException("快捷键方案过大。");
            var data=new JavaScriptSerializer().DeserializeObject(Encoding.UTF8.GetString(bytes).TrimStart('\uFEFF')) as Dictionary<string,object>;object raw;
            if(data==null||!data.TryGetValue("sequence",out raw)||!(raw is Dictionary<string,object>))throw new InvalidDataException("无法识别剪映快捷键配置。");var sequence=(Dictionary<string,object>)raw;
            var result=new JianyingShortcuts{Name=name,Root=root};
            foreach(string action in Actions){
                if(!sequence.TryGetValue(action,out raw)||!(raw is object[]))throw new InvalidOperationException("方案未绑定操作："+action);
                foreach(var value in (object[])raw){string text=Convert.ToString(value);try{JianyingWorkspace.ParseShortcut(text);result.Bindings[action]=text;break;}catch(InvalidOperationException){}}
                if(!result.Bindings.ContainsKey(action))throw new InvalidOperationException("操作没有可用的键盘绑定："+action);
            }
            string active=Path.Combine(root,"keymapSettings");using(var sha=SHA256.Create())result.Fingerprint=Convert.ToBase64String(sha.ComputeHash(bytes.Concat(File.Exists(active)?File.ReadAllBytes(active):new byte[0]).ToArray()));return result;
        }
        internal void CheckUnchanged(){if(Read(Root,Name).Fingerprint!=Fingerprint)throw new InvalidOperationException("剪映快捷键或启用方案已变化，本批次已停止，请重新读取快捷键。");}
    }
}
