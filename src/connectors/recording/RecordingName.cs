#if !RECORDING_WORKER
using System;
using System.IO;
using System.Text;
namespace Xiaolu.Recording {
    // A sidecar created atomically reserves the name across simultaneous recorders.
    internal sealed class RecordingName:IDisposable {
        internal readonly string Path;readonly string marker;FileStream reservation;
        RecordingName(string path,string temporary,FileStream handle){Path=path;marker=temporary;reservation=handle;}
        internal static string WindowTitle(string title){
            var name=new StringBuilder();foreach(char c in title??"")name.Append(c<32||Array.IndexOf(System.IO.Path.GetInvalidFileNameChars(),c)>=0?'_':c);
            string value=name.ToString().Trim().TrimEnd('.');if(value.Length>80){value=value.Substring(0,80);if(Char.IsHighSurrogate(value[value.Length-1]))value=value.Substring(0,value.Length-1);}
            return value.TrimEnd(' ','.');
        }
        internal static RecordingName Reserve(string folder,string windowTitle,DateTime time){
            Directory.CreateDirectory(folder);string title=WindowTitle(windowTitle);string stem=(title==""?"":title+" ")+time.ToString("yyyy-MM-dd HH-mm",System.Globalization.CultureInfo.InvariantCulture);
            for(int index=1;index<100000;index++){
                string path=System.IO.Path.Combine(folder,stem+(index==1?"":" ("+index+")")+".mp4"),lockFile=path+".recording";
                if(File.Exists(path)||File.Exists(path+".saving"))continue;FileStream handle;
                try{handle=new FileStream(lockFile,FileMode.CreateNew,FileAccess.Write,FileShare.None);}
                catch(IOException){if(File.Exists(path)||File.Exists(lockFile))continue;throw;}
                var selected=new RecordingName(path,lockFile,handle);if(!File.Exists(path))return selected;selected.Dispose();
            }
            throw new IOException("同一分钟的录像文件过多，请稍后重试。");
        }
        public void Dispose(){var handle=reservation;reservation=null;if(handle==null)return;handle.Dispose();try{File.Delete(marker);}catch{}}
    }
}
#endif
