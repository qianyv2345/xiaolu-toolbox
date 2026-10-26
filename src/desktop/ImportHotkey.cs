using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed class ImportHotkey:NativeWindow,IDisposable {
        const int Id=0x5843;
        readonly Action action;bool registered;
        [DllImport("user32.dll",SetLastError=true)]static extern bool RegisterHotKey(IntPtr hwnd,int id,uint modifiers,uint key);
        [DllImport("user32.dll")]static extern bool UnregisterHotKey(IntPtr hwnd,int id);
        [DllImport("user32.dll")]internal static extern IntPtr GetForegroundWindow();
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern IntPtr LoadLibrary(string file);
        [DllImport("kernel32.dll",CharSet=CharSet.Ansi)]static extern IntPtr GetProcAddress(IntPtr library,string name);
        [UnmanagedFunctionPointer(CallingConvention.StdCall)]delegate int ReadSelection(IntPtr foreground,out IntPtr path);
        static IntPtr library;static ReadSelection readSelection;
        internal ImportHotkey(Action callback){action=callback;CreateHandle(new CreateParams{Caption="Xiaolu Import Hotkey",Parent=new IntPtr(-3)});}
        internal bool Registered {get{return registered;}}
        internal void Clear(){if(registered)UnregisterHotKey(Handle,Id);registered=false;}
        internal bool Set(Keys key){Clear();if(key==Keys.None)return true;uint mods=0x4000u|((key&Keys.Control)!=0?2u:0u)|((key&Keys.Alt)!=0?1u:0u)|((key&Keys.Shift)!=0?4u:0u);registered=RegisterHotKey(Handle,Id,mods,(uint)(key&Keys.KeyCode));return registered;}
        internal static bool Valid(Keys keys){
            if(keys==Keys.None)return true;Keys key=keys&Keys.KeyCode;
            if((keys&~(Keys.KeyCode|Keys.Control|Keys.Alt|Keys.Shift))!=0||key==Keys.None||key==Keys.ControlKey||key==Keys.ShiftKey||key==Keys.Menu||key==Keys.LWin||key==Keys.RWin||key==Keys.Escape)return false;
            return (key>=Keys.F1&&key<=Keys.F24)||(keys&(Keys.Control|Keys.Alt))!=0;
        }
        internal static string Describe(Keys keys){return keys==Keys.None?"未设置":new KeysConverter().ConvertToString(keys);}
        internal static string Selection(){
            if(readSelection==null){
                library=LoadLibrary(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"shell-extension","XiaoluExplorerCommand.dll"));
                if(library==IntPtr.Zero)throw new IOException("缺少素材右键组件，请保留随包 shell-extension 文件夹。");
                IntPtr entry=GetProcAddress(library,"GetSelectedExplorerFile");if(entry==IntPtr.Zero)throw new IOException("素材右键组件版本不匹配。");
                readSelection=(ReadSelection)Marshal.GetDelegateForFunctionPointer(entry,typeof(ReadSelection));
            }
            IntPtr value=IntPtr.Zero;
            try{int result=readSelection(GetForegroundWindow(),out value);if(result<0||value==IntPtr.Zero)throw new InvalidOperationException("请在前台资源管理器的当前标签页中，只选中一个音频、视频或图片文件。");return ExplorerImport.Validate(Marshal.PtrToStringUni(value));}
            finally{if(value!=IntPtr.Zero)Marshal.FreeCoTaskMem(value);}
        }
        protected override void WndProc(ref Message message){if(message.Msg==0x0312&&message.WParam.ToInt32()==Id){action();return;}base.WndProc(ref message);}
        public void Dispose(){Clear();DestroyHandle();}
    }
    internal sealed class ImportKeyBox:TextBox {
        internal Action<Keys> Captured;
        internal ImportKeyBox(){ReadOnly=true;ShortcutsEnabled=false;}
        protected override bool ProcessCmdKey(ref Message message,Keys keys){
            if(keys==Keys.Tab||keys==(Keys.Shift|Keys.Tab)||keys==Keys.Escape)return base.ProcessCmdKey(ref message,keys);
            Keys key=keys&Keys.KeyCode;if(key!=Keys.ControlKey&&key!=Keys.ShiftKey&&key!=Keys.Menu&&key!=Keys.LWin&&key!=Keys.RWin&&Captured!=null)Captured(keys);return true;
        }
    }
}
