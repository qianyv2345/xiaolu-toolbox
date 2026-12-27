using System;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed class ReleaseUpdate {
        internal const string Repository="qianyv2345/xiaolu-toolbox";
        internal string Tag,Notes;
        internal string Page {get{return "https://github.com/"+Repository+"/releases/tag/"+Uri.EscapeDataString(Tag);}}
        internal static ReleaseUpdate Newer(object release,Version installed){
            if(Data.Get(release,"draft") as bool?!=false||Data.Get(release,"prerelease") as bool?!=false)return null;
            string tag=Data.Text(release,"tag_name");Version candidate;
            if(!Regex.IsMatch(tag,@"^[vV]?\d+(?:\.\d+){1,3}$")||!Version.TryParse(tag.TrimStart('v','V'),out candidate))return null;
            Func<Version,Version> full=v=>new Version(v.Major,v.Minor,Math.Max(0,v.Build),Math.Max(0,v.Revision));
            if(full(candidate)<=full(installed))return null;
            return new ReleaseUpdate{Tag=tag,Notes=Data.Text(release,"body").Trim()};
        }
        internal static object Latest(){
            // HttpWebRequest snapshots the protocols at creation. Zero delegates to Windows.
            if((int)ServicePointManager.SecurityProtocol!=0)ServicePointManager.SecurityProtocol|=SecurityProtocolType.Tls12;
            var request=(HttpWebRequest)WebRequest.Create("https://api.github.com/repos/"+Repository+"/releases/latest");
            request.Method="GET";request.Accept="application/vnd.github+json";request.UserAgent="XiaoluToolbox/"+typeof(ReleaseUpdate).Assembly.GetName().Version;
            request.AllowAutoRedirect=false;request.Timeout=6500;request.ReadWriteTimeout=6500;
            string token=Environment.GetEnvironmentVariable("XIAOLU_GITHUB_TOKEN");
            if(!String.IsNullOrWhiteSpace(token))request.Headers[HttpRequestHeader.Authorization]="Bearer "+token.Trim();
            try{
                using(var response=(HttpWebResponse)request.GetResponse())
                using(var reader=new StreamReader(response.GetResponseStream(),Encoding.UTF8)){
                    if(response.StatusCode!=HttpStatusCode.OK)throw new IOException("GitHub 未返回发布信息。");
                    return Data.Parse(reader.ReadToEnd());
                }
            }catch(WebException error){
                using(var response=error.Response as HttpWebResponse){
                    if(response!=null&&(response.StatusCode==HttpStatusCode.Unauthorized||response.StatusCode==HttpStatusCode.Forbidden||response.StatusCode==HttpStatusCode.NotFound))
                        throw new IOException("无法读取私有仓库的发行版。请检查发布访问权限、XIAOLU_GITHUB_TOKEN 或 GitHub 请求限额。");
                }
                throw new IOException("暂时无法连接 GitHub，请稍后重试。");
            }
        }
    }
    internal sealed partial class MainForm {
        Timer releaseTimer;bool checkingRelease;
        void StartReleaseChecks(){
            if(testMode)return;
            releaseTimer=new Timer{Interval=(int)TimeSpan.FromHours(6).TotalMilliseconds};
            releaseTimer.Tick+=async(s,e)=>await CheckRelease(false);
            releaseTimer.Start();
        }
        async Task CheckRelease(bool manual){
            if(checkingRelease||exiting)return;
            checkingRelease=true;
            if(manual)SetStatus("正在检查工具箱更新…");
            try{
                var latest=await Task.Run(()=>ReleaseUpdate.Newer(ReleaseUpdate.Latest(),typeof(MainForm).Assembly.GetName().Version));
                if(IsDisposed||exiting)return;
                if(latest==null){if(manual)SetStatus("当前没有更高的正式版本。");return;}
                string stamp=Path.Combine(Settings.Folder,"已提醒发行版.txt");
                if(!manual&&File.Exists(stamp)&&File.ReadAllText(stamp).Trim()==latest.Tag)return;
                string notes=latest.Notes;
                if(notes.Length>320)notes=notes.Substring(0,320)+"…";
                Notify("工具箱有新版本 "+latest.Tag,notes.Length==0?"打开发布页查看版本说明。":notes,15000,"查看发布页",()=>{
                    try{Process.Start(new ProcessStartInfo(latest.Page){UseShellExecute=true});}catch(Exception err){SetStatus(err.Message);}
                });
                SettingsFile.Write(stamp,latest.Tag);
            }catch(Exception error){if(manual&&!IsDisposed&&!exiting)SetStatus("检查更新失败。"+error.Message);}
            finally{checkingRelease=false;}
        }
    }
}
