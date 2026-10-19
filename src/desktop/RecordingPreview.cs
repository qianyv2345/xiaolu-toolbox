#if RECORDING
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xiaolu.Recording;
namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        bool capturePreviewBusy,capturePreviewDisposed,captureDragging;int capturePreviewVersion,captureImageVersion;
        Rectangle captureSelection,captureImageSource;Point captureDragStart;
        [StructLayout(LayoutKind.Sequential)]struct CaptureRect{internal int Left,Top,Right,Bottom;}
        [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr window,out CaptureRect rect);
        int SelectedCaptureBitrate(){int value;return Int32.TryParse(captureBitrate.Text.Split(' ')[0],out value)?value*1000000:8000000;}
        static string CaptureDeviceId(ComboBox box,object[] devices){int index=box.SelectedIndex-2;return index<0||index>=devices.Length?"":Data.Text(devices[index],"id");}
        static void FillCaptureDevices(ComboBox box,object[] devices,string saved,bool enabled,string defaultLabel){
            box.Items.Clear();box.Items.Add("不录制");box.Items.Add(defaultLabel);
            foreach(var item in devices)box.Items.Add(Data.Text(item,"name"));int index=enabled&&String.IsNullOrEmpty(saved)?1:0;
            for(int i=0;i<devices.Length;i++)if(enabled&&!String.IsNullOrEmpty(saved)&&Data.Text(devices[i],"id")==saved)index=i+2;
            box.SelectedIndex=index;
        }
        async Task RefreshCaptureAudio(){
            if(capturePreparing||(capture!=null&&capture.Active))return;
            bool system=captureSystem.SelectedIndex>0,mic=captureMic.SelectedIndex>0;
            string output=CaptureDeviceId(captureSystem,captureOutputs),input=CaptureDeviceId(captureMic,captureMics);
            try{
                if(File.Exists(CapturePreferencesPath)){
                    var saved=Data.Parse(File.ReadAllText(CapturePreferencesPath));
                    if(Data.Get(saved,"systemEnabled")!=null)system=Data.Bool(saved,"systemEnabled");if(Data.Get(saved,"micEnabled")!=null)mic=Data.Bool(saved,"micEnabled");
                    output=Data.Text(saved,"outputDevice");input=Data.Text(saved,"inputDevice");
                }
                var data=await Task.Run(()=>{
                    var info=new ProcessStartInfo(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"小鹿录屏后台.exe"),"--devices"){UseShellExecute=false,CreateNoWindow=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=System.Text.Encoding.UTF8};
                    using(var process=Process.Start(info)){
                        var result=process.StandardOutput.ReadToEndAsync();var errors=process.StandardError.ReadToEndAsync();
                        if(!process.WaitForExit(8000)){process.Kill();throw new InvalidOperationException("声音设备检测超时，可稍后重试。");}
                        string text=result.GetAwaiter().GetResult();if(process.ExitCode!=0)throw new InvalidOperationException("声音设备检测失败，请检查运行库。");return Data.Parse(text.Trim());
                    }
                });
                if(IsDisposed||capturePreviewDisposed||(capture!=null&&capture.Active))return;
                captureOutputs=Data.Items(Data.Get(data,"outputs"));captureMics=Data.Items(Data.Get(data,"inputs"));
                captureFilling=true;FillCaptureDevices(captureSystem,captureOutputs,output,system,"默认播放设备");FillCaptureDevices(captureMic,captureMics,input,mic,"默认麦克风");captureFilling=false;
            }catch(Exception error){if(!IsDisposed)captureNotice=error.Message;}
            UpdateCaptureUi();
        }
        void OpenCaptureFile(){
            if(capture!=null&&!capture.Active&&File.Exists(capture.FilePath)){Process.Start("explorer.exe","/select,\""+capture.FilePath+"\"");return;}
            try{Directory.CreateDirectory(captureFolder.Text);OpenFolder(captureFolder.Text);}catch(Exception error){captureNotice=error.Message;UpdateCaptureUi();}
        }
        void InvalidateCapturePreview(){
            capturePreviewVersion++;captureSelection=Rectangle.Empty;captureDragging=false;
            if(capturePreview!=null){var old=capturePreview.Image;capturePreview.Image=null;if(old!=null)old.Dispose();}
        }
        Rectangle CaptureTargetBounds(){
            var target=captureTarget.SelectedItem as CaptureTarget;if(target==null)return Rectangle.Empty;
            if(target.Window!=IntPtr.Zero){CaptureRect rect;if(!GetWindowRect(target.Window,out rect))return Rectangle.Empty;return Rectangle.FromLTRB(rect.Left,rect.Top,rect.Right,rect.Bottom);}
            foreach(var screen in Screen.AllScreens)if(screen.DeviceName==target.Display){var bounds=screen.Bounds;if(captureMode.SelectedIndex==2&&!captureCrop.IsEmpty)return new Rectangle(bounds.X+captureCrop.X,bounds.Y+captureCrop.Y,captureCrop.Width,captureCrop.Height);return bounds;}
            return Rectangle.Empty;
        }
        void InitializeCapturePreview(){
            capturePreview.MouseDown+=(s,e)=>{
                if(e.Button!=MouseButtons.Left||capturePreparing||(capture!=null&&capture.Active)||captureMode.SelectedIndex!=0||captureImageVersion!=capturePreviewVersion||capturePreview.Image==null)return;
                captureDragging=true;captureDragStart=e.Location;captureSelection=Rectangle.Empty;capturePreview.Capture=true;
            };
            capturePreview.MouseMove+=(s,e)=>{if(!captureDragging)return;captureSelection=Rectangle.FromLTRB(Math.Min(captureDragStart.X,e.X),Math.Min(captureDragStart.Y,e.Y),Math.Max(captureDragStart.X,e.X),Math.Max(captureDragStart.Y,e.Y));capturePreview.Invalidate();};
            capturePreview.MouseUp+=(s,e)=>{if(!captureDragging)return;captureDragging=false;capturePreview.Capture=false;ApplyCapturePreviewSelection();};
            capturePreview.Paint+=(s,e)=>{if(captureSelection.Width<1)return;using(var brush=new SolidBrush(Color.FromArgb(40,CurrentPalette.Accent)))e.Graphics.FillRectangle(brush,captureSelection);using(var pen=new Pen(CurrentPalette.Accent,2))e.Graphics.DrawRectangle(pen,captureSelection);};
        }
        async void RefreshCapturePreview(){
            if(!capturePreviewToggle.Checked||capturePreviewDisposed||IsDisposed||capturePreviewBusy||capturePreparing||captureDragging||!Visible||WindowState==FormWindowState.Minimized||!pages["录屏"].Visible||(capture!=null&&capture.Active))return;
            Rectangle bounds=CaptureTargetBounds();if(bounds.Width<16||bounds.Height<16||bounds.Width>16384||bounds.Height>16384)return;
            int version=capturePreviewVersion;capturePreviewBusy=true;Bitmap image=null;
            try{
                image=await Task.Run(()=>{
                    using(var full=new Bitmap(bounds.Width,bounds.Height)){
                        using(var graphics=Graphics.FromImage(full))graphics.CopyFromScreen(bounds.Location,Point.Empty,bounds.Size,CopyPixelOperation.SourceCopy);
                        int width=Math.Min(720,bounds.Width),height=Math.Max(2,(int)((double)bounds.Height*width/bounds.Width));
                        var thumbnail=new Bitmap(width,height);using(var graphics=Graphics.FromImage(thumbnail)){graphics.InterpolationMode=InterpolationMode.HighQualityBilinear;graphics.DrawImage(full,new Rectangle(0,0,width,height));}return thumbnail;
                    }
                });
                if(version!=capturePreviewVersion||capturePreviewDisposed||IsDisposed||(capture!=null&&capture.Active)){image.Dispose();image=null;return;}
                captureImageSource=bounds;captureImageVersion=version;var old=capturePreview.Image;capturePreview.Image=image;image=null;if(old!=null)old.Dispose();
                var size=CaptureGeometry.OutputSize(bounds.Width,bounds.Height,captureResolution.SelectedIndex);
                capturePreviewHint.Text="预览 · 输出 "+size.Width+"×"+size.Height+"　目标 "+captureBitrate.Text+(captureMode.SelectedIndex==1?"　窗口待机预览显示桌面上的对应区域。":"　全屏画面可拖动框选。");
            }catch{if(image!=null)image.Dispose();}
            finally{capturePreviewBusy=false;}
        }
        void ShowCapturePreview(byte[] bytes){
            if(!capturePreviewToggle.Checked||capturePreviewDisposed||IsDisposed)return;
            try{using(var memory=new MemoryStream(bytes))using(var decoded=Image.FromStream(memory)){
                var image=new Bitmap(decoded);var old=capturePreview.Image;capturePreview.Image=image;if(old!=null)old.Dispose();
                capturePreviewHint.Text="录制画面预览 · "+capture.OutputWidth+"×"+capture.OutputHeight+"　目标 "+captureBitrate.Text;
            }}catch{}
        }
        Rectangle CapturePreviewImageRect(){
            var image=capturePreview.Image;if(image==null)return Rectangle.Empty;double scale=Math.Min((double)capturePreview.ClientSize.Width/image.Width,(double)capturePreview.ClientSize.Height/image.Height);
            int width=(int)Math.Round(image.Width*scale),height=(int)Math.Round(image.Height*scale);return new Rectangle((capturePreview.Width-width)/2,(capturePreview.Height-height)/2,width,height);
        }
        internal static Rectangle MapCaptureSelection(Rectangle display,Rectangle selection,Size source){
            if(display.Width<1||display.Height<1||source.Width<16||source.Height<16)return Rectangle.Empty;
            var area=Rectangle.Intersect(display,selection);if(area.Width<8||area.Height<8)return Rectangle.Empty;
            int x=Math.Max(0,Math.Min(source.Width-16,(int)Math.Round((double)(area.X-display.X)*source.Width/display.Width)))&~1;
            int y=Math.Max(0,Math.Min(source.Height-16,(int)Math.Round((double)(area.Y-display.Y)*source.Height/display.Height)))&~1;
            int width=Math.Min(source.Width-x,(int)Math.Round((double)area.Width*source.Width/display.Width))&~1;
            int height=Math.Min(source.Height-y,(int)Math.Round((double)area.Height*source.Height/display.Height))&~1;
            return width<16||height<16?Rectangle.Empty:new Rectangle(x,y,width,height);
        }
        void ApplyCapturePreviewSelection(){
            var selection=captureSelection;captureSelection=Rectangle.Empty;capturePreview.Invalidate();
            if(capturePreparing||(capture!=null&&capture.Active)||captureMode.SelectedIndex!=0||captureImageVersion!=capturePreviewVersion)return;
            var area=MapCaptureSelection(CapturePreviewImageRect(),selection,captureImageSource.Size);if(area.IsEmpty)return;
            captureFilling=true;captureMode.SelectedIndex=2;captureFilling=false;captureCrop=area;InvalidateCapturePreview();captureNotice="区域 "+area.Width+"×"+area.Height+"（"+area.X+", "+area.Y+"）";UpdateCaptureUi();
        }
    }
}
#endif
