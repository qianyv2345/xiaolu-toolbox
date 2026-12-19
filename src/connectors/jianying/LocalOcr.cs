using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Xiaolu.Jianying {
    internal sealed class OcrSampleException:InvalidOperationException {
        internal OcrSampleException(string message):base(message){}
    }
    internal sealed class OcrWord {
        public string text { get; set; } public double score { get; set; }
        public int x { get; set; } public int y { get; set; } public int width { get; set; } public int height { get; set; }
        internal Point Center { get { return new Point(x+width/2,y+height/2); } }
    }
    internal sealed class OcrReply { public bool ok { get; set; } public bool ready { get; set; } public string error { get; set; } public OcrWord[] items { get; set; } }
    internal sealed class OcrFrame {
        internal IntPtr Window;internal Rectangle Bounds;internal OcrWord[] Words;internal string SnapshotFile;internal bool Background;
        internal static string Normal(string value){return new string((value??"").Where(c=>!Char.IsWhiteSpace(c)).ToArray()).ToLowerInvariant();}
        internal OcrWord[] Match(string text,Rectangle? region=null,bool contains=false){
            string wanted=Normal(text);
            return Words.Where(w=>w.score>=0.50&&(!region.HasValue||region.Value.Contains(w.Center))&&(contains?Normal(w.text).Contains(wanted):Normal(w.text)==wanted)).ToArray();
        }
        internal bool Has(string text,Rectangle? region=null,bool contains=false){return Match(text,region,contains).Length>0;}
        internal OcrWord Need(string text,Rectangle? region=null,bool contains=false){
            var matches=Match(text,region,contains);
            if(matches.Length!=1)throw new OcrSampleException("尚未确认界面文字“"+text+"”（找到 "+matches.Length+" 处）。");
            if((text=="开始识别"||text=="开始匹配"||text=="导出")&&matches[0].score<.72)
                throw new OcrSampleException("按钮“"+text+"”识别置信度不足");
            return matches[0];
        }
        internal Rectangle Area(double left,double top,double width,double height){return new Rectangle((int)(Bounds.Width*left),(int)(Bounds.Height*top),(int)(Bounds.Width*width),(int)(Bounds.Height*height));}
    }
    internal sealed class LocalOcr:IDisposable {
        readonly string runtime;string sessionFolder;Process process;readonly JavaScriptSerializer json=new JavaScriptSerializer{MaxJsonLength=16*1024*1024};int counter;bool disposed;
        readonly SemaphoreSlim callGate=new SemaphoreSlim(1,1);
        byte[] lastPixels;IntPtr lastWindow;Rectangle lastBounds;bool lastBackground;
        readonly Dictionary<Tuple<Rectangle,int>,OcrWord[]> cachedRegions=new Dictionary<Tuple<Rectangle,int>,OcrWord[]>();
        internal LocalOcr(string directory,string session){runtime=directory;sessionFolder=session;}
        internal void ResetCapture(string session){
            sessionFolder=session;counter=0;lastPixels=null;cachedRegions.Clear();
        }
        internal static string FindRuntime(){
            string beside=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"jianying-runtime");
            return Directory.Exists(beside)?beside:null;
        }
        internal static bool Available(string directory){return directory!=null&&File.Exists(Path.Combine(directory,"python","python.exe"))&&File.Exists(Path.Combine(directory,"ocr_worker.py"))&&File.Exists(Path.Combine(directory,"runtime-ready.json"));}
        internal static void SaveDetailImage(string source,string destination,Rectangle scan){
            using(var full=new Bitmap(source))using(var part=full.Clone(scan,full.PixelFormat))using(var enlarged=new Bitmap(part.Width*2,part.Height*2)){
                using(var g=Graphics.FromImage(enlarged)){g.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;g.DrawImage(part,new Rectangle(Point.Empty,enlarged.Size));}
                enlarged.Save(destination,System.Drawing.Imaging.ImageFormat.Png);
            }
        }
        internal static void MapWords(OcrWord[] words,Rectangle scan,int magnification){
            foreach(var word in words){word.x=scan.X+word.x/magnification;word.y=scan.Y+word.y/magnification;word.width=(word.width+magnification-1)/magnification;word.height=(word.height+magnification-1)/magnification;}
        }
        async Task<string> Read(CancellationToken token){
            Task<string> line=process.StandardOutput.ReadLineAsync();
            using(var delayCts=CancellationTokenSource.CreateLinkedTokenSource(token)){
                if(await Task.WhenAny(line,Task.Delay(45000,delayCts.Token))!=line){StopWorker();token.ThrowIfCancellationRequested();throw new OcrSampleException("本地 OCR 采样超时。");}
                delayCts.Cancel();
            }
            string value=await line;if(value==null){StopWorker();throw new OcrSampleException("本地 OCR 进程已结束。");}return value;
        }
        internal async Task Start(CancellationToken token,int preloadModel=0){
            if(disposed)throw new ObjectDisposedException("LocalOcr");
            if(process!=null){
                if(!process.HasExited)return;
                process.Dispose();process=null;
            }
            if(!Available(runtime))throw new FileNotFoundException("缺少随包的本地 OCR 运行库，请使用包含 jianying-runtime 的试验包。");
            Directory.CreateDirectory(sessionFolder);
            var info=new ProcessStartInfo(Path.Combine(runtime,"python","python.exe"),"-u \""+Path.Combine(runtime,"ocr_worker.py")+"\""){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,
                StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8,WorkingDirectory=runtime
            };
            info.EnvironmentVariables["PYTHONUTF8"]="1";info.EnvironmentVariables["PYTHONDONTWRITEBYTECODE"]="1";
            if(preloadModel!=0)info.Arguments+=" --preload-model "+preloadModel;
            process=new Process{StartInfo=info};
            process.ErrorDataReceived+=(s,e)=>{
                string logFolder=sessionFolder;
                if(logFolder!=null&&e.Data!=null)try{File.AppendAllText(Path.Combine(logFolder,"ocr-runtime.log"),e.Data+Environment.NewLine,Encoding.UTF8);}catch{}
            };
            process.Start();process.BeginErrorReadLine();
            var reply=json.Deserialize<OcrReply>(await Read(token));if(!reply.ready)throw new IOException("本地 OCR 未就绪。");
        }
        internal static int ModelForMisses(int misses){return misses%3==2?5:6;}
        internal Task<OcrFrame> Observe(IntPtr window,CancellationToken token,Rectangle? region=null,bool fresh=false,int model=0){return ObserveWithModel(window,token,region,0,fresh,model);}
        internal Task<OcrFrame> ObserveBackground(IntPtr window,int expectedProcess,CancellationToken token,Rectangle? region=null,bool fresh=false,int model=0){
            if(expectedProcess<=0)throw new ArgumentOutOfRangeException("expectedProcess");
            return ObserveWithModel(window,token,region,expectedProcess,fresh,model);
        }
        async Task<OcrFrame> ObserveWithModel(IntPtr window,CancellationToken token,Rectangle? region,int expectedProcess,bool fresh,int model){
            if(model!=0)return await ObserveCore(window,token,region,expectedProcess,fresh,model);
            for(int misses=0;;misses++){
                try{
                    var frame=await ObserveCore(window,token,region,expectedProcess,fresh||misses>0,ModelForMisses(misses));
                    if(frame.Words.Length>0||misses==2)return frame;
                }catch(OcrSampleException){if(misses==2)throw;}
            }
        }
        internal static bool SameCaptureSource(IntPtr window,Rectangle bounds,bool background,IntPtr previousWindow,Rectangle previousBounds,bool previousBackground){
            return window==previousWindow&&bounds==previousBounds&&background==previousBackground;
        }
        static Bitmap CaptureScreen(Rectangle bounds){
            var image=new Bitmap(bounds.Width,bounds.Height);
            try{using(var graphics=Graphics.FromImage(image))graphics.CopyFromScreen(bounds.Location,Point.Empty,bounds.Size);return image;}
            catch{image.Dispose();throw;}
        }
        static byte[] RawPixels(Bitmap image){
            var data=image.LockBits(new Rectangle(0,0,image.Width,image.Height),ImageLockMode.ReadOnly,PixelFormat.Format32bppArgb);
            try{
                int stride=Math.Abs(data.Stride);
                var bytes=new byte[stride*image.Height];
                Marshal.Copy(data.Scan0,bytes,0,bytes.Length);
                return bytes;
            }finally{image.UnlockBits(data);}
        }
        static bool SameBytes(byte[] a,byte[] b){
            if(ReferenceEquals(a,b))return true;
            if(a==null||b==null||a.Length!=b.Length)return false;
            int len=a.Length;
            for(int i=0;i<len;i++)if(a[i]!=b[i])return false;
            return true;
        }
        async Task<OcrFrame> ObserveCore(IntPtr window,CancellationToken token,Rectangle? region,int expectedProcess,bool fresh,int model){
            var elapsed=Stopwatch.StartNew();
            bool background=expectedProcess>0;
            Action requireTarget=()=>{if(background)BackgroundCapture.RequireTarget(window,expectedProcess);else NativeDesktop.RequireForeground(window);};
            token.ThrowIfCancellationRequested();requireTarget();await Start(token);requireTarget();
            Rectangle bounds=NativeDesktop.Bounds(window);string imagePath=Path.Combine(sessionFolder,"frame.png");
            Rectangle scan=region.HasValue?Rectangle.Intersect(new Rectangle(Point.Empty,bounds.Size),region.Value):new Rectangle(Point.Empty,bounds.Size);
            if(scan.Width<1||scan.Height<1)throw new InvalidOperationException("OCR 局部范围无效。");
            byte[] pixels;bool sameFrame;
            var cacheKey=Tuple.Create(scan,model);
            using(var image=background?await BackgroundCapture.Capture(window,expectedProcess,token):CaptureScreen(bounds)){
                requireTarget();
                if(NativeDesktop.Bounds(window)!=bounds)throw new OcrSampleException("OCR 截图期间窗口位置或尺寸已变化，请重试。");
                pixels=RawPixels(image);
                sameFrame=SameCaptureSource(window,bounds,background,lastWindow,lastBounds,lastBackground)&&SameBytes(pixels,lastPixels);
                OcrWord[] cachedWords;
                if(!fresh&&sameFrame&&cachedRegions.TryGetValue(cacheKey,out cachedWords)){
                    if(!File.Exists(imagePath))image.Save(imagePath,ImageFormat.Png);
                    File.AppendAllText(Path.Combine(sessionFolder,"ocr-timing.log"),"cache "+elapsed.ElapsedMilliseconds+"ms"+Environment.NewLine);
                    return new OcrFrame{Window=window,Bounds=bounds,Words=cachedWords,SnapshotFile=imagePath,Background=background};
                }
                if(!sameFrame||!File.Exists(imagePath))image.Save(imagePath,ImageFormat.Png);
            }
            string recognitionPath=imagePath;int magnification=region.HasValue?2:1;
            if(region.HasValue){recognitionPath=Path.Combine(sessionFolder,"ocr-region.png");SaveDetailImage(imagePath,recognitionPath,scan);}
            byte[] request=Encoding.UTF8.GetBytes(json.Serialize(new{image=recognitionPath,model=model})+"\n");
            await process.StandardInput.BaseStream.WriteAsync(request,0,request.Length,token);await process.StandardInput.BaseStream.FlushAsync(token);
            var reply=json.Deserialize<OcrReply>(await Read(token));
            token.ThrowIfCancellationRequested();
            if(!reply.ok)throw new OcrSampleException("本地 OCR v"+model+" 读取失败："+reply.error);
            requireTarget();
            if(NativeDesktop.Bounds(window)!=bounds)throw new OcrSampleException("OCR 识别期间窗口位置或尺寸已变化，请重试。");
            counter++;
            var words=reply.items??new OcrWord[0];
            MapWords(words,scan,magnification);
            if(!sameFrame)cachedRegions.Clear();
            lastPixels=pixels;lastWindow=window;lastBounds=bounds;lastBackground=background;cachedRegions[cacheKey]=words;
            File.AppendAllText(Path.Combine(sessionFolder,"ocr-timing.log"),"ocr v"+model+" "+elapsed.ElapsedMilliseconds+"ms"+Environment.NewLine);
            File.WriteAllText(Path.Combine(sessionFolder,"last-ocr.json"),json.Serialize(new{step=counter,model=model,items=words}),new UTF8Encoding(false));
            return new OcrFrame{Window=window,Bounds=bounds,Words=words,SnapshotFile=imagePath,Background=background};
        }
        internal async Task<OcrWord[]> RecognizeBitmapAsync(Bitmap image,CancellationToken token,int model=6){
            if(image==null)throw new ArgumentNullException("image");
            if(model!=5&&model!=6)model=6;
            await callGate.WaitAsync(token).ConfigureAwait(false);
            try{
                token.ThrowIfCancellationRequested();
                await Start(token,model).ConfigureAwait(false);
                string encoded;
                using(var ms=new MemoryStream()){
                    image.Save(ms,ImageFormat.Png);
                    encoded=Convert.ToBase64String(ms.GetBuffer(),0,checked((int)ms.Length));
                }
                string payload=json.Serialize(new{image_base64=encoded,model=model})+"\n";
                byte[] request=Encoding.UTF8.GetBytes(payload);
                await process.StandardInput.BaseStream.WriteAsync(request,0,request.Length,token).ConfigureAwait(false);
                await process.StandardInput.BaseStream.FlushAsync(token).ConfigureAwait(false);
                var reply=json.Deserialize<OcrReply>(await Read(token).ConfigureAwait(false));
                token.ThrowIfCancellationRequested();
                if(reply==null||!reply.ok)throw new OcrSampleException("本地 OCR v"+model+" 读取失败："+(reply==null?"空响应":reply.error));
                return reply.items??new OcrWord[0];
            }finally{
                callGate.Release();
            }
        }
        void StopWorker(){
            if(process==null)return;
            try{if(!process.HasExited){try{process.StandardInput.WriteLine("{\"action\":\"exit\"}");process.StandardInput.Flush();}catch{}if(!process.WaitForExit(200))process.Kill();}}
            catch(InvalidOperationException){}finally{process.Dispose();process=null;lastPixels=null;cachedRegions.Clear();}
        }
        public void Dispose(){if(disposed)return;disposed=true;StopWorker();callGate.Dispose();}
    }
}
