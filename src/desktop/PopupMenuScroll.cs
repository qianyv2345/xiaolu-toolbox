using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    // ToolStripDropDownMenu already owns the scroll range and keyboard focus.
    // Expose the same range to wheel, drag and page clicks without moving items
    // into a custom panel (which would lose the native command semantics).
    internal sealed partial class RoundedTrayMenu {
        int wheelRemainder, rowHeight, grab;
        bool overflow, tracking, dragging, hover;
        internal int Gutter { get { return overflow ? UI.Px(this, 16) : 0; } }

        Rectangle Rail {
            get {
                int inset = UI.Px(this, 12);
                return new Rectangle(Width - Gutter - UI.Px(this, 2), inset, Gutter, Math.Max(1, Height - inset * 2));
            }
        }

        internal Rectangle ScrollThumb {
            get {
                if (!overflow) return Rectangle.Empty;
                var rail = Rail;
                var view = DisplayRectangle;
                var first = Items.Cast<ToolStripItem>().FirstOrDefault(i => i.Available);
                var last = Items.Cast<ToolStripItem>().LastOrDefault(i => i.Available);
                if (first == null || last == null) return Rectangle.Empty;
                int total = last.Bounds.Bottom - first.Bounds.Top;
                if (total <= view.Height) return Rectangle.Empty;
                int length = Math.Min(rail.Height, Math.Max(UI.Px(this, 28), (int)((long)rail.Height * view.Height / total)));
                int range = total - view.Height;
                int position = last.Bounds.Bottom <= view.Bottom ? range : Math.Max(0, Math.Min(range, view.Top - first.Bounds.Top));
                int y = rail.Top + (int)((long)(rail.Height - length) * position / range);
                int thickness = UI.Px(this, 6);
                return new Rectangle(rail.Left + (rail.Width - thickness) / 2, y, thickness, length);
            }
        }

        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            var thumb = ScrollThumb;
            if (thumb.IsEmpty) return;
            var color = dragging ? Colors.Accent : hover ? ModernUI.ColorLerp(Colors.Line, Colors.Accent, .55f)
                : ModernUI.ColorLerp(Colors.Line, Colors.Muted, .24f);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using (var path = Shape(thumb, thumb.Width / 2))
            using (var brush = new SolidBrush(color)) e.Graphics.FillPath(brush, path);
        }

        protected override void OnControlAdded(ControlEventArgs e) {
            base.OnControlAdded(e);
            // Native scroll buttons host bitmap arrows in labels on the top/bottom edges.
            if (e.Control is Label) e.Control.Paint += PaintScrollEdge;
        }
        protected override void OnControlRemoved(ControlEventArgs e) {
            if (e.Control is Label) e.Control.Paint -= PaintScrollEdge;
            base.OnControlRemoved(e);
        }
        void PaintScrollEdge(object sender, PaintEventArgs e) {
            var label = (Control)sender;
            var state = e.Graphics.Save();
            e.Graphics.Clear(Colors.Surface);
            e.Graphics.TranslateTransform(-label.Left, -label.Top);
            RoundedTrayRenderer.DrawBorder(this, e.Graphics);
            e.Graphics.Restore(state);
        }

        void ScrollRows(int count) {
            if (count == 0 || !overflow) return;
            bool down = count > 0;
            var entries = Items.OfType<ToolStripMenuItem>().Where(i => i.Available && i.Enabled).ToArray();
            if (entries.Length == 0) return;
            var target = down ? entries.Last() : entries.First();
            var view = DisplayRectangle;
            int steps = Math.Min(entries.Length, Math.Abs(count));
            for (int n = 0; n < steps && !view.Contains(target.Bounds); n++) {
                var visible = entries.Where(i => view.Contains(i.Bounds));
                var edge = down ? visible.LastOrDefault() : visible.FirstOrDefault();
                if (edge == null) break;
                edge.Select();
                ProcessDialogKey(down ? Keys.Down : Keys.Up);
            }
            Invalidate(Rail);
        }

        int PageRows { get { return Math.Max(1, DisplayRectangle.Height / Math.Max(1, rowHeight) - 1); } }
        protected override void OnMouseWheel(MouseEventArgs e) {
            base.OnMouseWheel(e);
            if (!overflow) return;
            int lines = SystemInformation.MouseWheelScrollLines;
            wheelRemainder += e.Delta;
            int ticks = wheelRemainder / SystemInformation.MouseWheelScrollDelta;
            wheelRemainder %= SystemInformation.MouseWheelScrollDelta;
            ScrollRows(-ticks * (lines < 0 ? PageRows : lines));
        }
        protected override void OnMouseDown(MouseEventArgs e) {
            if (e.Button != MouseButtons.Left || !overflow || !Rail.Contains(e.Location)) { base.OnMouseDown(e); return; }
            var thumb = ScrollThumb;
            if (thumb.IsEmpty) return;
            tracking = true;
            Capture = true;
            dragging = e.Y >= thumb.Top && e.Y < thumb.Bottom;
            if (dragging) grab = e.Y - thumb.Top;
            else ScrollRows(e.Y < thumb.Top ? -PageRows : PageRows);
            Invalidate(Rail);
        }
        protected override void OnMouseMove(MouseEventArgs e) {
            if (dragging) {
                var thumb = ScrollThumb;
                int delta = e.Y - grab - thumb.Top;
                int travel = Rail.Height - thumb.Height;
                if (travel > 0) ScrollRows((int)Math.Round(delta * (Items.Count - PageRows) / (double)travel));
                return;
            }
            bool next = overflow && Rail.Contains(e.Location);
            if (next != hover) { hover = next; Invalidate(Rail); }
            if (!hover && !tracking) base.OnMouseMove(e);
        }
        protected override void OnMouseUp(MouseEventArgs e) {
            if (!tracking) { base.OnMouseUp(e); return; }
            tracking = dragging = Capture = false;
            Invalidate(Rail);
        }
        protected override void OnMouseCaptureChanged(EventArgs e) {
            base.OnMouseCaptureChanged(e);
            if (tracking && !Capture) { tracking = dragging = false; Invalidate(Rail); }
        }
        protected override void OnMouseLeave(EventArgs e) {
            if (hover) { hover = false; Invalidate(Rail); }
            base.OnMouseLeave(e);
        }
    }
}
