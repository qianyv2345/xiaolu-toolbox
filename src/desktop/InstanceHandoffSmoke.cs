#if RECORDING
using System;
using System.IO;
using System.Threading.Tasks;
using Xiaolu.Recording;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        internal async Task RunHandoffRecordingSmoke(string folder){
            Navigate("录屏");EnsureCapture();
            var fixture=new RecordingFixture();fixture.Show();await Task.Delay(300);
            int saved=0;string output=null;
            capture.Saved+=path=>{saved++;output=path;};
            Exception failure=null;
            try{
                capture.Start(new CaptureRequest{Target=new CaptureTarget{Title="版本交接录屏测试",Window=fixture.Handle},Folder=folder,Fps=30});
                await WaitCapture(CaptureState.Recording,30000);await Task.Delay(1200);
                FormClosed+=(s,e)=>{
                    fixture.Close();
                    try{
                        Check(saved==1&&output!=null&&File.Exists(output)&&new FileInfo(output).Length>0&&!File.Exists(output+".recording"),"version handoff publishes exactly one completed recording before exit");
                        File.WriteAllText(Path.Combine(folder,"recording-path.txt"),output);
                        File.WriteAllText(Path.Combine(folder,"result.txt"),"PASS: upgrade exit stops and saves actual recording, emits one completed-file event, removes reservation and closes normally");
                    }catch(Exception error){File.WriteAllText(Path.Combine(folder,"error.txt"),error.ToString());}
                };
                Check(await Task.Run(()=>RequestVersionExit())==HandoffReply.Accepted,"active recording accepts graceful version handoff");
            }catch(Exception error){failure=error;}
            if(failure!=null){await StopCapture();fixture.Close();throw failure;}
        }
    }
}
#endif
