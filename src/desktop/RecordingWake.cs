#if RECORDING
using System;
namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        bool captureWakeBusy,captureAutoWakeTest,captureShutdownRequested;
        DateTime captureWakeRetry=DateTime.MinValue;
        async void MaintainCaptureBackend(bool manual=false){
            if(exiting||captureShutdownRequested||IsDisposed||capturePreviewDisposed||!IsHandleCreated||capturePreparing||captureWakeBusy)return;
            if(testMode&&!captureWorkbench&&!captureAutoWakeTest)return;
            EnsureCapture();if(capture.Active||capture.Ready)return;
            if(!manual&&DateTime.UtcNow<captureWakeRetry)return;
            captureWakeBusy=true;captureWakeRetry=DateTime.UtcNow.AddSeconds(3);
            try{await capture.PrepareEncoderAsync(captureEncoding);}
            catch{captureWakeRetry=DateTime.UtcNow.AddSeconds(30);}
            finally{captureWakeBusy=false;if(!IsDisposed&&!exiting)UpdateCaptureUi();}
        }
    }
}
#endif
