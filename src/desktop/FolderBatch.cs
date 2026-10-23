using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace Xiaolu.Desktop {
    internal sealed class FolderBatchItem {
        internal string Name,Path,State;
        internal bool Ready {get{return State=="待创建";}}
    }
    internal static class FolderBatch {
        internal const int Limit=2000;
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        [return:MarshalAs(UnmanagedType.Bool)]
        static extern bool CreateDirectory(string path,IntPtr attributes);

        internal static List<string> Names(string input,bool custom,string prefix,string suffix,int digits){
            if(String.IsNullOrWhiteSpace(input))throw new ArgumentException("请输入编号范围或文件夹名称。");
            if(input.Length>100000)throw new ArgumentException("输入内容过长，请分批创建。");
            if(digits<1||digits>9)throw new ArgumentException("编号位数应为 1–9。");
            var names=new List<string>();var seen=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Action<string> add=name=>{
                ValidateName(name);
                if(seen.Add(name))names.Add(name);
                if(names.Count>Limit)throw new ArgumentException("每批最多创建 "+Limit+" 个文件夹，请拆成多批。");
            };
            if(custom){
                foreach(string line in input.Replace("\r","").Split('\n'))if(!String.IsNullOrWhiteSpace(line))add(line.Trim());
            }else{
                foreach(string part in Regex.Split(input.Trim(),@"[\s,，、;；.。]+")){
                    if(part.Length==0)continue;
                    var match=Regex.Match(part,@"^(\d{1,9})(?:[-~～至](\d{1,9}))?$");
                    if(!match.Success)throw new ArgumentException("无法识别编号："+part+"。请用 1-3,6-8 或 1.2.3.6.7.8。");
                    int first=Int32.Parse(match.Groups[1].Value,CultureInfo.InvariantCulture);
                    int last=match.Groups[2].Success?Int32.Parse(match.Groups[2].Value,CultureInfo.InvariantCulture):first;
                    if(last<first)throw new ArgumentException("编号范围起点不能大于终点："+part);
                    if((long)last-first+1>Limit)throw new ArgumentException("每批最多创建 "+Limit+" 个文件夹。");
                    for(int number=first;number<=last;number++)add((prefix??"")+number.ToString("D"+digits,CultureInfo.InvariantCulture)+(suffix??""));
                }
            }
            if(names.Count==0)throw new ArgumentException("没有可创建的文件夹名称。");
            return names;
        }
        static void ValidateName(string name){
            if(String.IsNullOrWhiteSpace(name)||name=="."||name==".."||name.Length>255||name.EndsWith(".")||name.EndsWith(" ")||name.IndexOfAny(Path.GetInvalidFileNameChars())>=0)
                throw new ArgumentException("无效的文件夹名称："+name+"。不能包含路径分隔符、特殊字符或以点/空格结尾。");
            if(Regex.IsMatch(name,@"^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³])(?:\.|$)",RegexOptions.IgnoreCase|RegexOptions.CultureInvariant))
                throw new ArgumentException("Windows 保留名称不能用作文件夹："+name);
        }
        internal static List<FolderBatchItem> Plan(string parent,IEnumerable<string> names){
            if(String.IsNullOrWhiteSpace(parent)||!Path.IsPathRooted(parent.Trim()))throw new ArgumentException("请选择或输入完整的目标目录。");
            string root=System.IO.Path.GetFullPath(parent.Trim());
            if(!Directory.Exists(root))throw new ArgumentException("目标目录不存在，请先选择已有文件夹。");
            var result=new List<FolderBatchItem>();
            foreach(string name in names){
                ValidateName(name);string path=System.IO.Path.Combine(root,name);
                if(path.Length>=248)throw new ArgumentException("路径过长，请缩短目标目录或名称："+name);
                string state=Directory.Exists(path)?"已存在，跳过":File.Exists(path)?"同名文件，跳过":"待创建";
                result.Add(new FolderBatchItem{Name=name,Path=path,State=state});
            }
            return result;
        }
        internal static string Create(FolderBatchItem item){
            // One native call creates only this leaf and reports concurrent existence accurately.
            if(CreateDirectory(item.Path,IntPtr.Zero))return "已创建";
            int error=Marshal.GetLastWin32Error();
            if(error==183||error==80)return Directory.Exists(item.Path)?"已存在，跳过":"同名文件，跳过";
            return "失败："+new Win32Exception(error).Message;
        }
    }
}
