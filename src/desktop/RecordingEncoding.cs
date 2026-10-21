#if RECORDING
using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Xiaolu.Recording;
namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        CaptureEncodingOptions captureEncoding=new CaptureEncodingOptions();
        string CaptureQualityText(){return captureEncoding.RateControl=="QUALITY"?"质量值 "+captureEncoding.Quality:"目标 "+captureBitrate.Text;}
        int SelectedCaptureFps(){int fps;return Int32.TryParse(captureFps.Text.Split(' ')[0],out fps)?fps:30;}
        void SelectCaptureFps(int fps){for(int i=0;i<captureFps.Items.Count;i++)if(Convert.ToString(captureFps.Items[i])==fps+" FPS"){captureFps.SelectedIndex=i;return;}captureFps.SelectedIndex=2;}
        void ConfigureCaptureEncoding(){
            if(capturePreparing||(capture!=null&&capture.Active))return;
            captureEditingHotkeys=true;
            try{using(var dialog=new CaptureEncodingDialog(this,CurrentPalette,captureEncoding,options=>{
                var old=captureEncoding;try{captureEncoding=options;SaveCapturePreferences();UpdateCaptureUi();return "";}catch(Exception error){captureEncoding=old;return "保存失败："+error.Message;}
            })){if(dialog.ShowDialog(this)==DialogResult.OK)WarmCaptureEncoding();}}
            finally{captureEditingHotkeys=false;}
        }
        async void WarmCaptureEncoding(){if(testMode&&String.IsNullOrEmpty(Environment.GetEnvironmentVariable("XIAOLU_RECORDING_DIAGNOSTICS")))return;try{EnsureCapture();await capture.PrepareEncoderAsync(captureEncoding);}catch(Exception error){captureNotice=error.Message;UpdateCaptureUi();}}
    }
    internal sealed class CaptureEncodingDialog:ThemedForm {
        internal readonly ComboBox Encoder,Codec,Rate,Preset,Quality,Keyframe;readonly Label message;
        internal CaptureEncodingDialog(Form owner,Palette palette,CaptureEncodingOptions initial,Func<CaptureEncodingOptions,string> apply){
            Icon=owner.Icon;Text="录屏编码设置";Font=new Font("Microsoft YaHei UI",10);Size=new Size(750,555);MinimumSize=Size;MaximumSize=Size;StartPosition=FormStartPosition.CenterParent;ShowInTaskbar=false;
            var layout=UI.Stack(this,48,48,48,48,48,48,48,54,0);
            layout.Controls.Add(UI.Label("保存后用于下一次录制；分辨率、码率和帧率在录屏页调整。",665),0,0);
            Encoder=UI.Combo(430,"自动（优先 GPU，失败回退 CPU）","GPU（NVIDIA NVENC）","CPU（x264 H.264）");Encoder.SelectedIndex=initial.Encoder=="gpu"?1:initial.Encoder=="cpu"?2:0;
            Rate=UI.Combo(430,"固定码率（CBR）","恒定质量（GPU CQP / CPU CRF）");Rate.SelectedIndex=initial.RateControl=="QUALITY"?1:0;
            Quality=UI.Combo(430,Enumerable.Range(0,52).Select(i=>i+"（越小画质越高）").ToArray());Quality.SelectedIndex=initial.Quality;
            Preset=UI.Combo(430,"速度优先","均衡","画质优先");Preset.SelectedIndex=initial.Preset=="speed"?0:initial.Preset=="quality"?2:1;
            Keyframe=UI.Combo(430,Enumerable.Range(0,11).Select(i=>i==0?"自动":i+" 秒").ToArray());Keyframe.SelectedIndex=initial.Keyframe;
            Codec=UI.Combo(430,"H.264（兼容优先）","HEVC / H.265（GPU，支持 8K）");Codec.SelectedIndex=initial.Codec=="hevc"?1:0;
            layout.Controls.Add(UI.Row(UI.Label("编码方式",145),Encoder),0,1);layout.Controls.Add(UI.Row(UI.Label("质量模式",145),Rate),0,2);layout.Controls.Add(UI.Row(UI.Label("质量值",145),Quality),0,3);layout.Controls.Add(UI.Row(UI.Label("编码速度预设",145),Preset),0,4);layout.Controls.Add(UI.Row(UI.Label("关键帧间隔",145),Keyframe),0,5);
            layout.Controls.Add(UI.Row(UI.Label("视频编码格式",145),Codec),0,6);
            Action refresh=()=>{Quality.Enabled=Rate.SelectedIndex==1;Codec.Enabled=Encoder.SelectedIndex!=2;if(!Codec.Enabled)Codec.SelectedIndex=0;};Rate.SelectedIndexChanged+=(s,e)=>refresh();Encoder.SelectedIndexChanged+=(s,e)=>refresh();refresh();
            layout.Controls.Add(UI.Row(UI.Button("恢复默认",(s,e)=>{Encoder.SelectedIndex=0;Rate.SelectedIndex=0;Quality.SelectedIndex=23;Codec.SelectedIndex=0;Preset.SelectedIndex=1;Keyframe.SelectedIndex=2;},130),UI.Button("保存",(s,e)=>{
                var options=new CaptureEncodingOptions{Encoder=Encoder.SelectedIndex==1?"gpu":Encoder.SelectedIndex==2?"cpu":"auto",RateControl=Rate.SelectedIndex==1?"QUALITY":"CBR",Quality=Quality.SelectedIndex,Preset=Preset.SelectedIndex==0?"speed":Preset.SelectedIndex==2?"quality":"balanced",Keyframe=Keyframe.SelectedIndex,Codec=Codec.SelectedIndex==1?"hevc":"h264"};string error=apply(options);if(error!=""){message.Text=error;return;}DialogResult=DialogResult.OK;Close();
            },110,true),UI.Button("取消",(s,e)=>{DialogResult=DialogResult.Cancel;Close();},110)),0,7);
            message=new Label{Dock=DockStyle.Fill,Text="8K 可选 GPU HEVC；恒定质量模式不使用固定码率。",AutoEllipsis=true};layout.Controls.Add(message,0,8);palette.Apply(this);ApplyWindowTheme(palette);
        }
    }
}
#endif
