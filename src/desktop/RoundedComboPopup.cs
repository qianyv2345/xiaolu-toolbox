using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    // Subclass the ComboLBox owned by the Win32 combo. Windows keeps its
    // capture, accessibility, type-ahead, selection and dismissal semantics.
    internal sealed class RoundedComboPopup : NativeWindow {
        [StructLayout(LayoutKind.Sequential)] internal struct Rect { internal int left, top, right, bottom; }
        [StructLayout(LayoutKind.Sequential)] internal struct ComboInfo {
            internal int size;
            internal Rect item, button;
            internal uint buttonState;
            internal IntPtr combo, edit, list;
        }
        [StructLayout(LayoutKind.Sequential)] struct WindowPosition {
            internal IntPtr window, after;
            internal int x, y, width, height;
            internal uint flags;
        }
        [DllImport("user32.dll")] internal static extern bool GetComboBoxInfo(IntPtr combo, ref ComboInfo info);
        [DllImport("user32.dll")] static extern IntPtr SendMessageW(IntPtr window, int message, IntPtr param, IntPtr data);
        [DllImport("gdi32.dll")] static extern IntPtr CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);
        [DllImport("user32.dll")] static extern int SetWindowRgn(IntPtr window, IntPtr region, bool redraw);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr region);
        [DllImport("user32.dll")] static extern IntPtr GetWindowDC(IntPtr window);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr window, int index);
        [DllImport("user32.dll")] static extern int SetWindowLong(IntPtr window, int index, int value);
        [DllImport("user32.dll")] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
        [DllImport("user32.dll")] static extern bool InvalidateRect(IntPtr window, IntPtr rect, bool erase);
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

        const int NativeBorder = 0x00800000, NativeEdges = 0x00020301;
        const int GetTopIndex = 0x018e, SetTopIndex = 0x0197, SetItemHeight = 0x01a0;
        const int NonClientSize = 0x0083, NonClientPaint = 0x0085, PositionChanging = 0x0046;
        const int MouseMove = 0x0200, ButtonDown = 0x0201, ButtonUp = 0x0202, MouseWheel = 0x020a;
        const TextFormatFlags TextFlags = TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine;
        readonly SoftComboBox owner;
        Rectangle bounds;
        int inset, gutter, rowHeight, rows, grab, wheelDelta;
        bool dragging, paging, hovering;
        Bitmap frame;
        Rectangle paintedThumb;
        Color paintedColor;
        Palette paintedPalette;
        ToolTip tip;
        int tipped = -1;
        internal bool Open { get; private set; }
        internal int Selection { get; private set; }
        internal bool Rounded { get; private set; }
        internal bool Borderless {
            get { return Handle != IntPtr.Zero && (GetWindowLong(Handle, -16) & NativeBorder) == 0 &&
                (GetWindowLong(Handle, -20) & NativeEdges) == 0; }
        }
        internal RoundedComboPopup(SoftComboBox owner) { this.owner = owner; }
        int Px(int value) { return UI.Px(owner, value); }
        int Top { get { return (int)SendMessageW(Handle, GetTopIndex, IntPtr.Zero, IntPtr.Zero); } }
        Rectangle Client {
            get { return new Rectangle(inset, inset, bounds.Width - 2 * inset - gutter, bounds.Height - 2 * inset); }
        }

        internal void ShowList() {
            var info = new ComboInfo();
            info.size = Marshal.SizeOf(info);
            if (!GetComboBoxInfo(owner.Handle, ref info) || info.list == IntPtr.Zero) return;
            if (Handle != info.list) {
                Detach();
                AssignHandle(info.list);
                int disabled = 1;
                DwmSetWindowAttribute(Handle, 2, ref disabled, 4);
                DwmSetWindowAttribute(Handle, 3, ref disabled, 4);
            }
            ClearFrame();
            Selection = owner.SelectedIndex;
            Measure();
            Open = true;
            // The list and the collapsed field use separate heights. Setting the
            // combo's ItemHeight would resize the field in compact toolbars.
            SendMessageW(Handle, SetItemHeight, IntPtr.Zero, (IntPtr)rowHeight);
            int style = GetWindowLong(Handle, -16), extended = GetWindowLong(Handle, -20);
            if ((style & NativeBorder) != 0) SetWindowLong(Handle, -16, style & ~NativeBorder);
            if ((extended & NativeEdges) != 0) SetWindowLong(Handle, -20, extended & ~NativeEdges);
            SetWindowPos(Handle, IntPtr.Zero, bounds.X, bounds.Y, bounds.Width, bounds.Height, 0x0034);
            int diameter = Px(20);
            IntPtr region = CreateRoundRectRgn(0, 0, bounds.Width + 1, bounds.Height + 1, diameter, diameter);
            Rounded = region != IntPtr.Zero && SetWindowRgn(Handle, region, true) != 0;
            if (!Rounded && region != IntPtr.Zero) DeleteObject(region);
            RefreshTheme();
        }

        void Measure() {
            Control anchor = owner.Parent is RoundedInputFrame ? owner.Parent : owner;
            var rect = anchor.RectangleToScreen(anchor.ClientRectangle);
            var screen = Screen.FromRectangle(rect).WorkingArea;
            screen.Inflate(-Px(4), -Px(4));
            inset = Px(5);
            int gap = Px(4), below = screen.Bottom - rect.Bottom - gap, above = rect.Top - gap - screen.Top;
            rowHeight = Math.Max(Px(36), owner.Font.Height + Px(12));
            int room = Math.Min(owner.DropDownHeight, Math.Max(below, above)) - inset * 2;
            rows = Math.Max(1, Math.Min(owner.Items.Count, room / rowHeight));
            gutter = owner.Items.Count > rows ? Px(14) : 0;
            int height = rows * rowHeight + 2 * inset;
            int width = Math.Max(rect.Width, Math.Max(owner.DropDownWidth, Px(120)));
            int limit = Math.Min(screen.Width, Math.Max(width, Px(640)));
            for (int index = 0; index < owner.Items.Count && width < limit; index++) {
                int text = TextRenderer.MeasureText(owner.ItemLabel(index), owner.Font, Size.Empty, TextFlags).Width;
                width = Math.Max(width, text + 2 * inset + gutter + Px(46));
            }
            width = Math.Min(limit, width);
            int x = Math.Max(screen.Left, Math.Min(rect.Left, screen.Right - width));
            int y = below >= height || below >= above ? rect.Bottom + gap : rect.Top - height - gap;
            y = Math.Max(screen.Top, Math.Min(y, screen.Bottom - height));
            bounds = new Rectangle(x, y, width, height);
        }

        internal void SetSelection(int index) {
            if (!Open || Selection == index) return;
            Selection = index;
            RefreshTheme();
        }
        internal void RefreshTheme() {
            if (!Open || Handle == IntPtr.Zero) return;
            InvalidateRect(Handle, IntPtr.Zero, false);
            PaintFrame();
        }
        internal void CloseList() {
            Open = dragging = paging = hovering = false;
            wheelDelta = 0;
            ClearFrame();
            if (tip != null) { tip.Dispose(); tip = null; }
            tipped = -1;
        }
        internal void Detach() {
            CloseList();
            if (Handle != IntPtr.Zero) ReleaseHandle();
            Rounded = false;
        }

        internal void DrawItem(DrawItemEventArgs e) {
            var g = e.Graphics;
            var p = owner.Palette;
            using (var paper = new SolidBrush(p.Surface)) g.FillRectangle(paper, e.Bounds);
            if (e.Index < 0 || e.Index >= owner.Items.Count) return;
            bool selected = e.Index == Selection;
            bool hot = (e.State & DrawItemState.Selected) != 0;
            var row = Rectangle.Inflate(e.Bounds, 0, -Px(1));
            var state = g.Save();
            g.SmoothingMode = SmoothingMode.AntiAlias;
            if ((selected || hot) && row.Width > 0 && row.Height > 0) {
                var fill = selected ? p.Selection : ModernUI.ColorLerp(p.Surface, p.Selection, .55f);
                using (var shape = RoundedTrayMenu.Shape(row, Px(7)))
                using (var brush = new SolidBrush(fill)) g.FillPath(brush, shape);
            }
            int pad = Px(8);
            var text = new Rectangle(row.X + pad, row.Y, Math.Max(1, row.Width - Px(42)), row.Height);
            TextRenderer.DrawText(g, owner.ItemLabel(e.Index), owner.Font, text, p.Text,
                TextFlags | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis);
            if (selected) {
                float scale = UI.ScaleFor(owner);
                float x = row.Right - Px(17), y = row.Top + row.Height / 2f;
                using (var brush = new SolidBrush(p.Accent)) g.FillEllipse(brush, x - 8 * scale, y - 8 * scale, 16 * scale, 16 * scale);
                using (var pen = new Pen(p.OnAccent, 1.7f * scale) {
                    StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round
                }) g.DrawLines(pen, new[] { new PointF(x - 3.6f * scale, y), new PointF(x - 1.2f * scale, y + 2.6f * scale),
                    new PointF(x + 3.7f * scale, y - 2.6f * scale) });
            }
            g.Restore(state);
        }

        Rectangle Thumb {
            get {
                int track = Client.Height, count = owner.Items.Count;
                if (gutter == 0 || count <= rows) return Rectangle.Empty;
                int height = Math.Min(track, Math.Max(Px(24), track * rows / count));
                int top = inset + (track - height) * Math.Max(0, Math.Min(Top, count - rows)) / (count - rows);
                return new Rectangle(Client.Right + (gutter - Px(6)) / 2, top, Px(6), height);
            }
        }
        void PaintFrame() {
            if (!Open || Handle == IntPtr.Zero) return;
            IntPtr dc = GetWindowDC(Handle);
            if (dc == IntPtr.Zero) return;
            try { using (var g = Graphics.FromHdc(dc)) DrawFrame(g); }
            finally { ReleaseDC(Handle, dc); }
        }
        void ClearFrame() {
            if (frame != null) { frame.Dispose(); frame = null; }
        }
        void DrawFrame(Graphics target) {
            var p = owner.Palette;
            var thumb = Thumb;
            Color color = dragging ? p.Accent : hovering
                ? ModernUI.ColorLerp(p.Line, p.Accent, .55f) : ModernUI.ColorLerp(p.Line, p.Muted, .24f);
            // A client refresh may also invalidate the non-client area. Keep a
            // single rendered border until the thumb, palette or size changes.
            if (frame == null || p != paintedPalette || thumb != paintedThumb || color != paintedColor) {
                if (frame == null) frame = new Bitmap(bounds.Width, bounds.Height);
                using (var g = Graphics.FromImage(frame)) {
                    g.Clear(p.Surface);
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    int d = (int)Math.Floor(UI.ScaleFor(owner) / 2);
                    var rect = new Rectangle(d, d, bounds.Width - d * 2 - 1, bounds.Height - d * 2 - 1);
                    using (var outline = RoundedTrayMenu.Shape(rect, Px(10)))
                    using (var pen = new Pen(ModernUI.ColorLerp(p.Line, p.Accent, .18f), UI.ScaleFor(owner)))
                        g.DrawPath(pen, outline);
                    if (!thumb.IsEmpty) {
                        using (var shape = RoundedTrayMenu.Shape(thumb, thumb.Width / 2))
                        using (var brush = new SolidBrush(color)) g.FillPath(brush, shape);
                    }
                }
                paintedPalette = p;
                paintedThumb = thumb;
                paintedColor = color;
            }
            var state = target.Save();
            target.ExcludeClip(Client);
            target.DrawImageUnscaled(frame, 0, 0);
            target.Restore(state);
            if (owner.Items.Count == 0)
                TextRenderer.DrawText(target, "暂无可选项", owner.Font, Client, p.Muted,
                    TextFlags | TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter);
        }
        void ScrollTo(int index) {
            int top = Math.Max(0, Math.Min(owner.Items.Count - rows, index));
            if (top == Top) return;
            SendMessageW(Handle, SetTopIndex, (IntPtr)top, IntPtr.Zero);
        }
        void ScrollWheel(int delta) {
            // Avoid Win32's animated list scroll. Keep partial trackpad ticks
            // and respect the Windows preference for lines or a whole page.
            wheelDelta += delta;
            int ticks = wheelDelta / SystemInformation.MouseWheelScrollDelta;
            wheelDelta %= SystemInformation.MouseWheelScrollDelta;
            int lines = SystemInformation.MouseWheelScrollLines;
            if (lines < 0 || lines > rows) lines = rows;
            if (ticks != 0 && lines > 0) ScrollTo(Top - ticks * lines);
        }
        bool HandleMouse(int message, int data) {
            int x = (short)data + inset, y = (short)(data >> 16) + inset;
            bool inTrack = gutter > 0 && x >= Client.Right && x < bounds.Width && y >= 0 && y < bounds.Height;
            if (hovering != inTrack) { hovering = inTrack; PaintFrame(); }
            if (paging) {
                if (message == ButtonUp) paging = false;
                return true;
            }
            if (dragging) {
                if (message == ButtonUp) { dragging = false; PaintFrame(); }
                else if (message == MouseMove) {
                    int span = Client.Height - Thumb.Height;
                    if (span > 0) ScrollTo((int)Math.Round((y - grab - inset) * (double)(owner.Items.Count - rows) / span));
                }
                return true;
            }
            if (!inTrack) {
                if (message == MouseMove) ShowLongLabel(x, y);
                return false;
            }
            ShowLongLabel(-1, -1);
            if (message == ButtonDown) {
                var thumb = Thumb;
                if (y < thumb.Top || y >= thumb.Bottom) {
                    paging = true;
                    ScrollTo(Top + (y < thumb.Top ? -rows : rows));
                }
                else { dragging = true; grab = y - thumb.Top; PaintFrame(); }
            }
            return true;
        }
        void ShowLongLabel(int x, int y) {
            int index = Client.Contains(x, y) ? Top + (y - inset) / rowHeight : -1;
            if (index == tipped) return;
            tipped = index;
            if (tip != null) tip.Hide(owner);
            if (index < 0 || index >= owner.Items.Count) return;
            string text = owner.ItemLabel(index);
            if (TextRenderer.MeasureText(text, owner.Font, Size.Empty, TextFlags).Width <= Client.Width - Px(42)) return;
            if (tip == null) tip = new ToolTip { ShowAlways = true, StripAmpersands = false };
            var point = owner.PointToClient(new Point(bounds.Left + inset, bounds.Top + inset + (index - Top + 1) * rowHeight));
            tip.Show(text, owner, point, 15000);
        }

        protected override void WndProc(ref Message m) {
            if (!Open) { base.WndProc(ref m); return; }
            switch (m.Msg) {
                case PositionChanging:
                    base.WndProc(ref m);
                    var pos = (WindowPosition)Marshal.PtrToStructure(m.LParam, typeof(WindowPosition));
                    pos.x = bounds.X; pos.y = bounds.Y; pos.width = bounds.Width; pos.height = bounds.Height;
                    Marshal.StructureToPtr(pos, m.LParam, false);
                    return;
                case NonClientSize:
                    // The native list still owns the client rows. Padding and the
                    // scrollbar live entirely outside the scrollable client area.
                    var rect = (Rect)Marshal.PtrToStructure(m.LParam, typeof(Rect));
                    rect.left += inset; rect.top += inset; rect.right -= inset + gutter; rect.bottom -= inset;
                    Marshal.StructureToPtr(rect, m.LParam, false);
                    m.Result = IntPtr.Zero;
                    return;
                case NonClientPaint:
                    PaintFrame();
                    m.Result = IntPtr.Zero;
                    return;
                case MouseMove: case ButtonDown: case ButtonUp:
                    if (HandleMouse(m.Msg, unchecked((int)m.LParam.ToInt64()))) { m.Result = IntPtr.Zero; return; }
                    break;
                case MouseWheel:
                    ShowLongLabel(-1, -1);
                    if (gutter > 0) {
                        ScrollWheel((short)(m.WParam.ToInt64() >> 16));
                        m.Result = IntPtr.Zero;
                        return;
                    }
                    break;
            }
            base.WndProc(ref m);
            if (!Open) return;
            if (m.Msg == 0x0317 && m.WParam != IntPtr.Zero) {
                using (var g = Graphics.FromHdc(m.WParam)) DrawFrame(g);
            } else if (m.Msg == 0x000f || m.Msg == 0x0086 || m.Msg == MouseWheel || m.Msg == SetTopIndex) PaintFrame();
        }
    }
}
