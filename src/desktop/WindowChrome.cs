using System;
using System.IO;
using System.Drawing;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal class ThemedForm:Form {
        bool layoutPrepared, moving, fitting, fitQueued;
        Rectangle fittedArea;
        Size required, unconstrained;
        internal bool LayoutPrepared { get { return layoutPrepared; } }

        // Programmatically built forms have no designer AutoScaleDimensions.
        // Scale the finished tree exactly once, before first display.
        protected void PrepareDesktopLayout() {
            if (layoutPrepared) return;
            layoutPrepared = true;
            Size designSize = Size, designMinimum = MinimumSize, designMaximum = MaximumSize;
            float scale = UI.ScaleFor(this);
            if (scale != 1f) Scale(new SizeF(scale, scale));
            required = new Size(UI.Px(this, designMinimum.Width), UI.Px(this, designMinimum.Height));
            if (!designMaximum.IsEmpty)
                MaximumSize = new Size(UI.Px(this, designMaximum.Width), UI.Px(this, designMaximum.Height));
            unconstrained = new Size(UI.Px(this, designSize.Width), UI.Px(this, designSize.Height));
            FitToArea(Screen.FromControl(Owner ?? this).WorkingArea, false);
        }

        // The application is system-DPI aware. On a portrait display the usable
        // work area can still be narrower than the already scaled minimum.
        // Fit after the drag, without re-scaling fonts or fighting the pointer.
        void FitToArea(Rectangle area, bool place) {
            if (fitting || area.IsEmpty || WindowState != FormWindowState.Normal) return;
            fitting = true;
            try {
                fittedArea = area;
                Size preferred = unconstrained.IsEmpty ? Size : unconstrained;
                MinimumSize = new Size(Math.Min(required.Width, area.Width), Math.Min(required.Height, area.Height));
                Size = new Size(Math.Min(preferred.Width, area.Width), Math.Min(preferred.Height, area.Height));
                unconstrained = Size == preferred ? Size.Empty : preferred;
                if (place) {
                    Location = new Point(Math.Max(area.Left, Math.Min(Left, area.Right - Width)),
                        Math.Max(area.Top, Math.Min(Top, area.Bottom - Height)));
                }
                if (!(this is MainForm) && required != MinimumSize && Controls.Count == 1 &&
                    Controls[0].Dock == DockStyle.Fill && Controls[0] is TableLayoutPanel) {
                    var layout = Controls[0];
                    var viewport = new LayoutViewport(layout) { BackColor = BackColor };
                    Controls.Add(viewport);
                    viewport.SetContentMinimum(new Size(
                        Math.Max(0, required.Width - (Width - ClientSize.Width) - Padding.Horizontal),
                        Math.Max(0, required.Height - (Height - ClientSize.Height) - Padding.Vertical)));
                }
            } finally { fitting = false; }
        }

        protected override void SetVisibleCore(bool value) {
            if (value) PrepareDesktopLayout();
            base.SetVisibleCore(value);
        }
        protected override void OnShown(EventArgs e) {
            if (layoutPrepared) FitToArea(Screen.FromControl(this).WorkingArea, true);
            base.OnShown(e);
        }
        protected override void OnResizeBegin(EventArgs e) {
            moving = true;
            base.OnResizeBegin(e);
        }
        protected override void OnResizeEnd(EventArgs e) {
            moving = false;
            base.OnResizeEnd(e);
            CheckWorkArea();
        }
        protected override void OnLocationChanged(EventArgs e) {
            base.OnLocationChanged(e);
            if (moving || fitting || fitQueued || !layoutPrepared || !Visible || !IsHandleCreated || Disposing) return;
            fitQueued = true;
            BeginInvoke(new Action(() => { fitQueued = false; CheckWorkArea(); }));
        }
        void CheckWorkArea() {
            if (IsDisposed || Disposing || !Visible || moving || fitting || WindowState != FormWindowState.Normal) return;
            var area = Screen.FromControl(this).WorkingArea;
            if (area != fittedArea) FitToArea(area, true);
        }

        internal Palette WindowPalette;internal int CaptionThemeResult=-1;
        internal void ApplyWindowTheme(Palette palette){WindowPalette=palette;if(IsHandleCreated)CaptionThemeResult=WindowChrome.Apply(Handle,palette);}
        protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);if(WindowPalette!=null)CaptionThemeResult=WindowChrome.Apply(Handle,WindowPalette);}
    }
    internal static class WindowChrome {
        [DllImport("user32.dll")]internal static extern int GetWindowLongW(IntPtr window,int index);
        [DllImport("user32.dll")]internal static extern bool ShowWindow(IntPtr window,int command);
        [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr window,int attribute,ref int value,int size);
        [DllImport("dwmapi.dll")]internal static extern int DwmGetWindowAttribute(IntPtr window,int attribute,out int value,int size);
        internal static int ColorRef(Color c){return c.R|(c.G<<8)|(c.B<<16);}
        internal static int Apply(IntPtr window,Palette palette){
            try{
                int dark=palette.Background.GetBrightness()<0.4f?1:0;DwmSetWindowAttribute(window,20,ref dark,4);
                int corner=2;DwmSetWindowAttribute(window,33,ref corner,4);
                int caption=ColorRef(palette.Background),text=ColorRef(palette.Text),border=ColorRef(palette.Line);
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
