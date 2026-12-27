using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    // Last-resort scrolling for work areas smaller than a form's design minimum.
    // Normal windows have no reserved gutter, and the desktop header, status and
    // navigation stay outside the scrolling area.
    internal sealed class LayoutViewport : Panel {
        readonly Panel clip = new BufferedPanel { Margin = Padding.Empty };
        readonly Control view;
        readonly ViewportThumb vertical, horizontal;
        Size minimum;
        bool arranging, tracking;

        internal LayoutViewport(Control client) {
            Dock = DockStyle.Fill;
            Margin = Padding.Empty;
            view = client;
            view.Dock = DockStyle.None;
            clip.Controls.Add(view);
            vertical = new ViewportThumb(false, MoveY);
            horizontal = new ViewportThumb(true, MoveX);
            Controls.AddRange(new Control[] { clip, vertical, horizontal });
        }

        internal void SetContentMinimum(Size size) {
            if (minimum == size) return;
            minimum = size;
            Arrange();
        }

        internal void ResetPosition() { MoveX(0); MoveY(0); }

        protected override void OnSizeChanged(EventArgs e) {
            base.OnSizeChanged(e);
            Arrange();
        }

        void Arrange() {
            if (arranging || vertical == null || IsDisposed || ClientSize.Width < 1 || ClientSize.Height < 1) return;
            arranging = true;
            try {
                int width = ClientSize.Width, height = ClientSize.Height;
                int gutter = UI.Px(this, 16);
                bool v = minimum.Height > height;
                bool h = minimum.Width > width - (v ? gutter : 0);
                if (h && minimum.Height > height - gutter) v = true;
                width = Math.Max(1, width - (v ? gutter : 0));
                height = Math.Max(1, height - (h ? gutter : 0));
                if ((v || h) && !tracking) {
                    tracking = true;
                    TrackFocus(view);
                }
                clip.SetBounds(0, 0, width, height);
                int fullWidth = Math.Max(width, minimum.Width), fullHeight = Math.Max(height, minimum.Height);
                int left = Math.Max(width - fullWidth, Math.Min(0, view.Left));
                int top = Math.Max(height - fullHeight, Math.Min(0, view.Top));
                view.SetBounds(left, top, fullWidth, fullHeight);
                vertical.SetBounds(width, 0, gutter, height);
                horizontal.SetBounds(0, height, width, gutter);
                vertical.Configure(height, fullHeight, -top);
                horizontal.Configure(width, fullWidth, -left);
            } finally { arranging = false; }
        }

        void TrackFocus(Control parent) {
            if (parent.TabStop) parent.GotFocus += RevealFocused;
            foreach (Control child in parent.Controls) TrackFocus(child);
        }

        void RevealFocused(object sender, EventArgs e) {
            if ((!vertical.Visible && !horizontal.Visible) || arranging || Disposing) return;
            var control = (Control)sender;
            if (control.Parent is RoundedInputFrame) control = control.Parent;
            var origin = clip.PointToClient(control.PointToScreen(Point.Empty));
            int right = Math.Min(control.Width, clip.Width) + origin.X;
            int bottom = Math.Min(control.Height, clip.Height) + origin.Y;
            if (origin.X < 0 || right > clip.Width) MoveX(-view.Left + (origin.X < 0 ? origin.X : right - clip.Width));
            if (origin.Y < 0 || bottom > clip.Height) MoveY(-view.Top + (origin.Y < 0 ? origin.Y : bottom - clip.Height));
        }

        void MoveY(int position) {
            view.Top = -Math.Max(0, Math.Min(view.Height - clip.Height, position));
            vertical.Configure(clip.Height, view.Height, -view.Top);
        }
        void MoveX(int position) {
            view.Left = -Math.Max(0, Math.Min(view.Width - clip.Width, position));
            horizontal.Configure(clip.Width, view.Width, -view.Left);
        }

        protected override void OnMouseWheel(MouseEventArgs e) {
            int delta = e.Delta * UI.Px(this, 56) / 120;
            if (horizontal.Visible && (!vertical.Visible || (ModifierKeys & Keys.Shift) != 0)) MoveX(-view.Left - delta);
            else if (vertical.Visible) MoveY(-view.Top - delta);
            else { base.OnMouseWheel(e); return; }
            var handled = e as HandledMouseEventArgs;
            if (handled != null) handled.Handled = true;
        }
    }

    internal sealed class ViewportThumb : Control {
        readonly bool horizontal;
        readonly Action<int> move;
        int page, range, start, length, grab;
        bool dragging, hover;

        internal Palette ThumbPalette { get; set; }

        internal ViewportThumb(bool horizontal, Action<int> move) {
            this.horizontal = horizontal;
            this.move = move;
            TabStop = false;
            Visible = false;
            AccessibleRole = AccessibleRole.ScrollBar;
            AccessibleName = horizontal ? "横向滚动" : "纵向滚动";
            SetStyle(ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            SetStyle(ControlStyles.Selectable, false);
        }

        internal void Configure(int viewport, int full, int position) {
            page = viewport;
            range = full - viewport;
            if (range <= 0 || page < 1) { Visible = false; return; }
            length = Math.Min(page, Math.Max(UI.Px(this, 28), (int)((long)page * page / full)));
            start = (int)((long)(page - length) * position / range);
            Visible = true;
            Invalidate();
        }

        int Axis(Point point) { return horizontal ? point.X : point.Y; }

        protected override void OnMouseDown(MouseEventArgs e) {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            int axis = Axis(e.Location);
            if (axis >= start && axis < start + length) {
                grab = axis - start;
                Capture = dragging = true;
            } else {
                int position = start * range / Math.Max(1, page - length);
                move(position + (axis < start ? -page : page));
            }
        }
        protected override void OnMouseMove(MouseEventArgs e) {
            base.OnMouseMove(e);
            if (dragging) move((int)Math.Round((Axis(e.Location) - grab) * (double)range / Math.Max(1, page - length)));
        }
        protected override void OnMouseUp(MouseEventArgs e) {
            base.OnMouseUp(e);
            Capture = dragging = false;
            Invalidate();
        }
        protected override void OnMouseCaptureChanged(EventArgs e) {
            base.OnMouseCaptureChanged(e);
            if (!Capture) { dragging = false; Invalidate(); }
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hover = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            int thickness = UI.Px(this, 6);
            if (length < thickness) return;
            var bounds = horizontal ? new Rectangle(start, (Height - thickness) / 2, length, thickness)
                : new Rectangle((Width - thickness) / 2, start, thickness, length);
            var form = FindForm() as ThemedForm;
            var p = ThumbPalette ?? (form == null ? null : form.WindowPalette) ?? Palette.Find("浅樱粉");
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var shape = RoundedTrayMenu.Shape(bounds, thickness / 2))
            using (var brush = new SolidBrush(hover || dragging ? p.AccentText : ModernUI.ColorLerp(p.Line, p.Muted, .45f)))
                e.Graphics.FillPath(brush, shape);
        }
    }
}
