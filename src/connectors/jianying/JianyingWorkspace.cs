using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace Xiaolu.Jianying {
    internal sealed class JianyingWorkspace:ISubtitleWorkspace,IDisposable {
        readonly LocalOcr ocr;readonly Action<string> report;readonly string profile;readonly bool backgroundRecognition;
        internal bool RecognitionCanLeaveForeground { get; private set; }
        internal Func<CancellationToken,Task> ResumeObservation;
        DesktopWindow editor;string draftToken,currentMedia;bool empty=true;readonly string session;JianyingShortcuts shortcuts;
        internal JianyingWorkspace(string runtime,string logFolder,string shortcutProfile,Action<string> progress,bool backgroundRecognition=false){session=logFolder;profile=shortcutProfile;report=progress;this.backgroundRecognition=backgroundRecognition;ocr=new LocalOcr(runtime,logFolder);}
        void Log(string text){Directory.CreateDirectory(session);File.AppendAllText(Path.Combine(session,"automation.log"),DateTime.Now.ToString("O")+" "+text+Environment.NewLine,new UTF8Encoding(false));report(text);}
        static async Task Pause(int milliseconds,CancellationToken token){await Task.Delay(milliseconds,token);}
        async Task<OcrFrame> Main(CancellationToken token){return await ocr.Observe(editor.Handle,token);}
        internal static async Task<T> RetryObservation<T>(Func<bool,Task<T>> observe,Action<string> progress,Func<CancellationToken,Task> resume,CancellationToken token,int delayMilliseconds=250){
            const int retries=3;
            bool fresh=false;
            for(int attempt=0;;attempt++){
                token.ThrowIfCancellationRequested();
                string failure;
                try{
                    var result=await observe(fresh);token.ThrowIfCancellationRequested();return result;
                }catch(OcrSampleException error){
                    if(attempt==retries&&resume==null)throw;
                    failure=error.Message;
                }
                token.ThrowIfCancellationRequested();fresh=true;
                if(attempt<retries){
                    progress(failure+" 正在自动重试 "+(attempt+1)+" / "+retries);
                    await Pause(delayMilliseconds<<attempt,token);continue;
                }
                progress(failure+" 请点「重试」后回到原剪映窗口。");
                await resume(token);attempt=-1;
            }
        }
        async Task AwaitObservationRetry(IntPtr window,CancellationToken token){
            await ResumeObservation(token);
            Log("等待回到原剪映窗口，再重新核对画面");
            while(NativeDesktop.GetForegroundWindow()!=window){
                token.ThrowIfCancellationRequested();NativeDesktop.CheckEscape();
                if(NativeDesktop.ProcessId(window)!=editor.ProcessId)throw new InvalidOperationException("原剪映窗口已关闭。");
                await Pause(100,token);
            }
            token.ThrowIfCancellationRequested();NativeDesktop.RequireForeground(window);
        }
        Task<T> VerifyObservation<T>(IntPtr window,Func<bool,Task<T>> observe,CancellationToken token){
            Func<CancellationToken,Task> resume=null;
            if(ResumeObservation!=null)resume=retryToken=>AwaitObservationRetry(window,retryToken);
            return RetryObservation(observe,Log,resume,token);
        }
        Task<OcrFrame> VerifyFrame(IntPtr window,Action<OcrFrame> verify,CancellationToken token){
            return VerifyObservation(window,async fresh=>{var frame=await ocr.Observe(window,token,fresh:fresh);verify(frame);return frame;},token);
        }
        async Task<OcrFrame> WaitMain(Func<OcrFrame,bool> ready,string step,CancellationToken token){
            Log(step);DateTime end=DateTime.UtcNow.AddSeconds(12);
            do{var frame=await Main(token);if(ready(frame))return frame;await Pause(150,token);}while(DateTime.UtcNow<end);
            throw new TimeoutException(step+"超时，当前界面未就绪。");
        }
        async Task ClickText(IntPtr window,string text,Rectangle? region,CancellationToken token,bool contains=false){var frame=await ocr.Observe(window,token);NativeDesktop.Click(frame,frame.Need(text,region,contains));await Pause(220,token);}
        void Shortcut(IntPtr window,string action){
            if(shortcuts==null)shortcuts=JianyingShortcuts.Read(JianyingShortcuts.DefaultRoot,profile);
            shortcuts.CheckUnchanged();string shortcut;if(!shortcuts.Bindings.TryGetValue(action,out shortcut))throw new InvalidOperationException("当前方案未绑定操作："+action);SendShortcut(window,shortcut);
        }
        internal sealed class ShortcutBinding { internal ushort Key;internal ushort[] Modifiers; }
        internal static ShortcutBinding ParseShortcut(string text){
            string[] parts=text.Split('+');var modifiers=new List<ushort>();ushort key=0;
            foreach(string part in parts){
                string value=part.Trim().ToUpperInvariant();int function;
                if(value=="CTRL")modifiers.Add(17);else if(value=="ALT")modifiers.Add(18);else if(value=="SHIFT")modifiers.Add(16);
                else if(key!=0)throw new InvalidOperationException("快捷键包含多个主键："+text);
                else if(value=="DEL"||value=="DELETE")key=46;else if(value=="BACKSPACE")key=8;else if(value=="RETURN"||value=="ENTER")key=13;
                else if(value=="SPACE")key=32;else if(value=="TAB")key=9;else if(value=="HOME")key=36;else if(value=="END")key=35;else if(value=="INSERT")key=45;
                else if(value=="LEFT")key=37;else if(value=="UP")key=38;else if(value=="RIGHT")key=39;else if(value=="DOWN")key=40;
                else if(value=="PAGEUP"||value=="PGUP")key=33;else if(value=="PAGEDOWN"||value=="PGDOWN")key=34;
                else if(value.StartsWith("F")&&Int32.TryParse(value.Substring(1),out function)&&function>=1&&function<=24)key=(ushort)(111+function);
                else if(value.Length==1&&((value[0]>='A'&&value[0]<='Z')||(value[0]>='0'&&value[0]<='9')))key=value[0];
                else throw new InvalidOperationException("暂不支持此快捷键绑定："+text);
            }
            if(key==0||modifiers.Distinct().Count()!=modifiers.Count)throw new InvalidOperationException("快捷键格式无效："+text);return new ShortcutBinding{Key=key,Modifiers=modifiers.ToArray()};
        }
        internal static void SendShortcut(IntPtr window,string text){var binding=ParseShortcut(text);NativeDesktop.Key(window,binding.Key,binding.Modifiers);}
        async Task<DesktopWindow> WaitWindow(Func<DesktopWindow,bool> matches,int seconds,CancellationToken token){
            DateTime end=DateTime.UtcNow.AddSeconds(seconds);
            while(DateTime.UtcNow<end){
                token.ThrowIfCancellationRequested();
                var windows=NativeDesktop.Windows(editor.ProcessId).Where(matches).ToArray();
                if(windows.Length>1)throw new InvalidOperationException("找到多个相同对话框，已停止。");
                if(windows.Length==1){await Pause(120,token);NativeDesktop.RequireForeground(windows[0].Handle);return windows[0];}
                await Pause(120,token);
            }
            throw new TimeoutException("等待剪映对话框超时。");
        }
        internal async Task Prepare(CancellationToken token){
            shortcuts=JianyingShortcuts.Read(JianyingShortcuts.DefaultRoot,profile);shortcuts.CheckUnchanged();
            Log("准备剪映窗口和本地 OCR");
            editor=NativeDesktop.FindEditor();NativeDesktop.Activate(editor.Handle);await Pause(500,token);NativeDesktop.RequireForeground(editor.Handle);
            await ocr.Start(token);var frame=await Main(token);
            if(backgroundRecognition){
                Log("检查剪映后台取图兼容性（尚未新建草稿）");
                var background=await ocr.ObserveBackground(editor.Handle,editor.ProcessId,token);
                if(!new[]{"开始创作","素材","文本","音频"}.Any(name=>frame.Has(name,null,true)&&background.Has(name,null,true)))
                    throw new InvalidOperationException("后台取图未能读到剪映主要界面，请关闭“识别时可切出”后重试。尚未新建批处理草稿。");
                NativeDesktop.RequireForeground(editor.Handle);
                Log("后台取图初检通过；仅识别等待阶段允许切出");
            }
            bool fromHome=frame.Has("开始创作",null,true),confirmedNew=fromHome;
            if(fromHome){
                NativeDesktop.Click(frame,frame.Need("开始创作",null,true));await Pause(5000,token);editor=NativeDesktop.FindEditor();
            }else {
                // Click a known editor tab before sending a shortcut; never type into the draft-name edit box.
                var tabWords=new[]{"素材","文本","音频"}.SelectMany(name=>frame.Match(name,frame.Area(0,0.035,0.45,0.08))).ToArray();
                if(tabWords.Length==0)throw new InvalidOperationException("未找到编辑器功能栏。");
                NativeDesktop.Click(frame,new Point(tabWords[0].Center.X,tabWords[0].Center.Y-(int)(16*NativeDesktop.Scale(editor.Handle))));await Pause(600,token);
                Shortcut(editor.Handle,"newProject");await Pause(1800,token);editor=NativeDesktop.FindEditor();
            }
            IntPtr foreground=NativeDesktop.GetForegroundWindow();
            if(foreground!=editor.Handle&&NativeDesktop.ProcessId(foreground)==editor.ProcessId){
                var confirmation=await ocr.Observe(foreground,token);
                if(!confirmation.Has("新建草稿",null,true)||!confirmation.Has("自动保存",null,true))throw new InvalidOperationException("新建草稿时出现未识别的对话框，已停止。");
                NativeDesktop.Click(confirmation,confirmation.Need("确认"));confirmedNew=true;await Pause(1800,token);
            }
            if(!confirmedNew)throw new InvalidOperationException("未确认创建新草稿，未绑定或修改现有草稿。");
            Log("等待新草稿编辑器加载。");
            DateTime loadEnd=DateTime.UtcNow.AddSeconds(45);
            do {
                await Pause(700,token);editor=NativeDesktop.FindEditor();frame=await Main(token);
                if(EmptyTimeline(frame))break;
            }while(DateTime.UtcNow<loadEnd);
            if(!EmptyTimeline(frame))throw new InvalidOperationException("未确认新建的空白草稿，未继续导入或清空。");
            var titles=frame.Words.Where(w=>w.score>=0.6&&frame.Area(0.32,0,0.35,0.045).Contains(w.Center)).ToArray();
            DateTime titleEnd=DateTime.UtcNow.AddSeconds(15);
            while(titles.Length==0&&DateTime.UtcNow<titleEnd){await Pause(800,token);frame=await Main(token);titles=frame.Words.Where(w=>w.score>=0.6&&frame.Area(0.32,0,0.35,0.045).Contains(w.Center)).ToArray();}
            if(titles.Length!=1)throw new InvalidOperationException("未唯一定位草稿名，请关闭遮挡窗口后重试。");
            draftToken="7310"+DateTime.Now.ToString("MMddHHmmss");
            NativeDesktop.Click(frame,titles[0]);NativeDesktop.Key(editor.Handle,65,17);NativeDesktop.Text(editor.Handle,draftToken);NativeDesktop.Key(editor.Handle,13);await Pause(300,token);
            await CheckOwnedDraft(token);Log("已新建专用草稿："+draftToken);
        }
        static bool EmptyTimeline(OcrFrame frame){return frame.Has("素材拖",frame.Area(0,0.45,0.76,0.55),true)||frame.Has("开始你的大作",frame.Area(0,0.45,0.76,0.55),true);}
        public async Task CheckOwnedDraft(CancellationToken token){
            await VerifyObservation(editor.Handle,async fresh=>{
                var frame=await ocr.Observe(editor.Handle,token,fresh:fresh);
                if(String.IsNullOrEmpty(draftToken)||!frame.Has(draftToken,frame.Area(0.28,0,0.45,0.05),true))throw new InvalidOperationException("专用草稿名称校验失败，已停止，未操作其他项目。");
                if(empty){
                    if(!EmptyTimeline(frame))throw new InvalidOperationException("专用时间线不为空，未继续导入或清空。");
                    return frame;
                }
                if(HasMediaOnTimeline(frame,currentMedia))return frame;
                Log("整窗未读到素材名，放大核对时间线："+currentMedia);
                var detail=await ocr.Observe(editor.Handle,token,TimelineDetailArea(frame),fresh,timelineName:true);
                if(detail.Bounds!=frame.Bounds||!HasMediaOnTimeline(detail,currentMedia))throw new OcrSampleException("未能从时间线读回素材名“"+currentMedia+"”，未清理时间线。");
                return detail;
            },token);
        }
        internal static Rectangle TimelineDetailArea(OcrFrame frame){return frame.Area(0.035,0.45,0.40,0.53);}
        internal static bool HasMediaOnTimeline(OcrFrame frame,string media){
            if(String.IsNullOrEmpty(media))return false;
            // OCR may join the name and duration. Boundaries prevent 153.mp4 matching 53.mp4.
            string name=OcrFrame.Normal(media),wanted=Regex.Escape(name);
            if(name.EndsWith(".mp4",StringComparison.Ordinal))wanted=Regex.Escape(name.Substring(0,name.Length-4))+@"\.m[p\u03c1]4";
            return frame.Words.Any(w=>w.score>=0.5&&frame.Area(0,0.45,0.76,0.55).Contains(w.Center)&&Regex.IsMatch(OcrFrame.Normal(w.text),@"(?<![\p{L}\p{N}_.\-])"+wanted+@"(?=(?:\d{2}:\d{2}:\d{2}(?::\d{2})?)?(?![\p{L}\p{N}_.\-]))"));
        }
        static string FileText(string value){return Regex.Replace(OcrFrame.Normal(value),@"[._\-]","");}
        internal static Rectangle LibraryDetailArea(OcrFrame frame){return frame.Area(0.05,0.10,0.43,0.44);}
        internal static OcrWord[] MediaLibraryEntries(OcrFrame frame,string name){
            return frame.Words.Where(w=>w.score>=0.5&&LibraryDetailArea(frame).Contains(w.Center)&&FileText(w.text)==FileText(name)).ToArray();
        }
        async Task<OcrFrame> LibraryFrame(CancellationToken token){
            var bounds=NativeDesktop.Bounds(editor.Handle);
            return await ocr.Observe(editor.Handle,token,LibraryDetailArea(new OcrFrame{Bounds=bounds}));
        }
        async Task VerifyInput(IntPtr window,string expected,CancellationToken token){
            string actual="";DateTime end=DateTime.UtcNow.AddSeconds(3);
            do{await Pause(80,token);actual=NativeDesktop.FocusedText(window);if(String.Equals(actual,expected,StringComparison.OrdinalIgnoreCase))return;}while(DateTime.UtcNow<end);
            throw new InvalidOperationException("文件对话框输入未正确读回："+actual);
        }
        async Task SetDirectory(DesktopWindow dialog,string path,CancellationToken token){
            // Click the address bar: Alt+D can be intercepted by a global app hotkey.
            await Pause(600,token);NativeDesktop.RequireForeground(dialog.Handle);
            var address=await ocr.Observe(dialog.Handle,token);
            NativeDesktop.Click(address,new Point((int)(address.Bounds.Width*0.67),(int)(address.Bounds.Height*0.11)));await Pause(250,token);
            if(NativeDesktop.FocusedClass(dialog.Handle)!="Edit"){NativeDesktop.Key(dialog.Handle,76,17);await Pause(250,token);}
            if(NativeDesktop.FocusedClass(dialog.Handle)!="Edit")throw new InvalidOperationException("文件对话框地址栏未获得焦点。");
            NativeDesktop.Key(dialog.Handle,65,17);
            NativeDesktop.Text(dialog.Handle,path);
            await VerifyInput(dialog.Handle,path,token);
            NativeDesktop.Key(dialog.Handle,13);await Pause(500,token);
            // Read the navigated native address instead of OCR of a random folder name.
            DateTime deadline=DateTime.UtcNow.AddSeconds(5);string actual="";
            do{
                NativeDesktop.Key(dialog.Handle,76,17);await Pause(150,token);
                if(NativeDesktop.FocusedClass(dialog.Handle)!="Edit")throw new InvalidOperationException("无法读取文件对话框地址栏。");
                actual=NativeDesktop.FocusedText(dialog.Handle);
                bool matches=SameDirectory(actual,path);
                NativeDesktop.Key(dialog.Handle,13);
                if(matches){await Pause(200,token);Log("目录完整路径核对通过："+actual);return;}
                await Pause(350,token);
            }while(DateTime.UtcNow<deadline);
            throw new InvalidOperationException("文件对话框没有进入指定目录。实际路径："+actual);
        }
        internal static bool SameDirectory(string actual,string expected){
            if(String.IsNullOrWhiteSpace(actual)||String.IsNullOrWhiteSpace(expected)||!Path.IsPathRooted(actual)||!Path.IsPathRooted(expected))return false;
            try{return String.Equals(Path.GetFullPath(actual).TrimEnd('\\','/'),Path.GetFullPath(expected).TrimEnd('\\','/'),StringComparison.OrdinalIgnoreCase);}catch{return false;}
        }
        internal static bool CanRetryRecognitionFocus(int editorProcess,int activeProcess){return editorProcess>0&&editorProcess==activeProcess;}
        public async Task ImportSingle(SubtitleJob job,CancellationToken token){
            Log("定位素材页，准备导入："+Path.GetFileName(job.MediaPath));
            await CheckOwnedDraft(token);var frame=await Main(token);
            var materialTabs=frame.Match("素材",frame.Area(0,0.035,0.45,0.08));float scale=NativeDesktop.Scale(editor.Handle);
            Point materialPoint=materialTabs.Length==1?new Point(materialTabs[0].Center.X,materialTabs[0].Center.Y-(int)(16*scale)):new Point((int)(32*scale),(int)(52*scale));
            NativeDesktop.Click(frame,materialPoint);frame=await WaitMain(f=>f.Has("导入",f.Area(0,0.09,0.45,0.30),true),"等待素材导入页面",token);
            if(!frame.Has("导入",frame.Area(0,0.09,0.45,0.30),true))throw new InvalidOperationException("未确认已进入素材导入页面。");
            Shortcut(editor.Handle,"importMedia");
            var dialog=await WaitWindow(w=>w.ClassName=="#32770"&&w.Title.Contains("媒体"),10,token);
            await SetDirectory(dialog,Path.GetDirectoryName(job.MediaPath),token);
            Log("填写素材文件名并确认导入");
            var fileFrame=await ocr.Observe(dialog.Handle,token);NativeDesktop.Click(fileFrame,new Point((int)(fileFrame.Bounds.Width*0.46),(int)(fileFrame.Bounds.Height*0.884)));await Pause(150,token);
            if(NativeDesktop.FocusedClass(dialog.Handle)!="Edit")throw new InvalidOperationException("文件名输入框未获得焦点。");
            string name=Path.GetFileName(job.MediaPath);NativeDesktop.Key(dialog.Handle,65,17);NativeDesktop.Text(dialog.Handle,name);
            await VerifyInput(dialog.Handle,name,token);
            NativeDesktop.Key(dialog.Handle,13);await Pause(700,token);
            Log("等待素材出现在素材库");
            DateTime deadline=DateTime.UtcNow.AddSeconds(30);OcrWord label=null;
            while(DateTime.UtcNow<deadline){
                frame=await LibraryFrame(token);var matches=MediaLibraryEntries(frame,name);
                if(matches.Length>1)throw new InvalidOperationException("素材库中当前文件名重复，未添加时间线："+name);
                if(matches.Length==1){label=matches[0];break;}await Pause(300,token);
            }
            if(label==null)throw new InvalidOperationException("素材库中未唯一找到刚导入的素材。");
            // Hover the thumbnail, then locate its visible add icon by color and cross shape.
            Log("将素材加入专用时间线");
            NativeDesktop.Hover(frame,new Point(label.x+40,(int)(label.y-45*NativeDesktop.Scale(editor.Handle))));await Pause(200,token);
            frame=await LibraryFrame(token);var hovered=MediaLibraryEntries(frame,name);
            if(hovered.Length!=1)throw new InvalidOperationException("悬停后未唯一读回当前素材名，未添加时间线："+name);
            label=hovered[0];
            Point add=FindAddIcon(frame,label);NativeDesktop.Click(frame,add);await Pause(600,token);
            currentMedia=name;empty=false;await CheckOwnedDraft(token);Log("素材已加入专用时间线："+name);
        }
        internal static Point FindAddIcon(OcrFrame frame,OcrWord label){
            var points=new List<Point>();float scale=NativeDesktop.Scale(frame.Window);
            using(var image=new Bitmap(frame.SnapshotFile)){
                for(int y=Math.Max(8,label.y-(int)(45*scale));y<Math.Min(image.Height-8,label.y);y++)for(int x=Math.Max(8,label.x);x<Math.Min(image.Width-8,label.x+(int)(165*scale));x++){
                    Color center=image.GetPixel(x,y);if(center.R<180||center.G<180||center.B<180)continue;
                    int s=Math.Max(4,(int)(6*scale));Color a=image.GetPixel(x+s,y+s),b=image.GetPixel(x-s,y-s);
                    if(a.R<100&&a.G>130&&a.B>130&&b.R<100&&b.G>130&&b.B>130)points.Add(new Point(x,y));
                }
            }
            if(points.Count==0)throw new InvalidOperationException("未确认素材缩略图的添加按钮；当前布局不受支持。");
            int min=points.Min(p=>p.X),max=points.Max(p=>p.X);
            if(max-min>24*scale)throw new InvalidOperationException("素材添加按钮候选不唯一。");
            return new Point((int)points.Average(p=>p.X),(int)points.Average(p=>p.Y));
        }
        internal static OcrWord[] RecognitionEntries(OcrFrame frame,SubtitleMode mode,Rectangle region){
            string[] names=mode==SubtitleMode.Manuscript?new[]{"文稿匹配","文箱匹配"}:new[]{"智能字幕","智能字慕"};
            return names.SelectMany(name=>frame.Match(name,region)).ToArray();
        }
        async Task SubmitRecognitionOnce(IntPtr handle,string label,bool editorButton,CancellationToken token){
            OcrWord button=null;
            var frame=await VerifyFrame(handle,observed=>{
                if(RecognitionWait.Classify(observed,editor.Handle)==RecognitionWait.State.Pending)
                    throw new InvalidOperationException("剪映已显示正在识别或匹配，请先核对现有任务。");
                if(editorButton&&!observed.Has(draftToken,observed.Area(0.28,0,0.45,0.05),true))
                    throw new InvalidOperationException("专用草稿名称校验失败，未操作其他项目。");
                var region=editorButton?observed.Area(.08,.1,.62,.55):observed.Area(0,.45,1,.55);
                button=observed.Need(label,region);
            },token);
            NativeDesktop.Click(frame,button);
        }
        public async Task Recognize(SubtitleJob job,SubtitleMode mode,string manuscript,CancellationToken token){
            Log("打开文本与字幕模式");
            await CheckOwnedDraft(token);var frame=await VerifyFrame(editor.Handle,f=>{
                if(!f.Has(draftToken,f.Area(0.28,0,0.45,0.05),true))throw new InvalidOperationException("专用草稿名称校验失败，未操作其他项目。");
                f.Need("文本",f.Area(0,0.035,0.45,0.08));
            },token);
            var textTab=frame.Need("文本",frame.Area(0,0.035,0.45,0.08));
            NativeDesktop.Click(frame,new Point(textTab.Center.X,textTab.Center.Y-(int)(16*NativeDesktop.Scale(editor.Handle))));
            frame=await WaitMain(f=>RecognitionEntries(f,mode,new Rectangle(0,(int)(f.Bounds.Height*0.09),(int)(110*NativeDesktop.Scale(editor.Handle)),(int)(f.Bounds.Height*0.5))).Length>0||f.Has("智能文本",f.Area(0,0.09,0.12,0.5)),"等待字幕功能栏",token);
            var left=new Rectangle(0,(int)(frame.Bounds.Height*0.09),(int)(110*NativeDesktop.Scale(editor.Handle)),(int)(frame.Bounds.Height*0.5));
            string entry=mode==SubtitleMode.Manuscript?"文稿匹配":"智能字幕";
            DateTime textEnd=DateTime.UtcNow.AddSeconds(12);
            while(RecognitionEntries(frame,mode,left).Length==0&&!frame.Has("智能文本",left)&&DateTime.UtcNow<textEnd){await Pause(700,token);frame=await Main(token);}
            if(RecognitionEntries(frame,mode,left).Length==0){
                NativeDesktop.Click(frame,frame.Need("智能文本",left));frame=await WaitMain(f=>RecognitionEntries(f,mode,left).Length>0,"展开字幕模式",token);
            }
            var entries=RecognitionEntries(frame,mode,left);if(entries.Length!=1)throw new InvalidOperationException("字幕模式入口未唯一确认："+entry);
            NativeDesktop.Click(frame,entries[0]);
            if(mode==SubtitleMode.Manuscript){
                frame=await WaitMain(f=>f.Has("开始使用",f.Area(0.08,0.08,0.62,0.55)),"等待文稿匹配页面",token);
                NativeDesktop.Click(frame,frame.Need("开始使用",frame.Area(0.08,0.08,0.62,0.40)));
                Log("打开输入文稿窗口");
                var dialog=await WaitWindow(w=>w.Title=="输入文稿",10,token);var input=await WaitText(dialog.Handle,"在这里",token,true);
                var placeholder=input.Need("在这里",input.Area(0,0.05,1,0.25),true);NativeDesktop.Click(input,new Point(placeholder.x+12,placeholder.y+12));
                await ManuscriptInput.PasteAndVerify(dialog.Handle,manuscript,token,Log);
                Log("提交文稿匹配");
                await SubmitRecognitionOnce(dialog.Handle,"开始匹配",false,token);
            }else await SubmitRecognitionOnce(editor.Handle,"开始识别",true,token);
            RecognitionCanLeaveForeground=backgroundRecognition;
            try{
                Log((mode==SubtitleMode.Manuscript?"等待剪映文稿匹配":"等待剪映智能识别")+(backgroundRecognition?"；现在可切出，勿最小化或锁屏":""));
                await RecognitionWait.Run(ObserveRecognition,editor.Handle,RecognitionEditorIsForeground,async t=>{
                    RecognitionCanLeaveForeground=false;Log("字幕画面已确认，开始复核专用草稿；请保持剪映前台");await CheckOwnedDraft(t);
                },Log,
                    backgroundRecognition,mode==SubtitleMode.Manuscript?"文稿匹配":"智能识别",token,resume:ResumeObservation);
            }finally{RecognitionCanLeaveForeground=false;}
        }
        internal static DesktopWindow RecognitionWindow(DesktopWindow editor,IList<DesktopWindow> windows){
            var owned=windows.Where(w=>w.ProcessId==editor.ProcessId).ToArray();
            if(!owned.Any(w=>w.Handle==editor.Handle))throw new InvalidOperationException("原剪映编辑器已关闭，已停止后台等待。");
            var dialogs=owned.Where(w=>w.Handle!=editor.Handle).ToArray();
            if(dialogs.Length>1)throw new InvalidOperationException("识别期间出现多个剪映窗口，无法确定当前进度，请检查后重试。");
            return dialogs.Length==1?dialogs[0]:owned.Single(w=>w.Handle==editor.Handle);
        }
        bool RecognitionEditorIsForeground(){
            NativeDesktop.CheckEscape();
            BackgroundCapture.RequireTarget(editor.Handle,editor.ProcessId);
            return NativeDesktop.GetForegroundWindow()==editor.Handle;
        }
        async Task<OcrFrame> ObserveRecognition(CancellationToken token){
            NativeDesktop.CheckEscape();
            if(!backgroundRecognition){
                IntPtr active=NativeDesktop.GetForegroundWindow();
                if(NativeDesktop.ProcessId(active)!=editor.ProcessId)throw new InvalidOperationException("识别期间窗口焦点切换，已暂停。");
                try{return await ocr.Observe(active,token);}
                catch(ForegroundChangedException){
                    if(!CanRetryRecognitionFocus(editor.ProcessId,NativeDesktop.ProcessId(NativeDesktop.GetForegroundWindow())))throw;
                    Log("剪映识别窗口切换，重新读取当前进度");return null;
                }
            }
            BackgroundCapture.RequireTarget(editor.Handle,editor.ProcessId);
            var target=RecognitionWindow(editor,NativeDesktop.Windows(editor.ProcessId));
            try{
                // On return, use the visible current frame; background completion alone never authorizes export.
                if(NativeDesktop.GetForegroundWindow()==target.Handle)return await ocr.Observe(target.Handle,token);
                return await ocr.ObserveBackground(target.Handle,editor.ProcessId,token);
            }
            catch(ForegroundChangedException){return null;}
            catch(InvalidOperationException){
                // A progress dialog can close during capture; only that disappearance is retryable.
                if(target.Handle==editor.Handle||NativeDesktop.Windows(editor.ProcessId).Any(w=>w.Handle==target.Handle))throw;
                Log("剪映进度窗口已关闭，重新读取编辑器");return null;
            }
        }
        async Task<OcrFrame> ExportFrame(IntPtr window,CancellationToken token){return await ocr.Observe(window,token);}
        async Task<OcrFrame> WaitText(IntPtr window,string text,CancellationToken token,bool contains=false){
            DateTime end=DateTime.UtcNow.AddSeconds(15);OcrFrame frame;
            do{frame=await ocr.Observe(window,token);if(frame.Has(text,null,contains))return frame;await Pause(150,token);}while(DateTime.UtcNow<end);
            throw new InvalidOperationException("对话框未就绪："+text);
        }
        static async Task WriteExportTitle(OcrFrame frame,OcrWord title,string value,CancellationToken token){
            NativeDesktop.Click(frame,new Point((int)(frame.Bounds.Width*0.81),title.Center.Y));await Pause(120,token);
            NativeDesktop.Key(frame.Window,65,17);NativeDesktop.Text(frame.Window,value);await Pause(200,token);
            NativeDesktop.Key(frame.Window,9);await Pause(200,token);
        }
        public async Task ExportSrt(SubtitleJob job,string temporaryPath,CancellationToken token){
            Log("打开字幕导出窗口");
            await CheckOwnedDraft(token);var frame=await Main(token);
            Shortcut(editor.Handle,"exportVideo");
            var dialog=await WaitWindow(w=>w.Title.StartsWith("导出-",StringComparison.Ordinal),10,token);
            frame=await VerifyFrame(dialog.Handle,f=>f.Need("标题",f.Area(0.5,0.04,0.5,0.25)),token);
            var title=frame.Need("标题",frame.Area(0.5,0.04,0.5,0.25));
            string basename=Path.GetFileNameWithoutExtension(temporaryPath);
            await WriteExportTitle(frame,title,basename,token);
            int titleRewrites=0;
            await VerifyObservation(dialog.Handle,async fresh=>{
                var observed=await ocr.Observe(dialog.Handle,token,fresh:fresh);
                var titleLabel=observed.Need("标题",observed.Area(0.5,0.04,0.5,0.25));
                var nameArea=Rectangle.FromLTRB((int)(observed.Bounds.Width*0.68),titleLabel.y-4,observed.Bounds.Width,titleLabel.y+titleLabel.height+4);
                if(observed.Match(basename,nameArea).Length==1)return observed;
                if(titleRewrites<2&&observed.Match(draftToken,nameArea).Length==1){
                    titleRewrites++;Log("导出标题仍是草稿名，重新填写第 "+titleRewrites+" 次");
                    await WriteExportTitle(observed,titleLabel,basename,token);
                    observed=await ocr.Observe(dialog.Handle,token,fresh:true);
                    if(observed.Match(basename,nameArea).Length==1)return observed;
                }
                var detail=await ocr.Observe(dialog.Handle,token,nameArea,fresh);
                if(detail.Bounds==observed.Bounds&&detail.Match(basename,nameArea).Length==1)return detail;
                throw new OcrSampleException("导出文件名还未确认，尚未导出。请核对标题应为“"+basename+"”。");
            },token);
            frame=await VerifyFrame(dialog.Handle,f=>f.Need("导出至",f.Area(0.5,0.05,0.5,0.3)),token);
            var location=frame.Need("导出至",frame.Area(0.5,0.05,0.5,0.3));NativeDesktop.Click(frame,new Point((int)(frame.Bounds.Width*0.81),location.Center.Y));
            Log("设置字幕输出目录");
            var folder=await WaitWindow(w=>w.ClassName=="#32770"&&w.Title.Contains("导出路径"),10,token);
            await SetDirectory(folder,Path.GetDirectoryName(temporaryPath),token);var choice=await ocr.Observe(folder.Handle,token);
            NativeDesktop.Click(choice,choice.Need("选择文件夹",choice.Area(0.5,0.75,0.5,0.25)));await Pause(200,token);
            frame=await WaitText(dialog.Handle,"视频导出",token,true);Log("设置仅导出 SRT 字幕");frame=await EnsureCheckbox(dialog.Handle,"视频导出",false,token,frame);
            // Scroll the options pane only; no settings from the previous export are trusted.
            for(int i=0;i<5;i++){
                if(frame.Has("音频导出",null,true))frame=await EnsureCheckbox(dialog.Handle,"音频导出",false,token,frame);
                if(frame.Has("GIF导出",null,true))frame=await EnsureCheckbox(dialog.Handle,"GIF导出",false,token,frame);
                if(frame.Has("字幕导出",null,true))break;
                NativeDesktop.Wheel(frame,new Point((int)(frame.Bounds.Width*0.9),(int)(frame.Bounds.Height*0.75)),-480);await Pause(150,token);
                frame=await ExportFrame(dialog.Handle,token);
            }
            frame=await EnsureCheckbox(dialog.Handle,"字幕导出",true,token,frame);
            if(!frame.Has("SRT",frame.Area(0.6,0.3,0.4,0.6),true)){
                var format=frame.Need("格式",frame.Area(0.5,0.5,0.5,0.4));NativeDesktop.Click(frame,new Point((int)(frame.Bounds.Width*0.81),format.Center.Y));await Pause(100,token);
                frame=await ExportFrame(dialog.Handle,token);NativeDesktop.Click(frame,frame.Need("SRT",null,true));await Pause(100,token);
            }
            frame=await RetryObservation(async fresh=>{
                var verified=await ocr.Observe(dialog.Handle,token,fresh:fresh);
                if(!verified.Has("SRT",verified.Area(0.6,0.3,0.4,0.6),true))throw new OcrSampleException("未确认字幕格式为 SRT，尚未导出。");
                verified.Need("导出",verified.Area(0.5,0.88,0.5,0.12));return verified;
            },Log,null,token);
            Log("导出字幕，等待文件写入并校验");NativeDesktop.Click(frame,frame.Need("导出",frame.Area(0.5,0.88,0.5,0.12)));
            DateTime deadline=DateTime.UtcNow.AddSeconds(60);long last=-1;int stable=0;
            while(DateTime.UtcNow<deadline){
                await Pause(500,token);
                if(File.Exists(temporaryPath)){long size=new FileInfo(temporaryPath).Length;stable=size>0&&size==last?stable+1:0;last=size;if(stable>=2){SrtCheck.Validate(temporaryPath);break;}}
            }
            if(stable<2)throw new TimeoutException("没有找到有效的字幕导出文件。");
            // Close only a successful export's own completion window.
            var open=NativeDesktop.Windows(editor.ProcessId).Where(w=>w.Title.StartsWith("导出-",StringComparison.Ordinal)).ToArray();
            if(open.Length==1){frame=await ExportFrame(open[0].Handle,token);var finish=frame.Match("完成");if(finish.Length==1)NativeDesktop.Click(frame,finish[0]);else if(frame.Has("关闭"))NativeDesktop.Click(frame,frame.Need("关闭"));else throw new InvalidOperationException("字幕已导出，但完成窗口未关闭；请手动关闭后重试。");await Pause(200,token);}
            await CheckOwnedDraft(token);Log("SRT 已导出并校验");
        }
        async Task<OcrFrame> EnsureCheckbox(IntPtr window,string label,bool required,CancellationToken token,OcrFrame frame){
            var word=frame.Need(label,null,true);var box=FindCheckbox(frame,word);bool selected=box.Selected;
            if(selected==required)return frame;
            NativeDesktop.Click(frame,box.Center);await Pause(150,token);
            DateTime end=DateTime.UtcNow.AddSeconds(5);
            do{
                frame=await ExportFrame(window,token);
                var labels=frame.Match(label,null,true);
                if(labels.Length==1){
                    CheckboxLocation updated=null;try{updated=FindCheckbox(frame,labels[0]);}catch(InvalidOperationException){}
                    if(updated!=null&&updated.Selected==required)return frame;
                }
                await Pause(150,token);
            }while(DateTime.UtcNow<end);
            throw new InvalidOperationException("无法确认导出选项："+label+"，未继续导出。");
        }
        internal sealed class CheckboxLocation {internal Point Center;internal bool Selected;}
        internal static bool Checkbox(OcrFrame frame,OcrWord label){return FindCheckbox(frame,label).Selected;}
        static int CheckboxPixel(Color c){if(c.R<110&&c.G>120&&c.B>120)return 1;if(c.R>=55&&c.R<=180&&Math.Abs(c.R-c.G)<12&&Math.Abs(c.G-c.B)<12)return 2;return 0;}
        internal static CheckboxLocation FindCheckbox(OcrFrame frame,OcrWord label){
            float scale=NativeDesktop.Scale(frame.Window);var found=new List<CheckboxLocation>();
            using(var image=new Bitmap(frame.SnapshotFile)){
                // OCR can merge the checkbox into its text box (e.g. “✅视频导出”).
                // Search for an actual compact checkbox on either side of the text's left edge.
                var area=Rectangle.Intersect(new Rectangle(0,0,image.Width,image.Height),Rectangle.FromLTRB(label.x-(int)(26*scale),label.Center.Y-(int)(13*scale),label.x+(int)(19*scale),label.Center.Y+(int)(14*scale)));
                var visited=new bool[area.Width,area.Height];
                for(int y=area.Top;y<area.Bottom;y++)for(int x=area.Left;x<area.Right;x++){
                    if(visited[x-area.Left,y-area.Top])continue;int kind=CheckboxPixel(image.GetPixel(x,y));if(kind==0)continue;
                    var queue=new Queue<Point>();queue.Enqueue(new Point(x,y));visited[x-area.Left,y-area.Top]=true;
                    int minX=x,maxX=x,minY=y,maxY=y,count=0;
                    while(queue.Count>0){var p=queue.Dequeue();count++;minX=Math.Min(minX,p.X);maxX=Math.Max(maxX,p.X);minY=Math.Min(minY,p.Y);maxY=Math.Max(maxY,p.Y);
                        foreach(var n in new[]{new Point(p.X-1,p.Y),new Point(p.X+1,p.Y),new Point(p.X,p.Y-1),new Point(p.X,p.Y+1)}){
                            if(!area.Contains(n)||visited[n.X-area.Left,n.Y-area.Top]||CheckboxPixel(image.GetPixel(n.X,n.Y))!=kind)continue;
                            visited[n.X-area.Left,n.Y-area.Top]=true;queue.Enqueue(n);
                        }
                    }
                    int width=maxX-minX+1,height=maxY-minY+1;
                    if(width<8*scale||height<8*scale||width>22*scale||height>22*scale||Math.Abs(width-height)>4*scale||count<width*height*.4||Math.Abs((minY+maxY)/2-label.Center.Y)>8*scale)continue;
                    found.Add(new CheckboxLocation{Center=new Point((minX+maxX)/2,(minY+maxY)/2),Selected=kind==1});
                }
            }
            if(found.Count!=1)throw new InvalidOperationException("导出勾选框未唯一确认："+label.text+"（"+found.Count+"处），未继续导出。");
            return found[0];
        }
        internal static async Task WaitForEmptyTimeline(Func<Task<OcrFrame>> observe,string ownedDraft,Action<string> progress,CancellationToken token,int timeoutMilliseconds=15000){
            DateTime started=DateTime.UtcNow,end=started.AddMilliseconds(timeoutMilliseconds);int stable=0;
            do{
                token.ThrowIfCancellationRequested();var frame=await observe();
                if(String.IsNullOrEmpty(ownedDraft)||!frame.Has(ownedDraft,frame.Area(0.28,0,0.45,0.05),true))
                    throw new InvalidOperationException("清理期间专用草稿名称校验失败，未处理下一条。");
                stable=EmptyTimeline(frame)?stable+1:0;
                if(stable>=2)return;
                progress("等待剪映刷新空时间线（已等待 "+(int)(DateTime.UtcNow-started).TotalSeconds+" 秒，不重复删除）");
                await Pause(200,token);
            }while(DateTime.UtcNow<end);
            throw new InvalidOperationException("等待15秒仍未确认时间线已清空，已保存字幕保留，未处理下一条。");
        }
        public async Task ClearOwnedTimeline(CancellationToken token){
            Log("清理专用时间线，准备下一条素材");
            await CheckOwnedDraft(token);var frame=await Main(token);
            NativeDesktop.Click(frame,new Point((int)(frame.Bounds.Width*0.3),(int)(frame.Bounds.Height*0.91)));
            Shortcut(editor.Handle,"selectAll");await Pause(150,token);Shortcut(editor.Handle,"del");
            await WaitForEmptyTimeline(()=>Main(token),draftToken,Log,token);
            empty=true;currentMedia=null;await CheckOwnedDraft(token);Log("专用时间线已清空");
        }
        public void Dispose(){ocr.Dispose();}
    }
}
