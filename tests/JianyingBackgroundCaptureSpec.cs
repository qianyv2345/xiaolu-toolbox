using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xiaolu.Jianying;

internal static class JianyingBackgroundCaptureSpec {
    static int checks;
    static Exception failure;
    [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")]static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int cx,int cy,uint flags);
    [DllImport("user32.dll")]static extern IntPtr WindowFromPoint(Point point);
    sealed class Fixture:Form {
        internal bool Cover;
        protected override bool ShowWithoutActivation {get{return true;}}
        protected override CreateParams CreateParams {get{var value=base.CreateParams;value.ExStyle|=0x08000000;return value;}}
        internal Fixture(bool cover){Cover=cover;ShowInTaskbar=false;FormBorderStyle=FormBorderStyle.None;StartPosition=FormStartPosition.Manual;Bounds=new Rectangle(60,60,360,220);Text="小鹿后台取图独立测试";}
        protected override void OnPaint(PaintEventArgs e){
            if(Cover){e.Graphics.Clear(Color.DarkSlateGray);return;}
            e.Graphics.Clear(Color.White);
            using(var red=new SolidBrush(Color.FromArgb(220,30,40)))e.Graphics.FillRectangle(red,0,0,180,110);
            using(var green=new SolidBrush(Color.FromArgb(25,180,60)))e.Graphics.FillRectangle(green,180,0,180,110);
            using(var blue=new SolidBrush(Color.FromArgb(25,60,220)))e.Graphics.FillRectangle(blue,0,110,180,110);
            e.Graphics.DrawString("后台截图 73101234",Font,Brushes.Black,190,145);
        }
    }
    static void Check(bool value,string message){if(!value)throw new Exception(message);checks++;}
    static void Throws(Action action,string message){bool failed=false;try{action();}catch{failed=true;}Check(failed,message);}
    static async Task ThrowsAsync(Func<Task> action,string message){bool failed=false;try{await action();}catch{failed=true;}Check(failed,message);}
    static bool Disposed(Bitmap image){try{int width=image.Width;return false;}catch(ArgumentException){return true;}}
    static async Task WaitFor(Func<bool> condition,string message){var elapsed=Stopwatch.StartNew();while(!condition()&&elapsed.ElapsedMilliseconds<3000)await Task.Delay(10);Check(condition(),message);}
    static async Task Offline(){
        using(var image=new Bitmap(240,160)){
            using(var g=Graphics.FromImage(image))g.Clear(Color.Black);Check(!BackgroundCapture.HasContent(image),"black capture rejected");
            using(var g=Graphics.FromImage(image))g.Clear(Color.White);Check(!BackgroundCapture.HasContent(image),"blank white capture rejected");
            using(var g=Graphics.FromImage(image)){g.Clear(Color.Black);g.FillRectangle(Brushes.White,0,0,240,10);}Check(!BackgroundCapture.HasContent(image),"painted title above black client rejected");
            using(var g=Graphics.FromImage(image)){g.Clear(Color.White);g.FillRectangle(Brushes.Red,50,40,60,60);g.FillRectangle(Brushes.Blue,120,40,60,60);}Check(BackgroundCapture.HasContent(image),"meaningful client pixels accepted");
        }
        var bounds=new Rectangle(1,2,30,40);var window=new IntPtr(123);
        Check(LocalOcr.SameCaptureSource(window,bounds,true,window,bounds,true),"same background source may cache OCR");
        Check(!LocalOcr.SameCaptureSource(window,bounds,true,window,bounds,false),"screen OCR never reused as background OCR");
        Check(!LocalOcr.SameCaptureSource(window,bounds,true,new IntPtr(124),bounds,true),"different target never shares OCR");
        Check(!LocalOcr.SameCaptureSource(window,bounds,true,window,new Rectangle(2,2,30,40),true),"moved target never shares OCR");
        using(var cancelled=new CancellationTokenSource()){
            cancelled.Cancel();bool called=false;
            await ThrowsAsync(async()=>{using(await BackgroundCapture.CaptureBounded(()=>{called=true;return new Bitmap(1,1);},cancelled.Token,100)){}},"cancelled capture rejected before work");
            Check(!called,"cancelled capture sends no window request");
        }
        using(var release=new ManualResetEventSlim()){
            Bitmap late=null;bool second=false;
            await ThrowsAsync(async()=>{using(await BackgroundCapture.CaptureBounded(()=>{release.Wait();late=new Bitmap(3,3);return late;},CancellationToken.None,40)){}},"blocked capture times out");
            await ThrowsAsync(async()=>{using(await BackgroundCapture.CaptureBounded(()=>{second=true;return new Bitmap(1,1);},CancellationToken.None,40)){}},"second worker rejected while first still blocked");
            Check(!second,"timeout cannot grow hung capture workers");release.Set();
            await WaitFor(()=>late!=null&&Disposed(late),"late timeout bitmap disposed");
        }
        using(var release=new ManualResetEventSlim())using(var cancelled=new CancellationTokenSource()){
            Bitmap late=null;cancelled.CancelAfter(40);
            await ThrowsAsync(async()=>{using(await BackgroundCapture.CaptureBounded(()=>{release.Wait();late=new Bitmap(3,3);return late;},cancelled.Token,2000)){}},"pending capture cancellation returns promptly");
            release.Set();await WaitFor(()=>late!=null&&Disposed(late),"late cancelled bitmap disposed");
        }
        await ThrowsAsync(async()=>{using(await BackgroundCapture.CaptureBounded(()=>{throw new InvalidOperationException("fixture failure");},CancellationToken.None,100)){}},"capture error observed");
        using(var image=await BackgroundCapture.CaptureBounded(()=>new Bitmap(3,4),CancellationToken.None,100))Check(image.Width==3&&image.Height==4,"slot recovered after errors and cancellation");
    }
    static async Task WindowChecks(Fixture target){
        int process=Process.GetCurrentProcess().Id;IntPtr handle=target.Handle;
        using(var cover=new Fixture(true)){
            cover.Show(target);SetWindowPos(cover.Handle,IntPtr.Zero,0,0,0,0,0x0013);await Task.Delay(120);
            Check(WindowFromPoint(new Point(240,170))==cover.Handle,"fixture is covered by a different window");
            IntPtr foreground=GetForegroundWindow();Point cursor;GetCursorPos(out cursor);
            using(var image=await BackgroundCapture.Capture(handle,process,CancellationToken.None)){
                Check(image.Size==target.Size,"full-window capture dimensions match");
                Color red=image.GetPixel(50,50),green=image.GetPixel(250,50),blue=image.GetPixel(50,160);
                Check(red.R>200&&red.G<70&&green.G>150&&green.R<70&&blue.B>190&&blue.R<70,"occluded capture contains target pixels, never cover pixels");
            }
            Point after;GetCursorPos(out after);
            Check(GetForegroundWindow()==foreground,"background capture preserves real foreground");Check(after==cursor,"background capture does not move mouse");
            await ThrowsAsync(async()=>{using(await BackgroundCapture.Capture(handle,process+1,CancellationToken.None)){}},"wrong process rejected");
            await ThrowsAsync(async()=>{using(await BackgroundCapture.Capture(IntPtr.Zero,process,CancellationToken.None)){}},"missing target rejected");
            target.WindowState=FormWindowState.Minimized;await Task.Delay(80);
            await ThrowsAsync(async()=>{using(await BackgroundCapture.Capture(handle,process,CancellationToken.None)){}},"minimized window rejected");
            target.WindowState=FormWindowState.Normal;await Task.Delay(80);target.Hide();
            await ThrowsAsync(async()=>{using(await BackgroundCapture.Capture(handle,process,CancellationToken.None)){}},"hidden window rejected");
        }
    }
    [STAThread]static int Main(){
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        using(var target=new Fixture(false)){
            target.Shown+=async(s,e)=>{try{await Offline();await WindowChecks(target);}catch(Exception error){failure=error;}finally{target.Close();}};
            Application.Run(target);
        }
        if(failure!=null){Console.Error.WriteLine(failure);return 1;}
        Console.WriteLine("PASS "+checks+" background capture checks (isolated WinForms windows; no Jianying project/input)");return 0;
    }
}
