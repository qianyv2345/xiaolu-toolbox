using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Xiaolu.Desktop {
    internal static class DeliveryReports {
        internal static readonly string Root=Path.Combine(ResolveBackend.Root,"导出报告");
        internal const string Plan="交付计划.json",Receipt="提交结果.json",Summary="交付结果.txt",Done="交付完成.txt";
        static readonly Regex BatchName=new Regex(@"^_导出报告_\d{8}_\d{6}_\d{1,3}$");
        static readonly Regex DeliveryName=new Regex(@"^_一键交付_\d{8}_\d{6}_[a-f0-9]{32}$");
        static readonly Regex ReportFile=new Regex(@"^(?:传输记录\.jsonl|(?:ready|titles)_\d{6}\.json|交付计划\.json|提交结果\.json|已渲染\.json|提交标记\.txt|交付结果\.txt|交付完成\.txt|任务\.json|进度\.txt|progress_\d{8}\.txt|worker-ended\.txt|finished\.txt|结果_最终_[a-f0-9]{32}\.json|导出报告_[a-f0-9]{32}\.txt|导出结果窗口_[a-f0-9]{32}\.json)$");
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
        internal static string RelativeFile(string source,string root){
            string folder=DeliveryFolders.Absolute(root).TrimEnd('\\')+"\\";
            string full=DeliveryFolders.Absolute(source);
            if(!full.StartsWith(folder,StringComparison.OrdinalIgnoreCase)||full.Length<=folder.Length)
                throw new IOException("本次文件超出所选交付目录："+source);
            return full.Substring(folder.Length);
        }
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern bool MoveFileEx(string source,string target,int flags);
        internal static void Commit(string source,string target,string expected){
            string current=DeliveryNames.Stamp(target);
            if(current!=(expected??""))throw new IOException("同名文件未确认或确认后已变化，未覆盖："+target);
            if(current!=""&&(File.GetAttributes(target)&FileAttributes.ReparsePoint)!=0)throw new IOException("不能覆盖链接："+target);
            if(!MoveFileEx(source,target,current==""?8:9))
                throw new IOException("写入失败，Windows "+Marshal.GetLastWin32Error()+"："+target);
        }
        internal static void EnsureFolder(string root,string target){
            string relative=RelativeFile(target,root);
            string parent=root;
            var parts=relative.Split('\\');
            foreach(string part in parts.Take(parts.Length-1)){
                parent=Path.Combine(parent,part);
                Directory.CreateDirectory(parent);
                if((File.GetAttributes(parent)&FileAttributes.ReparsePoint)!=0)throw new IOException("不能写入链接目录："+parent);
            }
        }
        // Read the source once, hash in the write loop, then verify the flushed
        // length. A successful receipt is reusable without downloading the NAS file.
        internal static string Publish(string source,string target,string transferId,string expected){
            if(DeliveryNames.Stamp(target)!=(expected??""))throw new IOException("第二地址同名文件未确认或已改变："+target);
            string parent=Path.GetDirectoryName(target);
            string part=Path.Combine(parent,".xiaolu-"+transferId+".partial");
            if(File.Exists(part)&&(File.GetAttributes(part)&FileAttributes.ReparsePoint)!=0)throw new IOException("复制暂存路径指向链接："+part);
            bool owned=false;
            try{
                using(var input=new FileStream(source,FileMode.Open,FileAccess.Read,FileShare.Read,131072,FileOptions.SequentialScan))
                using(var digest=SHA256.Create()){
                    long bytes=0;
                    using(var temp=new FileStream(part,FileMode.OpenOrCreate,FileAccess.Write,FileShare.None,131072)){
                        owned=true;temp.SetLength(0);
                        byte[] buffer=new byte[1024*1024];
                        int n;
                        while((n=input.Read(buffer,0,buffer.Length))!=0){
                            digest.TransformBlock(buffer,0,n,buffer,0);
                            temp.Write(buffer,0,n);bytes+=n;
                        }
                        digest.TransformFinalBlock(buffer,0,0);
                        temp.Flush(true);
                        if(input.Length!=bytes||bytes!=temp.Length||bytes==0)throw new IOException("复制长度不一致："+target);
                    }
                    Commit(part,target,expected);owned=false;
                    if(new FileInfo(target).Length!=bytes)throw new IOException("目标文件大小异常："+target);
                    return BitConverter.ToString(digest.Hash).Replace("-","");
                }
            }finally{
                if(owned)try{File.Delete(part);}catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
    }
}
