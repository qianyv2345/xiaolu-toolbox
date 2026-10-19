#if RECORDING_WORKER
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using ScreenRecorderLib;

namespace Xiaolu.Recording {
    internal static class RecordingWorker {
        static readonly object outputLock=new object();static StreamWriter output;
        static void Emit(object value){lock(outputLock){output.WriteLine(new JavaScriptSerializer().Serialize(value));output.Flush();}}
        [MTAThread]static int Main(string[] args){
            output=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)){AutoFlush=true};
            try{if(args.Length>0&&args[0]=="--devices")return Devices();return Run();}catch(Exception error){Emit(new {type="done",ok=false,error="录屏后台无法加载，请检查 x64 VC++ 运行库和 Media Foundation："+error.Message,elapsed=0});return 1;}
        }
        static int Devices(){
            var outputs=new List<object>();var inputs=new List<object>();
            foreach(var d in Recorder.GetSystemAudioLoopbackDevices())outputs.Add(new{id=d.DeviceName,name=d.FriendlyName,isDefault=d.IsDefaultDevice});
            foreach(var d in Recorder.GetSystemAudioCaptureDevices())inputs.Add(new{id=d.DeviceName,name=d.FriendlyName,isDefault=d.IsDefaultDevice});
            Emit(new{type="devices",outputs=outputs,inputs=inputs});return 0;
        }
        static int Run(){
            using(var done=new ManualResetEvent(false)){
                Recorder recorder=null;string failure="",path="";bool success=false;var clock=new Stopwatch();
                try{
                    var data=new JavaScriptSerializer().Deserialize<Dictionary<string,object>>(Console.ReadLine());path=Convert.ToString(data["path"]);
                    if(File.Exists(path))throw new IOException("录屏文件已存在，拒绝覆盖。");
                    var target=new CaptureTarget{Display=Convert.ToString(data["display"]),Window=new IntPtr(Convert.ToInt64(data["window"])),ProcessId=data.ContainsKey("processId")?Convert.ToUInt32(data["processId"]):0,Crop=new Rectangle(Convert.ToInt32(data["x"]),Convert.ToInt32(data["y"]),Convert.ToInt32(data["width"]),Convert.ToInt32(data["height"]))};
                    int previewEnabled=!data.ContainsKey("preview")||Convert.ToBoolean(data["preview"])?1:0;
                    var options=RecordingOptions.Options(new CaptureRequest{Target=target,Fps=Convert.ToInt32(data["fps"]),SystemAudio=Convert.ToBoolean(data["system"]),Microphone=Convert.ToBoolean(data["mic"]),Cursor=Convert.ToBoolean(data["cursor"]),Resolution=data.ContainsKey("resolution")?Convert.ToInt32(data["resolution"]):0,Bitrate=data.ContainsKey("bitrate")?Convert.ToInt32(data["bitrate"]):8000000,OutputDevice=data.ContainsKey("outputDevice")?Convert.ToString(data["outputDevice"]):"",InputDevice=data.ContainsKey("inputDevice")?Convert.ToString(data["inputDevice"]):"",Preview=!data.ContainsKey("preview")||Convert.ToBoolean(data["preview"])});
                    string diagnostics=Environment.GetEnvironmentVariable("XIAOLU_RECORDING_DIAGNOSTICS");if(!String.IsNullOrEmpty(diagnostics))options.LogOptions=new LogOptions{IsLogEnabled=true,LogFilePath=Path.Combine(diagnostics,Path.GetFileName(path)+".log"),LogSeverityLevel=LogLevel.Trace};
                    else {string log=Environment.GetEnvironmentVariable("XIAOLU_RECORDING_LOG_PATH");if(!String.IsNullOrEmpty(log))options.LogOptions=new LogOptions{IsLogEnabled=true,LogFilePath=log,LogSeverityLevel=LogLevel.Warn};}
                    Emit(new{type="format",width=(int)options.OutputOptions.OutputFrameSize.Width,height=(int)options.OutputOptions.OutputFrameSize.Height,bitrate=options.VideoEncoderOptions.Bitrate});
                    options.OutputOptions.IsVideoFramePreviewEnabled=false;recorder=Recorder.CreateRecorder(options);
                    var previewClock=Stopwatch.StartNew();long previewLast=-1000;int previewBusy=0;
                    var previewRecorder=recorder;var previewSize=options.OutputOptions.VideoFramePreviewSize;
                    Action<bool> enablePreview=enabled=>{try{previewRecorder.GetDynamicOptionsBuilder().SetDynamicOutputOptions(new DynamicOutputOptions{IsVideoFramePreviewEnabled=enabled,VideoFramePreviewSize=previewSize}).Apply();}catch{}};
                    recorder.OnFrameRecorded+=(s,e)=>{
                        if(System.Threading.Volatile.Read(ref previewEnabled)==0)return;var frame=e.BitmapData;
                        if(frame==null||frame.Data==IntPtr.Zero){
                            if(previewClock.ElapsedMilliseconds-previewLast<250||Interlocked.CompareExchange(ref previewBusy,1,0)!=0)return;
                            previewLast=previewClock.ElapsedMilliseconds;
                            Task.Run(()=>{try{enablePreview(true);}finally{Interlocked.Exchange(ref previewBusy,0);}});return;
                        }
                        if(Interlocked.CompareExchange(ref previewBusy,1,0)!=0)return;
                        Bitmap copy=null;
                        try{using(var bitmap=new Bitmap(frame.Width,frame.Height,frame.Stride,System.Drawing.Imaging.PixelFormat.Format32bppArgb,frame.Data))copy=new Bitmap(bitmap);}
                        catch{Interlocked.Exchange(ref previewBusy,0);return;}
                        Task.Run(()=>{try{enablePreview(false);using(copy)using(var memory=new MemoryStream()){copy.Save(memory,System.Drawing.Imaging.ImageFormat.Jpeg);Emit(new{type="frame",image=Convert.ToBase64String(memory.ToArray())});}}catch{}finally{Interlocked.Exchange(ref previewBusy,0);}});
                    };
                    recorder.OnStatusChanged+=(s,e)=>{
                        CaptureState state;
                        if(e.Status==RecorderStatus.Recording){clock.Start();state=CaptureState.Recording;}
                        else if(e.Status==RecorderStatus.Paused){clock.Stop();state=CaptureState.Paused;}
                        else if(e.Status==RecorderStatus.Finishing){clock.Stop();state=CaptureState.Stopping;}else return;
                        Emit(new {type="state",state=(int)state,elapsed=clock.Elapsed.TotalMilliseconds});
                    };
                    recorder.OnRecordingComplete+=(s,e)=>{success=true;done.Set();};recorder.OnRecordingFailed+=(s,e)=>{failure=e.Error;if(target.Window!=IntPtr.Zero&&(String.IsNullOrWhiteSpace(failure)||failure.Contains("未指定")||failure.IndexOf("unspecified",StringComparison.OrdinalIgnoreCase)>=0))failure="窗口采集失败（引擎未返回具体原因），请恢复窗口后重试，或改用屏幕区域。";done.Set();};
                    recorder.Record(path);var active=recorder;
                    Task.Run(()=>{try{string command;while((command=Console.ReadLine())!=null&&!done.WaitOne(0)){if(command=="preview-on")System.Threading.Volatile.Write(ref previewEnabled,1);else if(command=="preview-off"){System.Threading.Volatile.Write(ref previewEnabled,0);enablePreview(false);}else if(command=="pause")active.Pause();else if(command=="resume")active.Resume();else if(command=="stop")active.Stop();}if(!done.WaitOne(0))active.Stop();}catch(Exception error){failure=error.Message;try{active.Stop();}catch{} }});
                    done.WaitOne();clock.Stop();
                }catch(Exception error){failure=error.Message;}
                finally{if(recorder!=null)try{recorder.Dispose();}catch(Exception error){failure=error.Message;}}
                bool ok=success&&failure==""&&File.Exists(path)&&new FileInfo(path).Length>0;
                Emit(new {type="done",ok=ok,error=failure==""&&!ok?"录制未完成。":failure,elapsed=clock.Elapsed.TotalMilliseconds});return ok?0:1;
            }
        }
    }
}
#endif
