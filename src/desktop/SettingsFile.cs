using System;
using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Xiaolu.Desktop {
    internal static class SettingsFile {
        static readonly object gate=new object();
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]
        static extern bool MoveFileEx(string source,string target,int flags);
        internal static void Write(string path,string text){
            lock(gate){
                string target=Path.GetFullPath(path);Directory.CreateDirectory(Path.GetDirectoryName(target));
                string temp=target+"."+Guid.NewGuid().ToString("N")+".tmp";
                try{
                    using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                        byte[] bytes=new UTF8Encoding(false).GetBytes(text);stream.Write(bytes,0,bytes.Length);stream.Flush(true);
                    }
                    for(int attempt=0;;attempt++){
                        // Same-directory atomic rename avoids ReplaceFile's metadata/delete
                        // failure. Never delete the destination as a fallback.
                        if(MoveFileEx(temp,target,1|8))return;
                        int code=Marshal.GetLastWin32Error();
                        if(attempt>=3||(code!=5&&code!=32&&code!=33))throw new IOException("无法保存设置，请确认文件未被占用且目录允许写入。",new Win32Exception(code));
                        Thread.Sleep(25*(attempt+1));
                    }
                }finally{try{if(File.Exists(temp))File.Delete(temp);}catch(IOException){}catch(UnauthorizedAccessException){}}
            }
        }
    }
}
