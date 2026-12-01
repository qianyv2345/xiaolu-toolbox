using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;

namespace Xiaolu.Jianying {
    internal enum SubtitleMode { Speech, Manuscript }
    internal sealed class SubtitleJob {
        internal string MediaPath, ManuscriptPath, OutputPath, Problem="", State="待处理";
        internal long SourceLength, SourceModified;
        internal bool Published;
        internal bool Ready { get { return Problem.Length==0; } }
    }
    internal static class SubtitlePlan {
        static readonly HashSet<string> MediaTypes=new HashSet<string>(new[]{".mp4",".mov",".mkv",".avi",".m4v",".webm",".mp3",".wav",".m4a",".aac",".flac"},StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> TextTypes=new HashSet<string>(new[]{".txt",".md"},StringComparer.OrdinalIgnoreCase);
        internal static string Episode(string stem){
            var match=Regex.Match(stem,@"^(?:第\s*)?([0-9]+)(?:\s*集)?$");
            if(!match.Success)return "";
            string number=match.Groups[1].Value.TrimStart('0');return number.Length==0?"0":number;
        }
        internal static List<SubtitleJob> Scan(string mediaFolder,string textFolder,string outputFolder,SubtitleMode mode){
            if(!Directory.Exists(mediaFolder))throw new DirectoryNotFoundException("请选择存在的素材文件夹。");
            if(mode==SubtitleMode.Manuscript&&!Directory.Exists(textFolder))throw new DirectoryNotFoundException("请选择存在的文稿文件夹（TXT / MD）。");
            if(String.IsNullOrWhiteSpace(outputFolder))throw new ArgumentException("请选择字幕输出目录。");
            string output=Path.GetFullPath(outputFolder);
            if(File.Exists(output))throw new IOException("字幕输出位置是文件，请选择目录。");
            var texts=mode==SubtitleMode.Manuscript?Directory.GetFiles(textFolder).Where(p=>TextTypes.Contains(Path.GetExtension(p))).ToArray():new string[0];
            var jobs=new List<SubtitleJob>();
            foreach(string path in Directory.GetFiles(mediaFolder).Where(p=>MediaTypes.Contains(Path.GetExtension(p))).OrderBy(p=>p,new FilenameComparer())){
                var info=new FileInfo(path);string stem=Path.GetFileNameWithoutExtension(path),episode=Episode(stem);
                var job=new SubtitleJob{MediaPath=info.FullName,OutputPath=Path.Combine(output,stem+".srt"),SourceLength=info.Length,SourceModified=info.LastWriteTimeUtc.Ticks};
                if(info.Length==0)job.Problem="素材文件为空";
                if(mode==SubtitleMode.Manuscript){
                    var matches=texts.Where(p=>String.Equals(Path.GetFileNameWithoutExtension(p),stem,StringComparison.OrdinalIgnoreCase)||(episode!=""&&Episode(Path.GetFileNameWithoutExtension(p))==episode)).ToArray();
                    if(matches.Length==0)job.Problem="缺少对应文稿";
                    else if(matches.Length>1)job.Problem="对应文稿不唯一";
                    else {
                        job.ManuscriptPath=Path.GetFullPath(matches[0]);
                        try{ReadManuscript(job.ManuscriptPath);}catch(Exception error){job.Problem=error.Message;}
                    }
                }
                if(File.Exists(job.OutputPath))job.Problem="输出已存在（不覆盖）";
                jobs.Add(job);
            }
            foreach(var group in jobs.GroupBy(j=>j.OutputPath,StringComparer.OrdinalIgnoreCase).Where(g=>g.Count()>1))foreach(var job in group)job.Problem="多个素材的字幕输出重名";
            return jobs;
        }
        internal static string ReadManuscript(string path){
            string text=File.ReadAllText(path,new UTF8Encoding(false,true)).TrimStart('\uFEFF');
            if(String.IsNullOrWhiteSpace(text))throw new InvalidDataException("文稿内容为空");
            // The observed Jianying manuscript dialog has a 5000-character limit.
            if(text.Length>5000)throw new InvalidDataException("文稿超过剪映输入框5000字限制");
            return text;
        }
        internal static void CheckSource(SubtitleJob job){
            var info=new FileInfo(job.MediaPath);
            if(!info.Exists||info.Length!=job.SourceLength||info.LastWriteTimeUtc.Ticks!=job.SourceModified)throw new IOException("素材在扫描后发生变化，请重新扫描。");
        }
        sealed class FilenameComparer:IComparer<string> {
            public int Compare(string a,string b){
                string[] left=Regex.Split(Path.GetFileName(a),"([0-9]+)"),right=Regex.Split(Path.GetFileName(b),"([0-9]+)");
                for(int i=0;i<Math.Min(left.Length,right.Length);i++){
                    string x=left[i],y=right[i];int value;
                    if(i%2==1){x=x.TrimStart('0');y=y.TrimStart('0');value=x.Length.CompareTo(y.Length);if(value==0)value=String.CompareOrdinal(x,y);}
                    else value=String.Compare(x,y,StringComparison.OrdinalIgnoreCase);
                    if(value!=0)return value;
                }
                int result=left.Length.CompareTo(right.Length);return result!=0?result:String.Compare(a,b,StringComparison.OrdinalIgnoreCase);
            }
        }
    }
    internal static class SrtCheck {
        static long Milliseconds(string value){
            var m=Regex.Match(value,@"^(\d{2,}):([0-5]\d):([0-5]\d),(\d{3})$");
            if(!m.Success)throw new InvalidDataException("字幕时间码格式不正确。");
            return checked(((Int64.Parse(m.Groups[1].Value)*60+Int64.Parse(m.Groups[2].Value))*60+Int64.Parse(m.Groups[3].Value))*1000+Int64.Parse(m.Groups[4].Value));
        }
        internal static int Validate(string path){
            string text=File.ReadAllText(path,new UTF8Encoding(false,true)).TrimStart('\uFEFF').Replace("\r\n","\n").Trim();
            if(text.Length==0)throw new InvalidDataException("导出字幕为空。");
            string[] blocks=Regex.Split(text,@"\n\s*\n");long previous=-1;int count=0;
            foreach(string block in blocks){
                string[] lines=block.Split('\n');int index;
                if(lines.Length<3||!Int32.TryParse(lines[0].Trim(),out index)||index!=count+1)throw new InvalidDataException("字幕编号不连续或字幕块不完整。");
                var time=Regex.Match(lines[1].Trim(),@"^(\d{2,}:[0-5]\d:[0-5]\d,\d{3})\s+-->\s+(\d{2,}:[0-5]\d:[0-5]\d,\d{3})$");
                if(!time.Success)throw new InvalidDataException("字幕时间码格式不正确。");
                long start=Milliseconds(time.Groups[1].Value),end=Milliseconds(time.Groups[2].Value);
                if(start<previous||end<=start)throw new InvalidDataException("字幕时间顺序或时长不正确。");
                if(!lines.Skip(2).Any(l=>!String.IsNullOrWhiteSpace(l)))throw new InvalidDataException("字幕块缺少正文。");
                previous=start;count++;
            }
            return count;
        }
    }
    // A concrete UI adapter must check its owned draft and one-clip timeline before each mutation.
    internal interface ISubtitleWorkspace {
        Task CheckOwnedDraft(CancellationToken token);
        Task ImportSingle(SubtitleJob job,CancellationToken token);
        Task Recognize(SubtitleJob job,SubtitleMode mode,string manuscript,CancellationToken token);
        Task ExportSrt(SubtitleJob job,string temporaryPath,CancellationToken token);
        Task ClearOwnedTimeline(CancellationToken token);
    }
    internal sealed class SubtitleBatch {
        readonly ISubtitleWorkspace workspace;
        internal SubtitleBatch(ISubtitleWorkspace value){workspace=value;}
        internal async Task Run(IList<SubtitleJob> jobs,SubtitleMode mode,Action<SubtitleJob> changed,CancellationToken token){
            if(jobs.Any(j=>!j.Ready))throw new InvalidOperationException("任务清单存在文稿或输出冲突，请先处理。");
            foreach(var job in jobs){
                string temporary=null;bool published=false;
                try{
                    token.ThrowIfCancellationRequested();SubtitlePlan.CheckSource(job);
                    if(File.Exists(job.OutputPath))throw new IOException("输出已存在，不覆盖。");
                    string manuscript=mode==SubtitleMode.Manuscript?SubtitlePlan.ReadManuscript(job.ManuscriptPath):"";
                    await workspace.CheckOwnedDraft(token);token.ThrowIfCancellationRequested();
                    job.State="导入素材";changed(job);await workspace.ImportSingle(job,token);
                    token.ThrowIfCancellationRequested();await workspace.CheckOwnedDraft(token);
                    job.State=mode==SubtitleMode.Manuscript?"文稿匹配":"智能识别";changed(job);await workspace.Recognize(job,mode,manuscript,token);
                    token.ThrowIfCancellationRequested();await workspace.CheckOwnedDraft(token);
                    Directory.CreateDirectory(Path.GetDirectoryName(job.OutputPath));
                    string staging=Path.Combine(Path.GetDirectoryName(job.OutputPath),"xiaolu-export-"+Guid.NewGuid().ToString("N").Substring(0,10));
                    Directory.CreateDirectory(staging);temporary=Path.Combine(staging,Path.GetFileName(job.OutputPath));
                    job.State="导出并校验";changed(job);await workspace.ExportSrt(job,temporary,token);
                    token.ThrowIfCancellationRequested();int cues=SrtCheck.Validate(temporary);
                    File.Move(temporary,job.OutputPath);published=job.Published=true;
                    // Only remove our now-empty staging folder; failed exports remain inspectable.
                    try{Directory.Delete(staging);}catch{}
                    token.ThrowIfCancellationRequested();await workspace.CheckOwnedDraft(token);
                    job.State="字幕已保存，清理时间线";changed(job);await workspace.ClearOwnedTimeline(token);
                    job.State="完成（"+cues+"条）";changed(job);
                }catch(OperationCanceledException){job.State=published?"已保存，清理未完成":"已停止";changed(job);throw;}
                catch(Exception error){job.State=(published?"已保存，清理未完成：":"失败：")+error.Message;changed(job);throw;}
                // Keep failed temporary exports for inspection; never delete a previous output.
            }
        }
    }
}
