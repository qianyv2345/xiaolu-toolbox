using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;

namespace Xiaolu.Desktop {
    internal sealed class AudioStemRenamer {
        internal readonly string ProjectId;
        internal string OutputDirectory {get{return root;}}
        internal static string[] FindReports(string reportRoot,string projectId,string output){
            if(!Directory.Exists(reportRoot))return new string[0];
            return Directory.GetDirectories(reportRoot,"分轨WAV_*").Select(d=>Path.Combine(d,"结果.json")).Where(File.Exists).Where(file=>{
                try{var batch=new AudioStemRenamer(file);return batch.ProjectId==projectId&&(String.IsNullOrWhiteSpace(output)||Same(batch.OutputDirectory,Absolute(output.Trim())));}catch{return false;}
            }).OrderByDescending(File.GetLastWriteTimeUtc).ToArray();
        }
        readonly string root,prefix;readonly object[] entries;
        internal AudioStemRenamer(string reportFile){
            if(!File.Exists(reportFile))throw new InvalidOperationException("找不到批次记录："+reportFile+"。请在工具箱配置目录的 resolve-audio-stems 中选择本批结果.json，不要选择音频输出目录。");
            if(new FileInfo(reportFile).Length>16*1024*1024)throw new InvalidOperationException("批次记录超过16 MB，无法读取："+reportFile);
            var report=Data.Parse(File.ReadAllText(reportFile,System.Text.Encoding.UTF8));
            if(Data.Number(report,"schema")!=2||String.IsNullOrEmpty(Data.Text(report,"projectId")))throw new InvalidOperationException("这份记录不包含渲染后改名信息，请使用新版生成的批次记录。");
            ProjectId=Data.Text(report,"projectId");root=Absolute(Data.Text(report,"output"));prefix=Data.Text(report,"folder");
            if(!prefix.StartsWith("分轨WAV_",StringComparison.Ordinal)||Path.GetFileName(prefix)!=prefix)throw new InvalidOperationException("批次标识无效。");
            entries=Data.Items(Data.Get(report,"results")).Where(e=>Data.Text(e,"status")=="ok"&&!String.IsNullOrEmpty(Data.Text(e,"jobId"))).ToArray();
            if(entries.Length==0)throw new InvalidOperationException("本批没有已确认的渲染任务可整理。");
            var jobs=new HashSet<string>();var targets=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach(var item in entries){string source,target;Paths(item,out source,out target);if(!jobs.Add(Data.Text(item,"jobId"))||!targets.Add(target))throw new InvalidOperationException("批次记录存在重复任务或目标路径。");}
        }
        static string Absolute(string path){if(String.IsNullOrWhiteSpace(path)||!Path.IsPathRooted(path))throw new InvalidOperationException("批次路径不是绝对路径。");string full=Path.GetFullPath(path);return Same(full,Path.GetPathRoot(full))?full:full.TrimEnd(Path.DirectorySeparatorChar,Path.AltDirectorySeparatorChar);}
        static bool Same(string a,string b){return String.Equals(a,b,StringComparison.OrdinalIgnoreCase);}
        void Paths(object item,out string source,out string target){
            string group=Data.Text(item,"group");if(group!="对白"&&group!="音乐"&&group!="音效")throw new InvalidOperationException("批次声音分类无效。");
            string directory=Path.Combine(root,group);source=Absolute(Data.Text(item,"renderedPath"));target=Absolute(Data.Text(item,"path"));
            if(!Same(Path.GetDirectoryName(source),directory)||!Same(Path.GetDirectoryName(target),directory)||!Same(Path.GetExtension(source),".wav")||!Same(Path.GetExtension(target),".wav"))throw new InvalidOperationException("批次路径超出对应声音分类目录。");
            if(!Same(source,target)&&!Path.GetFileName(source).StartsWith(prefix+"_",StringComparison.Ordinal))throw new InvalidOperationException("源文件名与本批副本前缀不符。");
            if(!Same(Path.GetFileName(source),Data.Text(item,"actualFileName"))||!Same(Absolute(Data.Text(item,"actualTargetDir")),directory))throw new InvalidOperationException("批次实际输出路径记录不一致。");
        }
        internal string[] JobIds {get{return entries.Select(e=>Data.Text(e,"jobId")).ToArray();}}
        internal object Rename(object checkedJobs){
            if(Data.Bool(checkedJobs,"rendering"))throw new InvalidOperationException("达芬奇仍在渲染，未改名。");
            if(Data.Text(checkedJobs,"projectId")!=ProjectId)throw new InvalidOperationException("达芬奇项目与本批记录不一致。");
            var complete=new HashSet<string>(Data.Items(Data.Get(checkedJobs,"results")).Where(e=>Data.Bool(e,"complete")).Select(e=>Data.Text(e,"jobId")));
            int renamed=0,skipped=0,failed=0;var messages=new List<string>();
            foreach(var item in entries){string source,target;Paths(item,out source,out target);string label=Data.Text(item,"group")+" / "+Path.GetFileName(target);
                if(!complete.Contains(Data.Text(item,"jobId"))){skipped++;messages.Add(label+"：任务未确认渲染完成，已跳过");continue;}
                if(Same(source,target)){skipped++;messages.Add(label+"：队列已使用目标文件名");continue;}
                if(File.Exists(target)){skipped++;messages.Add(label+"：目标文件已存在，未覆盖");continue;}
                if(!File.Exists(source)){skipped++;messages.Add(label+"：源文件未生成或已整理，已跳过");continue;}
                try{
                    if((File.GetAttributes(source)&FileAttributes.ReparsePoint)!=0||(File.GetAttributes(Path.GetDirectoryName(source))&FileAttributes.ReparsePoint)!=0)throw new IOException("源路径是链接，未移动");
                    using(var file=new FileStream(source,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){if(file.Length<44)throw new IOException("WAV文件尚未完整生成");}
                    // File.Move refuses an existing target. A concurrent render
                    // that reopens the source also prevents the move on Windows.
                    File.Move(source,target);renamed++;messages.Add(label+"：已整理");
                }catch(IOException error){failed++;messages.Add(label+"：文件被占用或无法改名（"+error.Message+"）");}
                catch(UnauthorizedAccessException error){failed++;messages.Add(label+"：无文件访问权限（"+error.Message+"）");}
            }
            return Data.Map("renamed",renamed,"skipped",skipped,"failed",failed,"message","文件名整理：已改名 "+renamed+"，跳过 "+skipped+"，未完成 "+failed+"。\r\n"+String.Join("\r\n",messages));
        }
    }
}
