#if RECORDING
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xiaolu.Obs;
using Xiaolu.Recording;
namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        internal void CheckCaptureControlStability(){
            int oldAudio=captureAudioMode.SelectedIndex,oldMode=captureMode.SelectedIndex;string oldRate=captureEncoding.RateControl;
            bool oldLoading=captureLoadingPreferences,oldFilling=captureFilling;
            captureLoadingPreferences=true;captureFilling=true;
            try{
                foreach(int audio in new[]{0,1})foreach(string rate in new[]{"CBR","QUALITY"})foreach(int mode in new[]{0,1,2}){
                    captureAudioMode.SelectedIndex=audio;captureEncoding.RateControl=rate;captureMode.SelectedIndex=mode;UpdateCaptureUi();
                    int changes=0;EventHandler changed=(s,e)=>changes++;
                    foreach(var input in captureInputs)input.EnabledChanged+=changed;
                    try{for(int tick=0;tick<16;tick++)UpdateCaptureUi();}
                    finally{foreach(var input in captureInputs)input.EnabledChanged-=changed;}
                    Check(changes==0,"idle refresh must not toggle input availability: audio="+audio+" rate="+rate+" mode="+mode+" changes="+changes);
                    Check(captureSystem.Enabled==(audio==0)&&captureAudioApp.Enabled==(audio==1),"audio availability follows chosen mode");
                    Check(captureBitrate.Enabled==(rate=="CBR"),"bitrate availability follows encoding mode");
                    Check(captureRegion.Enabled==(mode==2&&captureTarget.SelectedIndex>=0),"region availability follows capture mode");
                }
            }finally{captureAudioMode.SelectedIndex=oldAudio;captureMode.SelectedIndex=oldMode;captureEncoding.RateControl=oldRate;captureLoadingPreferences=oldLoading;captureFilling=oldFilling;UpdateCaptureUi();}
        }
        internal async Task RunApplicationAudioSmoke(string folder){
            EnsureCapture();await capture.WarmAsync();Navigate("录屏");
            captureFloatingAuto.Checked=false;capturePreviewToggle.Checked=false;captureFolder.Text=Path.Combine(folder,"videos");
            using(var first=Process.Start(new ProcessStartInfo(Path.Combine(folder,"AudioTarget.exe"),"\""+Path.Combine(folder,"440.wav")+"\" AudioTarget"){UseShellExecute=false}))
            using(var other=Process.Start(new ProcessStartInfo(Path.Combine(folder,"AudioOther.exe"),"\""+Path.Combine(folder,"880.wav")+"\" AudioOther"){UseShellExecute=false})){
                try{
                    await Task.Delay(900);await RefreshCaptureApplications();
                    string selector=captureAudioApps.Select(i=>Data.Text(i,"itemValue")).First(i=>ObsScene.ApplicationExe(i)=="AudioTarget.exe");
                    captureAudioApplication=selector;captureAudioMode.SelectedIndex=1;FillCaptureApplications();SaveCapturePreferences();
                    captureLoadingPreferences=true;captureAudioMode.SelectedIndex=0;captureAudioApplication="";captureLoadingPreferences=false;LoadCapturePreferences();
                    Check(captureAudioMode.SelectedIndex==1&&captureAudioApp.SelectedIndex>=0&&captureAudioApplication==selector,"application selection persists");
                    Check(!captureSystem.Enabled&&captureAudioApp.Enabled,"application mode excludes system mix UI");
                    foreach(var palette in Palette.All){CurrentPalette=palette;ApplyTheme();Application.DoEvents();Check(captureAudioMode.Parent is RoundedInputFrame&&captureAudioApp.Parent is RoundedInputFrame,"rounded audio controls: "+palette.Name);CheckComboPopup(captureAudioMode);CheckComboPopup(captureAudioApp);CaptureWindow(this,Path.Combine(folder,"audio-"+palette.Name+".png"));}
                    CurrentPalette=Palette.Find("浅樱粉");ApplyTheme();
                    var screen=Screen.PrimaryScreen;captureMode.SelectedIndex=2;RefreshCaptureTargets();captureCrop=new Rectangle(0,0,640,360);
                    captureSystem.SelectedIndex=1;captureMic.SelectedIndex=0;
                    // Exercise the actual UI request path, with system audio left selected.
                    await StartCapture();await WaitCapture(CaptureState.Recording);Check(!captureAudioApp.Enabled&&!captureAudioMode.Enabled,"audio source locked during recording");
                    await Task.Delay(2000);capture.PauseResume();await WaitCapture(CaptureState.Paused);await Task.Delay(400);capture.PauseResume();await WaitCapture(CaptureState.Recording);
                    File.WriteAllText(Path.Combine(folder,"440.wav.rename"),"");File.WriteAllText(Path.Combine(folder,"440.wav.min"),"");await Task.Delay(2500);
                    Check(await StopCapture(),"application audio saved through pause, rename and minimization");
                    var report=new System.Collections.Generic.List<string>{"application="+capture.FilePath};
                    captureAudioMode.SelectedIndex=0;await StartCapture();await WaitCapture(CaptureState.Recording);await Task.Delay(3000);Check(await StopCapture(),"system mix works after application capture");report.Add("system="+capture.FilePath);
                    captureAudioMode.SelectedIndex=1;await RefreshCaptureApplications();Check(captureAudioApp.SelectedIndex>=0,"renamed minimized application stays selected");
                    File.WriteAllText(Path.Combine(folder,"440.wav.stop"),"");await Task.Delay(400);
                    await StartCapture();await WaitCapture(CaptureState.Recording);await Task.Delay(2500);Check(await StopCapture(),"silent target with audible other app saved");report.Add("silent="+capture.FilePath);
                    first.Kill();first.WaitForExit();await RefreshCaptureApplications();Check(captureAudioApp.SelectedIndex==-1&&captureAudioApplication!="","closed target keeps identity without selecting another app");
                    await StartCapture();Check(!capture.Active&&captureNotice.Contains("请选择声音应用"),"missing application rejected by UI");
                    capture.Start(new CaptureRequest{Target=new CaptureTarget{Display=screen.DeviceName,Crop=new Rectangle(0,0,640,360)},Folder=captureFolder.Text,ApplicationAudio=true,AudioApplication=selector,SystemAudio=true});await WaitCapture(CaptureState.Failed);Check(capture.Error.Contains("声音应用"),"backend rejects missing application without system fallback");
                    captureAudioMode.SelectedIndex=0;await StartCapture();await WaitCapture(CaptureState.Recording);await Task.Delay(2200);Check(await StopCapture(),"system audio recovers after missing app failure");report.Add("recovery="+capture.FilePath);
                    File.WriteAllLines(Path.Combine(folder,"audio-files.txt"),report);
                    Check(await StopRecordingBeforeExit(),"application audio exit cleanup");DisposeRecording();
                    File.WriteAllText(Path.Combine(folder,"result.txt"),"PASS: application selection persistence, seven-theme rounded controls, exclusive system/app UI, actual UI recording, pause/resume, rename/minimization, missing app rejection in UI and backend, system mix switching and recovery. Spectrum checks run separately. Real microphone and QQ Music not tested.");
                }finally{if(!first.HasExited)first.Kill();if(!other.HasExited)other.Kill();}
            }
            TestClose();
        }
    }
}
#endif
