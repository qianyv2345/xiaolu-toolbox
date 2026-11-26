using System;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Xiaolu.Jianying {
    // Read-only window capture. It never activates a window or falls back to the desktop.
    internal static class BackgroundCapture {
        const uint DesktopReadObjects=0x0001,RenderFullContent=0x00000002;
        static readonly SemaphoreSlim captureSlot=new SemaphoreSlim(1,1);
        [DllImport("user32.dll",SetLastError=true)]static extern bool PrintWindow(IntPtr window,IntPtr dc,uint flags);
        [DllImport("user32.dll")]static extern bool IsWindow(IntPtr window);
        [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")]static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll",SetLastError=true)]static extern IntPtr OpenInputDesktop(uint flags,bool inherit,uint access);
        [DllImport("user32.dll")]static extern bool CloseDesktop(IntPtr desktop);
        [DllImport("user32.dll")]static extern IntPtr GetThreadDesktop(uint thread);
        [DllImport("kernel32.dll")]static extern uint GetCurrentThreadId();
        [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern bool GetUserObjectInformation(IntPtr handle,int index,StringBuilder info,uint length,out uint needed);

        static string DesktopName(IntPtr desktop){
            var name=new StringBuilder(256);uint needed;
            if(desktop==IntPtr.Zero||!GetUserObjectInformation(desktop,2,name,(uint)(name.Capacity*2),out needed))
                throw new InvalidOperationException("无法确认当前交互桌面；请解锁电脑后重试。");
            return name.ToString();
        }
        internal static void RequireTarget(IntPtr window,int expectedProcess){
            if(window==IntPtr.Zero||expectedProcess<=0||!IsWindow(window)||NativeDesktop.ProcessId(window)!=expectedProcess)
                throw new InvalidOperationException("后台观察的剪映窗口已关闭或所属进程已变化，已停止。");
            if(!IsWindowVisible(window)||IsIconic(window))
                throw new InvalidOperationException("后台观察不支持隐藏或最小化剪映；请还原窗口后重试。");
            IntPtr input=OpenInputDesktop(0,false,DesktopReadObjects);
            if(input==IntPtr.Zero)throw new InvalidOperationException("无法读取交互桌面；后台观察时请保持电脑解锁。");
            try{
                if(!String.Equals(DesktopName(input),DesktopName(GetThreadDesktop(GetCurrentThreadId())),StringComparison.Ordinal))
                    throw new InvalidOperationException("交互桌面已切换；后台观察时请保持电脑解锁。");
            }finally{CloseDesktop(input);}
        }
        internal static async Task<Bitmap> Capture(IntPtr window,int expectedProcess,CancellationToken token,int timeoutMilliseconds=3000){
            token.ThrowIfCancellationRequested();RequireTarget(window,expectedProcess);
            Rectangle bounds=NativeDesktop.Bounds(window);
            if(bounds.Width>16384||bounds.Height>16384||(long)bounds.Width*bounds.Height>64000000)
                throw new InvalidOperationException("剪映窗口尺寸异常，未执行后台截图。");
            return await CaptureBounded(()=>{
                RequireTarget(window,expectedProcess);
                var image=new Bitmap(bounds.Width,bounds.Height);
                try{
                    using(var graphics=Graphics.FromImage(image)){
                        // Clear first so an unpainted GPU surface is rejected instead of reusing pixels.
                        graphics.Clear(Color.Black);IntPtr dc=graphics.GetHdc();
                        try{if(!PrintWindow(window,dc,RenderFullContent))throw new Win32Exception(Marshal.GetLastWin32Error(),"剪映未提供后台窗口画面，请改用前台模式。");}
                        finally{graphics.ReleaseHdc(dc);}
                    }
                    RequireTarget(window,expectedProcess);
                    if(NativeDesktop.Bounds(window)!=bounds)throw new InvalidOperationException("后台截图期间窗口位置或尺寸已变化，请重试。");
                    if(!HasContent(image))throw new InvalidOperationException("后台窗口截图为空白或黑屏；当前剪映窗口不支持此取图方式，请改用前台模式。");
                    return image;
                }catch{image.Dispose();throw;}
            },token,timeoutMilliseconds);
        }
        // A timed-out PrintWindow cannot be safely aborted. Keep one process-wide slot until it
        // really returns, and dispose its late bitmap (or observe its error) without reusing it.
        internal static async Task<Bitmap> CaptureBounded(Func<Bitmap> capture,CancellationToken token,int timeoutMilliseconds){
            if(capture==null)throw new ArgumentNullException("capture");
            if(timeoutMilliseconds<1)throw new ArgumentOutOfRangeException("timeoutMilliseconds");
            token.ThrowIfCancellationRequested();
            if(!captureSlot.Wait(0))throw new InvalidOperationException("上一次后台截图仍未返回；已停止重试，请等待剪映响应后重新开始。");
            Task<Bitmap> pending;
            try{pending=Task.Run(()=>{try{return capture();}finally{captureSlot.Release();}});}
            catch{captureSlot.Release();throw;}
            using(var delayCts=CancellationTokenSource.CreateLinkedTokenSource(token)){
                if(await Task.WhenAny(pending,Task.Delay(timeoutMilliseconds,delayCts.Token))!=pending){
                    DisposeLateResult(pending);
                    token.ThrowIfCancellationRequested();
                    throw new TimeoutException("后台截图超过 "+timeoutMilliseconds+" 毫秒未返回，已停止；未切换前台或发送输入。");
                }
                delayCts.Cancel();
            }
            Bitmap result=await pending;
            if(token.IsCancellationRequested){if(result!=null)result.Dispose();token.ThrowIfCancellationRequested();}
            return result;
        }
        static void DisposeLateResult(Task<Bitmap> pending){
            pending.ContinueWith(done=>{
                if(done.Status==TaskStatus.RanToCompletion){if(done.Result!=null)done.Result.Dispose();}
                else if(done.IsFaulted){var observed=done.Exception;}
            },CancellationToken.None,TaskContinuationOptions.ExecuteSynchronously,TaskScheduler.Default);
        }
        internal static bool HasContent(Bitmap image){
            if(image==null||image.Width<10||image.Height<10)return false;
            // Ignore the frame/title bar: a painted title above a black client is not usable OCR.
            int left=image.Width/10,top=image.Height/10,right=image.Width-left,bottom=image.Height-top;
            if(right<=left||bottom<=top)return false;
            int stepX=Math.Max(1,(right-left)/64),stepY=Math.Max(1,(bottom-top)/64),dark=0,total=0,min=255,max=0;
            var colors=new System.Collections.Generic.HashSet<int>();
            var data=image.LockBits(new Rectangle(0,0,image.Width,image.Height),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            try{
                int stride=Math.Abs(data.Stride);
                var bytes=new byte[stride*image.Height];
                Marshal.Copy(data.Scan0,bytes,0,bytes.Length);
                for(int y=top;y<bottom;y+=stepY){
                    int row=y*stride;
                    for(int x=left;x<right;x+=stepX){
                        int offset=row+x*4;
                        byte b=bytes[offset],g=bytes[offset+1],r=bytes[offset+2];
                        int value=(299*r+587*g+114*b)/1000;
                        min=Math.Min(min,value);max=Math.Max(max,value);
                        if(Math.Max(r,Math.Max(g,b))<8)dark++;
                        total++;
                        colors.Add((r/8<<10)|(g/8<<5)|(b/8));
                    }
                }
            }finally{
                image.UnlockBits(data);
            }
            return total>0&&dark<total*0.98&&max-min>=12&&colors.Count>=3;
        }
    }
}
