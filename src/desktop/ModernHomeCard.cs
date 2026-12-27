using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed class ModernHomeCard : RoundCardPanel {
        readonly OwnedIconFont arrow = new OwnedIconFont();
        Font titleFont;
        string context = "";
        bool pressed;

        internal string CardIcon { get; set; }
        internal string CardTitle { get { return AccessibleName; } set { AccessibleName = value; } }
        internal string CardDescription { get { return AccessibleDescription; } set { AccessibleDescription = value; } }
        internal string ContextText {
            get { return context; }
            set {
                if (context == value) return;
                context = value ?? "";
                Invalidate();
            }
        }

        internal ModernHomeCard() {
            Radius = 14;
            SetStyle(ControlStyles.Selectable, true);
            TabStop = true;
            AccessibleRole = AccessibleRole.PushButton;
            Cursor = Cursors.Hand;
            HoverEffect = true;
        }

        int S(int value) { return UI.Px(this, value); }

        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            var p = Palette ?? Xiaolu.Desktop.Palette.Find("浅樱粉");
            var g = e.Graphics;
            int pad = S(20), width = Width - 2 * pad;
            if (width < S(60) || Height < S(70)) return;
            if (titleFont == null) titleFont = new Font(Font.FontFamily, 13, FontStyle.Bold);
            int textHeight = Math.Max(S(100), titleFont.Height + Font.Height * 2 + S(38));
            int artHeight = Height - textHeight;
            if (artHeight > S(36)) {
                var state = g.Save();
                using (var outline = RoundedTrayMenu.Shape(new Rectangle(1, 1, Width - 3, Height - 3), S(Radius))) {
                    g.SetClip(outline, CombineMode.Intersect);
                    HomeIllustration.Draw(g, new Rectangle(1, 1, Width - 3, artHeight), CardIcon, p,
                        pressed ? 1f : hoverRatio * .6f, UI.ScaleFor(this));
                }
                g.Restore(state);
            } else artHeight = 0;

            int top = artHeight + S(14);
            var titleRect = new Rectangle(pad, top, width - S(30), titleFont.Height + S(4));
            var line = TextFormatFlags.NoPadding | TextFormatFlags.SingleLine |
                TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis;
            TextRenderer.DrawText(g, CardTitle, titleFont, titleRect, Enabled ? p.Text : p.SecondaryText, line);
            var arrowRect = new Rectangle(Width - pad - S(24), top, S(24), titleRect.Height);
            TextRenderer.DrawText(g, Icons.ChevronRight, arrow.Get(12), arrowRect, p.AccentText,
                line | TextFormatFlags.Right);

            int descTop = titleRect.Bottom + S(6);
            var descRect = new Rectangle(pad, descTop, width, Math.Max(1, Height - descTop - S(8)));
            string description = CardDescription;
            if (context.Length > 0) description = context + "  ·  " + description;
            TextRenderer.DrawText(g, description, Font, descRect, p.SecondaryText,
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding);
            if (Focused && ShowFocusCues) ModernUI.DrawKeyboardFocus(g, ClientRectangle, p.AccentText, S(4));
        }

        protected override bool IsInputKey(Keys keyData) {
            return keyData == Keys.Enter || keyData == Keys.Space || base.IsInputKey(keyData);
        }
        protected override void OnKeyPress(KeyPressEventArgs e) {
            if (e.KeyChar == ' ' || e.KeyChar == '\r') e.Handled = true;
            base.OnKeyPress(e);
        }
        protected override void OnKeyDown(KeyEventArgs e) {
            if (e.KeyData == Keys.Enter || e.KeyData == Keys.Space) {
                if (!pressed) { pressed = true; Invalidate(); }
                e.Handled = true;
            }
            base.OnKeyDown(e);
        }
        protected override void OnKeyUp(KeyEventArgs e) {
            if (pressed && (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space)) {
                pressed = false;
                Invalidate();
                if (Enabled && Focused) OnClick(EventArgs.Empty);
                e.Handled = true;
            }
            base.OnKeyUp(e);
        }
        protected override void OnMouseDown(MouseEventArgs e) {
            if (e.Button == MouseButtons.Left) { Focus(); pressed = true; Invalidate(); }
            base.OnMouseDown(e);
        }
        protected override void OnMouseCaptureChanged(EventArgs e) {
            base.OnMouseCaptureChanged(e);
            if (!Capture) { pressed = false; Invalidate(); }
        }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); pressed = false; Invalidate(); }
        protected override void OnChangeUICues(UICuesEventArgs e) { base.OnChangeUICues(e); Invalidate(); }
        protected override void OnFontChanged(EventArgs e) {
            if (titleFont != null) { titleFont.Dispose(); titleFont = null; }
            base.OnFontChanged(e);
        }
        protected override void Dispose(bool disposing) {
            if (disposing) {
                arrow.Dispose();
                if (titleFont != null) titleFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    // Small, theme-aware drawings kept in vector coordinates so each card
    // stays sharp at fractional DPI. They do not start preview or capture jobs.
    internal static class HomeIllustration {
        static Color Mix(Color from, Color to, float fraction) { return ModernUI.ColorLerp(from, to, fraction); }

        internal static void Draw(Graphics g, Rectangle area, string icon, Palette p, float hover, float dpi) {
            bool timeline = icon == Icons.Video;
            int canvasWidth = timeline ? 390 : 190;
            float scale = Math.Min(Math.Min((area.Width - 20 * dpi) / canvasWidth, area.Height / 144f), dpi * 1.8f);
            if (scale <= 0) return;
            var bg = Mix(p.Surface, p.Selection, .43f + .26f * hover);
            var shade = Mix(p.Surface, p.Accent, .30f);
            var ink = Mix(p.Accent, p.Text, .38f);
            var cool = p.IllustrationAccent;
            using (var background = new SolidBrush(bg)) g.FillRectangle(background, area);
            g.SetClip(area, CombineMode.Intersect);
            g.TranslateTransform(area.Left + area.Width / 2f, area.Top + area.Height / 2f);
            g.ScaleTransform(scale, scale);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using (var dots = new SolidBrush(Mix(bg, p.Accent, .19f))) {
                int columns = (int)(area.Width / (scale * 36)) + 1;
                int rows = (int)(area.Height / (scale * 36)) + 1;
                for (int x = -columns; x <= columns; x++)
                    for (int y = -rows; y <= rows; y++)
                        g.FillEllipse(dots, x * 18, y * 18, 1.4f, 1.4f);
            }
            if (timeline) Timeline(g, p, ink, shade, cool);
            else if (icon == Icons.Record) Recording(g, p, ink, cool);
            else if (icon == Icons.Cut) Subtitles(g, p, ink, shade, cool);
            else if (icon == Icons.Folder) Folders(g, p, ink, shade, cool);
            else Windows(g, p, ink, shade, cool);
        }

        static void Block(Graphics g, int x, int y, int width, int height, int radius, Color fill, Color edge) {
            using (var path = RoundedTrayMenu.Shape(new Rectangle(x, y, width, height), radius))
            using (var brush = new SolidBrush(fill)) {
                g.FillPath(brush, path);
                if (!edge.IsEmpty) using (var pen = new Pen(edge, 1.3f)) g.DrawPath(pen, path);
            }
        }

        static void Circle(Graphics g, int x, int y, int radius, Color fill) {
            using (var brush = new SolidBrush(fill)) g.FillEllipse(brush, x - radius, y - radius, 2 * radius, 2 * radius);
        }

        static void Play(Graphics g, int x, int y, Color fill) {
            using (var brush = new SolidBrush(fill))
                g.FillPolygon(brush, new[] { new Point(x-5,y-8), new Point(x+8,y), new Point(x-5,y+8) });
        }

        static void Timeline(Graphics g, Palette p, Color ink, Color shade, Color cool) {
            // The preview, film strips and waveform share the same playhead.
            Block(g, -176, -47, 352, 94, 10, p.Surface, Mix(shade, ink, .34f));
            Block(g, -166, -37, 106, 74, 6, Mix(p.Surface, cool, .26f), Color.Empty);
            Circle(g, -85, -19, 8, p.Surface);
            using (var ridge = new SolidBrush(Mix(p.Surface, cool, .70f)))
                g.FillPolygon(ridge, new[]{new Point(-166,16),new Point(-134,-18),new Point(-110,5),
                    new Point(-96,-7),new Point(-60,23),new Point(-60,31),new Point(-166,31)});
            Block(g, -166, 20, 106, 17, 5, cool, Color.Empty);
            Circle(g, -113, 0, 16, p.Surface);
            Play(g, -112, 0, ink);
            using (var ruler = new Pen(Mix(shade, ink, .3f), 1)) {
                for (int i = 0; i < 31; i++) g.DrawLine(ruler, -46 + i * 7, -36, -46 + i * 7, i % 5 == 0 ? -28 : -32);
            }
            Block(g, -46, -22, 61, 17, 3, shade, Color.Empty);
            Block(g, 19, -22, 97, 17, 3, Mix(p.Surface, cool, .65f), Color.Empty);
            Block(g, 120, -22, 44, 17, 3, shade, Color.Empty);
            Block(g, -46, -1, 117, 14, 3, Mix(p.Surface, p.Accent, .80f), Color.Empty);
            Block(g, 75, -1, 89, 14, 3, shade, Color.Empty);
            using (var wave = new Pen(cool, 1.8f) { StartCap = LineCap.Round, EndCap = LineCap.Round }) {
                for (int i = 0; i < 70; i++) {
                    float half = (float)(1.25 + 6.5 * Math.Abs(Math.Sin(i * .23) * Math.Cos(i * 1.37)));
                    g.DrawLine(wave, -45 + i * 3, 27 - half, -45 + i * 3, 27 + half);
                }
            }
            using (var cursor = new Pen(ink, 1.6f)) g.DrawLine(cursor, 48, -40, 48, 39);
            using (var brush = new SolidBrush(ink))
                g.FillPolygon(brush, new[]{new Point(43,-42),new Point(53,-42),new Point(53,-35),new Point(48,-30),new Point(43,-35)});
        }

        static void Recording(Graphics g, Palette p, Color ink, Color cool) {
            Block(g, -71, -43, 142, 86, 10, p.Surface, Mix(p.Accent, p.Surface, .28f));
            using (var line = new Pen(cool, 2.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round }) {
                for (int i = -14; i <= 14; i++) {
                    float h = 2f + (float)Math.Abs(Math.Cos(i * .64) * Math.Sin(i * .18)) * 23;
                    g.DrawLine(line, i * 4, -h, i * 4, h);
                }
            }
            Circle(g, 0, 0, 22, p.Surface);
            Circle(g, 0, 0, 18, p.Accent);
            Circle(g, 0, 0, 8, p.Surface);
            Block(g, 27, 30, 53, 20, 10, ink, Color.Empty);
            Circle(g, 38, 40, 3, p.Surface);
            Block(g, 46, 38, 23, 4, 2, p.Surface, Color.Empty);
        }

        static void Subtitles(Graphics g, Palette p, Color ink, Color shade, Color cool) {
            Block(g, -67, -45, 134, 80, 9, p.Surface, Mix(shade, ink, .42f));
            Block(g, -57, -35, 114, 60, 5, Mix(p.Surface, cool, .28f), Color.Empty);
            Circle(g, 0, -11, 16, p.Surface);
            Play(g, 1, -11, ink);
            Block(g, -48, 14, 96, 35, 7, p.Surface, p.Accent);
            Block(g, -37, 24, 26, 5, 2, p.Accent, Color.Empty);
            Block(g, -7, 24, 44, 5, 2, shade, Color.Empty);
            Block(g, -37, 34, 57, 5, 2, cool, Color.Empty);
        }

        static void Folders(Graphics g, Palette p, Color ink, Color shade, Color cool) {
            Block(g, -56, -42, 48, 24, 7, ink, Color.Empty);
            Block(g, -56, -33, 111, 76, 7, ink, Color.Empty);
            Block(g, -43, -25, 88, 55, 6, p.Surface, Color.Empty);
            Block(g, -34, -17, 61, 5, 2, cool, Color.Empty);
            Block(g, -34, -7, 39, 5, 2, shade, Color.Empty);
            var state = g.Save();
            using (var skew = new Matrix(1, 0, -.15f, 1, 6, 0)) g.MultiplyTransform(skew);
            Block(g, -56, 1, 112, 42, 7, shade, ink);
            Block(g, 16, 13, 25, 7, 3, p.Surface, Color.Empty);
            g.Restore(state);
        }

        static void Windows(Graphics g, Palette p, Color ink, Color shade, Color cool) {
            Block(g, -68, -44, 102, 68, 7, Mix(p.Surface, cool, .26f), cool);
            Block(g, -58, -34, 47, 5, 2, cool, Color.Empty);
            Block(g, -58, -22, 17, 35, 3, p.Surface, Color.Empty);
            Block(g, -30, -22, 100, 67, 7, p.Surface, ink);
            Block(g, -20, -12, 37, 5, 2, shade, Color.Empty);
            Circle(g, 58, -10, 3, p.Accent);
            Block(g, -20, 1, 52, 33, 4, shade, Color.Empty);
            Block(g, 39, 1, 21, 33, 4, Mix(p.Surface, cool, .40f), Color.Empty);
        }
    }
}
