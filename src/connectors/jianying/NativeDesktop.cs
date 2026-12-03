using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;

namespace Xiaolu.Jianying {
    internal sealed class ForegroundChangedException:InvalidOperationException { internal readonly int ProcessId;internal ForegroundChangedException(string message,int processId=0):base(message){ProcessId=processId;} }
    internal sealed class DesktopWindow { internal IntPtr Handle;internal int ProcessId;internal string Title,ClassName;internal Rectangle Bounds; }
    internal static class NativeDesktop {
        delegate bool EnumWindow(IntPtr h,IntPtr p);
        [DllImport("user32.dll")]static extern bool EnumWindows(EnumWindow action,IntPtr parameter);
        [DllImport("user32.dll")]static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")]static extern bool IsWindowEnabled(IntPtr h);
        [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr h,out Rect r);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetWindowText(IntPtr h,StringBuilder s,int count);
        [DllImport("user32.dll",CharSet=CharSet.Unicode)]static extern int GetClassName(IntPtr h,StringBuilder s,int count);
        [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr h,out uint process);
        [DllImport("user32.dll")]internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")]static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")]static extern bool ShowWindow(IntPtr h,int command);
        [DllImport("user32.dll")]static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll")]static extern IntPtr GetAncestor(IntPtr h,uint flag);
        [DllImport("user32.dll")]static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32.dll")]static extern bool SetCursorPos(int x,int y);
        [DllImport("user32.dll",SetLastError=true)]static extern uint SendInput(uint count,Input[] inputs,int size);
        [DllImport("user32.dll")]static extern short GetAsyncKeyState(int key);
        [DllImport("user32.dll")]static extern uint GetDpiForWindow(IntPtr window);
        [DllImport("user32.dll")]static extern bool GetGUIThreadInfo(uint thread,ref GuiInfo info);
        [DllImport("user32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern IntPtr SendMessageTimeout(IntPtr h,uint message,IntPtr w,StringBuilder text,uint flags,uint timeout,out IntPtr result);
        [StructLayout(LayoutKind.Sequential)]struct GuiInfo {internal int Size,Flags;internal IntPtr Active,Focus,Capture,MenuOwner,MoveSize,Caret;internal Rect CaretRect;}
        [StructLayout(LayoutKind.Sequential)]struct Rect {internal int Left,Top,Right,Bottom;}
        [StructLayout(LayoutKind.Sequential)]struct Input {internal uint Type;internal InputUnion Data;}
        [StructLayout(LayoutKind.Explicit)]struct InputUnion {[FieldOffset(0)]internal MouseInput Mouse;[FieldOffset(0)]internal KeyboardInput Key;}
        [StructLayout(LayoutKind.Sequential)]struct MouseInput {internal int X,Y;internal uint MouseData,Flags,Time;internal UIntPtr Extra;}
        [StructLayout(LayoutKind.Sequential)]struct KeyboardInput {internal ushort VirtualKey,Scan;internal uint Flags,Time;internal UIntPtr Extra;}
        internal static Rectangle Bounds(IntPtr h){Rect r;if(!GetWindowRect(h,out r)||r.Right<=r.Left||r.Bottom<=r.Top)throw new InvalidOperationException("剪映窗口已关闭或尺寸无效。");return Rectangle.FromLTRB(r.Left,r.Top,r.Right,r.Bottom);}
        internal static int ProcessId(IntPtr h){uint id;GetWindowThreadProcessId(h,out id);return (int)id;}
        internal static float Scale(IntPtr h){try{return Math.Max(1,GetDpiForWindow(h)/96f);}catch{return 1;}}
        internal static string FocusedClass(IntPtr window){IntPtr focus=Focus(window);var value=new StringBuilder(256);GetClassName(focus,value,value.Capacity);return value.ToString();}
        static IntPtr Focus(IntPtr window){
            RequireForeground(window);
            var info=new GuiInfo{Size=Marshal.SizeOf(typeof(GuiInfo))};
            // Shell file-dialog edits can run on a different GUI thread from their owner.
            if(!GetGUIThreadInfo(0,ref info)||info.Focus==IntPtr.Zero||GetAncestor(info.Focus,2)!=window)
                throw new InvalidOperationException("无法确认文件对话框内的输入焦点。");
            return info.Focus;
        }
        internal static string FocusedText(IntPtr window){
            RequireForeground(window);var text=new StringBuilder(32768);IntPtr result;
            if(SendMessageTimeout(Focus(window),13,new IntPtr(text.Capacity),text,2,1000,out result)==IntPtr.Zero)throw new InvalidOperationException("无法读回文件对话框输入。");return text.ToString();
        }
        internal static IList<DesktopWindow> Windows(int process=0){
            var result=new List<DesktopWindow>();var title=new StringBuilder(1024);var type=new StringBuilder(256);
            EnumWindows((h,p)=>{
                if(!IsWindowVisible(h))return true;int id=ProcessId(h);if(process!=0&&id!=process)return true;
                title.Length=0;type.Length=0;GetWindowText(h,title,title.Capacity);GetClassName(h,type,type.Capacity);
                Rectangle bounds;try{bounds=Bounds(h);}catch{return true;}
                if(IsIconic(h)||(bounds.Width>100&&bounds.Height>50))result.Add(new DesktopWindow{Handle=h,ProcessId=id,Title=title.ToString(),ClassName=type.ToString(),Bounds=bounds});return true;
            },IntPtr.Zero);return result;
        }
        internal static DesktopWindow FindEditor(){
            var editor=FindEditorIfOpen();
            if(editor==null)throw new InvalidOperationException("请打开一个剪映专业版窗口后重试。");
            return editor;
        }
        internal static DesktopWindow FindEditorIfOpen(){return FindEditorIfOpen(false);}
        internal static DesktopWindow FindEditorIfOpen(bool waitForTransition){
            var candidates=new List<DesktopWindow>();
            foreach(var window in Windows()){
                if(window.Title!="剪映专业版"||(!IsIconic(window.Handle)&&(window.Bounds.Width<800||window.Bounds.Height<500)))continue;
                try{using(var proc=Process.GetProcessById(window.ProcessId))if(proc.ProcessName=="JianyingPro")candidates.Add(window);}catch{}
            }
            if(candidates.Count>1){if(waitForTransition)return null;throw new InvalidOperationException("当前找到 "+candidates.Count+" 个剪映窗口，请只保留一个后重试。");}
            return candidates.Count==0?null:candidates[0];
        }
        internal static void Activate(IntPtr window){if(IsIconic(window))ShowWindow(window,9);SetForegroundWindow(window);}
        internal static bool CanActivateForRetry(IntPtr window){return IsWindowVisible(window)&&IsWindowEnabled(window);}
        internal static bool IsStartupForeground(IntPtr window){
            if(window==IntPtr.Zero)return true;
            try{using(var proc=Process.GetProcessById(ProcessId(window)))using(var current=Process.GetCurrentProcess())
                return proc.Id==current.Id||String.Equals(proc.ProcessName,"JianyingPro",StringComparison.OrdinalIgnoreCase);}
            catch(ArgumentException){return true;}catch(InvalidOperationException){return true;}
        }
        internal static void CheckEscape(){if((GetAsyncKeyState(27)&0x8000)!=0)throw new OperationCanceledException("已按 Esc 停止。");}
        internal static void RequireForeground(IntPtr window){
            CheckEscape();
            IntPtr foreground=GetForegroundWindow();
            if(foreground!=window&&GetAncestor(foreground,2)!=window){
                string app="其他窗口";try{using(var proc=Process.GetProcessById(ProcessId(foreground)))app=proc.ProcessName;}catch{}
                throw new ForegroundChangedException("前台已切换到“"+app+"”，自动化已暂停。",ProcessId(foreground));
            }
        }
        static void Send(params Input[] inputs){if(SendInput((uint)inputs.Length,inputs,Marshal.SizeOf(typeof(Input)))!=inputs.Length)throw new InvalidOperationException("Windows 未接受输入，请确认剪映与工具箱使用相同权限运行。");}
        static Input KeyInput(ushort key,bool up){return new Input{Type=1,Data=new InputUnion{Key=new KeyboardInput{VirtualKey=key,Flags=up?2u:0u}}};}
        internal static void Key(IntPtr window,ushort key,params ushort[] modifiers){
            RequireForeground(window);var keys=new List<Input>();foreach(ushort modifier in modifiers)keys.Add(KeyInput(modifier,false));keys.Add(KeyInput(key,false));keys.Add(KeyInput(key,true));for(int i=modifiers.Length-1;i>=0;i--)keys.Add(KeyInput(modifiers[i],true));Send(keys.ToArray());
        }
        internal static void Text(IntPtr window,string value){
            RequireForeground(window);string normalized=(value??"").Replace("\r\n","\n");var chunk=new List<Input>(128);
            for(int i=0;i<normalized.Length;i++){
                char c=normalized[i];bool pair=Char.IsHighSurrogate(c)&&i+1<normalized.Length&&Char.IsLowSurrogate(normalized[i+1]);
                int needed=pair?4:2;
                if(chunk.Count+needed>128){RequireForeground(window);Send(chunk.ToArray());chunk.Clear();Thread.Sleep(8);}
                if(c=='\n'){chunk.Add(KeyInput(13,false));chunk.Add(KeyInput(13,true));}
                else if(pair){
                    char low=normalized[++i];
                    chunk.Add(new Input{Type=1,Data=new InputUnion{Key=new KeyboardInput{Scan=c,Flags=4}}});
                    chunk.Add(new Input{Type=1,Data=new InputUnion{Key=new KeyboardInput{Scan=c,Flags=6}}});
                    chunk.Add(new Input{Type=1,Data=new InputUnion{Key=new KeyboardInput{Scan=low,Flags=4}}});
                    chunk.Add(new Input{Type=1,Data=new InputUnion{Key=new KeyboardInput{Scan=low,Flags=6}}});
                }else{
                    chunk.Add(new Input{Type=1,Data=new InputUnion{Key=new KeyboardInput{Scan=c,Flags=4}}});
                    chunk.Add(new Input{Type=1,Data=new InputUnion{Key=new KeyboardInput{Scan=c,Flags=6}}});
                }
            }
            if(chunk.Count>0){RequireForeground(window);Send(chunk.ToArray());}
        }
        internal static void Click(OcrFrame frame,Point local){
            RequireForeground(frame.Window);if(Bounds(frame.Window)!=frame.Bounds)throw new InvalidOperationException("窗口位置已变化，请重试。");
            Point screen=new Point(frame.Bounds.Left+local.X,frame.Bounds.Top+local.Y);
            IntPtr hit=GetAncestor(WindowFromPoint(screen),2);
            if(hit!=frame.Window)throw new InvalidOperationException("按钮被其他窗口遮挡，已停止操作。");
            SetCursorPos(screen.X,screen.Y);Thread.Sleep(60);RequireForeground(frame.Window);
            Send(new Input{Type=0,Data=new InputUnion{Mouse=new MouseInput{Flags=2}}});
            try{Thread.Sleep(45);}finally{Send(new Input{Type=0,Data=new InputUnion{Mouse=new MouseInput{Flags=4}}});}
        }
        internal static void Click(OcrFrame frame,OcrWord word){Click(frame,word.Center);}
        internal static void Hover(OcrFrame frame,Point local){
            RequireForeground(frame.Window);if(Bounds(frame.Window)!=frame.Bounds)throw new InvalidOperationException("窗口位置已变化。");
            Point point=new Point(frame.Bounds.Left+local.X,frame.Bounds.Top+local.Y);
            if(GetAncestor(WindowFromPoint(point),2)!=frame.Window)throw new InvalidOperationException("素材区域被其他窗口遮挡。");SetCursorPos(point.X,point.Y);
        }
        internal static void Wheel(OcrFrame frame,Point local,int delta){
            RequireForeground(frame.Window);Point screen=new Point(frame.Bounds.Left+local.X,frame.Bounds.Top+local.Y);
            if(Bounds(frame.Window)!=frame.Bounds||GetAncestor(WindowFromPoint(screen),2)!=frame.Window)throw new InvalidOperationException("滚动区域已移动或被遮挡。");
            SetCursorPos(screen.X,screen.Y);Thread.Sleep(60);RequireForeground(frame.Window);
            if(GetAncestor(WindowFromPoint(screen),2)!=frame.Window)throw new InvalidOperationException("滚动区域被遮挡。");
            SetCursorPos(screen.X,screen.Y);Send(new Input{Type=0,Data=new InputUnion{Mouse=new MouseInput{Flags=0x800,MouseData=unchecked((uint)delta)}}});
        }
    }
}
