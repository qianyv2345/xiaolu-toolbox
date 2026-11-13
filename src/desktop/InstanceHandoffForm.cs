using System;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        volatile bool upgradeExitRequested;bool upgradeExitFailed,exitInProgress;
        internal HandoffReply RequestVersionExit(){
            if(IsDisposed||!IsHandleCreated)return HandoffReply.Busy;
            var response=new TaskCompletionSource<HandoffReply>();
            try{BeginInvoke(new Action(()=>{
                if(response.Task.IsCanceled)return;
                if(upgradeExitFailed){if(response.TrySetResult(HandoffReply.Failed))upgradeExitFailed=false;return;}
                if(upgradeExitRequested||exiting){response.TrySetResult(HandoffReply.Accepted);return;}
                if(busy||polling||jianyingRunning||batchRunning||exitInProgress||Application.OpenForms.Cast<Form>().Any(f=>f!=this&&f.Modal)){
                    response.TrySetResult(HandoffReply.Busy);return;
                }
#if RECORDING
                if(capturePreparing||captureWakeBusy){response.TrySetResult(HandoffReply.Busy);return;}
#endif
                lock(explorerFiles){
                    if(explorerFiles.Count>0||!heliosDownloads.TryPrepareUpgrade()){response.TrySetResult(HandoffReply.Busy);return;}
                    if(!response.TrySetResult(HandoffReply.Accepted)){heliosDownloads.CancelUpgrade();return;}
                    upgradeExitRequested=true;
                }
                // Do not start any new UI operation while recording is saved.
                Enabled=false;
                BeginInvoke(new Action(async()=>{
                    try{await ExitAsync();}catch(Exception error){SetStatus("版本切换未完成："+error.Message);}
                    finally{if(!exiting&&!IsDisposed){upgradeExitFailed=true;upgradeExitRequested=false;heliosDownloads.CancelUpgrade();Enabled=true;}}
                }));
            }));}catch{return HandoffReply.Busy;}
            if(!response.Task.Wait(1500)&&response.TrySetCanceled())return HandoffReply.Busy;
            return response.Task.Result;
        }
    }
}
