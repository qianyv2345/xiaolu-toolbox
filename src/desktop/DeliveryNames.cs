using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Xiaolu.Desktop {
    internal static class DeliveryNames {
        internal static string Stamp(string path){
            var f=new FileInfo(path);
            return f.Exists?f.Length+"/"+f.LastWriteTimeUtc.Ticks:"";
        }
        static void CheckLink(string path){
            if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("交付位置包含链接，请另选目录："+path);
        }
        // Collect metadata only. Never read file bodies on a share for preflight.
        internal static Dictionary<string,string> Conflicts(DeliveryItem[] routes,bool dual,bool merge,string[] keys,string[] names){
            var found=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            var used=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(string name in names){
                if(String.IsNullOrWhiteSpace(name)||name=="."||name==".."||name!=Path.GetFileName(name)||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
                    throw new IOException("时间线文件名无效，请刷新时间线列表。");
                if(!used.Add(name))throw new IOException("所选时间线输出名称重复，请分批交付或改名："+name);
            }
            foreach(var route in routes){
                bool folder=route.key=="media"||(merge&&keys.Contains(route.key));
                foreach(var dir in dual?new[]{route.first,route.second}:new[]{route.first}){
                    if(String.IsNullOrWhiteSpace(dir))continue;
                    foreach(var item in new DirectoryInfo(dir).EnumerateFileSystemInfos()){
                        if(folder){
                            if(!used.Contains(item.Name)||found.ContainsKey(item.FullName))continue;
                            CheckLink(item.FullName);
                            if(!(item is DirectoryInfo))throw new IOException("同名文件占用素材目录："+item.FullName);
                            found[item.FullName]="folder";
                            Collect((DirectoryInfo)item,found);
                        }else{
                            if(!used.Contains(Path.GetFileNameWithoutExtension(item.Name)))continue;
                            string ext=item.Extension.ToLowerInvariant();
                            if(route.Render?!VideoExtensions.Contains(ext):ext!="."+route.key)continue;
                            CheckLink(item.FullName);
                            if(!(item is FileInfo))throw new IOException("同名目录占用文件位置："+item.FullName);
                            found[item.FullName]=Stamp(item.FullName);
                        }
                    }
                }
            }
            return found;
        }
        static readonly string[] VideoExtensions={".mov",".mp4",".mxf",".avi",".mkv",".webm",".m4v",".mpg",".mpeg",".ts",".m2ts"};
        static void Collect(DirectoryInfo folder,Dictionary<string,string> found){
            foreach(var item in folder.EnumerateFileSystemInfos()){
                if((item.Attributes&FileAttributes.ReparsePoint)!=0)throw new IOException("素材目录包含链接："+item.FullName);
                var f=item as FileInfo;
                if(f!=null)found[f.FullName]=f.Length+"/"+f.LastWriteTimeUtc.Ticks;
                else if(item.Name.StartsWith("同名素材_",StringComparison.Ordinal))Collect((DirectoryInfo)item,found);
            }
        }
        internal static string Output(DeliveryItem route,bool dual,string stage){
            string root=route.ExportDirectory(dual);
            return String.IsNullOrEmpty(stage)?root:Path.Combine(root,stage);
        }
    }
}
