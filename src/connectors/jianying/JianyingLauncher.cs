using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Win32;

namespace Xiaolu.Jianying {
    internal static class JianyingLauncher {
        const string ExecutableName="JianyingPro.exe";

        static string InFolder(string folder){
            if(String.IsNullOrWhiteSpace(folder)||!Path.IsPathRooted(folder))return null;
            string path=Path.Combine(folder,ExecutableName);
            return File.Exists(path)?path:null;
        }

        internal static string FindExecutable(){
            const string software=@"SOFTWARE\Microsoft\Windows\CurrentVersion\";
            foreach(var hive in new[]{RegistryHive.CurrentUser,RegistryHive.LocalMachine}){
                foreach(var view in new[]{RegistryView.Registry64,RegistryView.Registry32}){
                    using(var root=RegistryKey.OpenBaseKey(hive,view)){
                        using(var app=root.OpenSubKey(software+@"App Paths\"+ExecutableName)){
                            string path=app==null?null:(app.GetValue("") as string);
                            if(path!=null){
                                path=path.Trim().Trim('"');
                                if(Path.IsPathRooted(path)&&String.Equals(Path.GetFileName(path),ExecutableName,StringComparison.OrdinalIgnoreCase)&&File.Exists(path))return path;
                            }
                        }
                        using(var install=root.OpenSubKey(software+@"Uninstall\JianyingPro")){
                            if(install==null)continue;
                            string path=InFolder(Convert.ToString(install.GetValue("InstallLocation")).Trim().Trim('"'));
                            if(path!=null)return path;
                            // Some installers only register an icon pointing to uninst.exe beside the launcher.
                            string icon=Convert.ToString(install.GetValue("DisplayIcon")).Trim();
                            int end=icon.LastIndexOf(".exe",StringComparison.OrdinalIgnoreCase);
                            if(end<0)continue;
                            string iconPath=icon.Substring(0,end+4).Trim('"');
                            path=InFolder(Path.GetDirectoryName(iconPath));
                            if(path!=null)return path;
                        }
                    }
                }
            }
            string local=Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            foreach(var folder in new[]{Path.Combine(local,"JianyingPro","Apps"),Path.Combine(local,"JianyingPro"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),"JianyingPro"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),"JianyingPro")}){
                string path=InFolder(folder);
                if(path!=null)return path;
            }
            return null;
        }

        static bool IsRunning(){
            int session;
            using(var current=Process.GetCurrentProcess())session=current.SessionId;
            bool found=false;
            foreach(var process in Process.GetProcessesByName("JianyingPro")){
                using(process){
                    try{if(process.SessionId==session)found=true;}
                    catch(InvalidOperationException){} // An updater or helper can exit during enumeration.
                }
            }
            return found;
        }

        static void Launch(){
            string path=FindExecutable();
            if(path==null)throw new FileNotFoundException("未找到剪映专业版的启动程序，请手动打开剪映后重试。");
            try{
                using(Process.Start(new ProcessStartInfo(path){WorkingDirectory=Path.GetDirectoryName(path),UseShellExecute=false})){}
            }catch(Win32Exception error){
                throw new InvalidOperationException("启动剪映失败："+error.Message+"。请手动打开剪映后重试。",error);
            }
        }

        internal static Task<DesktopWindow> OpenWindow(bool autoStart,Action<string> report,CancellationToken token){
            return OpenWindow(autoStart,report,token,()=>NativeDesktop.FindEditorIfOpen(true),IsRunning,Launch,45000,350);
        }

        internal static async Task<OcrFrame> WaitForMainFrame(Func<DesktopWindow> find,Func<IntPtr> foreground,
            Func<IntPtr,bool> mayWait,Action<IntPtr> activate,Func<DesktopWindow,int,Task<OcrFrame>> read,
            Func<OcrFrame,bool> ready,CancellationToken token,int timeoutMs=45000,int pollMs=300){
            var timer=Stopwatch.StartNew();IntPtr candidate=IntPtr.Zero;int stable=0,misses=0;
            do{
                token.ThrowIfCancellationRequested();NativeDesktop.CheckEscape();
                var main=find();IntPtr active=foreground();
                if(!mayWait(active))throw new ForegroundChangedException("前台已切换到其他应用。回到剪映后可继续未完成项。");
                IntPtr handle=main==null?IntPtr.Zero:main.Handle;
                if(handle!=candidate){
                    candidate=handle;stable=misses=0;
                    if(main!=null&&active!=handle)activate(handle);
                }
                if(main!=null&&active==handle){
                    if(++stable>=2){
                        try{
                            var frame=await read(main,LocalOcr.ModelForMisses(misses++));
                            token.ThrowIfCancellationRequested();
                            if(frame.Window==handle&&foreground()==handle&&ready(frame))return frame;
                        }catch(ForegroundChangedException){stable=0;}catch(OcrSampleException){}
                    }
                }else stable=0;
                await Task.Delay(pollMs,token);
            }while(timer.ElapsedMilliseconds<timeoutMs);
            throw new TimeoutException("剪映主窗口尚未就绪。请检查启动弹窗，回到首页或编辑器后继续未完成项。");
        }
        internal static async Task<DesktopWindow> OpenWindow(bool autoStart,Action<string> report,CancellationToken token,
            Func<DesktopWindow> findWindow,Func<bool> isRunning,Action launch,int timeoutMs,int pollMs){
            token.ThrowIfCancellationRequested();
            NativeDesktop.CheckEscape();
            var window=findWindow();
            if(window!=null)return window;
            if(!autoStart)throw new InvalidOperationException("请打开剪映专业版，或勾选「自动启动剪映」后重试。");
            var timer=Stopwatch.StartNew();
            bool launched=false;
            report("正在等待剪映主窗口，可按 Esc 或点击停止");
            do{
                token.ThrowIfCancellationRequested();
                if(!launched&&!isRunning()){
                    report("正在启动剪映专业版");
                    token.ThrowIfCancellationRequested();
                    launch();
                    launched=true;
                    report("正在等待剪映主窗口，可按 Esc 或点击停止");
                }
                await Task.Delay(pollMs,token);
                token.ThrowIfCancellationRequested();
                NativeDesktop.CheckEscape();
                window=findWindow();
                if(window!=null)return window;
            }while(timer.ElapsedMilliseconds<timeoutMs);
            throw new TimeoutException("未等到剪映主窗口，请打开剪映首页或编辑器，处理启动弹窗后重试。");
        }
    }
}
