using System;
using System.IO;
using System.Drawing;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal class ThemedForm:Form {
        internal Palette WindowPalette;internal int CaptionThemeResult=-1;
        internal void ApplyWindowTheme(Palette palette){WindowPalette=palette;if(IsHandleCreated)CaptionThemeResult=WindowChrome.Apply(Handle,palette,this is MainForm);}
        protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);if(WindowPalette!=null)ApplyWindowTheme(WindowPalette);}
    }
    internal static class WindowChrome {
        [DllImport("user32.dll")]internal static extern int GetWindowLongW(IntPtr window,int index);
        [DllImport("user32.dll")]internal static extern bool ShowWindow(IntPtr window,int command);
        [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr window,int attribute,ref int value,int size);
        [DllImport("dwmapi.dll")]internal static extern int DwmGetWindowAttribute(IntPtr window,int attribute,out int value,int size);
        internal static int ColorRef(Color c){return c.R|(c.G<<8)|(c.B<<16);}
        internal static Color CaptionBase(Palette palette){return palette.Mesh==null?palette.Background:ModernUI.ColorLerp(palette.Mesh.TopRight,Color.White,0.08f);}
        internal static int Apply(IntPtr window,Palette palette,bool mainWindow){
            try{
                int dark=palette.Background.GetBrightness()<0.4f?1:0;DwmSetWindowAttribute(window,20,ref dark,4);
                int corner=2;DwmSetWindowAttribute(window,33,ref corner,4);
                int caption=ColorRef(mainWindow?CaptionBase(palette):palette.Background),text=ColorRef(palette.Text),border=ColorRef(palette.Line);
                int result=DwmSetWindowAttribute(window,35,ref caption,4);DwmSetWindowAttribute(window,36,ref text,4);DwmSetWindowAttribute(window,34,ref border,4);return result;
            }catch(DllNotFoundException){return -1;}catch(EntryPointNotFoundException){return -1;}
        }
    }
    internal static class FolderLauncher {
        internal static string Prepare(string path){
            if(String.IsNullOrWhiteSpace(path))throw new IOException("目录位置为空。");
            string normalized=Path.GetFullPath(path.Replace('/',Path.DirectorySeparatorChar));Directory.CreateDirectory(normalized);
            if(!Directory.Exists(normalized))throw new IOException("目录不存在："+normalized);return normalized;
        }
        internal static void Open(string path){
            string normalized=Prepare(path);
            Process.Start(new ProcessStartInfo{FileName=normalized,UseShellExecute=true,Verb="open"});
        }
    }
}
