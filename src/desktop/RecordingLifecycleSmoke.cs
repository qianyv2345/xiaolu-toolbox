#if RECORDING
using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xiaolu.Obs;
using Xiaolu.Recording;
namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        Process OwnedObsForSmoke(){
            var flags=BindingFlags.Instance|BindingFlags.NonPublic;
            var runtime=(ObsRuntime)typeof(RecordingSession).GetField("runtime",flags).GetValue(capture);
            return runtime==null?null:(Process)typeof(ObsRuntime).GetField("child",flags).GetValue(runtime);
        }
        async Task WaitObsReady(int previous=0){
            var clock=Stopwatch.StartNew();
            while(capture==null||!capture.Ready||OwnedObsForSmoke().Id==previous){
                Check(clock.ElapsedMilliseconds<25000,"OBS automatically becomes ready");await Task.Delay(100);
            }
        }
        internal async Task RunLifecycleSmoke(string folder){
            captureAutoWakeTest=true;Navigate("首页");MaintainCaptureBackend();await WaitObsReady();
            int first=OwnedObsForSmoke().Id;OwnedObsForSmoke().Kill();await WaitObsReady(first);
            Check(pages["首页"].Visible,"startup recovery does not navigate to recording");
            Navigate("录屏");captureFloatingAuto.Checked=false;ToggleCaptureFloating();Hide();
            first=OwnedObsForSmoke().Id;OwnedObsForSmoke().Kill();await WaitObsReady(first);
            Check(!Visible&&captureFloating.Visible,"floating recorder recovers OBS while main window is hidden");
            Restore();captureMode.SelectedIndex=2;RefreshCaptureTargets();captureCrop=new System.Drawing.Rectangle(20,20,640,360);captureFolder.Text=folder;captureSystem.SelectedIndex=0;captureMic.SelectedIndex=0;SelectCaptureFps(60);
            captureEncoding=new CaptureEncodingOptions{Encoder="gpu",Preset="speed"};await capture.PrepareEncoderAsync(captureEncoding);
            int saved=0;capture.Saved+=path=>saved++;
            var start=Stopwatch.StartNew();await captureFloating.ActivateCompact();await WaitCapture(CaptureState.Recording,30000);long startMs=start.ElapsedMilliseconds;
            var settings=Data.Parse(File.ReadAllText(Path.Combine(ObsRuntime.PayloadDir,@"config\obs-studio\basic\profiles\Xiaolu\recordEncoder.json")));
            Check(Data.Text(settings,"preset")=="p3"&&Data.Text(settings,"multipass")=="disabled"&&!Data.Bool(settings,"adaptive_quantization"),"NVENC speed uses modern preset P3, single pass, no AQ");
            capture.ObserveEncodingStats(Data.Map("outputTotalFrames",600,"outputSkippedFrames",60));Check(capture.PerformanceWarning!=""&&SelectedCaptureFps()==60,"overload is visible without silently changing recording FPS");
            await Task.Delay(1600);Check(await StopCapture()&&saved==1,"warm floating recording saves");
            await StartCapture();await WaitCapture(CaptureState.Recording,30000);await Task.Delay(600);string interrupted=capture.FilePath;
            first=OwnedObsForSmoke().Id;OwnedObsForSmoke().Kill();await WaitCapture(CaptureState.Failed);await WaitObsReady(first);
            Check(!capture.Active&&saved==1&&!File.Exists(interrupted)&&!File.Exists(interrupted+".recording"),"recording loss remains failed and unpublished after automatic recovery");
            await StartCapture();await WaitCapture(CaptureState.Recording,30000);await Task.Delay(1200);Check(await StopCapture()&&saved==2,"next recording succeeds after automatic recovery");
            first=OwnedObsForSmoke().Id;OwnedObsForSmoke().Kill();captureWake.PerformClick();await WaitObsReady(first);
            int finalPid=OwnedObsForSmoke().Id;var exit=Stopwatch.StartNew();await ExitAsync();long exitMs=exit.ElapsedMilliseconds;
            Check(exitMs<2000,"idle toolbox exits without the old five-second OBS wait");
            File.WriteAllText(Path.Combine(folder,"lifecycle-report.json"),Data.Serialize(Data.Map("warmStartMs",startMs,"idleExitMs",exitMs,"ownedObsPid",finalPid,"saved",saved)));
            File.WriteAllText(Path.Combine(folder,"result.txt"),"PASS: startup/home prewarm, idle loss recovery, hidden-main floating recovery, enlarged capsule workflow, NVENC P3 single-pass settings, overload warning, interrupted recording stays failed, next recording succeeds, manual wake, fast idle exit.");
        }
    }
}
#endif
