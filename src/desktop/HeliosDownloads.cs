using System;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Threading;
using System.Threading.Tasks;

namespace Xiaolu.Desktop {
    // The browser sends only video metadata. Downloads and durable numbering belong
    // to the desktop, so tab navigation cannot interrupt an accepted download.
    internal sealed class HeliosDownloads:IDisposable {
        internal const int Port=18797;
        readonly object gate=new object(),ioGate=new object();
        string lastScan="";
        readonly string settingsPath,statePath;
        readonly Action<string,string> transfer;
        Dictionary<string,object> settings,state;
        long settingsVersion,writtenSettingsVersion,stateVersion,writtenStateVersion;
        readonly Queue<Tuple<string,string>> queue=new Queue<Tuple<string,string>>();
        readonly HashSet<string> queued=new HashSet<string>();
        readonly Dictionary<string,object[]> numberingNotes=new Dictionary<string,object[]>();
        TcpListener listener;bool working,disposed,upgradePaused;int activeConnections;HttpWebRequest activeRequest;
        internal bool TryPrepareUpgrade(){lock(gate){if(working||queue.Count>0||activeConnections>0)return false;upgradePaused=true;return true;}}
        internal void CancelUpgrade(){lock(gate)upgradePaused=false;}
        internal event Action Changed;
        internal readonly HeliosReferenceStore References;
        internal sealed class PairRequest {
            internal string Challenge,Origin,Project,State="pending",Error="";
            internal DateTime Expires;
            internal bool ReferenceOnly;
        }
        readonly Dictionary<string,PairRequest> pairs=new Dictionary<string,PairRequest>();
        internal event Action<PairRequest> PairRequested;
        internal object BeginPair(string origin,string project,string challenge,bool referenceOnly=false){
            Guid id;if(!Guid.TryParse(project,out id)||!System.Text.RegularExpressions.Regex.IsMatch(challenge??"",@"^[a-f0-9]{64}$"))throw new InvalidOperationException("连接请求无效。");
            PairRequest pair;
            lock(gate){
                foreach(string key in pairs.Where(p=>p.Value.Expires<=DateTime.UtcNow).Select(p=>p.Key).ToArray())pairs.Remove(key);
                if(pairs.TryGetValue(challenge,out pair)){if(pair.Origin!=origin||pair.Project!=project||pair.ReferenceOnly!=referenceOnly)throw new InvalidOperationException("请求来源不一致。");return Data.Map("ok",true,"state",pair.State);}
                if(!referenceOnly&&!Directory.Exists(Root))throw new InvalidOperationException("请先在工具箱 Helios 页面选择保存目录。");
                if(!referenceOnly&&Project!=""&&Project!=project)throw new InvalidOperationException("请先在工具箱解除原项目绑定，再连接新项目。");
                if(pairs.Values.Any(p=>p.State=="pending"))throw new InvalidOperationException("工具箱已有待确认连接，请先处理该窗口。");
                pair=new PairRequest{Challenge=challenge,Origin=origin,Project=project,ReferenceOnly=referenceOnly,Expires=DateTime.UtcNow.AddMinutes(2)};pairs[challenge]=pair;
            }
            var handler=PairRequested;if(handler==null){CompletePair(pair,false);throw new InvalidOperationException("工具箱确认窗口尚未准备，请重试。");}
            handler(pair);return Data.Map("ok",true,"state","pending");
        }
        internal void CompletePair(PairRequest pair,bool allow){
            lock(gate){
                if(!pairs.ContainsKey(pair.Challenge)||pair.State!="pending")return;
                if(pair.Expires<=DateTime.UtcNow){pair.State="expired";return;}
                if(!allow){pair.State="denied";return;}
                try{if(!pair.ReferenceOnly){Bind(pair.Project);Configure(Root,true);}settings["extensionOrigin"]=pair.Origin;SaveSettings();pair.State="approved";}
                catch(Exception e){pair.State="denied";pair.Error=e.Message;throw;}
            }Notify();
        }
        internal object PollPair(string origin,string challenge){
            lock(gate){
                PairRequest pair;if(!pairs.TryGetValue(challenge??"",out pair)||pair.Origin!=origin)throw new InvalidOperationException("连接请求不存在，请重新连接。");
                if(pair.Expires<=DateTime.UtcNow){pairs.Remove(challenge);throw new InvalidOperationException("确认已超时，请重新连接。");}
                return Data.Map("ok",true,"state",pair.State,"error",pair.Error,"token",pair.State=="approved"?Token:"","project",pair.Project,"referenceOnly",pair.ReferenceOnly);
            }
        }
        internal string Root {get{lock(gate)return Data.Text(settings,"root");}}
        internal string Token {get{lock(gate)return Data.Text(settings,"token");}}
        internal string Project {get{lock(gate)return Data.Text(settings,"project");}}
        internal bool Enabled {get{lock(gate)return Data.Bool(settings,"enabled");}}
        internal string ListenerError="";
        internal HeliosDownloads(string folder,Action<string,string> testTransfer=null){
            References=new HeliosReferenceStore(folder);
            settingsPath=Path.Combine(folder,"Helios下载设置.json");statePath=Path.Combine(folder,"Helios下载记录.json");transfer=testTransfer??Download;
            settings=Load(settingsPath);state=Load(statePath);
            if(Data.Text(settings,"token")==""){byte[] bytes=new byte[32];using(var rng=RandomNumberGenerator.Create())rng.GetBytes(bytes);settings["token"]=Convert.ToBase64String(bytes);SaveSettings();}
            if(!state.ContainsKey("groups"))state["groups"]=Data.Map();
            if(!state.ContainsKey("jobs"))state["jobs"]=Data.Map();
            if(!state.ContainsKey("dismissedNotes"))state["dismissedNotes"]=Data.Map();
            foreach(var job in Jobs())if(Data.Text(job,"status")=="下载中"||Data.Text(job,"status")=="排队中"){job["status"]="已中断";job["error"]="请在插件点击补下载重试";}
            SaveState();
        }
        static Dictionary<string,object> Load(string path){return File.Exists(path)?Data.Obj(Data.Parse(File.ReadAllText(path,Encoding.UTF8))):Data.Obj(Data.Map());}
        void SaveSettings(){
            long version;string payload;
            lock(gate){version=++settingsVersion;payload=Data.Serialize(settings);}
            WriteSettingsPayload(version,payload);
        }
        void WriteSettingsPayload(long version,string payload){
            lock(ioGate){if(version<=writtenSettingsVersion)return;SettingsFile.Write(settingsPath,payload);writtenSettingsVersion=version;}
        }
        void SaveState(){
            long version;string payload;
            lock(gate){version=++stateVersion;payload=Data.Serialize(state);}
            WriteStatePayload(version,payload);
        }
        void WriteStatePayload(long version,string payload){
            lock(ioGate){if(version<=writtenStateVersion)return;SettingsFile.Write(statePath,payload);writtenStateVersion=version;}
        }
        void CaptureStateSnapshot(out long version,out string payload){version=++stateVersion;payload=Data.Serialize(state);}
        void Notify(){var changed=Changed;if(changed!=null)changed();}
        internal void Configure(string root,bool enabled){
            lock(gate){
                if(enabled){root=Path.GetFullPath(root);if(!Directory.Exists(root))throw new IOException("请先选择已有下载目录。");}
                if(queued.Count>0&&!String.Equals(root,Root,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("下载完成后才能切换目录。");
                if(Project!=""&&Directory.Exists(root))BindDirectory(root,Project);
                if(!String.Equals(root,Root,StringComparison.OrdinalIgnoreCase))numberingNotes.Clear();
                settings["root"]=root;settings["enabled"]=enabled;SaveSettings();
            }Notify();
        }
        internal object Bind(string project){
            Guid id;if(!Guid.TryParse(project,out id))throw new InvalidOperationException("项目编号无效。");
            lock(gate){
                if(Project!=""&&Project!=project)throw new InvalidOperationException("请先在工具箱解除原项目绑定，再连接新项目。");
                if(Directory.Exists(Root))BindDirectory(Root,project);
                settings["project"]=project;SaveSettings();Notify();return Status();
            }
        }
        static void BindDirectory(string root,string project){
            string marker=Path.Combine(root,".xiaolu-helios-project.json");
            if(File.Exists(marker)){if(Data.Text(Data.Parse(File.ReadAllText(marker,Encoding.UTF8)),"project")!=project)throw new InvalidOperationException("这个目录已用于另一部剧，请为当前项目选择另一个目录。");return;}
            using(var stream=new FileStream(marker,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                byte[] bytes=Encoding.UTF8.GetBytes(Data.Serialize(Data.Map("project",project)));stream.Write(bytes,0,bytes.Length);stream.Flush(true);
            }
        }
        internal void Unbind(){lock(gate){if(queued.Count>0)throw new InvalidOperationException("请等待下载结束。");numberingNotes.Clear();settings["project"]="";settings["enabled"]=false;settings["extensionOrigin"]="";byte[] bytes=new byte[32];using(var rng=RandomNumberGenerator.Create())rng.GetBytes(bytes);settings["token"]=Convert.ToBase64String(bytes);SaveSettings();}Notify();}
        IEnumerable<Dictionary<string,object>> Jobs(){return Data.Obj(state["jobs"]).Values.Select(Data.Obj);}
        IEnumerable<object> VisibleNotes(){return numberingNotes.Values.SelectMany(n=>n).Where(n=>!Data.Bool(state["dismissedNotes"],Data.Text(n,"noticeKey")));}
        internal void ClearRecords(bool skippedOnly){
            lock(gate){
                foreach(var note in VisibleNotes().ToArray())Data.Obj(state["dismissedNotes"])[Data.Text(note,"noticeKey")]=true;
                if(!skippedOnly)foreach(var job in Jobs())if(!queued.Contains(Data.Text(job,"key")))job["hidden"]=true;
                SaveState();
            }Notify();
        }
        internal object[] Rows(){lock(gate)return VisibleNotes().Concat(Jobs().Where(j=>!Data.Bool(j,"hidden")).OrderByDescending(j=>Data.Text(j,"created"))).Select(j=>Data.Parse(Data.Serialize(j))).ToArray();}
        internal object Status(){lock(gate)return Data.Map("ok",true,"namingVersion",2,"enabled",Enabled,"root",Root,"project",Project,"queued",queued.Count,"completed",Jobs().Count(j=>Data.Text(j,"status")=="已完成"),"failed",Jobs().Count(j=>Data.Text(j,"status")=="失败"||Data.Text(j,"status")=="已中断"),"skipped",VisibleNotes().Count(),"lastScan",lastScan);}
        internal static string ParseShotNumber(string number,int episode){
            var match=System.Text.RegularExpressions.Regex.Match(number??"",@"\A([0-9]{1,5})-([0-9]{1,5})([A-Za-z]?)\z");
            if(!match.Success)throw new InvalidOperationException("编号格式错误，请在提示词第一行写 提示词编号：59-03。");
            int sourceEpisode=Int32.Parse(match.Groups[1].Value),shot=Int32.Parse(match.Groups[2].Value);
            if(sourceEpisode!=episode)throw new InvalidOperationException("提示词编号的集数与当前网页集数不一致，请核对后修改。");
            if(shot<1)throw new InvalidOperationException("镜头编号须从01开始。");
            return shot.ToString("D2")+match.Groups[3].Value.ToUpperInvariant();
        }
        static string JobShot(object job){
            string shot=Data.Text(job,"shot");int number;
            return Int32.TryParse(shot,out number)?number.ToString("D2"):shot;
        }
        internal static Uri VideoUri(string url,string project){
            Uri uri;if(!Uri.TryCreate(url,UriKind.Absolute,out uri)||uri.Scheme!="https"||uri.Host!="helios.tos-cn-beijing.volces.com"||!uri.IsDefaultPort||uri.UserInfo!=""||!uri.AbsolutePath.StartsWith("/projects/"+project+"/videos/",StringComparison.Ordinal)||!uri.AbsolutePath.EndsWith(".mp4",StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("不是当前项目的 Helios 视频地址。");
            return uri;
        }
        static string Hash(string text){using(var sha=SHA256.Create())return BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(text))).Replace("-","").ToLowerInvariant();}
        internal object Scan(object request){
            lock(gate){
                if(upgradePaused)throw new InvalidOperationException("工具箱正在切换版本，请稍后重试。");
                if(!Enabled)throw new InvalidOperationException("请先在工具箱启用下载接收。");
                if(Data.Number(request,"namingVersion")!=2)throw new InvalidOperationException("请更新 Helios 视频下载扩展至 v1.1.1，并刷新网页，使用提示词编号下载。");
                string project=Data.Text(request,"project");if(project==""||project!=Project)throw new InvalidOperationException("网页项目与工具箱绑定不一致。");
                int chapter=Data.Number(request,"chapter"),episode=Data.Number(request,"episode",-1);
                var clips=Data.Items(Data.Get(request,"clips")).OrderBy(c=>Data.Number(c,"order")).ThenBy(c=>Data.Number(c,"id")).ToArray();
                if(chapter<=0||episode<0||episode>99999||clips.Length>2000)throw new InvalidOperationException("剧集或分镜信息无效。");
                if(clips.Any(c=>Data.Number(c,"id")<=0)||clips.Select(c=>Data.Number(c,"id")).Distinct().Count()!=clips.Length)throw new InvalidOperationException("分镜编号重复或无效。");
                foreach(var c in clips)if(Data.Text(c,"url")!="")VideoUri(Data.Text(c,"url"),project);
                var groups=Data.Obj(state["groups"]);string chapterKey=project+":"+chapter;
                var map=Data.Obj(Data.Get(groups,chapterKey));groups[chapterKey]=map;
                bool first=!map.ContainsKey("initialized"),existing=Data.Bool(request,"includeExisting");
                var observed=Data.Obj(Data.Get(map,"observed"));map["observed"]=observed;
                lastScan=DateTime.Now.ToString("HH:mm:ss");
                int accepted=0;var notes=new List<object>();
                for(int index=0;index<clips.Length;index++){
                    var clip=clips[index];string id=Data.Text(clip,"id"),url=Data.Text(clip,"url");
                    if(Data.Text(clip,"status")!="completed"||url=="")continue;
                    string identity=VideoUri(url,project).GetLeftPart(UriPartial.Path),key=Hash(chapterKey+":"+id+":"+identity);
                    var jobs=Data.Obj(state["jobs"]);var job=Data.Obj(Data.Get(jobs,key));
                    if(job.Count>0&&(queued.Contains(key)||Data.Text(job,"status")=="已完成"&&File.Exists(Data.Text(job,"path"))))continue;
                    string shot;
                    try{
                        string number=Data.Text(clip,"shotNumber");
                        if(number=="")throw new InvalidOperationException(Data.Text(clip,"numberError")==""?"未设置编号，请在提示词第一行写 提示词编号：59-03。":"编号格式错误，请在提示词第一行写 提示词编号：59-03。");
                        shot=ParseShotNumber(number,episode);
                    }catch(InvalidOperationException error){
                        notes.Add(Data.Map("noticeKey",Hash(chapterKey+":"+id+":"+identity+":"+error.Message),"episode",episode,"clip",Convert.ToInt32(id),"name","","status","已跳过","error",error.Message));continue;
                    }
                    bool seen=Data.Text(observed,id)==identity;observed[id]=identity;
                    if(job.Count>0){
                        if(!existing)continue;
                    }else{
                        if((first||seen)&&!existing)continue;
                        int sequence=Jobs().Where(j=>Data.Text(j,"project")==project&&Data.Number(j,"chapter")==chapter&&JobShot(j)==shot).Select(j=>Data.Number(j,"sequence")).DefaultIfEmpty(0).Max()+1;
                        string name=episode+"-"+shot+"-"+sequence.ToString("D2")+"-"+Guid.NewGuid().ToString("N").Substring(0,8)+".mp4";
                        string folder=Path.Combine(Root,episode.ToString());
                        job=Data.Obj(Data.Map("key",key,"project",project,"chapter",chapter,"episode",episode,"clip",Convert.ToInt32(id),"shot",shot,"promptNumber",episode+"-"+shot,"sequence",sequence,"name",name,"path",Path.Combine(folder,name),"created",DateTime.UtcNow.ToString("o")));
                        jobs[key]=job;
                    }
                    job["hidden"]=false;job["status"]="排队中";job["error"]="";queued.Add(key);queue.Enqueue(Tuple.Create(key,url));accepted++;
                }
                numberingNotes[chapterKey]=notes.ToArray();
                map["initialized"]=true;SaveState();
                if(!working&&queue.Count>0){working=true;Task.Run((Action)Work);}
                Notify();return Data.Map("ok",true,"accepted",accepted,"skipped",notes.Count,"status",Status());
            }
        }
        void Work(){
            while(true){
                Tuple<string,string> item;Dictionary<string,object> job;long ver;string payload;
                lock(gate){if(disposed||queue.Count==0){working=false;return;}item=queue.Dequeue();job=Data.Obj(Data.Get(state["jobs"],item.Item1));job["status"]="下载中";CaptureStateSnapshot(out ver,out payload);}
                WriteStatePayload(ver,payload);
                Notify();
                string final=Data.Text(job,"path"),temp=final+".xiaolu-part";
                try{
                    Directory.CreateDirectory(Path.GetDirectoryName(final));
                    if(File.Exists(final))throw new IOException("目标文件已存在，请人工核对，未覆盖。");
                    if(File.Exists(temp))File.Delete(temp); // our reserved unfinished file
                    transfer(item.Item2,temp);
                    using(var stream=File.OpenRead(temp)){byte[] header=new byte[12];if(stream.Length<16||stream.Read(header,0,12)!=12||Encoding.ASCII.GetString(header,4,4)!="ftyp")throw new IOException("下载结果不是完整的 MP4 文件。");}
                    lock(gate){if(disposed)throw new IOException("工具箱已退出，任务可补下载重试。");}
                    File.Move(temp,final);
                    long len=new FileInfo(final).Length;
                    lock(gate){job["status"]="已完成";job["bytes"]=len;job["error"]="";}
                }catch(Exception error){lock(gate){job["status"]="失败";job["error"]=error is WebException?"网络下载失败，请在插件补下载重试。":error.Message;}}
                finally{
                    try{if(File.Exists(temp))File.Delete(temp);}catch(IOException){}
                    lock(gate){queued.Remove(item.Item1);CaptureStateSnapshot(out ver,out payload);}
                    WriteStatePayload(ver,payload);
                    Notify();
                }
            }
        }
        void Download(string url,string path){
            ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
            var request=(HttpWebRequest)WebRequest.Create(url);request.AllowAutoRedirect=false;request.Timeout=30000;request.ReadWriteTimeout=30000;
            lock(gate){if(disposed)throw new IOException("工具箱已退出。");activeRequest=request;}
            try{using(var response=(HttpWebResponse)request.GetResponse()){
                if(response.StatusCode!=HttpStatusCode.OK)throw new IOException("视频地址返回异常，请重新补下载。");
                if(response.ContentLength>4L*1024*1024*1024)throw new IOException("视频超过4GB上限。");
                using(var input=response.GetResponseStream())using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    byte[] buffer=new byte[128*1024];int count;long total=0;
                    while((count=input.Read(buffer,0,buffer.Length))>0){total+=count;if(total>4L*1024*1024*1024)throw new IOException("视频超过4GB上限。");output.Write(buffer,0,count);}
                    if(response.ContentLength>=0&&total!=response.ContentLength)throw new IOException("视频下载不完整。");output.Flush(true);
                }
            }}finally{lock(gate)activeRequest=null;}
        }
        internal void Start(int port=Port){try{listener=new TcpListener(IPAddress.Loopback,port);listener.Start();Task.Run((Action)Listen);}catch(Exception e){ListenerError="联动端口被占用："+e.Message;}}
        void Listen(){while(!disposed){try{var client=listener.AcceptTcpClient();Task.Run(()=>Serve(client));}catch(SocketException){if(disposed)return;}catch(ObjectDisposedException){return;}}}
        void Serve(TcpClient client){
            bool registered=false;
            using(client){try{
                lock(gate){if(disposed||upgradePaused)return;activeConnections++;registered=true;}
                client.ReceiveTimeout=5000;client.SendTimeout=5000;
                using(var stream=client.GetStream()){
                    var header=new List<byte>();int b;
                    while(header.Count<16384&&(b=stream.ReadByte())>=0){header.Add((byte)b);int n=header.Count;if(n>=4&&header[n-4]==13&&header[n-3]==10&&header[n-2]==13&&header[n-1]==10)break;}
                    string[] lines=Encoding.ASCII.GetString(header.ToArray()).Split(new[]{"\r\n"},StringSplitOptions.None);
                    string[] first=lines[0].Split(' ');if(first.Length!=3)return;
                    var headers=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);foreach(string line in lines.Skip(1)){int colon=line.IndexOf(':');if(colon>0)headers[line.Substring(0,colon)]=line.Substring(colon+1).Trim();}
                    string origin=headers.ContainsKey("Origin")?headers["Origin"]:"";
                    bool extension=System.Text.RegularExpressions.Regex.IsMatch(origin,@"^chrome-extension://[a-p]{32}$");
                    if(!extension){Reply(stream,403,"",Data.Map("ok",false,"error","仅接受浏览器扩展连接"));return;}
                    if(first[0]=="OPTIONS"){Reply(stream,200,origin,Data.Map("ok",true));return;}
                    int length=0;if(headers.ContainsKey("Content-Length")&&!Int32.TryParse(headers["Content-Length"],out length)||length<0||length>(first[1]=="/reference/save"?24:2)*1024*1024||headers.ContainsKey("Transfer-Encoding")){Reply(stream,400,origin,Data.Map("ok",false,"error","请求大小无效"));return;}
                    byte[] body=new byte[length];for(int offset=0;offset<length;){int count=stream.Read(body,offset,length-offset);if(count==0)throw new IOException();offset+=count;}
                    object result;
                    try{var data=length==0?Data.Map():Data.Parse(Encoding.UTF8.GetString(body));
                        if(first[0]=="POST"&&first[1]=="/reference/pair/start")result=BeginPair(origin,Data.Text(data,"project"),Data.Text(data,"challenge"),true);
                        else if(first[0]=="POST"&&first[1]=="/pair/start")result=BeginPair(origin,Data.Text(data,"project"),Data.Text(data,"challenge"));
                        else if(first[0]=="POST"&&first[1]=="/pair/poll")result=PollPair(origin,Data.Text(data,"challenge"));
                        else if(!headers.ContainsKey("X-Xiaolu-Token")||headers["X-Xiaolu-Token"]!=Token||(Data.Text(settings,"extensionOrigin")!=""&&Data.Text(settings,"extensionOrigin")!=origin)){Reply(stream,403,origin,Data.Map("ok",false,"error","请在插件点击连接，并在工具箱允许连接。"));return;}
                        else if((first[0]=="GET"||first[0]=="POST")&&first[1]=="/status")result=Status();
                        else if(first[0]=="POST"&&first[1]=="/reference/load")result=References.Load(Data.Text(data,"project"));
                        else if(first[0]=="POST"&&first[1]=="/reference/chunk")result=References.Chunk(data);
                        else if(first[0]=="POST"&&first[1]=="/reference/save"){result=References.Save(data);Notify();}
                        else if(first[0]=="POST"&&first[1]=="/bind")result=Bind(Data.Text(data,"project"));
                        else if(first[0]=="POST"&&first[1]=="/scan")result=Scan(data);
                        else throw new InvalidOperationException("接口不存在");
                        Reply(stream,200,origin,result);
                    }catch(Exception e){Reply(stream,400,origin,Data.Map("ok",false,"error",e.Message));}
                }
            }catch(IOException){}catch(SocketException){}catch(ObjectDisposedException){}
            finally{if(registered)lock(gate)activeConnections--;}}
        }
        static void Reply(Stream stream,int code,string origin,object result){byte[] body=Encoding.UTF8.GetBytes(Data.Serialize(result));string header="HTTP/1.1 "+code+" "+(code==200?"OK":"Error")+"\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: "+body.Length+"\r\nConnection: close\r\nCache-Control: no-store\r\n"+(origin==""?"":"Access-Control-Allow-Origin: "+origin+"\r\nVary: Origin\r\nAccess-Control-Allow-Methods: GET, POST, OPTIONS\r\nAccess-Control-Allow-Headers: Content-Type, X-Xiaolu-Token\r\n")+"\r\n";byte[] bytes=Encoding.ASCII.GetBytes(header);stream.Write(bytes,0,bytes.Length);stream.Write(body,0,body.Length);}
        public void Dispose(){lock(gate){disposed=true;if(activeRequest!=null)activeRequest.Abort();if(listener!=null)listener.Stop();}}
    }
}
