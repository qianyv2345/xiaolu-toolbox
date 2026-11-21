using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Xiaolu.Desktop {
    internal sealed class XingJiangBridgeService:IDisposable {
        internal const int Port=18799;
        internal static readonly string BridgeDir=Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"XiaoluToolbox","xingjiang_bridge");
        internal static readonly string ContextFile=Path.Combine(BridgeDir,"context.json");
        internal static readonly string XingJiangBridgeFile=Path.Combine(BridgeDir,"xingjiang.json");

        readonly object gate=new object();
        HttpListener listener;
        CancellationTokenSource cts;
        string lastContextSignature="";
        string latestContextJson="{}";
        Func<string,string,string[],Task<object>> onImportOutputs;

        internal int BoundPort {get{return boundPort;}}
        int boundPort=Port;
        readonly string contextFile;

        internal XingJiangBridgeService():this(Port,ContextFile){}
        internal XingJiangBridgeService(int listenPort,string customContextFile){
            boundPort=listenPort;
            contextFile=String.IsNullOrEmpty(customContextFile)?ContextFile:customContextFile;
        }

        internal bool HttpListening {get{return listener!=null&&listener.IsListening;}}

        internal void StartHttp(Func<string,string,string[],Task<object>> importHandler){
            onImportOutputs=importHandler;
            if(listener!=null)return;
            try{
                var server=new HttpListener();
                server.Prefixes.Add("http://127.0.0.1:"+boundPort+"/");
                server.Start();
                listener=server;
                cts=new CancellationTokenSource();
                Task.Run(()=>AcceptLoop(server,cts.Token));
            }catch{
                listener=null;
            }
        }

        internal void UpdateContext(bool connected,string projectId,string projectName,string projectsRoot,string templateDir,object[] renderConfigs){
            string cleanName=(projectName??"").Trim();
            string projDir=ResolveProjectDirectory(projectsRoot,cleanName);
            string roughDir=String.IsNullOrEmpty(projDir)?"":Path.Combine(projDir,"粗剪");
            string outDir=String.IsNullOrEmpty(roughDir)?"":Path.Combine(roughDir,"智能修正输出");
            string sig=String.Join("|",new[]{connected?"1":"0",projectId??"",cleanName,projDir,outDir,templateDir??""});
            var payload=Data.Map(
                "protocol",1,
                "updatedUtc",DateTime.UtcNow.ToString("o"),
                "resolveConnected",connected,
                "projectId",projectId??"",
                "projectName",cleanName,
                "projectDir",projDir,
                "roughCutDir",roughDir,
                "outputDir",outDir,
                "templateDir",templateDir??"",
                "presets",renderConfigs??new object[0],
                "xiaoluPort",boundPort,
                "xiaoluPid",Process.GetCurrentProcess().Id
            );
            string json=Data.Serialize(payload);
            lock(gate){
                latestContextJson=json;
                if(sig==lastContextSignature)return;
                lastContextSignature=sig;
            }
            try{SettingsFile.Write(contextFile,json);}catch{}
        }

        async Task AcceptLoop(HttpListener server,CancellationToken token){
            while(!token.IsCancellationRequested&&server.IsListening){
                HttpListenerContext ctx=null;
                try{
                    ctx=await server.GetContextAsync().ConfigureAwait(false);
                }catch{
                    break;
                }
                if(ctx!=null){
                    var captured=ctx;
                    var unused=Task.Run(()=>HandleRequest(captured));
                }
            }
        }

        async Task HandleRequest(HttpListenerContext ctx){
            try{
                string path=(ctx.Request.Url!=null?ctx.Request.Url.AbsolutePath:"").TrimEnd('/');
                if(String.Equals(ctx.Request.HttpMethod,"GET",StringComparison.OrdinalIgnoreCase)&&path=="/api/context"){
                    string json;lock(gate){json=latestContextJson;}
                    WriteJson(ctx.Response,200,json);
                    return;
                }
                if(String.Equals(ctx.Request.HttpMethod,"POST",StringComparison.OrdinalIgnoreCase)&&path=="/api/import-outputs"){
                    string body;
                    using(var reader=new StreamReader(ctx.Request.InputStream,ctx.Request.ContentEncoding??Encoding.UTF8)){
                        body=await reader.ReadToEndAsync().ConfigureAwait(false);
                    }
                    var req=Data.Parse(body);
                    string projectName=Data.Text(req,"projectName");
                    string outputDir=Data.Text(req,"outputDir");
                    string[] files=Data.Items(Data.Get(req,"files")).Select(f=>Convert.ToString(f)??"").Where(f=>f!="").ToArray();
                    if(onImportOutputs==null){
                        WriteJson(ctx.Response,503,Data.Serialize(Data.Map("ok",false,"error","达芬奇联动服务尚未就绪")));
                        return;
                    }
                    var result=await onImportOutputs(projectName,outputDir,files).ConfigureAwait(false);
                    WriteJson(ctx.Response,200,Data.Serialize(Data.Map("ok",true,"message",Data.Text(result,"message"),"result",result)));
                    return;
                }
                WriteJson(ctx.Response,404,Data.Serialize(Data.Map("ok",false,"error","Not found")));
            }catch(Exception error){
                try{WriteJson(ctx.Response,400,Data.Serialize(Data.Map("ok",false,"error",error.Message)));}catch{}
            }
        }

        static void WriteJson(HttpListenerResponse response,int code,string json){
            byte[] bytes=Encoding.UTF8.GetBytes(json??"{}");
            response.StatusCode=code;
            response.ContentType="application/json; charset=utf-8";
            response.ContentLength64=bytes.Length;
            using(var stream=response.OutputStream){stream.Write(bytes,0,bytes.Length);}
        }

        internal static bool IsXingJiangOnline(out int port,out string executable){
            port=0;executable="";
            try{
                if(!File.Exists(XingJiangBridgeFile))return false;
                var info=Data.Parse(File.ReadAllText(XingJiangBridgeFile,Encoding.UTF8));
                int pid=Data.Number(info,"pid");
                port=Data.Number(info,"port");
                executable=Data.Text(info,"executable");
                if(pid<=0||port<=0)return false;
                using(var proc=Process.GetProcessById(pid)){return !proc.HasExited;}
            }catch{
                port=0;return false;
            }
        }

        internal static readonly string[] AutoLaunchPresets={"星酱横屏","星酱竖屏"};

        internal static bool IsXingJiangAutoLaunchPreset(string preset){
            string p=(preset??"").Trim();
            if(p=="")return false;
            return Array.Exists(AutoLaunchPresets,name=>String.Equals(name,p,StringComparison.OrdinalIgnoreCase));
        }

        internal static string InferAspectHint(string preset){
            string p=(preset??"").Trim();
            if(p=="")return "";
            if(p.IndexOf("竖",StringComparison.Ordinal)>=0||p.IndexOf("9:16",StringComparison.OrdinalIgnoreCase)>=0||p.IndexOf("portrait",StringComparison.OrdinalIgnoreCase)>=0){
                return "9:16";
            }
            if(p.IndexOf("33",StringComparison.Ordinal)>=0||p.IndexOf("横",StringComparison.Ordinal)>=0||p.IndexOf("16:9",StringComparison.OrdinalIgnoreCase)>=0||p.IndexOf("landscape",StringComparison.OrdinalIgnoreCase)>=0){
                return "16:9";
            }
            return "";
        }

        internal static string ResolveProjectDirectory(string projectsRoot,string projectName){
            string root=(projectsRoot??"").Trim();
            string clean=(projectName??"").Trim();
            if(root==""||clean=="")return "";
            string invalid=new string(Path.GetInvalidFileNameChars());
            string safe=clean;
            foreach(char ch in invalid)safe=safe.Replace(ch.ToString(),"");
            string direct=Path.Combine(root,clean);
            if(Directory.Exists(direct))return direct;
            string wrapped=Path.Combine(root,"《"+clean+"》");
            if(Directory.Exists(wrapped))return wrapped;
            if(safe!=""&&safe!=clean){
                string safeDir=Path.Combine(root,safe);
                if(Directory.Exists(safeDir))return safeDir;
            }
            return direct;
        }

        internal static Tuple<bool,string> SendRoughCuts(string projectName,string workspaceDir,string roughCutDir,string aspectHint,string[] files,bool autoStart){
            int port;string exe;
            if(!IsXingJiangOnline(out port,out exe))return Tuple.Create(false,"星酱声幕未运行");
            try{
                string json=Data.Serialize(Data.Map(
                    "protocol",1,
                    "projectName",projectName??"",
                    "workspaceDir",workspaceDir??"",
                    "roughCutDir",roughCutDir??"",
                    "aspectHint",aspectHint??"",
                    "files",files??new string[0],
                    "autoStart",autoStart
                ));
                byte[] bytes=Encoding.UTF8.GetBytes(json);
                var req=(HttpWebRequest)WebRequest.Create("http://127.0.0.1:"+port+"/api/handoff");
                req.Method="POST";
                req.ContentType="application/json; charset=utf-8";
                req.ContentLength=bytes.Length;
                req.Timeout=2000;
                req.ReadWriteTimeout=2000;
                using(var s=req.GetRequestStream())s.Write(bytes,0,bytes.Length);
                using(var resp=(HttpWebResponse)req.GetResponse())
                using(var r=new StreamReader(resp.GetResponseStream(),Encoding.UTF8)){
                    var res=Data.Parse(r.ReadToEnd());
                    return Tuple.Create(Data.Bool(res,"ok"),Data.Text(res,"message"));
                }
            }catch(Exception error){
                return Tuple.Create(false,"发送失败："+error.Message);
            }
        }

        internal static void LaunchXingJiang(string configuredExe,string handoffJson){
            string targetExe=(configuredExe??"").Trim();
            string args="";
            string workDir="";
            if(targetExe!=""&&File.Exists(targetExe)){
                workDir=Path.GetDirectoryName(targetExe);
            }else{
                string[] exeCandidates={
                    @"D:\自动化\dist\XingJiangSubStudio\XingJiangSubStudio.exe",
                    @"D:\自动化\dist\星酱声幕\星酱声幕.exe",
                    @"D:\自动化\dist\星酱声幕.exe"
                };
                string foundExe=exeCandidates.FirstOrDefault(File.Exists);
                if(foundExe!=null){
                    targetExe=foundExe;
                    workDir=Path.GetDirectoryName(foundExe);
                }else{
                    string pyw=@"D:\自动化\.venv\Scripts\pythonw.exe";
                    string py=File.Exists(pyw)?pyw:@"D:\自动化\.venv\Scripts\python.exe";
                    string src=@"D:\自动化\src\drama_studio\app.py";
                    if(!File.Exists(py)||!File.Exists(src))throw new InvalidOperationException("未找到星酱声幕程序路径，请在设置中指定。");
                    targetExe=py;
                    workDir=@"D:\自动化";
                    args="-m drama_studio.app";
                }
            }
            if(!String.IsNullOrEmpty(handoffJson)){
                Directory.CreateDirectory(BridgeDir);
                string tmpFile=Path.Combine(BridgeDir,"handoff-"+Guid.NewGuid().ToString("N")+".json");
                File.WriteAllText(tmpFile,handoffJson,new UTF8Encoding(false));
                args=(args==""?"":args+" ")+"--handoff-file \""+tmpFile+"\"";
            }
            var info=new ProcessStartInfo(targetExe,args){WorkingDirectory=workDir,UseShellExecute=false};
            if(targetExe.EndsWith("python.exe",StringComparison.OrdinalIgnoreCase)){
                info.EnvironmentVariables["PYTHONPATH"]=@"D:\自动化\src";
                info.CreateNoWindow=true;
            }
            Process.Start(info);
        }

        internal static void InitializeProjectFromTemplate(string templateDir,string projectDir){
            if(String.IsNullOrWhiteSpace(projectDir))throw new InvalidOperationException("项目目录无效。");
            Directory.CreateDirectory(projectDir);
            string[] defaultSubDirs={"codex",@"交付\720",@"交付\字幕",@"交付\成片",@"交付\无字幕",@"交付\无音乐",@"交付\时间线",@"交付\素材","剪辑","生成","粗剪"};
            foreach(string sub in defaultSubDirs)Directory.CreateDirectory(Path.Combine(projectDir,sub));
            if(String.IsNullOrWhiteSpace(templateDir)||!Directory.Exists(templateDir))return;
            string srcRoot=Path.GetFullPath(templateDir).TrimEnd('\\');
            foreach(string dir in Directory.GetDirectories(srcRoot,"*",SearchOption.AllDirectories)){
                string rel=dir.Substring(srcRoot.Length).TrimStart('\\');
                if(rel!="")Directory.CreateDirectory(Path.Combine(projectDir,rel));
            }
            foreach(string file in Directory.GetFiles(srcRoot,"*",SearchOption.AllDirectories)){
                string rel=file.Substring(srcRoot.Length).TrimStart('\\');
                if(rel=="")continue;
                string dest=Path.Combine(projectDir,rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dest));
                if(!File.Exists(dest))File.Copy(file,dest,false);
            }
        }

        public void Dispose(){
            try{if(cts!=null)cts.Cancel();}catch{}
            try{if(listener!=null){listener.Stop();listener.Close();}}catch{}
            listener=null;
        }
    }
}
