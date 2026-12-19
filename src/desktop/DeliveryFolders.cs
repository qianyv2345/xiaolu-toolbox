using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32.SafeHandles;

namespace Xiaolu.Desktop {
    internal sealed class DeliveryItem {
        public string key {get;set;}
        public string first {get;set;}
        public string second {get;set;}
        public string preset {get;set;}
        public bool enabled {get;set;}
        internal string ExportDirectory(bool dual){return dual&&String.IsNullOrWhiteSpace(first)?second:first;}
        internal bool CopyToSecond(bool dual){return dual&&!String.IsNullOrWhiteSpace(first)&&!String.IsNullOrWhiteSpace(second);}
        internal bool Render {get{return DeliveryFolders.IsRender(key);}}
        internal string Title {get{return DeliveryFolders.Titles[key];}}
        internal DeliveryItem(string kind){key=kind;first=second=preset="";enabled=true;}
        internal static DeliveryItem Read(object data){
            return new DeliveryItem(Data.Text(data,"key")){first=Data.Text(data,"first"),second=Data.Text(data,"second"),preset=Data.Text(data,"preset"),enabled=Data.Bool(data,"enabled")};
        }
    }

    internal static class DeliveryFolders {
        internal static readonly string[] Keys={"master","720","clean","nomusic","srt","drt","media"};
        internal static readonly string[] MergeableKeys={"drt","srt","media"};
        internal static string[] NormalizeMergeKeys(IEnumerable<string> keys){
            if(keys==null)return new[]{"drt","media"};
            var set=new HashSet<string>(keys.Where(k=>MergeableKeys.Contains(k)));
            return MergeableKeys.Where(set.Contains).ToArray();
        }
        internal static readonly Dictionary<string,string> Titles=new Dictionary<string,string>{
            {"master","完整成片"},{"720","720p 压缩版"},{"clean","无字幕有音乐"},{"nomusic","无音乐版"},
            {"srt","字幕 SRT"},{"drt","时间线 DRT"},{"media","已用素材"}
        };
        static readonly Regex Punctuation=new Regex(@"[\s\p{P}_]+",RegexOptions.Compiled);
        static readonly string[] Containers={"交付","交付物","成片交付","最终交付","交付文件","交付文件夹","交付目录","交付包","导出","输出","delivery","deliverables","export"};
        internal static bool IsRender(string key){return key=="master"||key=="720"||key=="clean"||key=="nomusic";}
        static string Clean(string name){return Punctuation.Replace(ExportDirectoryMatcher.WithoutIndex(name.Normalize(NormalizationForm.FormKC)),"");}
        static bool Has(string text,params string[] tokens){return tokens.Any(text.Contains);}
        static int Score(string name,string key){
            string value=Clean(name);
            if(value==""||Has(value,"备份","废弃","废片","旧版","backup","预告","海报","截图","人物大头","工程图片","导出报告"))return 0;
            bool noMusic=Has(value,"无音乐","无背景音乐","不含音乐","去音乐","去配乐","无配乐","无bgm","无字无乐","无字幕无乐","nobgm","nomusic","musicless");
            bool noSubs=Has(value,"无字幕","不含字幕","去字幕","去除字幕","没字幕","无字","nosub","textless");
            bool small=Has(value,"720","压缩版","压缩成片")||value=="压缩";
            if(key=="720")return small&&!noSubs&&!noMusic?90:0;
            if(key=="nomusic")return noMusic&&!small?90:0;
            if(key=="clean")return noSubs&&!noMusic&&!small?90:0;
            if(noMusic||noSubs||small)return 0;
            if(key=="master"){
                if(value=="成片"||value=="完整成片"||value=="正片"||value=="master"||value=="final")return 100;
                return Has(value,"成片","正片","成品","完整版","最终版","有字幕有音乐","有字有音乐","有字有乐")?75:0;
            }
            if(Has(value,"成片","正片","有字幕","带字幕","有字有乐"))return 0;
            if(key=="media"&&Has(value,"音乐音效打包","音乐音效包","音效音乐打包","音乐与音效打包","音乐及音效打包","bgm音效打包","工程打包","工程包","项目打包","工程文件"))return 90;
            if(key=="drt"&&(value=="timeline"||value=="timelines"||value=="时间轴"))return 90;
            if(key=="srt"&&(value=="subtitles"||value=="subtitle"))return 90;
            return ExportDirectoryMatcher.ScoreName(name,key);
        }
        internal static string Best(string key,IEnumerable<string> values,Func<string,string> label){
            var ranked=values.Select(s=>new{Value=s,Rank=Score(label(s),key)}).Where(x=>x.Rank>0).OrderByDescending(x=>x.Rank).Take(2).ToArray();
            return ranked.Length==0||(ranked.Length==2&&ranked[0].Rank==ranked[1].Rank)?"":ranked[0].Value;
        }
        static Dictionary<string,string> Direct(string[] dirs){
            return Keys.ToDictionary(k=>k,k=>Best(k,dirs,Path.GetFileName));
        }
        static string[] Children(string path){
            return Directory.GetDirectories(path).Where(d=>{
                string name=Path.GetFileName(d);
                return !name.StartsWith("_导出报告_")&&!name.StartsWith("_一键交付_")&&!name.StartsWith(".")&&!name.StartsWith("$");
            }).ToArray();
        }
        internal static Dictionary<string,string> Match(string root,string[] selected=null){
            var dirs=Children(root);
            var direct=Direct(dirs);
            var groups=new List<Dictionary<string,string>>{direct};
            foreach(string dir in dirs.Where(d=>Containers.Contains(Clean(Path.GetFileName(d)))))groups.Add(Direct(Children(dir)));
            var keys=selected??Keys;
            Func<Dictionary<string,string>,int> count=g=>keys.Count(k=>g[k]!="");
            int best=groups.Max(count);
            if(count(direct)==best)return direct;
            var winners=groups.Where(g=>count(g)==best).ToArray();
            // Never merge two separate delivery packages or guess between equally good candidates.
            return winners.Length==1?winners[0]:Keys.ToDictionary(k=>k,k=>"");
        }
        internal static string Absolute(string text){
            string raw=(text??"").Trim().Replace('/','\\');
            if(!Regex.IsMatch(raw,@"^(?:[a-zA-Z]:\\|\\\\[^\\]+\\[^\\]+)"))throw new IOException("请选择完整的本地或共享文件夹路径。");
            string full=Path.GetFullPath(raw),root=Path.GetPathRoot(full);
            return full.TrimEnd('\\').Length<=root.TrimEnd('\\').Length?root:full.TrimEnd('\\');
        }
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern SafeFileHandle CreateFile(string name,uint access,uint share,IntPtr attr,uint disposition,uint flags,IntPtr template);
        [StructLayout(LayoutKind.Sequential)]
        struct FileIdentity {
            public uint Attributes;
            public System.Runtime.InteropServices.ComTypes.FILETIME Created,Accessed,Written;
            public uint Volume,SizeHigh,SizeLow,Links,IndexHigh,IndexLow;
        }
        [DllImport("kernel32.dll",SetLastError=true)]
        static extern bool GetFileInformationByHandle(SafeFileHandle file,out FileIdentity info);
        static string DirectoryKey(string path){
            // Mapped drives, UNC paths and junctions can name the same directory.
            using(var handle=CreateFile(path,0,7,IntPtr.Zero,3,0x02000000,IntPtr.Zero)){
                FileIdentity id;
                if(!handle.IsInvalid&&GetFileInformationByHandle(handle,out id)&&id.Volume!=0&&(id.IndexHigh!=0||id.IndexLow!=0))
                    return String.Format("{0:x8}/{1:x8}{2:x8}",id.Volume,id.IndexHigh,id.IndexLow);
            }
            return path;
        }
        internal static void Validate(DeliveryItem[] rows,bool dual,string reportRoot,bool merge=false,string[] mergeKeys=null){
            if(rows.Length==0)throw new IOException("请至少勾选一项交付内容。");
            var paths=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var mirrors=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var renderFirst=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var renderSecond=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var r in rows){
                if(r.Render&&String.IsNullOrEmpty(r.preset))throw new IOException("请为“"+r.Title+"”选择达芬奇渲染预设。");
                if(dual&&String.IsNullOrWhiteSpace(r.first)&&String.IsNullOrWhiteSpace(r.second))throw new IOException("请为“"+r.Title+"”至少选择一个交付地址。");
                foreach(bool secondary in dual?new[]{false,true}:new[]{false}){
                    string label=r.Title+"的第"+(secondary?"二":"一")+"地址";
                    string path=secondary?r.second:r.first;
                    if(dual&&String.IsNullOrWhiteSpace(path))continue;
                    if(String.IsNullOrWhiteSpace(path))throw new IOException("请选择"+label+"。");
                    path=Absolute(path);
                    if(!Directory.Exists(path))throw new IOException(label+"无法访问："+path);
                    if(ExportDirectoryMatcher.IsSubPathOf(path,reportRoot))throw new IOException(label+"位于工具箱报告目录，请另选交付位置。");
                    string identity=DirectoryKey(path);
                    if(secondary){r.second=path;mirrors.Add(identity);}else{r.first=path;paths.Add(identity);}
                    if(r.Render&&!(secondary?renderSecond:renderFirst).Add(identity))throw new IOException("不同视频版本需要分别选择目录，以免同名成片冲突。");
                }
            }
            if(paths.Overlaps(mirrors))throw new IOException("两个交付地址指向同一输出目录，请分别选择。");
            if(merge){
                var active=new HashSet<string>(NormalizeMergeKeys(mergeKeys));
                var merged=rows.Where(r=>active.Contains(r.key)).ToArray();
                if(merged.Length>1){
                    string firstId=String.IsNullOrWhiteSpace(merged[0].first)?"":DirectoryKey(merged[0].first);
                    string secondId=dual&&!String.IsNullOrWhiteSpace(merged[0].second)?DirectoryKey(merged[0].second):"";
                    for(int i=1;i<merged.Length;i++){
                        string curFirst=String.IsNullOrWhiteSpace(merged[i].first)?"":DirectoryKey(merged[i].first);
                        string curSecond=dual&&!String.IsNullOrWhiteSpace(merged[i].second)?DirectoryKey(merged[i].second):"";
                        if(!String.Equals(firstId,curFirst,StringComparison.OrdinalIgnoreCase)||!String.Equals(secondId,curSecond,StringComparison.OrdinalIgnoreCase))
                            throw new IOException("合并模式下的勾选项目需要使用相同的交付地址，请重新选择任一项地址同步。");
                    }
                }
            }
        }
    }
}
