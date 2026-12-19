using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal static class ScreenRegionPicker {
        [DllImport("user32.dll")] static extern bool GetCursorPos(out Point pt);
        [DllImport("user32.dll")] static extern bool EnableWindow(IntPtr hwnd, bool enable);
        [DllImport("user32.dll")] static extern uint MsgWaitForMultipleObjects(uint count, IntPtr handles, bool waitAll, uint timeout, uint mask);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out WindowNative.Rect rect);
        [DllImport("user32.dll")] internal static extern bool IsWindowEnabled(IntPtr hwnd);

        internal static Point GetPhysicalCursorPos() {
            using (new WindowNative.PhysicalPixels(true)) {
                Point pt;
                return GetCursorPos(out pt) ? pt : Cursor.Position;
            }
        }

        internal static Rectangle NormalizePhysical(Point a, Point b, Rectangle clampBounds) {
            int left = Math.Max(clampBounds.Left, Math.Min(a.X, b.X));
            int top = Math.Max(clampBounds.Top, Math.Min(a.Y, b.Y));
            int right = Math.Min(clampBounds.Right, Math.Max(a.X, b.X));
            int bottom = Math.Min(clampBounds.Bottom, Math.Max(a.Y, b.Y));
            int w = Math.Max(0, right - left);
            int h = Math.Max(0, bottom - top);
            return new Rectangle(left, top, w, h);
        }

        internal static bool IsValidRegion(Rectangle region, IList<WindowMonitor> monitors = null) {
            if (region.Width < 16 || region.Height < 16) return false;
            var list = monitors ?? WindowNative.Monitors();
            if (list.Count == 0) return true;
            foreach (var m in list) {
                var inter = Rectangle.Intersect(m.Bounds, region);
                if (inter.Width >= 16 && inter.Height >= 16) return true;
            }
            return false;
        }

        internal static Rectangle ClampToMonitors(Rectangle region, IList<WindowMonitor> monitors = null) {
            if (region.Width < 16 || region.Height < 16) return Rectangle.Empty;
            var list = monitors ?? WindowNative.Monitors();
            if (list.Count == 0) return region;
            WindowMonitor best = null;
            int bestArea = 0;
            foreach (var m in list) {
                var inter = Rectangle.Intersect(m.Bounds, region);
                int area = inter.Width > 0 && inter.Height > 0 ? inter.Width * inter.Height : 0;
                if (area > bestArea) {
                    bestArea = area;
                    best = m;
                }
            }
            if (best == null) return Rectangle.Empty;
            var clamped = Rectangle.Intersect(best.Bounds, region);
            return clamped.Width >= 16 && clamped.Height >= 16 ? clamped : Rectangle.Empty;
        }

        internal static Rectangle? Pick(IWin32Window owner, Color accent, Rectangle? previousPhysical = null) {
            var monitors = WindowNative.Monitors();
            if (monitors.Count == 0) {
                foreach (var s in Screen.AllScreens) {
                    monitors.Add(new WindowMonitor {
                        Device = s.DeviceName,
                        Bounds = s.Bounds,
                        Work = s.WorkingArea,
                        Primary = s.Primary,
                        Dpi = 96
                    });
                }
            }
            if (monitors.Count == 0) return null;

            using (var session = new PickerSession(monitors, accent, previousPhysical)) {
                return session.Run(owner);
            }
        }

        // Exposed for multi-monitor integration tests.
        internal static PickerSession CreateSessionForTest(List<WindowMonitor> monitors, Color accent, Rectangle? previous = null) {
            return new PickerSession(monitors, accent, previous);
        }

        internal sealed class PickerSession : IDisposable {
            readonly List<WindowMonitor> monitors;
            readonly List<MaskForm> forms = new List<MaskForm>();
            readonly Color accent;
            readonly Rectangle? previous;
            readonly EscapeFilter escapeFilter;
            WindowMonitor activeMonitor;
            Point dragStart;
            Point dragCurrent;
            bool dragging;
            bool decided;
            Rectangle? result;

            internal PickerSession(List<WindowMonitor> monitors, Color accent, Rectangle? previous) {
                this.monitors = monitors;
                this.accent = accent;
                this.previous = previous;
                escapeFilter = new EscapeFilter(this);
            }

            internal bool Decided { get { return decided; } }
            internal IList<Form> FormsForTest { get { return forms.ToArray(); } }

            internal void ShowAllNonModal() {
                Point cursor = GetPhysicalCursorPos();
                MaskForm underCursor = null;
                foreach (var m in monitors) {
                    var form = new MaskForm(this, m);
                    forms.Add(form);
                    form.ShowWithPhysicalBounds();
                    if (m.Bounds.Contains(cursor)) underCursor = form;
                }
                if (underCursor == null && forms.Count > 0) underCursor = forms[0];
                if (underCursor != null && !underCursor.IsDisposed) underCursor.Activate();
            }

            internal Rectangle? Run(IWin32Window owner) {
                IntPtr ownerHwnd = owner != null ? owner.Handle : IntPtr.Zero;
                bool reenableOwner = ownerHwnd != IntPtr.Zero && IsWindowEnabled(ownerHwnd);
                if (reenableOwner) EnableWindow(ownerHwnd, false);
                Application.AddMessageFilter(escapeFilter);
                try {
                    ShowAllNonModal();
                    while (!decided) {
                        Application.DoEvents();
                        if (decided) break;
                        // Abort gracefully if all masks were closed externally (e.g. Alt+F4).
                        bool anyOpen = false;
                        foreach (var f in forms) {
                            if (!f.IsDisposed && f.Visible) { anyOpen = true; break; }
                        }
                        if (!anyOpen) break;
                        MsgWaitForMultipleObjects(0, IntPtr.Zero, false, 25u, 0x04FFu);
                    }
                    return result;
                } finally {
                    Application.RemoveMessageFilter(escapeFilter);
                    if (reenableOwner && ownerHwnd != IntPtr.Zero) EnableWindow(ownerHwnd, true);
                    CloseAll();
                }
            }

            internal static Rectangle PhysicalBoundsOf(Form form) {
                using (new WindowNative.PhysicalPixels(true)) {
                    WindowNative.Rect r;
                    return GetWindowRect(form.Handle, out r) ? r.Value : form.Bounds;
                }
            }

            internal Color Accent { get { return accent; } }
            internal Rectangle? Previous { get { return previous; } }
            internal bool Dragging { get { return dragging; } }
            internal WindowMonitor ActiveMonitor { get { return activeMonitor; } }
            internal Rectangle CurrentSelection {
                get {
                    if (!dragging || activeMonitor == null) return Rectangle.Empty;
                    return NormalizePhysical(dragStart, dragCurrent, activeMonitor.Bounds);
                }
            }

            internal void BeginDrag(WindowMonitor monitor, Point physicalPt) {
                activeMonitor = monitor;
                dragStart = dragCurrent = physicalPt;
                dragging = true;
                InvalidateAll();
            }

            internal void UpdateDrag(Point physicalPt) {
                if (!dragging || activeMonitor == null) return;
                dragCurrent = new Point(
                    Math.Max(activeMonitor.Bounds.Left, Math.Min(activeMonitor.Bounds.Right, physicalPt.X)),
                    Math.Max(activeMonitor.Bounds.Top, Math.Min(activeMonitor.Bounds.Bottom, physicalPt.Y)));
                InvalidateAll();
            }

            internal void EndDrag(Point physicalPt) {
                if (!dragging || activeMonitor == null) return;
                UpdateDrag(physicalPt);
                Rectangle rect = CurrentSelection;
                dragging = false;
                if (rect.Width >= 16 && rect.Height >= 16) {
                    result = rect;
                    CloseAll();
                } else {
                    activeMonitor = null;
                    InvalidateAll();
                }
            }

            internal void Cancel() {
                result = null;
                CloseAll();
            }

            void InvalidateAll() {
                foreach (var f in forms) if (!f.IsDisposed) f.Invalidate();
            }

            void CloseAll() {
                if (decided) return;
                decided = true;
                foreach (var f in forms) {
                    if (!f.IsDisposed && f.Visible) f.Close();
                }
            }

            public void Dispose() {
                CloseAll();
                foreach (var f in forms) {
                    if (!f.IsDisposed) f.Dispose();
                }
                forms.Clear();
            }
        }

        sealed class EscapeFilter : IMessageFilter {
            readonly PickerSession session;
            internal EscapeFilter(PickerSession session) { this.session = session; }
            public bool PreFilterMessage(ref Message m) {
                if (m.Msg == 0x0100 && (Keys)m.WParam.ToInt32() == Keys.Escape) { // WM_KEYDOWN
                    session.Cancel();
                    return true;
                }
                return false;
            }
        }

        sealed class MaskForm : Form {
            readonly PickerSession session;
            readonly WindowMonitor monitor;
            readonly Font bannerFont;
            readonly Font badgeFont;

            internal MaskForm(PickerSession session, WindowMonitor monitor) {
                this.session = session;
                this.monitor = monitor;
                float fontScale = Math.Max(1f, monitor.Dpi / 96f);
                bannerFont = new Font("Microsoft YaHei UI", 12f * fontScale, FontStyle.Bold);
                badgeFont = new Font("Microsoft YaHei UI", 9.5f * fontScale, FontStyle.Bold);
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                TopMost = true;
                StartPosition = FormStartPosition.Manual;
                AutoScaleMode = AutoScaleMode.None;
                BackColor = Color.Black;
                Opacity = 0.46;
                Cursor = Cursors.Cross;
                DoubleBuffered = true;
                KeyPreview = true;
                Text = "框选达芬奇字幕区域";
            }

            protected override CreateParams CreateParams {
                get {
                    var cp = base.CreateParams;
                    cp.ExStyle |= 0x80; // WS_EX_TOOLWINDOW
                    if (monitor != null) {
                        cp.X = monitor.Bounds.X;
                        cp.Y = monitor.Bounds.Y;
                        cp.Width = monitor.Bounds.Width;
                        cp.Height = monitor.Bounds.Height;
                    }
                    return cp;
                }
            }

            protected override void WndProc(ref Message m) {
                // Keep exact physical bounds on mixed-DPI monitors without WinForms DPI rescaling.
                if (m.Msg == 0x02E0 || m.Msg == 0x02E4) { // WM_DPICHANGED / WM_GETDPISCALEDSIZE
                    m.Result = IntPtr.Zero;
                    return;
                }
                base.WndProc(ref m);
            }

            internal void ShowWithPhysicalBounds() {
                using (new WindowNative.PhysicalPixels(true)) {
                    var unused = Handle;
                    WindowNative.SetWindowPos(Handle, new IntPtr(-1),
                        monitor.Bounds.X, monitor.Bounds.Y, monitor.Bounds.Width, monitor.Bounds.Height,
                        0x0010u); // SWP_NOACTIVATE
                    Show();
                    WindowNative.SetWindowPos(Handle, new IntPtr(-1),
                        monitor.Bounds.X, monitor.Bounds.Y, monitor.Bounds.Width, monitor.Bounds.Height,
                        0x0040u | 0x0010u); // SWP_SHOWWINDOW | SWP_NOACTIVATE
                }
            }

            Rectangle ToLocal(Rectangle physicalRect) {
                if (physicalRect.IsEmpty || monitor.Bounds.Width <= 0 || monitor.Bounds.Height <= 0) return Rectangle.Empty;
                double sx = (double)ClientSize.Width / monitor.Bounds.Width;
                double sy = (double)ClientSize.Height / monitor.Bounds.Height;
                int x = (int)Math.Round((physicalRect.X - monitor.Bounds.X) * sx);
                int y = (int)Math.Round((physicalRect.Y - monitor.Bounds.Y) * sy);
                int w = Math.Max(1, (int)Math.Round(physicalRect.Width * sx));
                int h = Math.Max(1, (int)Math.Round(physicalRect.Height * sy));
                return new Rectangle(x, y, w, h);
            }

            protected override void OnMouseDown(MouseEventArgs e) {
                base.OnMouseDown(e);
                if (e.Button == MouseButtons.Right) { session.Cancel(); return; }
                if (e.Button != MouseButtons.Left) return;
                Capture = true;
                session.BeginDrag(monitor, GetPhysicalCursorPos());
            }

            protected override void OnMouseMove(MouseEventArgs e) {
                base.OnMouseMove(e);
                if (session.Dragging && Capture) {
                    session.UpdateDrag(GetPhysicalCursorPos());
                }
            }

            protected override void OnMouseUp(MouseEventArgs e) {
                base.OnMouseUp(e);
                if (e.Button == MouseButtons.Right) { session.Cancel(); return; }
                if (e.Button != MouseButtons.Left) return;
                Capture = false;
                session.EndDrag(GetPhysicalCursorPos());
            }

            protected override void OnKeyDown(KeyEventArgs e) {
                base.OnKeyDown(e);
                if (e.KeyCode == Keys.Escape) session.Cancel();
            }

            protected override void OnPaint(PaintEventArgs e) {
                base.OnPaint(e);
                e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
                float scale = Math.Max(1f, monitor.Dpi / 96f);

                string monLabel = String.IsNullOrEmpty(monitor.Device) ? "" : monitor.Label + " · ";
                string prompt = monLabel + "拖动鼠标框选字幕区域 · 松开确认 · 右键或 Esc 取消";
                Size promptSz = TextRenderer.MeasureText(e.Graphics, prompt, bannerFont, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                int padX = (int)Math.Round(16 * scale), padY = (int)Math.Round(10 * scale);
                Rectangle banner = new Rectangle((int)Math.Round(24 * scale), (int)Math.Round(24 * scale), promptSz.Width + padX * 2, promptSz.Height + padY * 2);
                using (var path = RoundedTrayMenu.Shape(banner, (int)Math.Round(10 * scale)))
                using (var bg = new SolidBrush(Color.FromArgb(220, 22, 25, 34)))
                using (var pen = new Pen(session.Accent, 1.5f)) {
                    e.Graphics.FillPath(bg, path);
                    e.Graphics.DrawPath(pen, path);
                }
                TextRenderer.DrawText(e.Graphics, prompt, bannerFont, banner, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

                // Previous saved region dashed hint
                if (session.Previous.HasValue && session.Previous.Value.Width >= 16) {
                    Rectangle inter = Rectangle.Intersect(monitor.Bounds, session.Previous.Value);
                    if (inter.Width >= 16 && inter.Height >= 16) {
                        Rectangle prevLocal = ToLocal(inter);
                        using (var dashPen = new Pen(Color.FromArgb(190, 220, 226, 240), Math.Max(1.5f, 1.5f * scale)) { DashStyle = DashStyle.Dash }) {
                            e.Graphics.DrawRectangle(dashPen, prevLocal);
                        }
                    }
                }

                // Active drag selection
                if (session.Dragging && session.ActiveMonitor == monitor) {
                    Rectangle phys = session.CurrentSelection;
                    if (phys.Width >= 2 && phys.Height >= 2) {
                        Rectangle r = ToLocal(phys);
                        using (var fill = new SolidBrush(Color.FromArgb(35, session.Accent))) e.Graphics.FillRectangle(fill, r);
                        using (var pen = new Pen(session.Accent, Math.Max(2f, 2.5f * scale))) e.Graphics.DrawRectangle(pen, r);

                        int dpiPercent = (int)Math.Round(monitor.Dpi * 100.0 / 96.0);
                        string dims = phys.Width + " × " + phys.Height + " px · " + dpiPercent + "%";
                        Size dimSz = TextRenderer.MeasureText(e.Graphics, dims, badgeFont, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                        int bx = Math.Min(ClientSize.Width - dimSz.Width - (int)Math.Round(18 * scale), Math.Max(8, r.Left));
                        int by = r.Top >= dimSz.Height + (int)Math.Round(14 * scale) ? r.Top - dimSz.Height - (int)Math.Round(10 * scale) : r.Bottom + (int)Math.Round(6 * scale);
                        Rectangle dimBox = new Rectangle(bx, by, dimSz.Width + (int)Math.Round(14 * scale), dimSz.Height + (int)Math.Round(6 * scale));
                        using (var path = RoundedTrayMenu.Shape(dimBox, (int)Math.Round(6 * scale)))
                        using (var bg = new SolidBrush(Color.FromArgb(235, 22, 25, 34))) {
                            e.Graphics.FillPath(bg, path);
                        }
                        TextRenderer.DrawText(e.Graphics, dims, badgeFont, dimBox, Color.White, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                    }
                }
            }

            protected override void Dispose(bool disposing) {
                if (disposing) {
                    bannerFont.Dispose();
                    badgeFont.Dispose();
                }
                base.Dispose(disposing);
            }
        }
    }
}
