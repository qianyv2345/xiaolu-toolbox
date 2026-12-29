using System;
using System.IO;
using System.Text;
using System.Linq;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal static class Data {
        internal static readonly JavaScriptSerializer Json=new JavaScriptSerializer{MaxJsonLength=32*1024*1024,RecursionLimit=64};
        internal static Dictionary<string,object> Obj(object value){return value as Dictionary<string,object>??new Dictionary<string,object>();}
        internal static object Get(object value,string key){object item;return Obj(value).TryGetValue(key,out item)?item:null;}
        internal static string Text(object value,string key){return Convert.ToString(Get(value,key))??"";}
        internal static bool Bool(object value,string key){return Get(value,key) is bool&&(bool)Get(value,key);}
        internal static int Number(object value,string key,int fallback=0){int number;return Int32.TryParse(Text(value,key),out number)?number:fallback;}
        internal static object[] Items(object value){var array=value as object[];if(array!=null)return array;var list=value as ArrayList;return list==null?new object[0]:list.ToArray();}
        internal static string Serialize(object value){lock(Json)return Json.Serialize(value);}
        internal static object Parse(string value){lock(Json)return Json.DeserializeObject(value);}
        internal static object Map(params object[] pairs){var map=new Dictionary<string,object>();for(int i=0;i<pairs.Length;i+=2)map[(string)pairs[i]]=pairs[i+1];return map;}
    }
    internal sealed partial class Settings {
        internal bool AlwaysOnTop;
        internal Dictionary<string,object> WindowManagement = new Dictionary<string,object>();
        internal int ImportShortcut=(int)(Keys.Control|Keys.Alt|Keys.D);
        internal int FreezeShortcut;
        internal string FreezeConfigDirectory="";
        internal string Theme="浅樱粉",LastDirectory="",RuntimePath="";
        internal string JianyingSource="",JianyingManuscripts="",JianyingOutput="";
        internal string XingJiangProjectsRoot=@"D:\2233bf",XingJiangTemplateDir=@"D:\2233bf\1模版",XingJiangExePath="",XingJiangTargetBin="__AUTO__";
        internal bool XingJiangAutoPushRender=true,XingJiangAutoImportOutputs=true,XingJiangAutoStartBatch=false;
        internal bool FreezeTemplateEnabledDefault=false,FreezeAudioAllowCreateDefault=true;
        internal int FreezeVideoTrackDefault=1,FreezeAudioTrackIndexDefault=3;
        internal string FreezeAudioTrackModeDefault=FreezeTemplateConfig.DefaultAudioMode,FreezeAudioTrackNameDefault="END_SFX",FreezeDurationModeDefault="template";
        internal string ScriptOverlayFile="",ScriptOverlayEpisode="",ScriptSearchDirs="";
        internal int SubtitleMode,SubtitleTrack;
        internal int ScriptOverlayOcrModel=6,ScriptOverlayOpacity=90,ScriptOverlayFontMode=1;
        internal bool ScriptOverlayShowOcr=false,ScriptOverlayAutoEpisode=true,ScriptOverlayBilingualMode=false,ScriptOverlayFocusMode=false,ScriptOverlayExcludeCapture=false;
        internal int ScriptOverlayRegionX=0,ScriptOverlayRegionY=0,ScriptOverlayRegionW=0,ScriptOverlayRegionH=0;
        internal bool ScriptOverlayHasPos=false;
        internal int ScriptOverlayWinX=0,ScriptOverlayWinY=0,ScriptOverlayWinW=0,ScriptOverlayWinH=0,ScriptOverlayFocusW=0;
        internal Dictionary<string,object> ScriptReader = new Dictionary<string,object>();
        internal bool ScriptPreviewHasPos=false,ScriptPreviewFollowMatch=true,ScriptPreviewShowEnglish=true,ScriptPreviewTopMost=true;
        internal int ScriptPreviewWinX=0,ScriptPreviewWinY=0,ScriptPreviewWinW=0,ScriptPreviewWinH=0;
        internal Dictionary<string,object> Projects=new Dictionary<string,object>();
        internal static string Folder=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),"小鹿的妙妙工具箱");
        internal static string FilePath=Path.Combine(Folder,"设置.json");
        internal static Settings Load(){
            var settings=new Settings();try{
                if(File.Exists(FilePath)){
                    var data=ParseSettings(File.ReadAllText(FilePath,Encoding.UTF8));settings.AlwaysOnTop=Data.Bool(data,"alwaysOnTop");if(Data.Get(data,"importShortcut")!=null)settings.ImportShortcut=Data.Number(data,"importShortcut");settings.FreezeShortcut=Data.Number(data,"freezeShortcut");settings.FreezeConfigDirectory=Data.Text(data,"freezeConfigDirectory");settings.Theme=Palette.Find(Data.Text(data,"theme")).Name;settings.LastDirectory=Data.Text(data,"lastDirectory");settings.RuntimePath=Data.Text(data,"runtime");settings.Projects=Data.Obj(Data.Get(data,"projects"));
                    settings.JianyingSource=Data.Text(data,"jianyingSource");settings.JianyingManuscripts=Data.Text(data,"jianyingManuscripts");settings.JianyingOutput=Data.Text(data,"jianyingOutput");
                    settings.WindowManagement=Data.Obj(Data.Get(data,"windowManagement"));
                    if(Data.Get(data,"xingJiangProjectsRoot")!=null)settings.XingJiangProjectsRoot=Data.Text(data,"xingJiangProjectsRoot");
                    if(Data.Get(data,"xingJiangTemplateDir")!=null)settings.XingJiangTemplateDir=Data.Text(data,"xingJiangTemplateDir");
                    if(Data.Get(data,"xingJiangExePath")!=null)settings.XingJiangExePath=Data.Text(data,"xingJiangExePath");
                    if(Data.Get(data,"xingJiangTargetBin")!=null)settings.XingJiangTargetBin=Data.Text(data,"xingJiangTargetBin");
                    if(Data.Get(data,"xingJiangAutoPushRender")!=null)settings.XingJiangAutoPushRender=Data.Bool(data,"xingJiangAutoPushRender");
                    if(Data.Get(data,"xingJiangAutoImportOutputs")!=null)settings.XingJiangAutoImportOutputs=Data.Bool(data,"xingJiangAutoImportOutputs");
                    if(Data.Get(data,"xingJiangAutoStartBatch")!=null)settings.XingJiangAutoStartBatch=Data.Bool(data,"xingJiangAutoStartBatch");
                    if(Data.Get(data,"freezeTemplateEnabledDefault")!=null)settings.FreezeTemplateEnabledDefault=Data.Bool(data,"freezeTemplateEnabledDefault");
                    if(Data.Get(data,"freezeVideoTrackDefault")!=null)settings.FreezeVideoTrackDefault=Math.Max(1,Math.Min(32,Data.Number(data,"freezeVideoTrackDefault",1)));
                    if(Data.Get(data,"freezeAudioTrackModeDefault")!=null)settings.FreezeAudioTrackModeDefault=FreezeTemplateConfig.NormalizeAudioMode(Data.Text(data,"freezeAudioTrackModeDefault"));
                    if(Data.Get(data,"freezeAudioTrackIndexDefault")!=null)settings.FreezeAudioTrackIndexDefault=Math.Max(1,Math.Min(64,Data.Number(data,"freezeAudioTrackIndexDefault",3)));
                    if(Data.Get(data,"freezeAudioTrackNameDefault")!=null)settings.FreezeAudioTrackNameDefault=Data.Text(data,"freezeAudioTrackNameDefault");
                    if(Data.Get(data,"freezeAudioAllowCreateDefault")!=null)settings.FreezeAudioAllowCreateDefault=Data.Bool(data,"freezeAudioAllowCreateDefault");
                    if(Data.Get(data,"freezeDurationModeDefault")!=null)settings.FreezeDurationModeDefault=FreezeTemplateConfig.NormalizeDurationMode(Data.Text(data,"freezeDurationModeDefault"));
                    if(Data.Get(data,"scriptOverlayFile")!=null)settings.ScriptOverlayFile=Data.Text(data,"scriptOverlayFile");
                    if(Data.Get(data,"scriptOverlayEpisode")!=null)settings.ScriptOverlayEpisode=Data.Text(data,"scriptOverlayEpisode");
                    if(Data.Get(data,"scriptSearchDirs")!=null)settings.ScriptSearchDirs=Data.Text(data,"scriptSearchDirs");
                    settings.SubtitleMode=Data.Number(data,"subtitleMode");settings.SubtitleTrack=Data.Number(data,"subtitleTrack");
                    if(Data.Get(data,"scriptOverlayOcrModel")!=null)settings.ScriptOverlayOcrModel=Data.Number(data,"scriptOverlayOcrModel",6)==5?5:6;
                    if(Data.Get(data,"scriptOverlayOpacity")!=null)settings.ScriptOverlayOpacity=Math.Max(70,Math.Min(95,Data.Number(data,"scriptOverlayOpacity",90)));
                    if(Data.Get(data,"scriptOverlayFontMode")!=null)settings.ScriptOverlayFontMode=Math.Max(0,Math.Min(2,Data.Number(data,"scriptOverlayFontMode",1)));
                    if(Data.Get(data,"scriptOverlayShowOcr")!=null)settings.ScriptOverlayShowOcr=Data.Bool(data,"scriptOverlayShowOcr");
                    if(Data.Get(data,"scriptOverlayAutoEpisode")!=null)settings.ScriptOverlayAutoEpisode=Data.Bool(data,"scriptOverlayAutoEpisode");
                    if(Data.Get(data,"scriptOverlayBilingualMode")!=null)settings.ScriptOverlayBilingualMode=Data.Bool(data,"scriptOverlayBilingualMode");
                    if(Data.Get(data,"scriptOverlayFocusMode")!=null)settings.ScriptOverlayFocusMode=Data.Bool(data,"scriptOverlayFocusMode");
                    if(Data.Get(data,"scriptOverlayExcludeCapture")!=null)settings.ScriptOverlayExcludeCapture=Data.Bool(data,"scriptOverlayExcludeCapture");
                    if(Data.Get(data,"scriptOverlayRegionX")!=null)settings.ScriptOverlayRegionX=Data.Number(data,"scriptOverlayRegionX");
                    if(Data.Get(data,"scriptOverlayRegionY")!=null)settings.ScriptOverlayRegionY=Data.Number(data,"scriptOverlayRegionY");
                    if(Data.Get(data,"scriptOverlayRegionW")!=null)settings.ScriptOverlayRegionW=Data.Number(data,"scriptOverlayRegionW");
                    if(Data.Get(data,"scriptOverlayRegionH")!=null)settings.ScriptOverlayRegionH=Data.Number(data,"scriptOverlayRegionH");
                    if(Data.Get(data,"scriptOverlayHasPos")!=null)settings.ScriptOverlayHasPos=Data.Bool(data,"scriptOverlayHasPos");
                    if(Data.Get(data,"scriptOverlayWinX")!=null)settings.ScriptOverlayWinX=Data.Number(data,"scriptOverlayWinX");
                    if(Data.Get(data,"scriptOverlayWinY")!=null)settings.ScriptOverlayWinY=Data.Number(data,"scriptOverlayWinY");
                    if(Data.Get(data,"scriptOverlayWinW")!=null)settings.ScriptOverlayWinW=Math.Max(0,Data.Number(data,"scriptOverlayWinW"));
                    if(Data.Get(data,"scriptOverlayWinH")!=null)settings.ScriptOverlayWinH=Math.Max(0,Data.Number(data,"scriptOverlayWinH"));
                    if(Data.Get(data,"scriptOverlayFocusW")!=null)settings.ScriptOverlayFocusW=Math.Max(0,Data.Number(data,"scriptOverlayFocusW"));
                    settings.ScriptReader=Data.Obj(Data.Get(data,"scriptReader"));
                    if(Data.Get(data,"scriptPreviewHasPos")!=null)settings.ScriptPreviewHasPos=Data.Bool(data,"scriptPreviewHasPos");
                    if(Data.Get(data,"scriptPreviewFollowMatch")!=null)settings.ScriptPreviewFollowMatch=Data.Bool(data,"scriptPreviewFollowMatch");
                    if(Data.Get(data,"scriptPreviewShowEnglish")!=null)settings.ScriptPreviewShowEnglish=Data.Bool(data,"scriptPreviewShowEnglish");
                    if(Data.Get(data,"scriptPreviewTopMost")!=null)settings.ScriptPreviewTopMost=Data.Bool(data,"scriptPreviewTopMost");
                    if(Data.Get(data,"scriptPreviewWinX")!=null)settings.ScriptPreviewWinX=Data.Number(data,"scriptPreviewWinX");
                    if(Data.Get(data,"scriptPreviewWinY")!=null)settings.ScriptPreviewWinY=Data.Number(data,"scriptPreviewWinY");
                    if(Data.Get(data,"scriptPreviewWinW")!=null)settings.ScriptPreviewWinW=Math.Max(0,Data.Number(data,"scriptPreviewWinW"));
                    if(Data.Get(data,"scriptPreviewWinH")!=null)settings.ScriptPreviewWinH=Math.Max(0,Data.Number(data,"scriptPreviewWinH"));
                }else{
                    string previous=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"ResolveBatchExeTest","0.9.7","payload","BatchTimelineExport.theme.txt");
                    if(File.Exists(previous)){string key=File.ReadAllText(previous).Trim();string[] ids={"black","white","blue","pink","green"},names={"曜石黑","纯净白","雾霭蓝","浅樱粉","浅薄荷"};int number=Array.IndexOf(ids,key);if(number>=0)settings.Theme=names[number];}
                }
            }catch(Exception error){
                settings.LoadWarning="未能读取个人设置，已使用默认值。"+error.Message;
            }
            settings.baseline=Data.Obj(Data.Parse(Data.Serialize(settings.Values())));
            return settings;
        }
        Dictionary<string,object> Values(){return Data.Obj(Data.Map("jianyingSource",JianyingSource,"jianyingManuscripts",JianyingManuscripts,"jianyingOutput",JianyingOutput,"windowManagement",WindowManagement,"theme",Theme,"alwaysOnTop",AlwaysOnTop,"importShortcut",ImportShortcut,"freezeShortcut",FreezeShortcut,"freezeConfigDirectory",FreezeConfigDirectory,"lastDirectory",LastDirectory,"runtime",RuntimePath,"projects",Projects,"xingJiangProjectsRoot",XingJiangProjectsRoot,"xingJiangTemplateDir",XingJiangTemplateDir,"xingJiangExePath",XingJiangExePath,"xingJiangTargetBin",XingJiangTargetBin,"xingJiangAutoPushRender",XingJiangAutoPushRender,"xingJiangAutoImportOutputs",XingJiangAutoImportOutputs,"xingJiangAutoStartBatch",XingJiangAutoStartBatch,"freezeTemplateEnabledDefault",FreezeTemplateEnabledDefault,"freezeVideoTrackDefault",FreezeVideoTrackDefault,"freezeAudioTrackModeDefault",FreezeAudioTrackModeDefault,"freezeAudioTrackIndexDefault",FreezeAudioTrackIndexDefault,"freezeAudioTrackNameDefault",FreezeAudioTrackNameDefault,"freezeAudioAllowCreateDefault",FreezeAudioAllowCreateDefault,"freezeDurationModeDefault",FreezeDurationModeDefault,"scriptOverlayFile",ScriptOverlayFile,"scriptOverlayEpisode",ScriptOverlayEpisode,"scriptSearchDirs",ScriptSearchDirs,"subtitleMode",SubtitleMode,"subtitleTrack",SubtitleTrack,"scriptOverlayOcrModel",ScriptOverlayOcrModel,"scriptOverlayOpacity",ScriptOverlayOpacity,"scriptOverlayFontMode",ScriptOverlayFontMode,"scriptOverlayShowOcr",ScriptOverlayShowOcr,"scriptOverlayAutoEpisode",ScriptOverlayAutoEpisode,"scriptOverlayBilingualMode",ScriptOverlayBilingualMode,"scriptOverlayFocusMode",ScriptOverlayFocusMode,"scriptOverlayExcludeCapture",ScriptOverlayExcludeCapture,"scriptOverlayRegionX",ScriptOverlayRegionX,"scriptOverlayRegionY",ScriptOverlayRegionY,"scriptOverlayRegionW",ScriptOverlayRegionW,"scriptOverlayRegionH",ScriptOverlayRegionH,"scriptOverlayHasPos",ScriptOverlayHasPos,"scriptOverlayWinX",ScriptOverlayWinX,"scriptOverlayWinY",ScriptOverlayWinY,"scriptOverlayWinW",ScriptOverlayWinW,"scriptOverlayWinH",ScriptOverlayWinH,"scriptOverlayFocusW",ScriptOverlayFocusW,"scriptPreviewHasPos",ScriptPreviewHasPos,"scriptPreviewFollowMatch",ScriptPreviewFollowMatch,"scriptPreviewShowEnglish",ScriptPreviewShowEnglish,"scriptPreviewTopMost",ScriptPreviewTopMost,"scriptPreviewWinX",ScriptPreviewWinX,"scriptPreviewWinY",ScriptPreviewWinY,"scriptPreviewWinW",ScriptPreviewWinW,"scriptPreviewWinH",ScriptPreviewWinH,"scriptReader",ScriptReader));}
        internal object Project(string id){object value;return Projects.TryGetValue(id,out value)?value:Data.Map();}
    }
    internal sealed class BackendCommandException:InvalidOperationException {
        internal BackendCommandException(string message):base(message){}
    }
    internal sealed class ResolveBackend:IDisposable {
        internal static readonly string Root=EditingQa.Requested?EditingQa.Storage:Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"XiaoluToolbox","6.0");
        internal static readonly string Payload=Path.Combine(Root,"payload",typeof(ResolveBackend).Assembly.ManifestModule.ModuleVersionId.ToString("N")),Logs=Path.Combine(Root,"logs");
        internal string LogFile;string logStem;Process worker;StreamWriter input;readonly SemaphoreSlim gate=new SemaphoreSlim(1,1);readonly object logLock=new object();
        readonly Dictionary<string,TaskCompletionSource<object>> pending=new Dictionary<string,TaskCompletionSource<object>>();
        readonly Settings settings;readonly SyncRecovery recovery;int generation;bool disposed;DateTime nextCleanup;
        internal event Action<object> Progress;internal event Action<string> Disconnected;
        internal ResolveBackend(Settings preferences){settings=preferences;recovery=new SyncRecovery(Send,()=>generation,WriteLog);}
        internal static void Extract(){
            Directory.CreateDirectory(Logs);
            ExtractTo(Payload);
        }

        internal static void ExtractTo(string folder) {
            Directory.CreateDirectory(folder);
            foreach(string name in new[]{"bootstrap.lua","bridge.lua","core.lua","json.lua","video_overlay.lua","freeze_frame.lua","freeze_template.lua","audio_stems.lua","timeline_qc.lua","subtitle_jobs.lua","cut_handles.lua","bin_sort.lua","episode_duration.lua","episode_scene_cuts.lua","BatchMediaCopy.ps1","SubtitleInsertMenu.exe","toolbox-icon.ico"}){
                using(var input=Assembly.GetExecutingAssembly().GetManifestResourceStream("Payload."+name)){
                    if(input==null)throw new IOException("缺少程序组件："+name);
                    byte[] bytes;using(var ms=new MemoryStream()){input.CopyTo(ms);bytes=ms.ToArray();}
                    string path=Path.Combine(folder,name);if(!File.Exists(path)||!File.ReadAllBytes(path).SequenceEqual(bytes))File.WriteAllBytes(path,bytes);
                }
            }
            string presetsDir=Path.Combine(folder,"presets");
            Directory.CreateDirectory(presetsDir);
            string fallbackDownload=Directory.Exists(@"D:\下载")?"":Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),"Downloads");
            foreach(var item in new[]{new[]{"xingjiang-landscape.xml","星酱横屏.xml"},new[]{"xingjiang-portrait.xml","星酱竖屏.xml"}}){
                using(var input=Assembly.GetExecutingAssembly().GetManifestResourceStream("Payload."+item[0])){
                    if(input==null)throw new IOException("缺少程序组件："+item[1]);
                    byte[] bytes;using(var ms=new MemoryStream()){input.CopyTo(ms);bytes=ms.ToArray();}
                    if(fallbackDownload!=""&&Directory.Exists(fallbackDownload)){
                        string xml=Encoding.UTF8.GetString(bytes);
                        string escaped=System.Security.SecurityElement.Escape(fallbackDownload);
                        string patched=xml.Replace("<RecordTargetDir>D:\\下载</RecordTargetDir>","<RecordTargetDir>"+escaped+"</RecordTargetDir>");
                        bytes=new UTF8Encoding(false).GetBytes(patched);
                    }
                    string path=Path.Combine(presetsDir,item[1]);
                    if(!File.Exists(path)||!File.ReadAllBytes(path).SequenceEqual(bytes))File.WriteAllBytes(path,bytes);
                }
            }
        }
        static string PrepareRuntime(string configured){
            var candidates=new List<string>();if(!String.IsNullOrWhiteSpace(configured))candidates.Add(configured);
            var livePids=new HashSet<int>(ResolveReadinessGate.FindLiveSystemProcessIds());
            if(livePids.Count==0)throw new InvalidOperationException("达芬奇尚未启动，界面可以继续使用；启动达芬奇后将自动连接。");
            var procs=Process.GetProcessesByName("Resolve");
            foreach(var process in procs.OrderByDescending(p=>livePids.Contains(p.Id))){try{candidates.Add(Path.Combine(Path.GetDirectoryName(process.MainModule.FileName),"fuscript.exe"));}catch{}finally{process.Dispose();}}
            string lib=Environment.GetEnvironmentVariable("RESOLVE_SCRIPT_LIB");if(!String.IsNullOrEmpty(lib))candidates.Add(Path.Combine(Path.GetDirectoryName(lib),"fuscript.exe"));
            candidates.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),@"Blackmagic Design\DaVinci Resolve\fuscript.exe"));candidates.Add(@"D:\dfq\fuscript.exe");
            string runtime=candidates.FirstOrDefault(File.Exists);
            if(runtime==null)throw new InvalidOperationException("未找到达芬奇脚本运行库，请在设置中选择 fuscript.exe。");
            Extract();
            return runtime;
        }
        void WriteLog(string line){
            if(line==null||logStem==null)return;line=DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")+" "+line;
            try{lock(logLock){LogFile=LogStore.Append(LogFile,logStem,line);if(DateTime.UtcNow>=nextCleanup){LogStore.Cleanup(new[]{Logs},LogFile,DateTime.Now);nextCleanup=DateTime.UtcNow.AddHours(1);}}}catch{}
        }
        internal bool ManualConnectPending=Environment.GetCommandLineArgs().Contains("--manual-resolve");
        internal bool IsRunning { get { var child=worker; return child!=null&&!child.HasExited; } }
        async Task StartAsync(){
            if(worker!=null&&!worker.HasExited)return;
            if(worker!=null){worker.Dispose();worker=null;}
            if(disposed)throw new ObjectDisposedException("ResolveBackend");
            string configured=settings.RuntimePath;
            string runtime=await Task.Run(()=>PrepareRuntime(configured));
            if(disposed)throw new ObjectDisposedException("ResolveBackend");
            logStem=Path.Combine(Logs,"run-"+DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));LogFile=logStem+".txt";
            var info=new ProcessStartInfo(runtime,"-l lua \""+Path.Combine(Payload,"bootstrap.lua")+"\""){
                UseShellExecute=false,CreateNoWindow=true,RedirectStandardInput=true,RedirectStandardOutput=true,RedirectStandardError=true,StandardOutputEncoding=Encoding.UTF8,StandardErrorEncoding=Encoding.UTF8,WorkingDirectory=Path.GetDirectoryName(runtime)};
            info.EnvironmentVariables["XIAOLU_PAYLOAD"]=Payload;
            string overwriteFolder=Directory.CreateDirectory(Path.Combine(Root,"render-overwrites")).FullName;
            info.EnvironmentVariables["XIAOLU_OVERWRITES_UTF8"]=BitConverter.ToString(Encoding.UTF8.GetBytes(overwriteFolder)).Replace("-","");
            var child=new Process{StartInfo=info,EnableRaisingEvents=true};worker=child;
            child.OutputDataReceived+=(s,e)=>ReadLine(e.Data);child.ErrorDataReceived+=(s,e)=>WriteLog(e.Data);
            child.Exited+=(s,e)=>{
                if(worker!=child)return;
                try{WriteLog("WORKER exited pid="+child.Id+" code="+child.ExitCode);}catch{}
                TaskCompletionSource<object>[] waiting;lock(pending){waiting=pending.Values.ToArray();pending.Clear();}
                foreach(var completion in waiting)completion.TrySetException(new IOException("达芬奇连接进程已结束，正在重新连接。"));
                if(Disconnected!=null)Disconnected("达芬奇连接已断开");
            };
            info.EnvironmentVariables["XIAOLU_SESSION_ID"]=logStem;
            info.EnvironmentVariables["XIAOLU_APP_EXE_UTF8"]=BitConverter.ToString(Encoding.UTF8.GetBytes(Application.ExecutablePath)).Replace("-","");
            info.EnvironmentVariables["XIAOLU_APP_VERSION"]=typeof(ResolveBackend).Assembly.GetName().Version.ToString();
            WriteLog("APP "+Data.Serialize(Data.Map("exe",Application.ExecutablePath,"mode",Environment.GetCommandLineArgs().Length>1?Environment.GetCommandLineArgs()[1]:"desktop","version",typeof(ResolveBackend).Assembly.GetName().Version.ToString(),"pid",Process.GetCurrentProcess().Id,"payload",Payload,"runtime",runtime,"build",typeof(ResolveBackend).Assembly.ManifestModule.ModuleVersionId.ToString())));
            child.Start();generation++;WriteLog("WORKER started pid="+child.Id+" generation="+generation);input=new StreamWriter(child.StandardInput.BaseStream,new UTF8Encoding(false)){AutoFlush=true};child.BeginOutputReadLine();child.BeginErrorReadLine();
        }
        void ReadLine(string line){
            if(line==null)return;
            if(!line.StartsWith("XIAOLU:")){WriteLog(line);return;}
            try{
                var data=Data.Parse(line.Substring(7));string type=Data.Text(data,"type");
                if(type=="progress"){if(Progress!=null)Progress(Data.Get(data,"data"));return;}
                if(type!="response")return;
                TaskCompletionSource<object> completion;lock(pending){if(!pending.TryGetValue(Data.Text(data,"id"),out completion))return;pending.Remove(Data.Text(data,"id"));}
                if(Data.Bool(data,"ok"))completion.TrySetResult(Data.Get(data,"data"));
                else {string error=Data.Text(data,"error");WriteLog("COMMAND rejected id="+Data.Text(data,"id")+" "+error);completion.TrySetException(new BackendCommandException(error));}
            }catch(Exception error){WriteLog(error.Message);}
        }
        internal async Task<object> Call(string action,string projectId,object args=null){
            if(ManualConnectPending)throw new InvalidOperationException("手动连接模式，请先点击连接达芬奇。");
            if(EditingQa.Requested&&(!EditingQa.Allows(action)||(action!="freeze_context"&&action!="exit"&&projectId!=EditingQa.Project)))
                throw new InvalidOperationException("隔离试用仅接受已绑定 QA 工程的本次验收操作");
            await gate.WaitAsync();
            try{
                if(action=="sync_stop")recovery.Cancel(projectId);
                if(action=="export"){
                    Directory.CreateDirectory(DeliveryReports.Root);
                    Data.Obj(args)["reportRoot"]=DeliveryReports.Root;
                }
                await StartAsync();return await recovery.Execute(action,projectId??"",args??Data.Map());
            }finally{gate.Release();}
        }
        // Poll only when idle. Never queue behind foreground work or start a worker.
        internal async Task<object> TrySubtitleRead(string project,string timeline,int track,bool full) {
            if(disposed || EditingQa.Requested || !IsRunning || !gate.Wait(0))return null;
            try {
                return await Send(full?"subtitle_snapshot":"subtitle_head",project,
                    Data.Map("timelineId",timeline,"track",track)).ConfigureAwait(false);
            } finally { gate.Release(); }
        }
        async Task<object> Send(string action,string projectId,object args){
            string id=Guid.NewGuid().ToString("N");var elapsed=Stopwatch.StartNew();
            try{
                var completion=new TaskCompletionSource<object>();lock(pending)pending[id]=completion;
                bool poll=action=="subtitle_head"||action=="subtitle_snapshot";
                if(!poll)WriteLog("REQUEST "+Data.Serialize(Data.Map("action",action,"id",id,"projectId",projectId??"","args",args??Data.Map(),"generation",generation,"origin",action=="tick"?"background_poll":action=="sync_saved"?"recording_saved":action=="sync_now"?"manual_sync":action=="sync_stop"?"manual_stop":action=="sync_start"?"start_or_recovery":"ui_or_refresh")));
                input.WriteLine(Data.Serialize(Data.Map("id",id,"action",action,"projectId",projectId??"","args",args??Data.Map())));
                int timeout=(poll||action=="subtitle_seek")?10000:(action=="probe"||action=="tick"||action=="snapshot"||action=="audio_stems_rename_check")?120000:30*60*1000;
                Task finished;
                using(var timeoutCts=new CancellationTokenSource()){
                    finished=await Task.WhenAny(completion.Task,Task.Delay(timeout,timeoutCts.Token));
                    timeoutCts.Cancel();
                }
                if(finished!=completion.Task){StopProcess("timeout action="+action+" id="+id+" elapsedMs="+elapsed.ElapsedMilliseconds);throw new TimeoutException("达芬奇连接超时，正在重新连接；本次运行的自动同步将在原项目恢复。");}
                var result=await completion.Task;
                if(!poll)WriteLog("RESPONSE action="+action+" id="+id+" elapsedMs="+elapsed.ElapsedMilliseconds);
                return result;
            }catch(Exception error){WriteLog("REQUEST failed action="+action+" id="+id+" elapsedMs="+elapsed.ElapsedMilliseconds+" "+error.ToString());throw;}
            finally{lock(pending)pending.Remove(id);}
        }
        void StopProcess(string reason="shutdown"){var child=worker;worker=null;if(child==null)return;WriteLog("WORKER stopping reason="+reason);try{if(!child.HasExited){child.Kill();if(!child.WaitForExit(5000))WriteLog("WORKER exit wait expired");}}catch(Exception error){WriteLog("WORKER stop failed: "+error.Message);}child.Dispose();}
        internal void Reset(string reason){StopProcess(reason);}
        internal async Task Stop(){if(worker==null||worker.HasExited)return;try{await Call("exit","");}finally{StopProcess();}}
        public void Dispose(){disposed=true;StopProcess();}
    }
    internal sealed class Timeline {
        internal string Id,Name,Folder,Output,Result="";internal int Index,Tracks;internal bool Checked;
        public override string ToString(){return Name+" / "+Folder+" / #"+Index;}
    }
    internal sealed class MediaFolder {
        internal string Id,Path;public override string ToString(){return Path;}
    }
    internal sealed class NaturalComparer:System.Collections.IComparer,IComparer<string> {
        public int Compare(object a,object b){return Compare(Convert.ToString(a),Convert.ToString(b));}
        public int Compare(string a,string b){
            a=(a??"").ToLowerInvariant();b=(b??"").ToLowerInvariant();int i=0,j=0;
            while(i<a.Length&&j<b.Length){
                if(Char.IsDigit(a[i])&&Char.IsDigit(b[j])){
                    int startA=i,startB=j;while(i<a.Length&&Char.IsDigit(a[i]))i++;while(j<b.Length&&Char.IsDigit(b[j]))j++;
                    string na=a.Substring(startA,i-startA).TrimStart('0'),nb=b.Substring(startB,j-startB).TrimStart('0');int cmp=na.Length.CompareTo(nb.Length);if(cmp!=0)return cmp;cmp=String.CompareOrdinal(na,nb);if(cmp!=0)return cmp;
                }else{int cmp=a[i++].CompareTo(b[j++]);if(cmp!=0)return cmp;}
            }
            return (a.Length-i).CompareTo(b.Length-j);
        }
    }
}
