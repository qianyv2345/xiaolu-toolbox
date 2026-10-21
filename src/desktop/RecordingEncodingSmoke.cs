#if RECORDING
using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xiaolu.Recording;
namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        internal async Task RunEncodingSmoke(string folder){
            Navigate("录屏");EnsureCapture();await capture.WarmAsync();
            foreach(var palette in Palette.All)using(var dialog=new CaptureEncodingDialog(this,palette,captureEncoding,o=>"")){
                dialog.Show(this);Application.DoEvents();Check(dialog.Encoder.Parent is RoundedInputFrame,"encoding dropdown uses rounded frame: "+palette.Name);CheckComboPopup(dialog.Encoder);CheckComboPopup(dialog.Codec);CaptureWindow(dialog,Path.Combine(folder,"encoding-"+palette.Name+".png"));dialog.Close();
            }
            captureEncoding=new CaptureEncodingOptions{Encoder="cpu",RateControl="QUALITY",Codec="h264",Quality=20,Preset="quality",Keyframe=5};SelectCaptureFps(120);captureResolution.SelectedIndex=5;captureBitrate.SelectedIndex=9;SaveCapturePreferences();
            captureEncoding=new CaptureEncodingOptions();SelectCaptureFps(30);captureResolution.SelectedIndex=0;captureBitrate.SelectedIndex=0;LoadCapturePreferences();
            Check(captureEncoding.Encoder=="cpu"&&captureEncoding.RateControl=="QUALITY"&&captureEncoding.Quality==20&&captureEncoding.Preset=="quality"&&captureEncoding.Keyframe==5&&SelectedCaptureFps()==120&&captureResolution.SelectedIndex==5&&SelectedCaptureBitrate()==200000000,"encoding and expanded output settings survive reload");
            captureEncoding=new CaptureEncodingOptions();SaveCapturePreferences();
            Check(CaptureGeometry.OutputSize(1920,1080,5)==new Size(7680,4320),"8K output geometry preserves aspect");
            var report=new System.Collections.Generic.List<object>();
            using(var fixture=new RecordingFixture()){
                fixture.Show();await Task.Delay(350);var screen=Screen.FromControl(fixture);var rect=fixture.RectangleToScreen(fixture.ClientRectangle);var crop=new Rectangle(rect.X-screen.Bounds.X,rect.Y-screen.Bounds.Y,640,360);
                string[] names={"cpu-cbr","cpu-quality","gpu-120-cbr","gpu-120-quality","gpu-4k","gpu-8k-hevc","gpu-return-1080","gpu-4k-120"};
                for(int index=0;index<names.Length;index++){
                    var encoding=new CaptureEncodingOptions{Encoder=index<2?"cpu":"gpu",RateControl=index==1||index==3||index==5?"QUALITY":"CBR",Preset="speed",Quality=23,Codec=index==5?"hevc":"h264",Keyframe=index==1?3:2};
                    int fps=index==2||index==3||index==7?120:index==5?24:30,resolution=index==4||index==7?4:index==5?5:index==6?2:0,bitrate=index==2?200000000:index==7?100000000:index==4?80000000:20000000;
                    await capture.PrepareEncoderAsync(encoding);
                    capture.Start(new CaptureRequest{Target=new CaptureTarget{Display=screen.DeviceName,Crop=crop},Folder=Path.Combine(folder,names[index]),Encoding=encoding,Fps=fps,Resolution=resolution,Bitrate=bitrate,Preview=false,SystemAudio=index==2||index==3});
                    await WaitCapture(CaptureState.Recording,30000);await Task.Delay(index==7?8000:index==5?1300:2200);
                    var flags=System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic;
                    var connection=(Xiaolu.Obs.ObsClient)typeof(RecordingSession).GetField("client",flags).GetValue(capture);var stats=await connection.RequestAsync("GetStats",null);capture.ObserveEncodingStats(stats);
                    string warning=capture.PerformanceWarning;
                    var actual=Data.Parse(File.ReadAllText(Path.Combine(Xiaolu.Obs.ObsRuntime.PayloadDir,@"config\obs-studio\basic\profiles\Xiaolu\recordEncoder.json")));
                    Check(Data.Text(actual,"preset")== (index<2?"veryfast":"p3"),"CPU/GPU preset uses the selected encoder's field values");
                    Check(await StopCapture(),names[index]+" saves");
                    report.Add(Data.Map("name",names[index],"path",capture.FilePath,"width",capture.OutputWidth,"height",capture.OutputHeight,"fps",fps,"encoder",capture.EncoderLabel,"rateControl",encoding.RateControl,"stats",stats,"performanceWarning",warning));
                }
                fixture.Close();
            }
            File.WriteAllText(Path.Combine(folder,"encoding-files.json"),Data.Serialize(report));File.WriteAllText(Path.Combine(folder,"result.txt"),"PASS: seven-theme encoding dialog, settings persistence, CPU CBR / CRF, GPU CBR / CQP, 120 FPS, 200 Mbps requested, 4K H.264 and 8K HEVC actual recordings. Decode separately to confirm media.");await ExitAsync();
        }
    }
}
#endif
