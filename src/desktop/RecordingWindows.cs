#if RECORDING
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text;
using Xiaolu.Recording;

namespace Xiaolu.Desktop {
    internal static class CaptureWindowCatalog {
        delegate bool Visitor(IntPtr window,IntPtr data);
        [StructLayout(LayoutKind.Sequential)]struct Rect{internal int Left,Top,Right,Bottom;}
        [DllImport("user32.dll")]static extern bool EnumWindows(Visitor callback,IntPtr data);
        [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")]static extern bool IsIconic(IntPtr window);
        [DllImport("user32.dll")]static extern IntPtr GetAncestor(IntPtr window,uint flags);
        [DllImport("user32.dll")]static extern IntPtr GetShellWindow();
        [DllImport("user32.dll")]static extern IntPtr GetWindow(IntPtr window,uint command);
        [DllImport("user32.dll")]static extern IntPtr GetWindowLongPtrW(IntPtr window,int index);
        [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr window,out uint processId);
        [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr window,out Rect rect);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetWindowText(IntPtr window,StringBuilder text,int count);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr window,StringBuilder text,int count);
        internal static bool IsAvailableDuringRecording(CaptureTarget target){
            if(IsIconic(target.Window)){
                uint processId;
                return IsWindowVisible(target.Window)
                    && GetWindowThreadProcessId(target.Window,out processId)!=0
                    && (target.ProcessId==0||target.ProcessId==processId);
            }
            var current=Read(target.Window);
            return current!=null&&(target.ProcessId==0||target.ProcessId==current.ProcessId);
        }
        internal static CaptureTarget Read(IntPtr window){
            if(!IsWindowVisible(window)||IsIconic(window)||window==GetShellWindow()||GetAncestor(window,2)!=window)return null;
            long style=GetWindowLongPtrW(window,-16).ToInt64(),extended=GetWindowLongPtrW(window,-20).ToInt64();
            if((style&0x40000000L)!=0||(extended&(0x80L|0x08000000L))!=0)return null;
            if(GetWindow(window,4)!=IntPtr.Zero&&(extended&0x40000L)==0)return null;
            int cloaked;if(WindowChrome.DwmGetWindowAttribute(window,14,out cloaked,4)==0&&cloaked!=0)return null;
            var title=new StringBuilder(1024);GetWindowText(window,title,title.Capacity);if(String.IsNullOrWhiteSpace(title.ToString()))return null;
            var name=new StringBuilder(256);GetClassName(window,name,name.Capacity);string cls=name.ToString();
            if(cls.StartsWith("wetype.",StringComparison.OrdinalIgnoreCase)||cls=="IME"||cls=="MSCTFIME UI"||cls=="tooltips_class32"||cls=="Progman"||cls=="WorkerW"||cls=="Shell_TrayWnd"||cls=="Shell_SecondaryTrayWnd")return null;
            Rect rect;if(!GetWindowRect(window,out rect)||rect.Right-rect.Left<16||rect.Bottom-rect.Top<16)return null;
            uint processId;GetWindowThreadProcessId(window,out processId);
            return new CaptureTarget{Window=window,ProcessId=processId,Title=title.ToString().Trim()};
        }
        internal static List<CaptureTarget> List(){
            var result=new List<CaptureTarget>();EnumWindows((window,data)=>{var item=Read(window);if(item!=null)result.Add(item);return true;},IntPtr.Zero);
            result.Sort((left,right)=>{int order=StringComparer.CurrentCultureIgnoreCase.Compare(left.Title,right.Title);return order!=0?order:left.Window.ToInt64().CompareTo(right.Window.ToInt64());});return result;
        }
    }
}
#endif
