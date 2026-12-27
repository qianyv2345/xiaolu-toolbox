using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class ScriptOverlayForm {
        // One measured layout drives both automatic window height and painting.
        // The subtitle area can scroll when a very long line exceeds the workspace.
        sealed class HudBodyPanel : Panel {
            const TextFormatFlags One = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
                TextFormatFlags.SingleLine | TextFormatFlags.VerticalCenter;
            const TextFormatFlags Wrap = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
                TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl;
            readonly ScriptOverlayForm owner;
            readonly ViewportThumb scroll;
            int offset, lastMode = -1;
            float lastScale;
            bool lastFocus;
            Font speakerFont, tagFont, hintFont, statusFont, zhFont, enFont;
            Reading reading;

            sealed class Reading {
                internal int Width, Height;
                internal bool Matched, Attention;
                internal string Title, Tag, Meta, Zh, En, Foot;
                internal Rectangle TitleBox, TagBox, MetaBox, ZhBox, EnBox, FootBox;
            }

            internal HudBodyPanel(ScriptOverlayForm owner) {
                this.owner = owner;
                DoubleBuffered = true;
                ResizeRedraw = true;
                Padding = Margin = Padding.Empty;
                AccessibleRole = AccessibleRole.StaticText;
                scroll = new ViewportThumb(false, MoveTo);
                Controls.Add(scroll);
            }

            int S(int n) { return owner.S(n); }
            Font Face(float points, bool bold = false) {
                return new Font(owner.Font.FontFamily, owner.Pt(points), bold ? FontStyle.Bold : FontStyle.Regular);
            }
            void PrepareFonts() {
                float scale = UI.ScaleFor(owner);
                if (lastMode == owner.fontSizeMode && lastFocus == owner.focusMode && lastScale == scale) return;
                ReleaseFonts();
                lastMode = owner.fontSizeMode;
                lastFocus = owner.focusMode;
                lastScale = scale;
                speakerFont = Face(lastFocus ? 11.5f : 13f, true);
                tagFont = Face(9f, true);
                hintFont = Face(9f);
                statusFont = Face(10f);
                zhFont = Face(lastMode == 0 ? 10.5f : lastMode == 2 ? 14f : 12f);
                enFont = Face(lastMode == 0 ? 9.3f : lastMode == 2 ? 12.8f : 10.8f);
            }
            void ReleaseFonts() {
                foreach (var font in new[] { speakerFont, tagFont, hintFont, statusFont, zhFont, enFont })
                    if (font != null) font.Dispose();
            }
            protected override void Dispose(bool disposing) {
                if (disposing) ReleaseFonts();
                base.Dispose(disposing);
            }

            static int WidthOf(Graphics g, string text, Font font) {
                return String.IsNullOrEmpty(text) ? 0 : TextRenderer.MeasureText(g, text, font, Size.Empty, One).Width;
            }
            static int HeightOf(Graphics g, string text, Font font, int width) {
                if (String.IsNullOrEmpty(text)) return 0;
                return TextRenderer.MeasureText(g, text, font, new Size(Math.Max(1, width), Int32.MaxValue), Wrap).Height;
            }
            string SourceText(bool compact) {
                if (owner.clickThrough) return owner.hotkeyAvailable ? "穿透 · Alt+L" : "穿透中";
                string hint = owner.sourceHint;
                if (String.IsNullOrEmpty(hint)) {
                    hint = "OCR v" + owner.ocrModel;
                    var region = owner.savedRegion;
                    if (!compact && region.Width >= 16) hint += " · " + region.Width + "×" + region.Height;
                } else if (compact) {
                    if (hint.StartsWith("ST · ", StringComparison.Ordinal)) hint = hint.Substring(5);
                    hint = hint.Replace("无可用轨 · ", "");
                }
                return hint;
            }

            Reading Measure(Graphics g, int width, bool scrollbar) {
                PrepareFonts();
                var status = owner.currentStatus;
                var line = status.State == ScriptWatchState.Matched && status.Match != null ? status.Match.Line : null;
                var read = new Reading { Width = width, Matched = line != null };
                int left = S(12), right = width - S(scrollbar ? 24 : 14);
                int gap = S(8), available = Math.Max(1, right - left);
                int row = owner.BaseRowHeight;
                if (line != null) {
                    read.Title = String.IsNullOrWhiteSpace(line.Speaker) ? "旁白" : line.Speaker;
                    read.Tag = String.IsNullOrWhiteSpace(line.Tag) ? "开口" : line.Tag;
                    read.Attention = status.Proof != null && status.Proof.NeedsReview;
                    string match = status.ManualAnchor ? "手动定位" : status.Proof == null ? "已定位" : status.Proof.Label;
                    string context = owner.sourceHint.Length == 0 ? line.Ep : owner.sourceHint.Replace(" · 已连接", "");
                    read.Meta = owner.clickThrough ? SourceText(true) :
                        status.ManualAnchor || String.IsNullOrEmpty(context) ? match : context + " · " + match;
                    int tagW = Math.Min(available / 2, WidthOf(g, read.Tag, tagFont) + S(27));
                    int tagH = S(owner.focusMode ? 21 : 23);
                    int titleW = Math.Min(available - gap - tagW, WidthOf(g, read.Title, speakerFont) + S(2));
                    int space = available - titleW - tagW - 2 * gap;
                    // Preserve the speaker and delivery tag. Drop redundant context
                    // first; if the verdict still won't fit, give it its own line.
                    if (!owner.clickThrough && WidthOf(g, read.Meta, hintFont) > space) read.Meta = match;
                    int metaW = WidthOf(g, read.Meta, hintFont) + 1;
                    int titleH = HeightOf(g, read.Title, speakerFont, titleW);
                    row = Math.Max(row, titleH + S(10));
                    read.TitleBox = new Rectangle(left, (row - titleH) / 2, titleW, titleH);
                    read.TagBox = new Rectangle(read.TitleBox.Right + gap, (row - tagH) / 2, tagW, tagH);
                    if (metaW <= space) read.MetaBox = new Rectangle(right - metaW, 0, metaW, row);
                    else {
                        read.MetaBox = new Rectangle(left, row - S(2), available, hintFont.Height + S(2));
                        row = read.MetaBox.Bottom + S(6);
                    }
                    if (owner.TranslationVisible) {
                        read.Zh = line.Zh;
                        if (owner.bilingualMode || (status.Native && String.IsNullOrEmpty(line.Zh))) read.En = line.En;
                    }
                } else {
                    read.Title = String.IsNullOrWhiteSpace(status.Message) ? "等待字幕…" : status.Message;
                    read.Meta = SourceText(width < S(280));
                    int metaW = Math.Min(available / 2, WidthOf(g, read.Meta, hintFont) + S(18));
                    int x = left + S(14), textW = Math.Max(1, right - metaW - gap - x);
                    int textH = HeightOf(g, read.Title, statusFont, textW);
                    row = Math.Max(row, textH + S(18));
                    read.TitleBox = new Rectangle(x, (row - textH) / 2, textW, textH);
                    int badgeH = S(24);
                    read.MetaBox = new Rectangle(right - metaW, (Math.Min(row, owner.BaseRowHeight) - badgeH) / 2, metaW, badgeH);
                }

                var layout = status.Layout;
                if (layout != null) {
                    read.Foot = (status.Native ? "" : "OCR 估算 · ") + layout.Summary;
                    if (owner.showOcrPreview) read.Foot += Environment.NewLine + String.Join(Environment.NewLine, layout.Lines);
                }
                int textX = left + S(10), textWidth = Math.Max(1, right - textX);
                int y = row;
                if (!String.IsNullOrEmpty(read.Zh)) {
                    read.ZhBox = new Rectangle(textX, y, textWidth, HeightOf(g, read.Zh, zhFont, textWidth));
                    y = read.ZhBox.Bottom;
                }
                if (!String.IsNullOrEmpty(read.En)) {
                    if (y != row) y += S(5);
                    read.EnBox = new Rectangle(textX, y, textWidth, HeightOf(g, read.En, enFont, textWidth));
                    y = read.EnBox.Bottom;
                }
                if (!String.IsNullOrEmpty(read.Foot)) {
                    if (y != row) y += S(8);
                    read.FootBox = new Rectangle(textX, y, textWidth, HeightOf(g, read.Foot, hintFont, textWidth));
                    y = read.FootBox.Bottom;
                }
                read.Height = y == row ? row : y + S(12);
                return read;
            }

            internal int NaturalHeight(int width) {
                using (var g = Graphics.FromHwnd(IsHandleCreated ? Handle : IntPtr.Zero))
                    reading = Measure(g, width, false);
                AccessibleName = reading.Title;
                AccessibleDescription = String.Join(" ", new[] { reading.Tag, reading.Meta, reading.Zh, reading.En, reading.Foot }).Trim();
                return reading.Height;
            }
            internal void ResetScroll() { offset = 0; }
            void MoveTo(int value) {
                int next = Math.Max(0, Math.Min(value, reading == null ? 0 : reading.Height - Height));
                if (offset == next) return;
                offset = next;
                Invalidate();
            }
            protected override void OnMouseWheel(MouseEventArgs e) {
                if (reading == null || reading.Height <= Height) { base.OnMouseWheel(e); return; }
                MoveTo(offset - (int)Math.Round(e.Delta * S(44) / 120.0));
                var handled = e as HandledMouseEventArgs;
                if (handled != null) handled.Handled = true;
            }

            protected override void WndProc(ref Message m) {
                if (m.Msg == WmNcHitTest && (owner.clickThrough ||
                    owner.HitTestResizeBorder(owner.PointToClient(CursorPositionFromLParam(m.LParam))) != 0)) {
                    m.Result = new IntPtr(-1);
                    return;
                }
                base.WndProc(ref m);
            }

            Rectangle Scrolled(Rectangle box) {
                box.Offset(0, -offset);
                return box;
            }
            void TextBlock(Graphics g, string text, Font font, Rectangle box, Color ink) {
                if (!box.IsEmpty) TextRenderer.DrawText(g, text, font, Scrolled(box), ink, Wrap);
            }
            static void Chip(Graphics g, Rectangle box, Color fill, Color edge) {
                using (var shape = RoundedTrayMenu.Shape(box, box.Height / 2))
                using (var brush = new SolidBrush(fill))
                using (var pen = new Pen(edge)) {
                    g.FillPath(brush, shape);
                    g.DrawPath(pen, shape);
                }
            }
            void PaintSpeaker(Graphics g, Palette p) {
                TextBlock(g, reading.Title, speakerFont, reading.TitleBox, p.Text);
                Color dot, fill, border, ink;
                TagVisualColors(reading.Tag, out dot, out fill, out border, out ink);
                Rectangle tag = Scrolled(reading.TagBox);
                Chip(g, tag, fill, border);
                int d = S(6);
                using (var brush = new SolidBrush(dot)) g.FillEllipse(brush, tag.Left + S(8), tag.Top + (tag.Height - d) / 2, d, d);
                TextRenderer.DrawText(g, reading.Tag, tagFont, new Rectangle(tag.Left + S(18), tag.Top, tag.Width - S(22), tag.Height),
                    ink, One | TextFormatFlags.EndEllipsis);
                TextRenderer.DrawText(g, reading.Meta, hintFont, Scrolled(reading.MetaBox),
                    reading.Attention ? Color.FromArgb(253, 218, 120) : p.Muted, One);
            }
            void PaintStatus(Graphics g, Palette p) {
                var state = owner.currentStatus.State;
                bool error = state == ScriptWatchState.Error || state == ScriptWatchState.MissingRuntime;
                bool warn = state == ScriptWatchState.Unmatched || state == ScriptWatchState.MissingRegion;
                Color ink = error ? Color.FromArgb(255, 159, 166) : warn ? Color.FromArgb(252, 211, 120) : p.Text;
                Color dot = error || warn ? ink : state == ScriptWatchState.WaitingSubtitle
                    ? Color.FromArgb(91, 204, 160) : state == ScriptWatchState.MissingScript ? p.Accent : p.Muted;
                int d = S(6), center = reading.TitleBox.Top + statusFont.Height / 2 - offset;
                using (var brush = new SolidBrush(dot)) g.FillEllipse(brush, S(12), center - d / 2, d, d);
                TextBlock(g, reading.Title, statusFont, reading.TitleBox, ink);
                var box = Scrolled(reading.MetaBox);
                Chip(g, box, p.Surface, p.Line);
                TextRenderer.DrawText(g, reading.Meta, hintFont, box, p.SecondaryText,
                    One | TextFormatFlags.HorizontalCenter | TextFormatFlags.EndEllipsis);
            }
            protected override void OnPaint(PaintEventArgs e) {
                base.OnPaint(e);
                if (Width < S(120) || Height < 1 || owner.hudPalette == null) return;
                var g = e.Graphics;
                var p = owner.hudPalette;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                if (reading == null || Width != reading.Width || scroll.Visible != (reading.Height > Height))
                    reading = Measure(g, Width, false);
                bool overflow = reading.Height > Height;
                if (overflow) {
                    reading = Measure(g, Width, true);
                    offset = Math.Min(offset, Math.Max(0, reading.Height - Height));
                    scroll.BackColor = BackColor;
                    scroll.ThumbPalette = p;
                    scroll.SetBounds(Width - S(22), S(2), S(15), Math.Max(1, Height - S(16)));
                    scroll.Configure(scroll.Height, scroll.Height + reading.Height - Height, offset);
                } else {
                    scroll.Visible = false;
                    offset = 0;
                }
                if (reading.Matched) PaintSpeaker(g, p);
                else PaintStatus(g, p);

                if (!reading.ZhBox.IsEmpty || !reading.EnBox.IsEmpty) {
                    int y = reading.ZhBox.IsEmpty ? reading.EnBox.Top : reading.ZhBox.Top;
                    int end = reading.EnBox.IsEmpty ? reading.ZhBox.Bottom : reading.EnBox.Bottom;
                    var accent = new Rectangle(S(12), y + S(2) - offset, S(3), Math.Max(S(6), end - y - S(4)));
                    using (var shape = RoundedTrayMenu.Shape(accent, Math.Max(1, accent.Width / 2)))
                    using (var fill = new SolidBrush(p.Accent)) g.FillPath(fill, shape);
                    TextBlock(g, reading.Zh, zhFont, reading.ZhBox, p.Text);
                    TextBlock(g, reading.En, enFont, reading.EnBox, Color.FromArgb(186, 209, 240));
                }
                TextBlock(g, reading.Foot, hintFont, reading.FootBox, p.Muted);
                if (!owner.clickThrough) {
                    using (var pen = new Pen(Color.FromArgb(120, p.Muted), S(1))) {
                        int x = Width - S(5), y = Height - S(5);
                        g.DrawLine(pen, x - S(8), y, x, y - S(8));
                        g.DrawLine(pen, x - S(4), y, x, y - S(4));
                    }
                }
            }
        }
    }
}
