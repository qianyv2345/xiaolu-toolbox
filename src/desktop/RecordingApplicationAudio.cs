#if RECORDING
using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xiaolu.Obs;
namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        ComboBox captureAudioMode,captureAudioApp;
        object[] captureAudioApps=new object[0];string captureAudioApplication="";
        bool captureAppsBusy,captureAppsFilling;string captureAppsError="";
        void BuildCaptureApplicationAudio(TableLayoutPanel layout){
            captureAudioMode=UI.Combo(160,"系统声音","指定应用声音");captureAudioApp=UI.Combo(300);
            layout.Controls.Add(UI.FlexRow(new Control[]{UI.Label("声音来源",90),captureAudioMode,UI.Label("声音应用",80),captureAudioApp},0,0,0,100),0,6);
            captureInputs.Add(captureAudioMode);captureInputs.Add(captureAudioApp);
            captureAudioMode.SelectedIndexChanged+=async(s,e)=>{UpdateCaptureUi();if(captureLoadingPreferences)return;SaveCapturePreferences();if(captureAudioMode.SelectedIndex==1)await RefreshCaptureApplications();};
            captureAudioApp.SelectedIndexChanged+=(s,e)=>{if(captureAppsFilling||captureLoadingPreferences)return;int i=captureAudioApp.SelectedIndex;if(i>=0){captureAudioApplication=Data.Text(captureAudioApps[i],"itemValue");captureNotice="";}SaveCapturePreferences();UpdateCaptureUi();};
        }
        void FillCaptureApplications(){
            captureAppsFilling=true;captureAudioApp.BeginUpdate();
            try{
                string match=ObsScene.MatchApplication(captureAudioApps,captureAudioApplication);
                captureAudioApp.Items.Clear();foreach(var item in captureAudioApps)captureAudioApp.Items.Add(Data.Text(item,"itemName"));
                captureAudioApp.SelectedIndex=Array.FindIndex(captureAudioApps,item=>match!=""&&Data.Text(item,"itemValue")==match);
                // Keep the saved identity when absent; never select an unrelated application.
                if(match!="")captureAudioApplication=match;
            }finally{captureAudioApp.EndUpdate();captureAppsFilling=false;}
        }
        async Task RefreshCaptureApplications(){
            if(captureAppsBusy||capturePreparing||(capture!=null&&capture.Active)||IsDisposed)return;
            if(testMode&&String.IsNullOrEmpty(Environment.GetEnvironmentVariable("XIAOLU_RECORDING_DIAGNOSTICS")))return;
            captureAppsBusy=true;
            try{
                EnsureCapture();var items=await capture.ApplicationsAsync();
                if(IsDisposed||capturePreparing||capture.Active)return;
                captureAudioApps=items.Where(item=>!String.IsNullOrEmpty(ObsScene.ApplicationExe(Data.Text(item,"itemValue")))&&(Data.Get(item,"itemEnabled")==null||Data.Bool(item,"itemEnabled"))).ToArray();
                FillCaptureApplications();
                if(captureNotice==captureAppsError)captureNotice="";captureAppsError="";
                if(captureAudioMode.SelectedIndex==1&&captureAudioApp.SelectedIndex<0)captureNotice=captureAudioApps.Length==0?"未找到声音应用，请打开目标应用并刷新声音。":"请选择声音应用；只录所选应用及其子进程的声音。";
            }catch(Exception error){captureAppsError=error.Message;if(!IsDisposed&&captureAudioMode.SelectedIndex==1)captureNotice=captureAppsError;}
            finally{captureAppsBusy=false;if(!IsDisposed)UpdateCaptureUi();}
        }
    }
}
#endif
