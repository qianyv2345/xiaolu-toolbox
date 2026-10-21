#if RECORDING
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xiaolu.Recording;
using Xiaolu.Obs;
namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        internal async Task RunPreviewSmoke(string folder){
            Navigate("录屏");EnsureCapture();await capture.WarmAsync();capturePreviewToggle.Checked=false;
            var listener=new System.Net.Sockets.TcpListener(System.Net.IPAddress.IPv6Loopback,0);listener.Start();try{int occupied=((System.Net.IPEndPoint)listener.LocalEndpoint).Port;Check(ObsRuntime.FindFreePort(occupied)!=occupied,"loopback probe skips active IPv6 listener");}finally{listener.Stop();}
            Check(captureFps.Items.Count==6&&Convert.ToString(captureFps.Items[0])=="24 FPS"&&Convert.ToString(captureFps.Items[5])=="120 FPS","ascending FPS menu");
            SelectCaptureFps(60);SaveCapturePreferences();SelectCaptureFps(24);LoadCapturePreferences();Check(SelectedCaptureFps()==60,"FPS preference survives reordered menu");
            var report=new System.Collections.Generic.List<object>();
            using(var fixture=new RecordingFixture()){
                fixture.ClientSize=new Size(1280,720);fixture.Show();await Task.Delay(500);var screen=Screen.FromControl(fixture);var rect=fixture.RectangleToScreen(fixture.ClientRectangle);
                capture.Start(new CaptureRequest{Target=new CaptureTarget{Display=screen.DeviceName,Crop=new Rectangle(rect.X-screen.Bounds.X,rect.Y-screen.Bounds.Y,1280,720)},Folder=folder,Fps=60,Preview=false});
                await WaitCapture(CaptureState.Recording,30000);await Task.Delay(600);
                var flags=BindingFlags.Instance|BindingFlags.NonPublic;
                var client=(ObsClient)typeof(RecordingSession).GetField("client",flags).GetValue(capture);
                var runtime=(ObsRuntime)typeof(RecordingSession).GetField("runtime",flags).GetValue(capture);
                var backend=(Process)typeof(ObsRuntime).GetField("child",flags).GetValue(runtime);
                foreach(string mode in new[]{"off","jpeg480-10fps","png1280-10fps"}){
                    var process=Process.GetCurrentProcess();var before=process.TotalProcessorTime;var obsBefore=backend.TotalProcessorTime;long bytes=0;int frames=0;double requestMs=0;var clock=Stopwatch.StartNew();
                    while(clock.ElapsedMilliseconds<6000){
                        var frameClock=Stopwatch.StartNew();
                        if(mode!="off"){
                            var requestClock=Stopwatch.StartNew();var data=await ObsScene.ScreenshotAsync(client,ObsScene.SceneName,mode.StartsWith("png")?1280:480,!mode.StartsWith("png"));
                            using(var memory=new MemoryStream(data))using(var image=Image.FromStream(memory))using(var bitmap=new Bitmap(image)){Check(bitmap.Width==(mode.StartsWith("png")?1280:480),"preview dimensions");}
                            if(frames==0)File.WriteAllBytes(Path.Combine(folder,mode+(mode.StartsWith("png")?".png":".jpg")),data);
                            requestMs+=requestClock.Elapsed.TotalMilliseconds;bytes+=data.Length;frames++;
                        }
                        await Task.Delay(Math.Max(1,100-(int)frameClock.ElapsedMilliseconds));
                    }
                    process.Refresh();backend.Refresh();double seconds=clock.Elapsed.TotalSeconds;
                    report.Add(Data.Map("mode",mode,"frames",frames,"fps",frames/seconds,"averageFrameMs",frames==0?0:requestMs/frames,"bytesPerSecond",bytes/seconds,"toolboxCpuPercent",(process.TotalProcessorTime-before).TotalSeconds/seconds/Environment.ProcessorCount*100,"obsCpuPercent",(backend.TotalProcessorTime-obsBefore).TotalSeconds/seconds/Environment.ProcessorCount*100));
                    if(mode.StartsWith("png"))Check(frames/seconds>=7.5,"clear preview reaches at least 7.5 FPS");
                }
                Check(await StopCapture(),"preview benchmark recording saves");fixture.Close();
            }
            File.WriteAllText(Path.Combine(folder,"preview-report.json"),Data.Serialize(report));File.WriteAllText(Path.Combine(folder,"result.txt"),"PASS: ascending FPS and persisted value, preview off / old JPEG 480 / lossless PNG 1280 at 10 FPS benchmark, actual recording saved.");await ExitAsync();
        }
    }
}
#endif
