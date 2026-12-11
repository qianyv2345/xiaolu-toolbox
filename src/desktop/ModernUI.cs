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
        internal const string ChevronRight = "\uE76C";
        internal const string ChevronDown = "\uE70D";
        internal const string ChevronUp = "\uE70E";
    }

    internal static class ModernUI {
        internal static void DrawKeyboardFocus(Graphics graphics,Rectangle bounds,Color color,int inset){
            bounds.Inflate(-inset,-inset);if(bounds.Width<4||bounds.Height<4)return;
            graphics.SmoothingMode=SmoothingMode.AntiAlias;
            using(var shape=RoundedTrayMenu.Shape(bounds,6))using(var pen=new Pen(color,1.5f))graphics.DrawPath(pen,shape);
        }
        static readonly string iconFamily=FindIconFamily();
        static string FindIconFamily(){
            foreach(string name in new[]{"Segoe Fluent Icons","Segoe MDL2 Assets","Microsoft YaHei UI"}){
                using(var probe=new Font(name,10))if(probe.Name==name)return name;
            }
            return SystemFonts.DefaultFont.Name;
        }
        // The caller owns this font; controls retain it until resized or disposed.
        internal static Font CreateIconFont(float size){return new Font(iconFamily,size);}

        internal static Color ColorLerp(Color c1, Color c2, float t) {
            t = Math.Max(0f, Math.Min(1f, t));
            return Color.FromArgb(
                (int)(c1.A + (c2.A - c1.A) * t),
                (int)(c1.R + (c2.R - c1.R) * t),
                (int)(c1.G + (c2.G - c1.G) * t),
                (int)(c1.B + (c2.B - c1.B) * t)
            );
        }
        static readonly Color darkInk = Color.FromArgb(24, 30, 42);
        static readonly double darkInkLuminance = RelativeLuminance(darkInk);
        internal static Color ContrastInk(Color bg) {
            double luminance = RelativeLuminance(bg);
            if (1.05 / (luminance + 0.05) >= 4.5) return Color.White;
            return (luminance + 0.05) / (darkInkLuminance + 0.05) >= 4.5 ? darkInk : Color.Black;
        }
        static double RelativeLuminance(Color color) {
            return 0.2126 * LinearChannel(color.R) + 0.7152 * LinearChannel(color.G) + 0.0722 * LinearChannel(color.B);
        }
        static double LinearChannel(byte channel) {
            double s = channel / 255.0;
            return s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        internal static float CubicOut(double elapsedMs, double durationMs) {
            if (durationMs <= 0) return 1f;
            double t = Math.Max(0.0, Math.Min(1.0, elapsedMs / durationMs));
            return (float)(1.0 - Math.Pow(1.0 - t, 3.0));
        }
    }

    internal sealed class OwnedIconFont:IDisposable {
        Font font;
        internal Font Get(float size){
            if(font==null||Math.Abs(font.Size-size)>0.01f){Dispose();font=ModernUI.CreateIconFont(size);}
            return font;
        }
        public void Dispose(){if(font!=null){font.Dispose();font=null;}}
    }

    internal class RoundCardPanel : Panel {
        internal Palette Palette;
        internal int Radius = 10;
        internal bool ShowBorder = true;
        internal bool HoverEffect = false;
        internal bool AccentStrip = false;
        protected float hoverRatio = 0f;
        float targetHover = 0f, hoverFrom = 0f;
        Timer animTimer;
        System.Diagnostics.Stopwatch animWatch;
        public RoundCardPanel() {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Padding = new Padding(16);
        }
        void UpdateHover(bool enter) {
            if (!HoverEffect) return;
            targetHover = enter ? 1f : 0f;
            if (!NavigationEffects.Enabled) {
                hoverRatio = hoverFrom = targetHover;
                if (animTimer != null) animTimer.Stop();
                Invalidate();
                return;
            }
            if (Math.Abs(hoverRatio - targetHover) < 0.001f) return;
            hoverFrom = hoverRatio;
            if (animWatch == null) animWatch = new System.Diagnostics.Stopwatch();
            animWatch.Restart();
            if (animTimer == null) {
                animTimer = new Timer { Interval = 10 };
                animTimer.Tick += (s, e) => {
                    float eased = ModernUI.CubicOut(animWatch.Elapsed.TotalMilliseconds, 160);
                    hoverRatio = hoverFrom + (targetHover - hoverFrom) * eased;
                    if (eased >= 1f) {
                        hoverRatio = targetHover;
                        animTimer.Stop();
                    }
                    Invalidate();
                };
            }
            if (!animTimer.Enabled) animTimer.Start();
        }
        protected override void OnVisibleChanged(EventArgs e) { base.OnVisibleChanged(e); if(!Visible){if(animTimer!=null)animTimer.Stop();hoverRatio=hoverFrom=targetHover=0;} }
        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); UpdateHover(true); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); UpdateHover(false); }
        protected override void OnPaint(PaintEventArgs e) {
            var p = Palette ?? Xiaolu.Desktop.Palette.Find("浅樱粉");
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            WorkspaceCanvas.ClearBehind(this,e.Graphics,p);
            Rectangle rect = new Rectangle(0, 0, Width - 1, Height - 1);
            float scale = DeviceDpi / 96f;
            int scaledRadius = Math.Max(4, (int)Math.Round(Radius * scale));
            if (rect.Width <= scaledRadius * 2 || rect.Height <= scaledRadius * 2) return;
            Color bg = HoverEffect ? ModernUI.ColorLerp(p.Surface, p.Selection, hoverRatio * 0.55f) : p.Surface;
            using (var path = RoundedTrayMenu.Shape(rect, scaledRadius)) {
                bool glass = p.Mesh!=null && WorkspaceCanvas.PaintCard(this,e.Graphics,path);
                if (!glass) {
                    using (var brush = new SolidBrush(bg)) e.Graphics.FillPath(brush,path);
                } else if (HoverEffect && hoverRatio>0) {
                    using (var brush=new SolidBrush(Color.FromArgb((int)(48*hoverRatio),p.Selection))) e.Graphics.FillPath(brush,path);
                }
                if (AccentStrip) {
                    var state = e.Graphics.Save();
                    e.Graphics.SetClip(path, CombineMode.Intersect);
                    int barW = Math.Max(3, (int)Math.Round(4 * scale));
                    using (var stripBrush = new SolidBrush(p.Accent)) e.Graphics.FillRectangle(stripBrush, new Rectangle(0, 0, barW, Height));
                    e.Graphics.Restore(state);
                }
                if (ShowBorder) {
                    Color borderColor = HoverEffect ? ModernUI.ColorLerp(p.Line, p.Accent, hoverRatio * 0.72f) : p.Line;
                    using (var pen = new Pen(glass?ModernUI.ColorLerp(borderColor,Color.White,0.72f):borderColor, 1f + 0.4f * hoverRatio)) e.Graphics.DrawPath(pen, path);
                }
            }
        }
        protected override void Dispose(bool disposing) {
            if (disposing && animTimer != null) animTimer.Dispose();
            base.Dispose(disposing);
        }
    }

    internal enum BadgeTone { Neutral, Success, Warning, Danger }

    internal class StatusBadge : Control {
        internal Palette Palette;
        BadgeTone tone = BadgeTone.Neutral;
        internal BadgeTone Tone { get { return tone; } set { tone = value; Invalidate(); } }
        internal bool Pulse = false;
        internal bool AutoFit = true;
        public StatusBadge() {
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            Height = 28; Width = 96; Font = new Font("Microsoft YaHei UI", 9);
        }
        internal void FitWidth() {
            if (!AutoFit) return;
            float scale = DeviceDpi / 96f;
            int dotSize = Math.Max(6, (int)Math.Round(6 * scale));
            int dotX = Math.Max(8, (int)Math.Round(10 * scale));
            int gap = Math.Max(5, (int)Math.Round(6 * scale));
            int rightPad = Math.Max(8, (int)Math.Round(11 * scale));
            int textW = String.IsNullOrEmpty(Text) ? 0 : TextRenderer.MeasureText(Text, Font, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width;
            int target = Math.Max((int)Math.Round(60 * scale), dotX + dotSize + gap + textW + rightPad);
            if (Width != target) Width = target;
        }
        protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); FitWidth(); Invalidate(); }
        protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); FitWidth(); Invalidate(); }
        protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); FitWidth(); }
        protected override void ScaleControl(SizeF factor, BoundsSpecified specified) { base.ScaleControl(factor, specified); FitWidth(); }
        protected override void OnPaint(PaintEventArgs e) {
            var p = Palette ?? Xiaolu.Desktop.Palette.Find("浅樱粉");
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            WorkspaceCanvas.ClearBehind(this,e.Graphics,p);
            Color dotColor, textColor, bgColor, borderColor;
            bool isDark = p.Background.GetBrightness() < 0.4f;
            if (Tone == BadgeTone.Success) {
                dotColor = Color.FromArgb(46, 164, 79);
                textColor = isDark ? Color.FromArgb(126, 231, 135) : Color.FromArgb(26, 127, 55);
                bgColor = Color.FromArgb(isDark ? 48 : 26, dotColor);
                borderColor = Color.FromArgb(isDark ? 95 : 70, dotColor);
            } else if (Tone == BadgeTone.Warning) {
                dotColor = Color.FromArgb(217, 119, 6);
                textColor = isDark ? Color.FromArgb(245, 158, 11) : Color.FromArgb(180, 83, 9);
                bgColor = Color.FromArgb(isDark ? 48 : 26, dotColor);
                borderColor = Color.FromArgb(isDark ? 95 : 70, dotColor);
            } else if (Tone == BadgeTone.Danger) {
                dotColor = Color.FromArgb(220, 53, 69);
                textColor = isDark ? Color.FromArgb(255, 123, 114) : Color.FromArgb(207, 34, 46);
                bgColor = Color.FromArgb(isDark ? 48 : 26, dotColor);
                borderColor = Color.FromArgb(isDark ? 95 : 70, dotColor);
            } else {
                dotColor = p.Muted; textColor = p.Muted; bgColor = p.ChromeSurface; borderColor = p.Line;
            }
            Rectangle rect = new Rectangle(0, 0, Width - 1, Height - 1);
            if (rect.Width < 4 || rect.Height < 4) return;
            float scale = DeviceDpi / 96f;
            int radius = Math.Max(4, Math.Min((Height - 2) / 2, (int)Math.Round((Height - 1) / 2f)));
            using (var path = RoundedTrayMenu.Shape(rect, radius)) {
                using (var brush = new SolidBrush(bgColor)) e.Graphics.FillPath(brush, path);
                using (var pen = new Pen(borderColor, 1f)) e.Graphics.DrawPath(pen, path);
            }
            int dotSize = Math.Max(6, (int)Math.Round(6 * scale));
            int dotX = Math.Max(8, (int)Math.Round(10 * scale));
            int dotY = (Height - dotSize) / 2;
            int gap = Math.Max(5, (int)Math.Round(6 * scale));
            int rightPad = Math.Max(8, (int)Math.Round(11 * scale));
            if (Pulse) {
                double wave = (DateTime.UtcNow.Ticks / 10000 % 1600) / 1600.0;
                float alpha = 0.4f + 0.6f * (float)Math.Sin(wave * Math.PI);
                int haloSize = dotSize + (int)(6 * (1f - alpha));
                int haloX = dotX - (haloSize - dotSize) / 2, haloY = dotY - (haloSize - dotSize) / 2;
                using (var haloBrush = new SolidBrush(Color.FromArgb((int)(75 * alpha), dotColor))) {
                    e.Graphics.FillEllipse(haloBrush, haloX, haloY, haloSize, haloSize);
                }
            }
            using (var dotBrush = new SolidBrush(dotColor)) e.Graphics.FillEllipse(dotBrush, dotX, dotY, dotSize, dotSize);
            int textX = dotX + dotSize + gap;
            TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(textX, 0, Math.Max(1, Width - textX - rightPad), Height), textColor, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        }
    }

    internal class ModernHomeCard : RoundCardPanel {
        readonly OwnedIconFont iconFont=new OwnedIconFont();
        Font titleFont,descriptionFont,hintFont;
        string cardHint;
        internal string CardIcon { get; set; }
        internal string CardTitle { get{return AccessibleName;} set{AccessibleName=value;Invalidate();} }
        internal string CardDescription { get{return AccessibleDescription;} set{AccessibleDescription=value;Invalidate();} }
        internal string CardHint { get{return cardHint;} set{cardHint=value;Invalidate();} }
        public ModernHomeCard() {
            Radius = 16;
            SetStyle(ControlStyles.Selectable,true);TabStop=true;AccessibleRole=AccessibleRole.PushButton;
            Cursor = Cursors.Hand;
            HoverEffect = true;
            Height = 160;
            Padding = new Padding(18, 16, 18, 16);
        }
        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            var p = Palette ?? Xiaolu.Desktop.Palette.Find("浅樱粉");
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

            float scale = DeviceDpi / 96f;
            int iconBoxSize = Math.Max(34, (int)Math.Round(48 * scale));
            int boxRadius = Math.Max(8, (int)Math.Round(14 * scale));
            int titleH = Math.Max(22, (int)Math.Round(28 * scale));
            int titleTop = Padding.Top + Math.Max(2, (int)Math.Round(2 * scale));
            int boxY = titleTop + Math.Max(0, (int)Math.Round(4 * scale));
            Rectangle iconBox = new Rectangle(Padding.Left, boxY, iconBoxSize, iconBoxSize);
            using (var boxPath = RoundedTrayMenu.Shape(iconBox, boxRadius)) {
                Color hoverSelection = ModernUI.ColorLerp(p.Selection, p.Accent, 0.18f * hoverRatio);
                Color g1 = hoverSelection;
                Color g2 = ModernUI.ColorLerp(p.Surface, hoverSelection, 0.72f);
                using (var brush = new LinearGradientBrush(iconBox, g1, g2, 135f)) e.Graphics.FillPath(brush, boxPath);
                int borderAlpha = (int)Math.Round(130 + 95 * hoverRatio);
                using (var pen = new Pen(Color.FromArgb(borderAlpha, p.Accent), 1f + 0.35f * hoverRatio)) e.Graphics.DrawPath(pen, boxPath);
            }
            if (!String.IsNullOrEmpty(CardIcon)) {
                var icFont=iconFont.Get(19);
                TextRenderer.DrawText(e.Graphics, CardIcon, icFont, iconBox, p.Action, TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine);
            }

            int textX = Padding.Left + iconBoxSize + Math.Max(12, (int)Math.Round(16 * scale));
            int rightEdge = Width - Padding.Right;
            int textWidth = rightEdge - textX;
            if (textWidth < 10) return;

            int chevSize = Math.Max(16, (int)Math.Round(20 * scale));
            int chevShift = (int)Math.Round(3 * scale * hoverRatio);
            Rectangle chevRect = new Rectangle(rightEdge - chevSize + chevShift, titleTop, chevSize, titleH);
            Color chevColor = ModernUI.ColorLerp(Color.FromArgb(145, p.Muted.R, p.Muted.G, p.Muted.B), p.Accent, hoverRatio);
            TextRenderer.DrawText(e.Graphics, Icons.ChevronRight, iconFont.Get(11), chevRect, chevColor, TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine);

            Color titleColor = ModernUI.ColorLerp(p.Text, p.Action, hoverRatio * 0.65f);
            if(titleFont==null)titleFont=new Font(Font.FontFamily,12.5f,FontStyle.Bold);
            int titleW = Math.Max(10, textWidth - chevSize - Math.Max(6, (int)Math.Round(8 * scale)));
            TextRenderer.DrawText(e.Graphics, CardTitle ?? "", titleFont, new Rectangle(textX, titleTop, titleW, titleH), titleColor, TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            if(descriptionFont==null)descriptionFont=new Font(Font.FontFamily,9.5f);
            int descTop = titleTop + Math.Max(26, (int)Math.Round(30 * scale));
            int footerH = String.IsNullOrEmpty(cardHint) ? 0 : Math.Max(28, (int)Math.Round(34 * scale));
            int descHeight = Math.Max(28, Height - descTop - Padding.Bottom - footerH);
            TextRenderer.DrawText(e.Graphics, CardDescription ?? "", descriptionFont, new Rectangle(textX, descTop, textWidth, descHeight), p.Muted, TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            if (!String.IsNullOrEmpty(cardHint)) {
                int chipH = Math.Max(20, (int)Math.Round(22 * scale));
                int chipY = Height - Padding.Bottom - chipH;
                int dividerY = chipY - Math.Max(6, (int)Math.Round(8 * scale));
                if (dividerY > descTop + 18) {
                    Color divColor = ModernUI.ColorLerp(Color.FromArgb(120, p.Line.R, p.Line.G, p.Line.B), Color.FromArgb(150, p.Accent.R, p.Accent.G, p.Accent.B), hoverRatio * 0.45f);
                    using (var pen = new Pen(divColor, 1f)) e.Graphics.DrawLine(pen, textX, dividerY, rightEdge, dividerY);
                }
                if (hintFont == null) hintFont = new Font(Font.FontFamily, 8.2f);
                string[] parts = cardHint.Split(new[] { '·' }, StringSplitOptions.RemoveEmptyEntries);
                int chipX = textX;
                int chipGap = Math.Max(5, (int)Math.Round(6 * scale));
                int chipPadX = Math.Max(8, (int)Math.Round(10 * scale));
                int chipRad = Math.Max(5, (int)Math.Round(7 * scale));
                Color chipBg = ModernUI.ColorLerp(p.ChromeSurface, p.Selection, 0.25f + 0.35f * hoverRatio);
                Color chipBorder = ModernUI.ColorLerp(Color.FromArgb(135, p.Line.R, p.Line.G, p.Line.B), Color.FromArgb(145, p.Accent.R, p.Accent.G, p.Accent.B), hoverRatio * 0.6f);
                Color chipText = ModernUI.ColorLerp(p.Muted, p.Text, hoverRatio * 0.5f);
                for (int i = 0; i < parts.Length; i++) {
                    string tag = parts[i].Trim();
                    if (tag.Length == 0) continue;
                    Size sz = TextRenderer.MeasureText(e.Graphics, tag, hintFont, new Size(rightEdge - chipX, chipH), TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);
                    int chipW = sz.Width + chipPadX * 2;
                    if (chipX + chipW > rightEdge) break;
                    Rectangle chipRect = new Rectangle(chipX, chipY, chipW, chipH);
                    using (var path = RoundedTrayMenu.Shape(chipRect, chipRad)) {
                        using (var br = new SolidBrush(chipBg)) e.Graphics.FillPath(br, path);
                        using (var pen = new Pen(chipBorder, 1f)) e.Graphics.DrawPath(pen, path);
                    }
                    TextRenderer.DrawText(e.Graphics, tag, hintFont, chipRect, chipText, TextFormatFlags.NoPadding | TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                    chipX += chipW + chipGap;
                }
            }
            if(Focused&&ShowFocusCues)ModernUI.DrawKeyboardFocus(e.Graphics,ClientRectangle,p.Accent,7);
        }
        protected override void OnKeyDown(KeyEventArgs e){
            if(e.KeyCode==Keys.Enter||e.KeyCode==Keys.Space){OnClick(EventArgs.Empty);e.Handled=true;e.SuppressKeyPress=true;}base.OnKeyDown(e);
        }
        protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
        protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
        protected override void OnChangeUICues(UICuesEventArgs e){base.OnChangeUICues(e);Invalidate();}
        protected override void OnMouseDown(MouseEventArgs e){if(e.Button==MouseButtons.Left)Focus();base.OnMouseDown(e);}
        protected override void OnFontChanged(EventArgs e){ClearTextFonts();base.OnFontChanged(e);}
        void ClearTextFonts(){if(titleFont!=null){titleFont.Dispose();titleFont=null;}if(descriptionFont!=null){descriptionFont.Dispose();descriptionFont=null;}if(hintFont!=null){hintFont.Dispose();hintFont=null;}}
        protected override void Dispose(bool disposing){if(disposing){iconFont.Dispose();ClearTextFonts();}base.Dispose(disposing);}
    }
}
