#if RECORDING_WORKER
using System;
using System.Runtime.InteropServices;
using ScreenRecorderLib;
namespace Xiaolu.Recording { internal static class RecordingOptions {
[DllImport("user32.dll")]static extern bool IsWindow(IntPtr hwnd);
[DllImport("user32.dll")]static extern bool IsIconic(IntPtr hwnd);
[DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr hwnd);
[DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr hwnd,out uint processId);
        internal static RecorderOptions Options(CaptureRequest request){
            if(request.Target==null)throw new InvalidOperationException("请选择录制目标。");
            if(request.Fps!=30&&request.Fps!=60)throw new InvalidOperationException("帧率仅支持 30 或 60。");
            RecordingSourceBase source;
            if(request.Target.Window!=IntPtr.Zero){
                if(!IsWindow(request.Target.Window)||IsIconic(request.Target.Window)||!IsWindowVisible(request.Target.Window))throw new InvalidOperationException("目标窗口已关闭、隐藏或最小化，请恢复窗口并刷新列表。");
                uint processId;GetWindowThreadProcessId(request.Target.Window,out processId);
                if(request.Target.ProcessId!=0&&request.Target.ProcessId!=processId)throw new InvalidOperationException("目标窗口已更换，请重新选择录制窗口。");
                source=new WindowRecordingSource(request.Target.Window);
            }else{
                if(String.IsNullOrWhiteSpace(request.Target.Display))throw new InvalidOperationException("未找到录制屏幕，请刷新列表。");
                source=new DisplayRecordingSource(request.Target.Display){RecorderApi=RecorderApi.DesktopDuplication};
            }
            if(!request.Target.Crop.IsEmpty){var r=request.Target.Crop;if(r.Width<16||r.Height<16)throw new InvalidOperationException("录制区域至少为 16×16 像素。");source.SourceRect=new ScreenRect(r.X,r.Y,r.Width,r.Height);}
            var audio=new AudioOptions{IsAudioEnabled=request.SystemAudio||request.Microphone};
            if(request.SystemAudio){var device=String.IsNullOrEmpty(request.OutputDevice)?LoopbackAudioSource.Default:new LoopbackAudioSource(request.OutputDevice);if(device==null)throw new InvalidOperationException("没有可用的默认播放设备，请取消系统声音或连接设备。");audio.AudioSources.Add(device);}
            if(request.Microphone){var device=String.IsNullOrEmpty(request.InputDevice)?CaptureAudioSource.Default:new CaptureAudioSource(request.InputDevice);if(device==null)throw new InvalidOperationException("没有可用的默认麦克风，请取消麦克风或连接设备。");audio.AudioSources.Add(device);}
            var options=new RecorderOptions{
                SourceOptions=new SourceOptions(),AudioOptions=audio,OutputOptions=new OutputOptions{RecorderMode=RecorderMode.Video},
                VideoEncoderOptions=new VideoEncoderOptions{Framerate=request.Fps,IsFixedFramerate=true,IsHardwareEncodingEnabled=false,IsLowLatencyEnabled=true,Encoder=new H264VideoEncoder{BitrateMode=H264BitrateControlMode.CBR},Bitrate=request.Bitrate,Quality=80},
                MouseOptions=new MouseOptions{IsMousePointerEnabled=request.Cursor,IsMouseClicksDetected=false}
            };
            options.SourceOptions.RecordingSources.Add(source);
            if(request.Bitrate<1000000||request.Bitrate>100000000)throw new InvalidOperationException("视频码率超出范围。");
            var dimensions=Recorder.GetOutputDimensionsForRecordingSources(options.SourceOptions.RecordingSources).CombinedOutputSize;
            var size=CaptureGeometry.OutputSize((int)dimensions.Width,(int)dimensions.Height,request.Resolution);
            options.OutputOptions.OutputFrameSize=new ScreenSize(size.Width,size.Height);
            options.OutputOptions.IsVideoFramePreviewEnabled=request.Preview;
            int previewWidth=Math.Min(720,size.Width);int previewHeight=Math.Max(2,(int)Math.Round((double)size.Height*previewWidth/size.Width)&~1);
            options.OutputOptions.VideoFramePreviewSize=new ScreenSize(previewWidth,previewHeight);
            return options;
        }
}}
#endif

