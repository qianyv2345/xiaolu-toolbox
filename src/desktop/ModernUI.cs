using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal static class Icons {
        internal const string Home = "\uE80F";
        internal const string Video = "\uE714";
        internal const string Record = "\uE7C8";
        internal const string Cut = "\uE8C6";
        internal const string Settings = "\uE713";
        internal const string Folder = "\uED25";
        internal const string Refresh = "\uE72C";
        internal const string Play = "\uE768";
        internal const string Pause = "\uE769";
        internal const string Stop = "\uE71A";
        internal const string Search = "\uE721";
        internal const string Check = "\uE73E";
        internal const string Clear = "\uE894";
        internal const string Manage = "\uE82D";
        internal const string Tracks = "\uE8A7";
        internal const string Export = "\uEDE1";
        internal const string Mic = "\uE720";
        internal const string Screen = "\uE7F4";
    }

    internal static class ModernUI {
        static Font cachedIconFont;
        static float cachedIconSize;
        internal static Font GetIconFont(float size) {
            if (cachedIconFont != null && Math.Abs(cachedIconSize - size) < 0.1f) return cachedIconFont;
            cachedIconSize = size;
            try {
                var f = new Font("Segoe Fluent Icons", size);
                if (f.Name == "Segoe Fluent Icons") return cachedIconFont = f;
            } catch {}
            try {
                var f = new Font("Segoe MDL2 Assets", size);
                if (f.Name == "Segoe MDL2 Assets") return cachedIconFont = f;
            } catch {}
            return cachedIconFont = new Font("Microsoft YaHei UI", size);
        }
    }

    internal class RoundCardPanel : Panel {
        internal Palette Palette;
        internal int Radius = 10;
        internal bool ShowBorder = true;
        internal bool HoverEffect = false;
        bool hovered;
        public RoundCardPanel() {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Padding = new Padding(14);
        }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); if (HoverEffect) { hovered = true; Invalidate(); } }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); if (HoverEffect) { hovered = false; Invalidate(); } }
        protected override void OnPaint(PaintEventArgs e) {
            var p = Palette ?? Xiaolu.Desktop.Palette.Find("浅樱粉");
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.Clear(Parent == null ? p.Background : Parent.BackColor);
            Rectangle rect = new Rectangle(0, 0, Width - 1, Height - 1);
            if (rect.Width <= Radius * 2 || rect.Height <= Radius * 2) return;
            Color bg = (HoverEffect && hovered) ? p.Selection : p.Surface;
            using (var path = RoundedTrayMenu.Shape(rect, Radius)) {
                using (var brush = new SolidBrush(bg)) e.Graphics.FillPath(brush, path);
                if (ShowBorder) using (var pen = new Pen(p.Line, 1f)) e.Graphics.DrawPath(pen, path);
            }
        }
    }

    internal enum BadgeTone { Neutral, Success, Warning, Danger }

    internal class StatusBadge : Control {
        internal Palette Palette;
        BadgeTone tone = BadgeTone.Neutral;
        internal BadgeTone Tone { get { return tone; } set { tone = value; Invalidate(); } }
        public StatusBadge() {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Height = 28; Width = 110; Font = new Font("Microsoft YaHei UI", 9);
        }
        protected override void OnPaint(PaintEventArgs e) {
            var p = Palette ?? Xiaolu.Desktop.Palette.Find("浅樱粉");
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            e.Graphics.Clear(Parent == null ? p.Background : Parent.BackColor);
            Color dotColor, textColor, bgColor;
            bool isDark = p.Background.GetBrightness() < 0.4f;
            if (Tone == BadgeTone.Success) {
                dotColor = Color.FromArgb(46, 164, 79);
                textColor = isDark ? Color.FromArgb(126, 231, 135) : Color.FromArgb(26, 127, 55);
                bgColor = Color.FromArgb(isDark ? 50 : 28, dotColor);
            } else if (Tone == BadgeTone.Warning) {
                dotColor = Color.FromArgb(217, 119, 6);
                textColor = isDark ? Color.FromArgb(245, 158, 11) : Color.FromArgb(180, 83, 9);
                bgColor = Color.FromArgb(isDark ? 50 : 28, dotColor);
            } else if (Tone == BadgeTone.Danger) {
                dotColor = Color.FromArgb(220, 53, 69);
                textColor = isDark ? Color.FromArgb(255, 123, 114) : Color.FromArgb(207, 34, 46);
                bgColor = Color.FromArgb(isDark ? 50 : 28, dotColor);
            } else {
                dotColor = p.Muted; textColor = p.Text; bgColor = p.Selection;
            }
            Rectangle rect = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var path = RoundedTrayMenu.Shape(rect, Height / 2)) {
                using (var brush = new SolidBrush(bgColor)) e.Graphics.FillPath(brush, path);
                using (var pen = new Pen(p.Line, 1f)) e.Graphics.DrawPath(pen, path);
            }
            int dotSize = 6, dotX = 10, dotY = (Height - dotSize) / 2;
            using (var dotBrush = new SolidBrush(dotColor)) e.Graphics.FillEllipse(dotBrush, dotX, dotY, dotSize, dotSize);
            TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(dotX + dotSize + 6, 0, Width - (dotX + dotSize + 10), Height), textColor, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
        }
    }

    internal class ModernHomeCard : RoundCardPanel {
        internal string CardIcon { get; set; }
        internal string CardTitle { get; set; }
        internal string CardDescription { get; set; }
        internal string BadgeText { get; set; }
        internal BadgeTone BadgeTone { get; set; }
        public ModernHomeCard() {
            Radius = 12;
            Cursor = Cursors.Hand;
            HoverEffect = true;
            Height = 118;
            Padding = new Padding(20, 16, 20, 16);
        }
        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            var p = Palette ?? Xiaolu.Desktop.Palette.Find("浅樱粉");
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

            // 绘制卡片图标胶囊
            int iconBoxSize = 44;
            Rectangle iconBox = new Rectangle(Padding.Left, Padding.Top + 4, iconBoxSize, iconBoxSize);
            using (var boxPath = RoundedTrayMenu.Shape(iconBox, 10)) {
                using (var brush = new SolidBrush(p.Selection)) e.Graphics.FillPath(brush, boxPath);
            }
            if (!String.IsNullOrEmpty(CardIcon)) {
                using (var icFont = ModernUI.GetIconFont(18)) {
                    TextRenderer.DrawText(e.Graphics, CardIcon, icFont, iconBox, p.Accent, TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine);
                }
            }

            // 绘制标题
            int textX = iconBox.Right + 16;
            int textWidth = Width - textX - Padding.Right;
            using (var titleFont = new Font(Font.FontFamily, 12, FontStyle.Bold)) {
                TextRenderer.DrawText(e.Graphics, CardTitle ?? "", titleFont, new Rectangle(textX, Padding.Top + 2, textWidth, 26), p.Text, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis);
            }

            // 绘制副描述
            using (var descFont = new Font(Font.FontFamily, 9.5f)) {
                TextRenderer.DrawText(e.Graphics, CardDescription ?? "", descFont, new Rectangle(textX, Padding.Top + 32, textWidth, 42), p.Muted, TextFormatFlags.Top | TextFormatFlags.WordBreak);
            }
        }
    }
}
