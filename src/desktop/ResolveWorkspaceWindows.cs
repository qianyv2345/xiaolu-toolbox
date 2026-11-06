using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using Xiaolu.Jianying;

namespace Xiaolu.Desktop {
    // Resolve dual-screen mode exposes a project window plus a Qt window named
    // "Resolve". Track these specific workspace handles, not every same-PID popup.
    internal sealed class ResolveWorkspaceWindows {
        internal DesktopWindow[] Windows;internal DesktopWindow Initial;
        [DllImport("user32.dll")]static extern bool IsWindowEnabled(IntPtr window);
        [DllImport("user32.dll")]static extern IntPtr SendMessageTimeout(IntPtr window,uint message,IntPtr wParam,IntPtr lParam,uint flags,uint timeout,out IntPtr result);
        static bool Primary(string title){return title=="DaVinci Resolve"||title=="DaVinci Resolve Studio"||title.StartsWith("DaVinci Resolve - ",StringComparison.Ordinal)||title.StartsWith("DaVinci Resolve Studio - ",StringComparison.Ordinal);}
        static bool Large(DesktopWindow window){return window.Bounds.Width>=800&&window.Bounds.Height>=500;}
        internal static ResolveWorkspaceWindows FromWindows(DesktopWindow[] windows,IntPtr foreground,bool activate,bool allowBusy=false){
            if(windows.Select(w=>w.ProcessId).Distinct().Count()!=1)throw new InvalidOperationException("未找到唯一达芬奇进程，请关闭额外启动的达芬奇后重试。双屏模式可以保留。");
            var roots=windows.Where(w=>Primary(w.Title??"")&&Large(w)&&RegexQt(w.ClassName)).ToArray();
            if(roots.Length!=1)throw new InvalidOperationException("无法确认达芬奇项目窗口，请关闭弹窗并回到剪辑页面。");
            var root=roots[0];var allowed=windows.Where(w=>w.Handle==root.Handle||(w.Title=="Resolve"&&w.ClassName==root.ClassName&&Large(w))).ToArray();
            var initial=allowed.FirstOrDefault(w=>w.Handle==foreground);
            if(initial==null){
                if(!(allowBusy&&windows.Any(w=>w.Handle==foreground))&&(!activate||windows.Any(w=>w.Handle==foreground)))throw new InvalidOperationException("请关闭达芬奇弹窗，回到任一屏的剪辑工作区后重试。");
                initial=root;
            }
            return new ResolveWorkspaceWindows{Windows=allowed,Initial=initial};
        }
        static bool RegexQt(string name){return name!=null&&name.StartsWith("Qt",StringComparison.Ordinal)&&name.EndsWith("QWindowIcon",StringComparison.Ordinal);}
        internal static ResolveWorkspaceWindows Read(bool activate,bool allowBusy=false){
            var windows=NativeDesktop.Windows().Where(w=>{try{using(var p=Process.GetProcessById(w.ProcessId))return p.ProcessName.Equals("Resolve",StringComparison.OrdinalIgnoreCase);}catch{return false;}}).ToArray();
            var result=FromWindows(windows,NativeDesktop.GetForegroundWindow(),activate,allowBusy);if(!allowBusy)result.RequireEnabled();return result;
        }
        internal int ProcessId {get{return Initial.ProcessId;}}
        internal ResolveInputState InputState(IntPtr dialog){
            foreach(var item in Windows)if(NativeDesktop.ProcessId(item.Handle)!=item.ProcessId)return ResolveInputState.Closed;
            var foreground=NativeDesktop.GetForegroundWindow();
            if(foreground==IntPtr.Zero)return ResolveInputState.Busy;
            if(NativeDesktop.ProcessId(foreground)!=ProcessId)return ResolveInputState.Outside;
            bool target=dialog!=IntPtr.Zero?foreground==dialog:Windows.Any(w=>w.Handle==foreground);
            if(!target||!IsWindowEnabled(foreground)||(dialog==IntPtr.Zero&&Windows.Any(w=>!IsWindowEnabled(w.Handle))))return ResolveInputState.Busy;
            IntPtr result;
            return SendMessageTimeout(foreground,0,IntPtr.Zero,IntPtr.Zero,2,50,out result)!=IntPtr.Zero?ResolveInputState.Ready:ResolveInputState.Busy;
        }
        internal DesktopWindow Foreground(IntPtr foreground){
            var result=Windows.FirstOrDefault(w=>w.Handle==foreground);if(result==null)throw new InvalidOperationException("前台已离开达芬奇双屏工作区，或出现其他弹窗，定格操作已停止。");return result;
        }
        internal void RequireEnabled(){foreach(var window in Windows)if(!IsWindowEnabled(window.Handle)||NativeDesktop.ProcessId(window.Handle)!=window.ProcessId)throw new InvalidOperationException("达芬奇工作区被弹窗阻挡或已关闭，请关闭弹窗后重试。");}
        internal DesktopWindow Current(){RequireEnabled();var window=Foreground(NativeDesktop.GetForegroundWindow());NativeDesktop.RequireForeground(window.Handle);return window;}
    }
}
