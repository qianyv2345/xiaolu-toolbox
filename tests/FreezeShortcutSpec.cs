using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Windows.Forms;
using System.Threading;
using System.Threading.Tasks;
using Xiaolu.Desktop;
using Xiaolu.Jianying;
using ComIDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;

internal static class FreezeShortcutSpec {
    static int checks;static void Check(bool value,string message){checks++;if(!value)throw new Exception(message);}
    static void Reject(Action action){try{action();}catch(Exception){checks++;return;}throw new Exception("Expected rejection");}
    static void U(Stream stream,uint value){stream.WriteByte((byte)(value>>24));stream.WriteByte((byte)(value>>16));stream.WriteByte((byte)(value>>8));stream.WriteByte((byte)value);}
    static void Block(Stream stream,byte[] bytes){U(stream,(uint)bytes.Length);stream.Write(bytes,0,bytes.Length);}static void S(Stream stream,string text){Block(stream,Encoding.BigEndianUnicode.GetBytes(text));}
    static void WriteResolve(string directory,uint freeze,bool template=false){
        Directory.CreateDirectory(directory);File.WriteAllText(Path.Combine(directory,"config.user.xml"),"<Config><KeyboardMappings>-1</KeyboardMappings><CustomKeyboardPreset>我的方案</CustomKeyboardPreset></Config>");
        using(var scheme=new MemoryStream())using(var all=new MemoryStream()){
            var actions=template?ResolveShortcuts.Actions.Concat(ResolveShortcuts.TemplateActions).ToArray():ResolveShortcuts.Actions;
            U(scheme,1);U(scheme,(uint)actions.Length);
            foreach(string action in actions){
                S(scheme,action);U(scheme,1);U(scheme,1);
                U(scheme,action=="clipFreezeFrame"?freeze:action=="editSelectAll"?0x04000041u:0x04000043u);
            }
            U(all,1);U(all,1);S(all,"我的方案");Block(all,scheme.ToArray());File.WriteAllText(Path.Combine(directory,"keyboard.preset.xml"),"<Root><PresetListBA>"+BitConverter.ToString(all.ToArray()).Replace("-","")+"</PresetListBA></Root>");
        }
    }
    static IEnumerable<Control> Descendants(Control root){foreach(Control c in root.Controls){yield return c;foreach(var child in Descendants(c))yield return child;}}
    static DesktopWindow Window(int handle,string title,int pid=123){return new DesktopWindow{Handle=new IntPtr(handle),Title=title,ProcessId=pid,ClassName="Qt5152QWindowIcon",Bounds=new Rectangle(handle==2?1920:0,0,1920,1040)};}
    static void CheckBusyWait(){
        long clock=0;int probes=0,reports=0,checksCalled=0;Func<int,Task> delay=ms=>{clock+=ms;return Task.FromResult(0);};
        Func<ResolveInputState> ready=()=>{probes++;return clock<750?ResolveInputState.Busy:ResolveInputState.Ready;};
        bool waited=ResolveBusyWait.Ready(ready,()=>checksCalled++,s=>reports++,CancellationToken.None,()=>clock,delay).GetAwaiter().GetResult();
        Check(waited&&clock>=900&&reports==1&&checksCalled==probes,"backup pauses until target remains stable, without sending any input");
        clock=0;probes=0;Check(!ResolveBusyWait.Ready(()=>{probes++;return ResolveInputState.Ready;},()=>{},s=>{},CancellationToken.None,()=>clock,delay).GetAwaiter().GetResult()&&clock==0&&probes==1,"normal path has no polling delay");
        clock=0;Reject(()=>ResolveBusyWait.Ready(()=>clock<150?ResolveInputState.Busy:ResolveInputState.Outside,()=>{},s=>{},CancellationToken.None,()=>clock,delay).GetAwaiter().GetResult());Check(clock==150,"switching to another application aborts during backup wait");
        clock=0;Reject(()=>ResolveBusyWait.Ready(()=>ResolveInputState.Closed,()=>{},s=>{},CancellationToken.None,()=>clock,delay).GetAwaiter().GetResult());Check(clock==0,"closed workspace aborts immediately");
        clock=0;Reject(()=>ResolveBusyWait.Ready(()=>ResolveInputState.Busy,()=>{},s=>{},CancellationToken.None,()=>clock,delay,300).GetAwaiter().GetResult());Check(clock==300,"busy timeout is bounded");
        clock=0;using(var cancellation=new CancellationTokenSource()){
            Reject(()=>ResolveBusyWait.Ready(()=>ResolveInputState.Busy,()=>{if(clock>=150)cancellation.Cancel();},s=>{},cancellation.Token,()=>clock,delay).GetAwaiter().GetResult());Check(clock<=225,"stop remains effective during wait");
        }
        clock=0;Reject(()=>ResolveBusyWait.Ready(()=>ResolveInputState.Busy,()=>{if(clock>=75)throw new InvalidOperationException("keys changed");},s=>{},CancellationToken.None,()=>clock,delay).GetAwaiter().GetResult());Check(clock==75,"shortcut changes are checked while paused");
        clock=0;ResolveBusyWait.Ready(()=>clock<150||(clock>=225&&clock<450)?ResolveInputState.Busy:ResolveInputState.Ready,()=>{},s=>{},CancellationToken.None,()=>clock,delay).GetAwaiter().GetResult();Check(clock>=600,"brief focus return does not resume between backup windows");
    }
    static void CheckWorkspace(bool observeResolve){
        CheckBusyWait();
        var main=Window(1,"DaVinci Resolve Studio - 测试项目");var second=Window(2,"Resolve");var dialog=Window(3,"修改片段时长");
        var single=ResolveWorkspaceWindows.FromWindows(new[]{main},main.Handle,false);Check(single.Initial==main&&single.Windows.Length==1,"single screen unchanged");
        var dual=ResolveWorkspaceWindows.FromWindows(new[]{main,second},second.Handle,false);Check(dual.Initial==second&&dual.Windows.Length==2,"dual screen starts on selected secondary window");Check(dual.Foreground(main.Handle)==main&&dual.Foreground(second.Handle)==second,"focus may move between workspace screens");
        Check(ResolveWorkspaceWindows.FromWindows(new[]{main,second},main.Handle,false).Initial==main,"dual screen starts on main");
        Check(ResolveWorkspaceWindows.FromWindows(new[]{main,second},new IntPtr(99),true).Initial==main,"manual invocation chooses named project window");
        Reject(()=>ResolveWorkspaceWindows.FromWindows(new[]{main,second},new IntPtr(99),false));Reject(()=>dual.Foreground(dialog.Handle));Reject(()=>dual.Foreground(new IntPtr(99)));
        Reject(()=>ResolveWorkspaceWindows.FromWindows(new[]{main,second,dialog},dialog.Handle,true));
        Check(ResolveWorkspaceWindows.FromWindows(new[]{main,second,dialog},dialog.Handle,false,true).Initial==main,"busy initialization discovers original workspace without accepting popup for input");
        Reject(()=>ResolveWorkspaceWindows.FromWindows(new[]{main,second},new IntPtr(99),false,true));
        Check(ResolveWorkspaceWindows.FromWindows(new[]{main,second,dialog},main.Handle,false).Windows.Length==2,"large same process popup never joins workspace");
        Reject(()=>ResolveWorkspaceWindows.FromWindows(new[]{main,Window(4,"DaVinci Resolve Studio - 第二实例",456)},main.Handle,false));
        Reject(()=>ResolveWorkspaceWindows.FromWindows(new DesktopWindow[0],main.Handle,false));Reject(()=>ResolveWorkspaceWindows.FromWindows(new[]{second},second.Handle,false));
        var unrelated=Window(5,"Resolve");unrelated.ClassName="#32770";Check(ResolveWorkspaceWindows.FromWindows(new[]{main,unrelated},main.Handle,false).Windows.Length==1,"title alone does not authorize unrelated window");
        second.Bounds=new Rectangle(-1920,-100,1920,1080);Check(ResolveWorkspaceWindows.FromWindows(new[]{main,second},second.Handle,false).Initial==second,"negative monitor coordinates supported");
        if(!observeResolve)return;
        var actual=NativeDesktop.Windows().Where(w=>{try{using(var p=System.Diagnostics.Process.GetProcessById(w.ProcessId))return p.ProcessName=="Resolve";}catch{return false;}}).ToArray();
        if(actual.Length>0){var observed=ResolveWorkspaceWindows.FromWindows(actual,IntPtr.Zero,true);Console.WriteLine("Read-only Resolve workspace windows: "+observed.Windows.Length);Check(observed.Windows.Length>=1,"actual workspace enumerated without activation or keys");}
    }
    static void CheckDurationRecovery(){
        var oldDialog=Window(301,"修改片段时长");var newDialog=Window(302,"修改片段时长");
        int finds=0,opens=0,fills=0,submits=0,guards=0;
        ResolveDurationRecovery.Run(()=>Task.FromResult(++finds==1?null:newDialog),()=>{opens++;guards++;return Task.FromResult(0);},d=>{Check(d==newDialog,"reacquired popup replaces lost handle");fills++;submits++;return Task.FromResult(0);},()=>{},message=>{}).GetAwaiter().GetResult();
        Check(opens==1&&fills==1&&submits==1&&guards==1,"missing duration popup reopens with a guard and submits once");
        finds=opens=fills=submits=0;
        ResolveDurationRecovery.Run(()=>Task.FromResult(++finds==1?oldDialog:finds==2?null:newDialog),()=>{opens++;return Task.FromResult(0);},d=>{fills++;if(d==oldDialog)throw new DurationDialogLostException();submits++;return Task.FromResult(0);},()=>{},message=>{}).GetAwaiter().GetResult();
        Check(opens==1&&fills==2&&submits==1,"autosave during OCR/input reopens and refills without repeating submission");
        finds=opens=fills=submits=0;
        ResolveDurationRecovery.Run(()=>Task.FromResult(++finds==1?oldDialog:newDialog),()=>{opens++;return Task.FromResult(0);},d=>{fills++;if(d==oldDialog)throw new DurationDialogLostException();submits++;return Task.FromResult(0);},()=>{},message=>{}).GetAwaiter().GetResult();
        Check(opens==0&&fills==2&&submits==1,"popup restored with a new handle is reused without another open key");
        opens=fills=submits=0;
        Reject(()=>ResolveDurationRecovery.Run(()=>Task.FromResult((DesktopWindow)null),()=>{opens++;throw new InvalidOperationException("copy changed");},d=>{fills++;return Task.FromResult(0);},()=>{},message=>{}).GetAwaiter().GetResult());
        Check(opens==1&&fills==0,"failed copy/project check blocks reopening and editing");
        opens=0;
        Reject(()=>ResolveDurationRecovery.Run(()=>Task.FromResult(oldDialog),()=>{opens++;return Task.FromResult(0);},d=>{submits++;throw new InvalidOperationException("submission outcome unknown");},()=>{},message=>{}).GetAwaiter().GetResult());
        Check(submits==1&&opens==0,"possibly sent Change click is never retried or reopened");
        Reject(()=>ResolveDurationRecovery.Run(()=>Task.FromResult(oldDialog),()=>Task.FromResult(0),d=>{throw new ForegroundChangedException("other app",999);},()=>{},message=>{}).GetAwaiter().GetResult());
        opens=0;
        Reject(()=>ResolveDurationRecovery.Run(()=>Task.FromResult((DesktopWindow)null),()=>{opens++;return Task.FromResult(0);},d=>Task.FromResult(0),()=>{},message=>{}).GetAwaiter().GetResult());
        Check(opens==8,"continuously missing popup has a bounded retry limit");
        opens=0;
        Reject(()=>ResolveDurationRecovery.Run(()=>Task.FromResult((DesktopWindow)null),()=>{opens++;return Task.FromResult(0);},d=>Task.FromResult(0),()=>{throw new OperationCanceledException();},message=>{}).GetAwaiter().GetResult());
        Check(opens==0,"Esc/stop cancels before any reopen");
    }
    [ComVisible(true)]
    sealed class UnsafeClipboardFixture : ComIDataObject {
        sealed class Enumerator : IEnumFORMATETC {
            readonly FORMATETC[] items={
                new FORMATETC{cfFormat=14,dwAspect=DVASPECT.DVASPECT_CONTENT,lindex=-1,tymed=TYMED.TYMED_ENHMF|TYMED.TYMED_ISTREAM},
                new FORMATETC{cfFormat=unchecked((short)(ushort)DataFormats.GetFormat("StreamOnlyTestFormat").Id),dwAspect=DVASPECT.DVASPECT_CONTENT,lindex=-1,tymed=TYMED.TYMED_ISTREAM},
                new FORMATETC{cfFormat=unchecked((short)(ushort)DataFormats.GetFormat("MismatchedTymedHandle").Id),dwAspect=DVASPECT.DVASPECT_CONTENT,lindex=-1,tymed=TYMED.TYMED_HGLOBAL|TYMED.TYMED_ISTREAM},
                new FORMATETC{cfFormat=13,dwAspect=DVASPECT.DVASPECT_CONTENT,lindex=-1,tymed=TYMED.TYMED_HGLOBAL}
            };
            int index;
            public void Clone(out IEnumFORMATETC newEnum){newEnum=new Enumerator();}
            public int Next(int celt,FORMATETC[] rgelt,int[] pceltFetched){
                if(index<items.Length&&celt>0){rgelt[0]=items[index++];if(pceltFetched!=null)pceltFetched[0]=1;return 0;}
                if(pceltFetched!=null)pceltFetched[0]=0;return 1;
            }
            public int Reset(){index=0;return 0;}
            public int Skip(int celt){index+=celt;return 0;}
        }
        public int DAdvise(ref FORMATETC pFormatetc,ADVF advf,IAdviseSink adviseSink,out int connection){connection=0;return unchecked((int)0x80004001);}
        public void DUnadvise(int connection){}
        public int EnumDAdvise(out IEnumSTATDATA enumAdvise){enumAdvise=null;return unchecked((int)0x80004001);}
        public IEnumFORMATETC EnumFormatEtc(DATADIR direction){return new Enumerator();}
        public int GetCanonicalFormatEtc(ref FORMATETC formatIn,out FORMATETC formatOut){formatOut=formatIn;return 0x40130;}
        public void GetData(ref FORMATETC format,out STGMEDIUM medium){
            if(format.cfFormat==13){medium=new STGMEDIUM{tymed=TYMED.TYMED_HGLOBAL,unionmember=Marshal.StringToHGlobalUni("安全保留")};return;}
            // Non-IStream handle that crashes WinForms OleConverter.GetDataFromOleIStream.
            medium=new STGMEDIUM{tymed=TYMED.TYMED_ENHMF,unionmember=new IntPtr(unchecked((int)0x8146283f))};
        }
        public void GetDataHere(ref FORMATETC format,ref STGMEDIUM medium){}
        public int QueryGetData(ref FORMATETC format){return 0;}
        public void SetData(ref FORMATETC formatIn,ref STGMEDIUM medium,bool release){}
    }
    static void CheckClipboardSnapshotSafety(){
        Check(ManuscriptInput.SnapshotFromComDataObject(null)==null,"null COM data object returns null snapshot");
        var safeFromBad=ManuscriptInput.SnapshotFromComDataObject(new UnsafeClipboardFixture());
        Check(safeFromBad!=null&&Convert.ToString(safeFromBad.GetData(DataFormats.UnicodeText,false))=="安全保留","unsafe EnhancedMetafile/IStream handles do not crash and preserve valid text");
        Check(!safeFromBad.GetDataPresent("MismatchedTymedHandle",false)&&!safeFromBad.GetDataPresent("StreamOnlyTestFormat",false),"mismatched tymed and stream-only formats are skipped safely");
        var managed=new DataObject();
        managed.SetText("你好世界");
        managed.SetFileDropList(new System.Collections.Specialized.StringCollection{@"C:\test-clip\a.mp4"});
        managed.SetData("CustomBytes",false,new MemoryStream(new byte[]{1,2,3,4}));
        using(var bmp=new Bitmap(4,4)){
            managed.SetImage(bmp);
            var snap=ManuscriptInput.SnapshotFromComDataObject((ComIDataObject)managed);
            Check(snap!=null,"managed DataObject snapshot created");
            Check(Convert.ToString(snap.GetData(DataFormats.UnicodeText,false))=="你好世界","UnicodeText preserved");
            var files=snap.GetData(DataFormats.FileDrop,false) as string[];
            Check(files!=null&&files.Length==1&&files[0]==@"C:\test-clip\a.mp4","FileDrop preserved");
            var custom=snap.GetData("CustomBytes",false) as MemoryStream;
            Check(custom!=null&&custom.Length==4,"custom HGLOBAL stream preserved");
            var snapBmp=snap.GetData(DataFormats.Bitmap,false) as Bitmap;
            Check(snapBmp!=null&&snapBmp.Width==4&&snapBmp.Height==4,"GDI Bitmap cloned independently");
        }
    }
    [STAThread]static int Main(string[] args){try{
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);string folder=Path.GetFullPath("work/freeze-shortcut-tests");Directory.CreateDirectory(folder);
        CheckClipboardSnapshotSafety();
        CheckDurationRecovery();CheckWorkspace(args.Contains("--observe-resolve"));
        Check(ResolveFreezeWorkflow.ClipboardOwnership(42,42,999,123)==0,"Resolve internal clipboard need not change Windows clipboard or owner");
        Check(ResolveFreezeWorkflow.ClipboardOwnership(42,43,123,123)==43,"changed Resolve system clipboard can be restored");Reject(()=>ResolveFreezeWorkflow.ClipboardOwnership(42,43,999,123));
        var applyButton=new OcrWord{text="更改",score=.99};var applyFrame=new OcrFrame{Words=new[]{new OcrWord{text="更改片段时长",score=.99},new OcrWord{text="5秒",score=.99},applyButton}};
        Check(ResolveFreezeWorkflow.DurationApply(applyFrame)==applyButton,"submit exact Change button instead of focused five-second preset");Reject(()=>ResolveFreezeWorkflow.DurationApply(new OcrFrame{Words=new[]{applyButton,applyButton}}));Reject(()=>ResolveFreezeWorkflow.DurationApply(new OcrFrame{Words=new[]{new OcrWord{text="更改",score=.2}}}));
        Check(!ResolveShortcuts.Actions.Contains("editDeselectAll"),"unused deselect shortcut no longer triggers third-party screen capture");
        string resolve=Path.Combine(folder,"resolve");WriteResolve(resolve,0x30);var keys=ResolveShortcuts.Read(resolve);Check(keys.Name=="我的方案"&&keys.Need("clipFreezeFrame")==0x30,"Qt stream and active scheme");keys.CheckUnchanged();checks++;
        File.WriteAllText(Path.Combine(resolve,"config.user.xml"),"<Config><KeyboardMappings>-1</KeyboardMappings><CustomKeyboardPreset>我的方案</CustomKeyboardPreset><Other>changed</Other></Config>");keys.CheckUnchanged();checks++;
        string presetPath=Path.Combine(resolve,"keyboard.preset.xml");byte[] savedPreset=File.ReadAllBytes(presetPath);DateTime savedDate=File.GetLastWriteTimeUtc(presetPath);long savedLength=savedPreset.Length;
        WriteResolve(resolve,0x31);File.SetLastWriteTimeUtc(presetPath,savedDate);Check(new FileInfo(presetPath).Length==savedLength,"same-size shortcut rewrite fixture");Reject(keys.CheckUnchanged);
        File.WriteAllBytes(presetPath,savedPreset);keys.CheckUnchanged();checks++;keys.CheckUnchanged();checks++;
        WriteResolve(resolve,0x04000031);Reject(keys.CheckUnchanged);Check(ResolveShortcuts.ToKeys(0x06000041)==(Keys.Control|Keys.Shift|Keys.A),"Qt modifiers");Check(ResolveShortcuts.ToKeys(0x01000030)==Keys.F1,"function key");Check(ResolveShortcuts.ToKeys(0x10000031)==Keys.NumPad1,"numpad distinct");Reject(()=>ResolveShortcuts.ToKeys(0x20000041));
        File.WriteAllText(Path.Combine(resolve,"config.user.xml"),"<Config><KeyboardMappings>0</KeyboardMappings><CustomKeyboardPreset>我的方案</CustomKeyboardPreset></Config>");Reject(()=>ResolveShortcuts.Read(resolve));WriteResolve(resolve,0x30);
        File.WriteAllText(Path.Combine(resolve,"keyboard.preset.xml"),"<Root><PresetListBA>00000001</PresetListBA></Root>");Reject(()=>ResolveShortcuts.Read(resolve));
        string jy=Path.Combine(folder,"jianying");Directory.CreateDirectory(Path.Combine(jy,"Shortcut"));var sequence=new Dictionary<string,object>();foreach(string action in JianyingShortcuts.Actions)sequence[action]=new[]{"MouseLeft","Ctrl+I"};
        File.WriteAllText(Path.Combine(jy,"Shortcut","Custom9.json"),Data.Serialize(Data.Map("sequence",sequence)));File.WriteAllText(Path.Combine(jy,"keymapSettings"),"[General]\ncurrentKeymapIndex=3\n");var shortcuts=JianyingShortcuts.Read(jy,"Custom9");Check(shortcuts.Bindings.Count==5&&shortcuts.Bindings["del"]=="Ctrl+I","custom machine bindings");Check(JianyingShortcuts.Profiles(jy).SequenceEqual(new[]{"Custom9"}),"enumerate installed profiles");shortcuts.CheckUnchanged();checks++;
        File.WriteAllText(Path.Combine(jy,"keymapSettings"),"currentKeymapIndex=4\n");Reject(shortcuts.CheckUnchanged);Reject(()=>JianyingShortcuts.Read(jy,"../Custom9"));sequence["del"]=new[]{"MouseLeft"};File.WriteAllText(Path.Combine(jy,"Shortcut","Custom9.json"),Data.Serialize(Data.Map("sequence",sequence)));Reject(()=>JianyingShortcuts.Read(jy,"Custom9"));
        var field=new OcrWord{text="00:00:02:00",score=.99};Check(ResolveFreezeWorkflow.DurationField(new OcrFrame{Words=new[]{field}})==field,"duration OCR unique");Reject(()=>ResolveFreezeWorkflow.DurationField(new OcrFrame{Words=new[]{field,field}}));Reject(()=>ResolveFreezeWorkflow.DurationField(new OcrFrame{Words=new[]{new OcrWord{text="00:00:02:00",score=.4}}}));
        var bordered=new OcrWord{text="[00:00:07:09",score=.98};Check(ResolveFreezeWorkflow.DurationField(new OcrFrame{Words=new[]{bordered}})==bordered&&ResolveFreezeWorkflow.DurationValue(bordered.text)=="00:00:07:09","real focus-border OCR preserves exact timecode");
        Reject(()=>ResolveFreezeWorkflow.DurationField(new OcrFrame{Words=new[]{new OcrWord{text="00:00:7:09",score=.99}}}));
        var durationLabel=new OcrWord{text="时长",score=.99,x=64,y=106,width=32,height=19};
        var anchored=new OcrWord{text="00:01:11:08",score=.99,x=104,y=109,width=74,height=14};
        var background=new OcrWord{text="00:02:00:00",score=.99,x=184,y=6,width=62,height=14};
        Check(ResolveFreezeWorkflow.DurationField(new OcrFrame{Words=new[]{durationLabel,anchored,background}})==anchored,"real Qt popup excludes background timeline timecodes by duration label row");
        Reject(()=>ResolveFreezeWorkflow.DurationField(new OcrFrame{Words=new[]{durationLabel,background}}));
        Reject(()=>ResolveFreezeWorkflow.DurationField(new OcrFrame{Words=new[]{durationLabel,anchored,anchored,background}}));
        Check(ResolveFreezeWorkflow.PendingMessage("freeze_ready").Contains("冻结状态")&&ResolveFreezeWorkflow.PendingMessage("paste_ready").Contains("新增视频")&&ResolveFreezeWorkflow.PendingMessage("duration_ready").Contains("目标时长"),"timeouts identify the actual pending stage");
        Check(ResolveFreezeWorkflow.PendingMessage("move_track_ready").Contains("跨轨移动")&&ResolveFreezeWorkflow.PendingMessage("template_video_ready").Contains("模板视频层")&&ResolveFreezeWorkflow.PendingMessage("template_audio_ready").Contains("模板音效"),"template and move timeouts identify actual pending stage");
        Check(ResolveFreezeWorkflow.FormatFailure("轨道被占用",true,true,false,"定格画面",false).StartsWith("定格成功、模板未完成："),"partial failure clearly reports freeze succeeded and template incomplete");
        Check(ResolveFreezeWorkflow.FormatFailure("已按 Esc 停止",true,false,false,"片尾可能已生成副本",true).Contains("已写入内容：片尾可能已生成副本"),"cancellation after paste reports written state");
        Check(ResolveFreezeWorkflow.FormatFailure("未激活",false,false,false,"尚未修改时间线",false).Contains("尚未粘贴"),"pre-paste error reports no mutation");
        bool isolated = args.Contains("--fixture-only");
        string profileDirectory = isolated ? Path.Combine(folder,"fixture-profile") : ResolveShortcuts.DefaultDirectory;
        if (isolated) WriteResolve(profileDirectory, 0x30, true);
        var local = ResolveShortcuts.Read(profileDirectory);
        foreach(string action in ResolveShortcuts.Actions){local.Need(action);checks++;}
        Console.WriteLine(isolated ? "Isolated Resolve shortcut fixture" : "Read-only Resolve profile: "+local.Name+"; freeze="+local.Describe("clipFreezeFrame"));
        if (!isolated) foreach(string profile in JianyingShortcuts.Profiles(JianyingShortcuts.DefaultRoot))
            Check(JianyingShortcuts.Read(JianyingShortcuts.DefaultRoot,profile).Bindings.Count==5,"local Jianying scheme readable");
        Check(MainForm.FreezeSeconds(Data.Map())==2m,"new project defaults to two seconds");Check(MainForm.FreezeSeconds(Data.Map("freezeSeconds",3.5m))==3.5m,"per project custom seconds");Check(MainForm.FreezeSeconds(Data.Map("freezeSeconds",-1))==2m,"invalid saved seconds recover");
        MainForm.ValidateFreezeTrigger(Keys.Control|Keys.Alt|Keys.F,local);checks++;Reject(()=>MainForm.ValidateFreezeTrigger(Keys.Control|Keys.C,local));Reject(()=>MainForm.ValidateFreezeTrigger(Keys.A,local));MainForm.ValidateFreezeTrigger(Keys.None,local);checks++;
        if(local.HasBinding("editSelectAll"))Reject(()=>MainForm.ValidateFreezeTrigger(Keys.Control|Keys.A,local));
        Check(JianyingWorkspace.ParseShortcut(" Ctrl + F12 ").Key==123,"custom function key supported");Check(JianyingWorkspace.ParseShortcut("Alt+Home").Key==36,"custom navigation key supported");Reject(()=>JianyingWorkspace.ParseShortcut("F25"));
        Settings.Folder=Path.Combine(folder,"settings");Settings.FilePath=Path.Combine(Settings.Folder,"settings.json");
        // Backward compatibility: legacy settings file without template keys must load cleanly with safe defaults.
        Directory.CreateDirectory(Settings.Folder);
        File.WriteAllText(Settings.FilePath,"{\"theme\":\"浅樱粉\",\"freezeShortcut\":0,\"projects\":{\"legacy-proj\":{\"freezeSeconds\":4.0}}}",Encoding.UTF8);
        var legacyLoaded=Settings.Load();
        var legacyTpl=FreezeTemplateConfig.FromProject(legacyLoaded,"legacy-proj");
        Check(!legacyTpl.Enabled&&legacyTpl.VideoTrack==1&&legacyTpl.AudioMode=="first_free"&&legacyTpl.AudioTrackName=="END_SFX"&&legacyTpl.AudioAllowCreate,"legacy settings without template keys load safely with template disabled by default");
        using(var owner=new MainForm(null,true)){
            owner.CurrentId="fixture-a";owner.CurrentName="隔离测试项目";
            var tplA=new FreezeTemplateConfig{Enabled=true,TimelineId="unique:tpl-1",TimelineName="定帧模板",AnchorKey="auto",VideoTrack=1,AudioMode="auto",AudioTrackName="END_SFX",AudioAllowCreate=true,DurationMode="template"};
            var tplB=new FreezeTemplateConfig{Enabled=true,TimelineId="unique:tpl-2",TimelineName="片尾B",AnchorKey="video:3:1",VideoTrack=2,AudioMode="index",AudioTrackIndex=4,AudioAllowCreate=false,DurationMode="manual"};
            var tplC=new FreezeTemplateConfig{Enabled=true,TimelineId="unique:tpl-3",TimelineName="片尾C",AnchorKey="auto",VideoTrack=1,AudioMode="first_free",AudioTrackName="END_SFX",AudioAllowCreate=false,DurationMode="template"};
            owner.SaveFreezeConfiguration("fixture-a",3.5m,Keys.Control|Keys.Alt|Keys.F,profileDirectory,tplA,true);
            owner.CurrentId="fixture-b";owner.SaveFreezeConfiguration("fixture-b",5m,Keys.Control|Keys.Alt|Keys.F,profileDirectory,tplB,false);
            owner.CurrentId="fixture-c";owner.SaveFreezeConfiguration("fixture-c",2m,Keys.Control|Keys.Alt|Keys.F,profileDirectory,tplC,false);
            var saved=Settings.Load();
            Check(MainForm.FreezeSeconds(saved.Project("fixture-a"))==3.5m&&MainForm.FreezeSeconds(saved.Project("fixture-b"))==5m,"project durations persist independently");
            var loadedA=FreezeTemplateConfig.FromProject(saved,"fixture-a");
            var loadedB=FreezeTemplateConfig.FromProject(saved,"fixture-b");
            var loadedC=FreezeTemplateConfig.FromProject(saved,"fixture-c");
            var loadedNew=FreezeTemplateConfig.FromProject(saved,"brand-new-project");
            Check(loadedA.Enabled&&loadedA.TimelineId=="unique:tpl-1"&&loadedA.AudioMode=="auto"&&loadedA.AudioTrackName=="END_SFX","project A template config persisted");
            Check(loadedB.TimelineId=="unique:tpl-2"&&loadedB.VideoTrack==2&&loadedB.AudioMode=="index"&&loadedB.AudioTrackIndex==4&&!loadedB.AudioAllowCreate&&loadedB.DurationMode=="manual","project B template config persisted independently");
            Check(loadedC.AudioMode=="first_free"&&!loadedC.AudioAllowCreate,"first_free audio mode persists cleanly");
            Check(loadedNew.Enabled&&loadedNew.AudioTrackName=="END_SFX"&&loadedNew.TimelineId=="","global defaults apply to new projects without leaking project timeline ID");
            Check(saved.FreezeShortcut==(int)(Keys.Control|Keys.Alt|Keys.F)&&saved.FreezeConfigDirectory==(isolated?profileDirectory:""),"trigger and selected profile path persist");
            // Template preview & summary formatting checks
            string previewText=FreezeTemplateConfig.FormatPreview(Data.Map("timeline","36","timecode","00:00:30:00","candidates",new object[]{"V3 / 36-4.mp4"},"mode","full","modeLabel","全自动生成片尾","templateName","定帧模板","templateDurationFrames",76,"templateDurationSeconds",3.17,"anchorLabel","自动","insertStartTimecode","00:00:52:13","targetVideoTrack",1,"durationFrames",76,"targetAudioTrackLabel","A8 · END_SFX","templateAudioLeadFrames",8,"audioOffsetFrames",-8,"willCreateAudioTrack",true,"expectedNewClips",5,"expectedEndTimecode","00:00:55:17"),"山海经");
            Check(previewText.Contains("全自动生成片尾")&&previewText.Contains("A8 · END_SFX")&&previewText.Contains("提前 8 帧")&&previewText.Contains("需新建音轨：是"),"preview text formats all required template fields");
            string differentRate=FreezeTemplateConfig.FormatPreview(Data.Map("mode","full","templateFps",24,"fps",25,"templateSourceFrames",76,
                "templateDurationFrames",79,"templateDurationSeconds",3.16,"durationFrames",50,"targetVideoTrack",1,"audioOffsetFrames",-8),"");
            Check(differentRate.Contains("24 fps · 76 帧 → 25 fps · 79 帧")&&differentRate.Contains("V1（50 帧）")&&differentRate.Contains("提前 8 帧"),
                "converted template duration, manual freeze duration, and target audio offset are distinct");
            // Save failure rollback for template config
            using(var locked=new FileStream(Settings.FilePath,FileMode.Open,FileAccess.Read,FileShare.None))
                Reject(()=>owner.SaveFreezeConfiguration("fixture-b",6m,Keys.Control|Keys.Alt|Keys.F,profileDirectory,tplA,true));
            Check(FreezeTemplateConfig.FromProject(owner.Preferences,"fixture-b").VideoTrack==2&&owner.Preferences.FreezeVideoTrackDefault==1,"save failure rolls back project template config and global defaults");
            Reject(()=>owner.SaveFreezeConfiguration("fixture-b",5m,(Keys)owner.Preferences.ImportShortcut,profileDirectory));Check(owner.ApplyImportShortcut(Keys.Control|Keys.Alt|Keys.F)!="","reverse hotkey conflict rejected");
            using(var locked=new FileStream(Settings.FilePath,FileMode.Open,FileAccess.Read,FileShare.None))Check(owner.ClearFreezePendingAfterFailure("fixture-b").Contains("保存失败"),"settings failure in error handler is reported, never an unhandled UI exception");
            Check(owner.ClearFreezePendingAfterFailure("fixture-b")==""&&!Data.Bool(Settings.Load().Project("fixture-b"),"freezePending"),"no-paste failure clears pending after settings become writable");
            owner.Preferences.Projects["fixture-b"]=Data.Map("freezePending",true,"freezePendingToken","review-one","freezeSeconds",5m);
            owner.Preferences.Projects["fixture-a"]=Data.Map("freezePending",true,"freezePendingToken","other-project");owner.Preferences.Save();
            Func<Task<object>> sameProject=()=>Task.FromResult((object)Data.Map("projectId","fixture-b"));
            Reject(()=>owner.AcknowledgeFreezePending("fixture-b","review-one",()=>Task.FromResult((object)Data.Map("projectId","fixture-a"))).GetAwaiter().GetResult());
            Check(Data.Bool(owner.Preferences.Project("fixture-b"),"freezePending"),"different live project never clears the paused project");
            Reject(()=>owner.AcknowledgeFreezePending("fixture-b","stale-notice",sameProject).GetAwaiter().GetResult());
            using(var locked=new FileStream(Settings.FilePath,FileMode.Open,FileAccess.Read,FileShare.None))Reject(()=>owner.AcknowledgeFreezePending("fixture-b","review-one",sameProject).GetAwaiter().GetResult());
            Check(Data.Bool(owner.Preferences.Project("fixture-b"),"freezePending")&&Data.Text(owner.Preferences.Project("fixture-b"),"freezePendingToken")=="review-one","failed save rolls back in-memory pause and token");
            owner.AcknowledgeFreezePending("fixture-b","review-one",sameProject).GetAwaiter().GetResult();
            Check(!Data.Bool(Settings.Load().Project("fixture-b"),"freezePending")&&Data.Bool(Settings.Load().Project("fixture-a"),"freezePending"),"notice acknowledgement persists only its project pause, without editing Resolve");
            Reject(()=>owner.AcknowledgeFreezePending("fixture-b","review-one",sameProject).GetAwaiter().GetResult());
            if(args.Contains("--render-workbench")){owner.PrepareMediaFixture();owner.Presets=new[]{"对白","音乐","音效"};owner.CurrentPalette=Palette.Find(args.Contains("--dark")?"曜石黑":"浅樱粉");using(var form=owner.CreateRenderDialog()){form.ShowInTaskbar=true;form.Shown+=(s,e)=>WindowChrome.ShowWindow(form.Handle,5);Application.Run(form);}return 0;}
            if(args.Contains("--workbench")){owner.CurrentPalette=Palette.Find(args.Contains("--dark")?"曜石黑":"浅樱粉");using(var form=owner.CreateFreezeFrameDialog()){form.Size=form.MinimumSize;form.ShowInTaskbar=true;form.Shown+=(s,e)=>WindowChrome.ShowWindow(form.Handle,5);Application.Run(form);}return 0;}
            if(args.Contains("--jianying-workbench")){owner.Size=owner.MinimumSize;owner.Navigate("剪映");owner.Shown+=(s,e)=>WindowChrome.ShowWindow(owner.Handle,5);Application.Run(owner);return 0;}
            owner.Size=owner.MinimumSize;owner.Show();foreach(string page in new[]{"达芬奇","剪映"}){owner.Navigate(page);Application.DoEvents();foreach(var button in Descendants(owner).OfType<SoftButton>().Where(c=>c.Visible&&(c.Text=="当前帧接片尾"||c.Text=="读取本机快捷键")))Check(button.Right<=button.Parent.ClientSize.Width&&button.Bottom<=button.Parent.ClientSize.Height,"new main controls fit minimum window");}owner.Hide();
            owner.CurrentId="fixture-a";
            foreach(var palette in Palette.All){owner.CurrentPalette=palette;using(var form=owner.CreateFreezeFrameDialog()){
                var controls=Descendants(form).ToArray();
                var audioModeCombo=controls.OfType<ComboBox>().FirstOrDefault(c=>c.Name=="FreezeAudioMode");
                Check(controls.Any(c=>c.Name=="FreezeTemplateEnabled")&&controls.Any(c=>c.Name=="FreezeTemplateTimeline")&&audioModeCombo!=null&&audioModeCombo.Items.Count==4&&controls.Any(c=>c.Name=="FreezeVideoTrack"),"freeze dialog renders all template and 4 audio mode controls");
                form.Show();foreach(var size in new[]{new Size(1060,760),form.MinimumSize}){form.Size=size;Application.DoEvents();foreach(var button in Descendants(form).OfType<SoftButton>())Check(button.Right<=button.Parent.ClientSize.Width&&button.Bottom<=button.Parent.ClientSize.Height,"freeze dialog controls fit");using(var image=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(image,new Rectangle(Point.Empty,form.Size));image.Save(Path.Combine(folder,palette.Name+"-"+size.Width+".png"));}}form.Close();
            }}
        }
        Console.WriteLine("PASS "+checks+" shortcut and freeze UI checks");File.WriteAllText(Path.Combine(folder,"result.txt"),"PASS "+checks);return 0;
    }catch(Exception error){Console.Error.WriteLine(error);return 1;}}
}
