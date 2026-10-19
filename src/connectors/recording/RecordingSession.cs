#if !RECORDING_WORKER
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Xiaolu.Recording {
    // Fresh MTA process per recording; native capture never runs in the UI process.
    internal sealed class RecordingSession:IDisposable {
        readonly SynchronizationContext context;
        readonly Stopwatch clock=new Stopwatch();TimeSpan elapsedBase;
        RecordingName reservedName;Process worker;StreamWriter input;TaskCompletionSource<bool> completion;
        internal CaptureState State=CaptureState.Idle;
        internal string FilePath="",Error="";internal int OutputWidth,OutputHeight;
        internal event Action<byte[]> PreviewFrame;int previewPending;bool previewEnabled=true;
        internal event Action Changed;
        internal RecordingSession(){context=SynchronizationContext.Current;if(context==null)throw new InvalidOperationException("录屏必须在界面线程初始化。");}
        internal bool Active {get{return State==CaptureState.Starting||State==CaptureState.Recording||State==CaptureState.Paused||State==CaptureState.Stopping;}}
        internal TimeSpan Elapsed {get{return elapsedBase+clock.Elapsed;}}
        void Notify(){if(Changed!=null)Changed();}
        void Post(Action action){context.Post(_=>action(),null);}
        internal void Start(CaptureRequest request){
            if(Active)throw new InvalidOperationException("当前录制尚未结束。");
            if(request.Target==null)throw new InvalidOperationException("请选择录制目标。");
            string exe=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"小鹿录屏后台.exe");
            if(!File.Exists(exe))throw new FileNotFoundException("缺少录屏后台，请保留完整试验包。",exe);
            string folder=Path.GetFullPath(request.Folder);Directory.CreateDirectory(folder);
            reservedName=RecordingName.Reserve(folder,request.Target.Window==IntPtr.Zero?"":request.Target.Title,DateTime.Now);FilePath=reservedName.Path;
            previewEnabled=request.Preview;Error="";clock.Reset();elapsedBase=TimeSpan.Zero;completion=new TaskCompletionSource<bool>();State=CaptureState.Starting;
            try{
                var info=new ProcessStartInfo(exe){UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=System.Text.Encoding.UTF8,StandardErrorEncoding=System.Text.Encoding.UTF8,WorkingDirectory=AppDomain.CurrentDomain.BaseDirectory};
                worker=Process.Start(info);input=worker.StandardInput;input.AutoFlush=true;
                worker.ErrorDataReceived+=(s,e)=>{};worker.BeginErrorReadLine();
                var child=worker;Task.Run(()=>ReadEvents(child));var r=request.Target.Crop;
                input.WriteLine(new JavaScriptSerializer().Serialize(new {path=FilePath,display=request.Target.Display,window=request.Target.Window.ToInt64(),x=r.X,y=r.Y,width=r.Width,height=r.Height,fps=request.Fps,system=request.SystemAudio,mic=request.Microphone,cursor=request.Cursor,resolution=request.Resolution,bitrate=request.Bitrate,outputDevice=request.OutputDevice,inputDevice=request.InputDevice,preview=request.Preview}));Notify();
            }catch(Exception error){Finish(error.Message);}
        }
        void ReadEvents(Process child){
            Dictionary<string,object> done=null;string failure="";
            try{
                var json=new JavaScriptSerializer();string line;
                while((line=child.StandardOutput.ReadLine())!=null){
                    var data=json.Deserialize<Dictionary<string,object>>(line);
                    string type=Convert.ToString(data["type"]);
                    if(type=="frame"){
                        if(Interlocked.CompareExchange(ref previewPending,1,0)!=0)continue;
                        byte[] bytes=Convert.FromBase64String(Convert.ToString(data["image"]));
                        Post(()=>{try{if(worker==child&&Active&&PreviewFrame!=null)PreviewFrame(bytes);}finally{Interlocked.Exchange(ref previewPending,0);}});continue;
                    }
                    if(type=="format"){int width=Convert.ToInt32(data["width"]),height=Convert.ToInt32(data["height"]);Post(()=>{if(worker==child){OutputWidth=width;OutputHeight=height;Notify();}});continue;}
                    if(type=="done")done=data;
                    else Post(()=>{if(worker!=child||!Active)return;var state=(CaptureState)Convert.ToInt32(data["state"]);if(State==CaptureState.Stopping&&state!=CaptureState.Stopping)return;elapsedBase=TimeSpan.FromMilliseconds(Convert.ToDouble(data["elapsed"]));clock.Reset();State=state;if(state==CaptureState.Recording)clock.Start();Notify();});
                }
                child.WaitForExit();if(done==null)failure="录屏后台意外退出（"+child.ExitCode+"），未确认视频保存完成；请检查 x64 VC++ 运行库。";
                else if(!Convert.ToBoolean(done["ok"]))failure=Convert.ToString(done["error"]);
            }catch(Exception error){failure="录屏后台通信失败："+error.Message;}
            Post(()=>{if(worker==child){if(done!=null){clock.Stop();elapsedBase=TimeSpan.FromMilliseconds(Convert.ToDouble(done["elapsed"]));clock.Reset();}Finish(failure);}});
        }
        void Finish(string error){
            clock.Stop();elapsedBase=Elapsed;clock.Reset();Error=error??"";
            if(input!=null){input.Dispose();input=null;}if(worker!=null){worker.Dispose();worker=null;}
            if(Error==""&&(!File.Exists(FilePath)||new FileInfo(FilePath).Length==0))Error="录制结束但未生成有效文件。";
            if(reservedName!=null){reservedName.Dispose();reservedName=null;}
            State=Error==""?CaptureState.Idle:CaptureState.Failed;
            if(completion!=null)completion.TrySetResult(Error=="");Notify();
        }
        void Send(string command){try{if(input!=null)input.WriteLine(command);}catch(Exception error){Error="录屏命令发送失败："+error.Message;Notify();}}
        internal void SetPreviewEnabled(bool value){if(!Active||value==previewEnabled)return;previewEnabled=value;Send(value?"preview-on":"preview-off");}
        internal void PauseResume(){if(State==CaptureState.Recording)Send("pause");else if(State==CaptureState.Paused)Send("resume");}
        internal Task<bool> Stop(){if(!Active)return Task.FromResult(Error=="");if(State!=CaptureState.Stopping){State=CaptureState.Stopping;clock.Stop();Send("stop");Notify();}return completion.Task;}
        public void Dispose(){if(Active){Stop();return;}if(worker!=null){worker.Dispose();worker=null;}}
    }
}
#endif
