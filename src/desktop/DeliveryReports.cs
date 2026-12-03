using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Xiaolu.Desktop {
    internal static class DeliveryReports {
        internal static readonly string Root=Path.Combine(ResolveBackend.Root,"导出报告");
        internal const string Plan="交付计划.json",Receipt="提交结果.json",Summary="交付结果.txt",Done="交付完成.txt";
        static readonly Regex BatchName=new Regex(@"^_导出报告_\d{8}_\d{6}_\d{1,3}$");
        static readonly Regex DeliveryName=new Regex(@"^_一键交付_\d{8}_\d{6}_[a-f0-9]{32}$");
        static readonly Regex ReportFile=new Regex(@"^(?:交付计划\.json|提交结果\.json|已渲染\.json|提交标记\.txt|交付结果\.txt|交付完成\.txt|任务\.json|进度\.txt|progress_\d{8}\.txt|worker-ended\.txt|finished\.txt|结果_最终_[a-f0-9]{32}\.json|导出报告_[a-f0-9]{32}\.txt|导出结果窗口_[a-f0-9]{32}\.json)$");
        static DateTime nextCleanup;
        internal static string NewJob(string root,object plan){
            string job=Path.Combine(root,"_一键交付_"+DateTime.Now.ToString("yyyyMMdd_HHmmss")+"_"+Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(job);
            SettingsFile.Write(Path.Combine(job,Plan),Data.Serialize(plan));return job;
        }
        internal static bool OwnedJob(string path,string root){
            return !String.IsNullOrEmpty(path)&&DeliveryName.IsMatch(Path.GetFileName(path))&&
                String.Equals(Path.GetDirectoryName(Path.GetFullPath(path)),Path.GetFullPath(root),StringComparison.OrdinalIgnoreCase);
        }
        internal static void ScheduleCleanup(){
            if(DateTime.UtcNow<nextCleanup)return;
            nextCleanup=DateTime.UtcNow.AddDays(1);
            Task.Run(()=>Cleanup(Root,DateTime.UtcNow.AddDays(-30)));
        }
        static bool Link(string path){return (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0;}
        internal static void Cleanup(string root,DateTime olderThan){
            try{
                if(!Directory.Exists(root)||Link(root))return;
                foreach(string dir in Directory.GetDirectories(root)){
                    try{
                        string name=Path.GetFileName(dir);
                        string marker=DeliveryName.IsMatch(name)?Done:BatchName.IsMatch(name)?"worker-ended.txt":null;
                        if(marker==null||Link(dir))continue;
                        string finished=Path.Combine(dir,marker);
                        if(!File.Exists(finished)||File.GetLastWriteTimeUtc(finished)>=olderThan)continue;
                        // An unmovable DRT can be the only recoverable export. Never descend into a directory/link.
                        var entries=Directory.GetFileSystemEntries(dir);
                        if(entries.Any(p=>Link(p)||Directory.Exists(p)||!ReportFile.IsMatch(Path.GetFileName(p))))continue;
                        foreach(string path in entries.Where(p=>p!=finished))File.Delete(path);
                        File.Delete(finished);Directory.Delete(dir,false);
                    }catch(IOException){}catch(UnauthorizedAccessException){}
                }
            }catch(IOException){}catch(UnauthorizedAccessException){}
        }
    }

    internal static class DeliveryFiles {
        static bool SameBytes(Stream first,Stream second){
            if(first.Length!=second.Length)return false;
            byte[] a=new byte[131072],b=new byte[a.Length];
            int n;
            while((n=first.Read(a,0,a.Length))>0){
                int filled=0;
                while(filled<n){int got=second.Read(b,filled,n-filled);if(got==0)return false;filled+=got;}
                for(int i=0;i<n;i++)if(a[i]!=b[i])return false;
            }
            return second.ReadByte()==-1;
        }
        internal static string RelativeFile(string source,string root){
            string folder=DeliveryFolders.Absolute(root).TrimEnd('\\')+"\\";
            string full=DeliveryFolders.Absolute(source);
            if(!full.StartsWith(folder,StringComparison.OrdinalIgnoreCase)||full.Length<=folder.Length)
                throw new IOException("本次文件超出所选交付目录："+source);
            return full.Substring(folder.Length);
        }
        internal static void Publish(string source,string target,string transferId){
            string parent=Path.GetDirectoryName(target);
            Directory.CreateDirectory(parent);
            string part=Path.Combine(parent,".xiaolu-"+transferId+".partial");
            using(var input=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read)){
                if(File.Exists(target)){
                    using(var existing=File.OpenRead(target))if(SameBytes(input,existing))return;
                    throw new IOException("第二地址有内容不同的同名文件："+target);
                }
                // One serial copier per job. A disconnected share may still hold its previous partial file.
                if(File.Exists(part)&&(File.GetAttributes(part)&FileAttributes.ReparsePoint)!=0)throw new IOException("复制暂存路径指向链接："+part);
                bool owned=false;
                try{
                    using(var temp=new FileStream(part,FileMode.OpenOrCreate,FileAccess.Write,FileShare.None)){
                        owned=true;temp.SetLength(0);input.CopyTo(temp,1024*1024);temp.Flush(true);
                        if(input.Length!=temp.Length)throw new IOException("复制长度不一致："+target);
                    }
                    File.Move(part,target);owned=false;
                }finally{
                    if(owned)try{File.Delete(part);}catch(IOException){}catch(UnauthorizedAccessException){}
                }
            }
        }
    }
}
