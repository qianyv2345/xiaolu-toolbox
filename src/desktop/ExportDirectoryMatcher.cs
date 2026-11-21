using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Xiaolu.Desktop {
    internal sealed class ExportDirectoryMatchResult {
        internal string Root="",Drt="",Srt="",Media="";
        internal int MatchedCount {get{return (Drt!=""?1:0)+(Srt!=""?1:0)+(Media!=""?1:0);}}
        internal string Get(string key){return key=="drt"?Drt:key=="srt"?Srt:key=="media"?Media:"";}
    }
    internal static class ExportDirectoryMatcher {
        static readonly Regex LeadingIndex=new Regex(@"^\d+[\s._、-]+",RegexOptions.Compiled);
        static readonly Regex TokenSplit=new Regex(@"[^a-z0-9\u4e00-\u9fa5]+",RegexOptions.Compiled);
        static readonly string[] CommonExcluded={"旧","备份","废弃","废片","backup","old"};
        static readonly string[] SrtExcluded={"无字幕","不含字幕","去字幕","没字幕","nosub","no_sub","no-sub"};
        static readonly string[] MediaExcluded={"无素材","粗剪"};
        static readonly string[] DrtExact={"时间线","drt","时间线drt","时间线 drt","时间线_drt","时间线-drt","工程时间线","时间线文件"};
        static readonly string[] SrtExact={"字幕","srt","字幕srt","字幕 srt","字幕_srt","字幕-srt","字幕文件","台词字幕","srt字幕"};
        static readonly string[] MediaExact={"素材","素材文件","工程素材","媒体","media","媒体文件","原素材","打包素材"};
        static readonly string[] PreferredContainers={"交付","最终交付","导出","输出","delivery","export"};

        internal static string ExistingDirectoryOrAncestor(string path){
            if(String.IsNullOrWhiteSpace(path))return "";
            string current;
            try{current=Path.GetFullPath(path.Trim());}catch{return "";}
            if(Directory.Exists(current))return current;
            string root;
            try{root=Path.GetPathRoot(current);}catch{return "";}
            if(String.IsNullOrEmpty(root)||!Directory.Exists(root))return "";
            current=Path.GetDirectoryName(current);
            for(int depth=0;depth<16&&!String.IsNullOrEmpty(current);depth++){
                if(Directory.Exists(current))return current;
                if(String.Equals(current.TrimEnd('\\'),root.TrimEnd('\\'),StringComparison.OrdinalIgnoreCase))break;
                current=Path.GetDirectoryName(current);
            }
            return "";
        }

        internal static string ExistingPickerStart(string preferred,string fallback){
            string hit=ExistingDirectoryOrAncestor(preferred);
            if(hit!="")return hit;
            hit=ExistingDirectoryOrAncestor(fallback);
            return hit;
        }

        internal static string CommonExistingParent(IEnumerable<string> paths){
            var parents=new List<string>();
            foreach(string raw in paths){
                if(String.IsNullOrWhiteSpace(raw))continue;
                try{
                    string full=Path.GetFullPath(raw.Trim()).TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);
                    string parent=Path.GetDirectoryName(full);
                    if(!String.IsNullOrEmpty(parent))parents.Add(parent);
                }catch{}
            }
            if(parents.Count==0)return "";
            string first=parents[0];
            if(parents.All(p=>String.Equals(p,first,StringComparison.OrdinalIgnoreCase))&&Directory.Exists(first))return first;
            return ExistingDirectoryOrAncestor(first);
        }

        internal static bool IsSubPathOf(string candidate,string root){
            if(String.IsNullOrWhiteSpace(candidate)||String.IsNullOrWhiteSpace(root))return false;
            try{
                string fullCandidate=Path.GetFullPath(candidate.Trim()).TrimEnd('\\','/');
                string fullRoot=Path.GetFullPath(root.Trim()).TrimEnd('\\','/');
                if(String.Equals(fullCandidate,fullRoot,StringComparison.OrdinalIgnoreCase))return true;
                return fullCandidate.StartsWith(fullRoot+Path.DirectorySeparatorChar,StringComparison.OrdinalIgnoreCase);
            }catch{return false;}
        }

        static string[] SafeSubDirectories(string parent){
            try{
                return Directory.GetDirectories(parent)
                    .Where(d=>{
                        string name=Path.GetFileName(d);
                        return !String.IsNullOrEmpty(name)&&!name.StartsWith(".")&&!name.StartsWith("$")&&!name.StartsWith("_导出报告_");
                    })
                    .OrderBy(d=>Path.GetFileName(d),new NaturalComparer())
                    .ToArray();
            }catch{return new string[0];}
        }

        static int ScoreName(string dirName,string key){
            string raw=(dirName??"").Trim().ToLowerInvariant();
            if(raw=="")return 0;
            string clean=LeadingIndex.Replace(raw,"").Trim();
            foreach(string bad in CommonExcluded)if(raw.Contains(bad))return 0;
            if(key=="srt"){
                foreach(string bad in SrtExcluded)if(raw.Contains(bad))return 0;
                if(SrtExact.Contains(raw)||SrtExact.Contains(clean))return 100;
                var tokens=TokenSplit.Split(clean);
                if(clean.StartsWith("字幕")||clean.EndsWith("字幕")||tokens.Contains("srt"))return 75;
                if(clean.Contains("字幕"))return 55;
                return 0;
            }
            if(key=="drt"){
                if(DrtExact.Contains(raw)||DrtExact.Contains(clean))return 100;
                var tokens=TokenSplit.Split(clean);
                if(clean.StartsWith("时间线")||clean.EndsWith("时间线")||tokens.Contains("drt"))return 75;
                if(clean.Contains("时间线"))return 55;
                return 0;
            }
            if(key=="media"){
                foreach(string bad in MediaExcluded)if(raw.Contains(bad))return 0;
                if(MediaExact.Contains(raw)||MediaExact.Contains(clean))return 100;
                var tokens=TokenSplit.Split(clean);
                if(clean.StartsWith("素材")||clean.EndsWith("素材")||tokens.Contains("media"))return 75;
                if(clean.Contains("素材"))return 55;
                return 0;
            }
            return 0;
        }

        static int ContainerBonus(string dirName){
            string clean=LeadingIndex.Replace((dirName??"").Trim().ToLowerInvariant(),"").Trim();
            foreach(string bad in CommonExcluded)if(clean.Contains(bad))return -50;
            for(int i=0;i<PreferredContainers.Length;i++)if(clean.Contains(PreferredContainers[i]))return 30-i*2;
            return 0;
        }

        static string BestForKey(string[] dirs,string key,HashSet<string> used){
            string best="";int bestScore=0;
            foreach(string dir in dirs){
                if(used.Contains(dir))continue;
                int score=ScoreName(Path.GetFileName(dir),key);
                if(score>bestScore){bestScore=score;best=dir;}
            }
            return best;
        }

        static ExportDirectoryMatchResult MatchDirect(string[] dirs,string root){
            var result=new ExportDirectoryMatchResult{Root=root};
            var used=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            result.Drt=BestForKey(dirs,"drt",used);if(result.Drt!="")used.Add(result.Drt);
            result.Srt=BestForKey(dirs,"srt",used);if(result.Srt!="")used.Add(result.Srt);
            result.Media=BestForKey(dirs,"media",used);
            return result;
        }

        internal static ExportDirectoryMatchResult Match(string rootDirectory){
            if(String.IsNullOrWhiteSpace(rootDirectory))return new ExportDirectoryMatchResult();
            string root;
            try{root=Path.GetFullPath(rootDirectory.Trim());}catch{return new ExportDirectoryMatchResult();}
            if(!Directory.Exists(root))return new ExportDirectoryMatchResult{Root=root};

            string[] topDirs=SafeSubDirectories(root);
            var direct=MatchDirect(topDirs,root);
            if(direct.MatchedCount==3)return direct;

            // If the user selected a parent project directory (e.g. "剧名" above "交付"),
            // check deeper preferred containers and keep matched folders grouped together.
            ExportDirectoryMatchResult bestNested=null;
            int bestRank=Int32.MinValue;
            Action<string[],int> consider=(dirs,bonus)=>{
                if(dirs.Length==0)return;
                var nested=MatchDirect(dirs,root);
                if(nested.MatchedCount==0)return;
                int rank=nested.MatchedCount*1000+bonus;
                if(rank>bestRank){bestRank=rank;bestNested=nested;}
            };
            foreach(string container in topDirs){
                int cBonus=ContainerBonus(Path.GetFileName(container));
                if(cBonus<-20)continue;
                string[] children=SafeSubDirectories(container);
                consider(children,cBonus);
                if(cBonus>0){
                    foreach(string sub in children){
                        int subBonus=ContainerBonus(Path.GetFileName(sub));
                        if(subBonus>0)consider(SafeSubDirectories(sub),cBonus+subBonus-5);
                    }
                }
            }

            if(direct.MatchedCount==0)return bestNested??direct;
            if(bestNested!=null&&bestNested.MatchedCount>direct.MatchedCount){
                return new ExportDirectoryMatchResult{
                    Root=root,
                    Drt=bestNested.Drt!=""?bestNested.Drt:direct.Drt,
                    Srt=bestNested.Srt!=""?bestNested.Srt:direct.Srt,
                    Media=bestNested.Media!=""?bestNested.Media:direct.Media
                };
            }
            return direct;
        }
    }
}
