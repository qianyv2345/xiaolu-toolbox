using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed class WindowOpacitySlider : TrackBar {
        [DllImport("user32")] static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, out WindowNative.Rect rect);
        internal WindowOpacitySlider() {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        }
        protected override void OnValueChanged(EventArgs e) { base.OnValueChanged(e); Invalidate(); }
        protected override void OnPaint(PaintEventArgs e) {
            var form = FindForm() as ThemedForm;
            var p = form != null && form.WindowPalette != null ? form.WindowPalette : Palette.All[3];
            WindowNative.Rect thumb, channel;
            SendMessage(Handle, 0x419, IntPtr.Zero, out thumb); // TBM_GETTHUMBRECT
            SendMessage(Handle, 0x41a, IntPtr.Zero, out channel);
            var g=e.Graphics; WorkspaceCanvas.ClearBehind(this,g,p);g.SmoothingMode=SmoothingMode.AntiAlias;
            float scale=DeviceDpi/96f, y=Height/2f, x=(thumb.Left+thumb.Right)/2f;
            float left=channel.Left+(thumb.Right-thumb.Left)/2f, right=channel.Right-(thumb.Right-thumb.Left)/2f;
            if(right<=left)return;
            x=Math.Max(left,Math.Min(right,x));
            using(var line=new Pen(p.Line,Math.Max(3,4*scale)) { StartCap=LineCap.Round, EndCap=LineCap.Round })
            using(var accent=new Pen(Enabled?p.Accent:p.Muted,line.Width) { StartCap=LineCap.Round, EndCap=LineCap.Round })
            using(var knob=new SolidBrush(Enabled?p.Accent:p.Muted)){
                g.DrawLine(line,left,y,right,y);if(x>left)g.DrawLine(accent,left,y,x,y);
                g.FillEllipse(knob,x-7*scale,y-7*scale,14*scale,14*scale);
            }
            if(Focused&&ShowFocusCues)ModernUI.DrawKeyboardFocus(g,ClientRectangle,p.Accent,2);
        }
    }
    internal struct WindowAlpha {
        internal bool Layered, Readable;
        internal uint ColorKey, Flags;
        internal byte Alpha;
        internal int Percent { get { return !Readable ? -1 : (Flags & 2) == 0 ? 100 : (int)Math.Round(Alpha * 100.0 / 255); } }
        internal static WindowAlpha Read(IntPtr h) {
            var state = new WindowAlpha { Layered = (WindowNative.GetWindowLongW(h, WindowNative.ExStyle) & WindowNative.Layered) != 0 };
            state.Readable = !state.Layered || WindowNative.GetLayeredWindowAttributes(h, out state.ColorKey, out state.Alpha, out state.Flags);
            return state;
        }
        internal bool Same(WindowAlpha other) {
            return Layered == other.Layered && Readable == other.Readable && Flags == other.Flags &&
                ((Flags & 2) == 0 || Alpha == other.Alpha) && ((Flags & 1) == 0 || ColorKey == other.ColorKey);
        }
    }
    internal sealed class ManagedWindow {
        internal readonly WindowIdentity Id;
        internal readonly IntPtr Token;
        internal readonly bool OriginalTop;
        internal bool? LastTop;
        internal bool Hidden, PinManaged;
        internal WindowAlpha? OriginalAlpha, LastAlpha;
        internal WindowPosition OriginalPosition, PendingPosition;
        internal WindowPosition LastMinimizedPosition;
        internal Rectangle? LastBounds;
        internal string RuleStamp;
        internal WindowOverlay Border;
        internal ManagedWindow(WindowIdentity id, IntPtr token) {
            Id = id; Token = token; OriginalTop = WindowNative.IsTop(id.Handle);
        }
        internal IntPtr Handle { get { return Id.Handle; } }
        internal bool Needed { get { return Hidden || PinManaged || LastTop.HasValue || OriginalAlpha.HasValue ||
            OriginalPosition != null || PendingPosition != null || RuleStamp != null; } }
        internal bool RestoreAlpha() {
            if (!OriginalAlpha.HasValue) return false;
            WindowAlpha current = WindowAlpha.Read(Handle), original = OriginalAlpha.Value;
            if (!LastAlpha.HasValue || !current.Same(LastAlpha.Value)) {
                OriginalAlpha = LastAlpha = null;
                throw new InvalidOperationException("应用已自行更改透明效果，保留了应用当前设置。");
            }
            if (original.Layered) WindowNative.Check(WindowNative.SetLayeredWindowAttributes(Handle, original.ColorKey, original.Alpha, original.Flags), "还原原始透明度失败");
            else WindowNative.ChangeLayerBit(Handle, false);
            OriginalAlpha = LastAlpha = null; return true;
        }
        internal void ApplyAlpha(int percent) {
            if (percent < 30 || percent > 100) throw new ArgumentOutOfRangeException("percent");
            var current = WindowAlpha.Read(Handle);
            if (LastAlpha.HasValue && !current.Same(LastAlpha.Value)) {
                OriginalAlpha = LastAlpha = null;
                throw new InvalidOperationException("应用已自行更改透明效果。请核对后再调整。");
            }
            if (!current.Readable || (WindowNative.GetClassLongW(Handle, -26) & (0x20u | 0x40u)) != 0 ||
                (WindowNative.GetWindowLongW(Handle, WindowNative.ExStyle) & 0x00200000) != 0)
                throw new InvalidOperationException("该窗口使用专用合成或逐像素透明效果，无法安全调整透明度。");
            if (current.Percent == percent) return;
            if (!current.Layered) WindowNative.ChangeLayerBit(Handle, true);
            byte alpha = (byte)Math.Round(percent * 255.0 / 100);
            try {
                WindowNative.Check(WindowNative.SetLayeredWindowAttributes(Handle, current.ColorKey, alpha, current.Flags | 2u), "应用未接受透明度");
            } catch { if (!current.Layered) WindowNative.ChangeLayerBit(Handle, false); throw; }
            if (!OriginalAlpha.HasValue) OriginalAlpha = current;
            LastAlpha = WindowAlpha.Read(Handle);
        }
    }

    // A layered, hit-test transparent, non-activating toolbox window. It is never owned by the external target.
    internal sealed class WindowOverlay : Form {
        readonly bool frame;
        readonly Timer lifetime = new Timer();
        string caption = "";
        Color ink;
        int stroke;
        internal WindowOverlay(bool border) {
            frame = border; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual; AutoScaleMode = AutoScaleMode.None; DoubleBuffered = true;
            Opacity = 0.99; // Enables WS_EX_LAYERED so WS_EX_TRANSPARENT passes mouse input across processes.
            lifetime.Tick += (s,e) => { lifetime.Stop(); Hide(); };
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x08000000 | 0x80 | 0x20 | 0x80000; return cp; } }
        protected override void WndProc(ref Message m) {
            if (m.Msg == 0x84) { m.Result = new IntPtr(-1); return; }
            if (m.Msg == 0x21) { m.Result = new IntPtr(3); return; }
            base.WndProc(ref m);
        }
        internal void Outline(IntPtr target, Rectangle bounds, Color color, int thickness, int duration = 0) {
            if (bounds.Width < 4 || bounds.Height < 4) { Hide(); return; }
            using (new WindowNative.PhysicalPixels(true)) {
                IntPtr above = WindowNative.GetWindow(target, 3); // GW_HWNDPREV
                bool sameOrder = above != IntPtr.Zero && above == Handle;
                if (Size != bounds.Size || stroke != thickness) {
                    stroke = thickness;
                    var region = new Region(new Rectangle(Point.Empty, bounds.Size));
                    var center = new Rectangle(stroke, stroke, bounds.Width - 2 * stroke, bounds.Height - 2 * stroke);
                    if (center.Width > 0 && center.Height > 0) region.Exclude(center);
                    var previous = Region; Region = region; if (previous != null) previous.Dispose();
                }
                BackColor = color;
                // Location flashes can target an ordinary window. Keep its own z-band intact.
                IntPtr insert = above != IntPtr.Zero ? above : new IntPtr(WindowNative.IsTop(target) ? -1 : 0);
                if (!Visible) Show();
                WindowNative.SetWindowPos(Handle, insert, bounds.X, bounds.Y, bounds.Width, bounds.Height,
                    WindowNative.KeepFocus | (sameOrder ? WindowNative.NoOrder : 0));
                if (duration > 0) Expire(duration);
            }
        }
        internal void Message(string text, WindowMonitor monitor, Palette palette) {
            using (new WindowNative.PhysicalPixels(true)) {
                caption = text; BackColor = palette.Surface; ink = palette.Text;
                int pad = Math.Max(8, 12 * monitor.Dpi / 96);
                int width = Math.Min(monitor.Work.Width, Math.Min(480 * monitor.Dpi / 96, Math.Max(200, TextRenderer.MeasureText(text, Font).Width + 2 * pad)));
                int height = Math.Min(monitor.Work.Height, Math.Max(48 * monitor.Dpi / 96,
                    TextRenderer.MeasureText(text, Font, new Size(Math.Max(1,width-2*pad), Int32.MaxValue), TextFormatFlags.WordBreak).Height + 2 * pad));
                if (!Visible) Show();
                WindowNative.SetWindowPos(Handle, new IntPtr(-1), monitor.Work.Right - width - pad, monitor.Work.Top + pad, width, height, WindowNative.KeepFocus);
                Invalidate(); Expire(1600);
            }
        }
        void Expire(int milliseconds) { lifetime.Stop(); lifetime.Interval = milliseconds; lifetime.Start(); }
        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            if (!frame) TextRenderer.DrawText(e.Graphics, caption, Font, Rectangle.Inflate(ClientRectangle, -8, -3), ink,
                TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
        }
        protected override void Dispose(bool disposing) { if (disposing) lifetime.Dispose(); base.Dispose(disposing); }
    }
}
