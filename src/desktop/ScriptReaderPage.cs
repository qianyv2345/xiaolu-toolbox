using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class ScriptReaderForm {
        // Lay out just the selected episode. Finding a row while playing or scrubbing
        // never reparses text or revisits every paragraph in the script.
        internal sealed class ReaderPage : Panel {
            const TextFormatFlags Wrap = TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl |
                TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding;
            sealed class Row {
                internal ScriptParagraph First, Second;
                internal int Top, Height, FirstHeight, SecondHeight, Scene;
                internal bool Heading { get { return First.Kind == ScriptParagraphKind.Scene || First.Kind == ScriptParagraphKind.Location; } }
                internal bool Dialogue { get { return First.Dialogue != null; } }
            }
            readonly ScriptReaderForm owner;
            readonly List<Row> rows = new List<Row>(), scenes = new List<Row>(), hits = new List<Row>();
            readonly Dictionary<ScriptParagraph, Row> lookup = new Dictionary<ScriptParagraph, Row>();
            readonly TextBox selection = new TextBox {
                ReadOnly = true, Multiline = true, BorderStyle = BorderStyle.None,
                WordWrap = true, HideSelection = false, TabStop = false, Visible = false
            };
            Row active, found;
            readonly Timer scrollTimer = new Timer { Interval = NavigationEffects.FrameInterval };
            readonly System.Diagnostics.Stopwatch elapsed = new System.Diagnostics.Stopwatch();
            int fromOffset, toOffset;
            int offset, height, laidOutWidth, dragY, dragOffset, wheel;
            bool dragging, hovering;
            [DllImport("user32.dll", EntryPoint = "SendMessageW")]
            static extern IntPtr SendMouse(IntPtr window, int message, IntPtr keys, IntPtr position);

            internal ReaderPage(ScriptReaderForm form) {
                owner = form;
                DoubleBuffered = true;
                ResizeRedraw = true;
                TabStop = true;
                AccessibleName = "剧本原文";
                AccessibleRole = AccessibleRole.Document;
                SetStyle(ControlStyles.Selectable, true);
                scrollTimer.Tick += (s, e) => {
                    if (!Visible || !owner.following) { scrollTimer.Stop(); return; }
                    double t = NavigationEffects.Progress(elapsed, 135);
                    if (t >= 1) FinishMotion();
                    else ScrollTo(fromOffset + (int)Math.Round((toOffset - fromOffset) * (1 - Math.Pow(1 - t, 3))));
                };
                VisibleChanged += (s, e) => { if (!Visible) scrollTimer.Stop(); };
                Controls.Add(selection);
                selection.LostFocus += (s, e) => EndSelection();
                selection.MouseWheel += (s, e) => { Focus(); OnMouseWheel(e); };
                selection.KeyDown += (s, e) => { if (e.KeyCode == Keys.Escape) { Focus(); e.SuppressKeyPress = true; } };
            }

            int S(int n) { return owner.S(n); }
            int MaxScroll { get { return Math.Max(0, height - Height); } }
            internal int SceneCount { get { return scenes.Count; } }
            internal int HitCount { get { return hits.Count; } }
            internal int HitNumber { get; private set; }
            internal int SceneNumber { get; private set; }
            internal string Caption {
                get {
                    if (scenes.Count == 0) return owner.SelectedEpisode;
                    var row = scenes[SceneNumber];
                    return row.First.Text + (row.Second == null ? "" : "   ·   " + row.Second.Text);
                }
            }

            internal void SetParagraphs(List<ScriptParagraph> paragraphs) {
                EndSelection();
                rows.Clear(); scenes.Clear(); hits.Clear(); lookup.Clear();
                offset = height = SceneNumber = HitNumber = wheel = 0;
                active = found = null;
                for (int i = 0; i < paragraphs.Count; i++) {
                    var p = paragraphs[i];
                    var row = new Row { First = p };
                    if (i + 1 < paragraphs.Count) {
                        var next = paragraphs[i + 1];
                        if ((p.Dialogue != null && p.Dialogue == next.Dialogue) ||
                            (p.Kind == ScriptParagraphKind.Scene && next.Kind == ScriptParagraphKind.Location)) {
                            row.Second = next;
                            lookup.Add(next, row);
                            i++;
                        }
                    }
                    if (row.Heading) scenes.Add(row);
                    row.Scene = Math.Max(0, scenes.Count - 1);
                    rows.Add(row);
                    lookup.Add(p, row);
                }
                LayoutRows(true);
                owner.UpdateNavigation();
            }

            bool Show(ScriptParagraph p) {
                return p != null && (owner.english || !p.Translation ||
                    (owner.search.Text.Trim().Length > 0 && Contains(p, owner.search.Text.Trim())));
            }
            Font FontFor(ScriptParagraph p) {
                if (p.Translation) return owner.translation;
                switch (p.Kind) {
                    case ScriptParagraphKind.Episode: return owner.title;
                    case ScriptParagraphKind.Scene:
                    case ScriptParagraphKind.Location:
                    case ScriptParagraphKind.Speaker: return owner.heading;
                    case ScriptParagraphKind.Cast: return owner.regular;
                    default: return owner.body;
                }
            }
            int Indent(Row row) { return S(row.Dialogue ? 22 : row.Heading ? 16 : 14); }
            int BodyWidth(Row row) { return Math.Max(1, Width - S(28) - Indent(row)); }
            int PaddingY(Row row) { return S(row.Dialogue ? 9 : row.Heading ? 7 : 5); }
            int Measure(Graphics g, Row row, ScriptParagraph p) {
                return !Show(p) ? 0 : TextRenderer.MeasureText(g, p.Text, FontFor(p),
                    new Size(BodyWidth(row), Int32.MaxValue), Wrap).Height;
            }

            protected override void OnResize(EventArgs e) {
                base.OnResize(e);
                if (owner != null) LayoutRows(false);
            }

            internal void LayoutRows(bool force) {
                scrollTimer.Stop();
                EndSelection();
                if (!Visible || !IsHandleCreated || Width < S(64) || owner.body == null) { laidOutWidth = 0; return; }
                int first = FirstAt(offset);
                Row anchor = first < rows.Count ? rows[first] : null;
                int relative = anchor == null ? 0 : offset - anchor.Top;
                if (force || laidOutWidth != Width) {
                    laidOutWidth = Width;
                    int y = S(3);
                    using (var g = CreateGraphics()) {
                        foreach (var row in rows) {
                            if (row.Heading && y > S(6)) y += S(9);
                            row.Top = y;
                            row.FirstHeight = Measure(g, row, row.First);
                            row.SecondHeight = Measure(g, row, row.Second);
                            int gap = row.FirstHeight > 0 && row.SecondHeight > 0 ? S(4) : 0;
                            row.Height = row.FirstHeight + row.SecondHeight;
                            if (row.Height > 0) { row.Height += gap + 2 * PaddingY(row); y += row.Height + S(row.Dialogue ? 6 : 2); }
                        }
                    }
                    height = y + S(8);
                }
                if (active != null && owner.following) Reveal(active);
                else ScrollTo(anchor == null ? 0 : anchor.Top + Math.Min(relative, Math.Max(0, anchor.Height - 1)));
                Invalidate();
            }

            int FirstAt(int y) {
                int lo = 0, hi = rows.Count;
                while (lo < hi) {
                    int mid = lo + (hi - lo) / 2;
                    if (rows[mid].Top + rows[mid].Height <= y) lo = mid + 1; else hi = mid;
                }
                return lo;
            }

            void ScrollTo(int top) {
                offset = Math.Max(0, Math.Min(MaxScroll, top));
                int index = FirstAt(offset + S(6));
                var context = active ?? found ?? (index < rows.Count ? rows[index] : null);
                SceneNumber = context == null ? 0 : context.Scene;
                owner.UpdateNavigation();
                Invalidate();
            }

            internal void FinishMotion() {
                if (!scrollTimer.Enabled) return;
                scrollTimer.Stop();
                ScrollTo(toOffset);
            }
            protected override void Dispose(bool disposing) {
                if (disposing) scrollTimer.Dispose();
                base.Dispose(disposing);
            }

            void Reveal(Row row, bool advancing = false) {
                EndSelection();
                // Keep the preceding action above the line and leave room to read ahead.
                int target = Math.Max(0, Math.Min(MaxScroll, row.Top - Math.Max(S(6), (Height - row.Height) * 2 / 5)));
                // Only ease a small forward step during playback. All direct input,
                // seeking, and reduced-motion mode go immediately to the final position.
                if (advancing && Visible && target > offset && target - offset <= S(150) && NavigationEffects.Enabled) {
                    fromOffset = offset;
                    toOffset = target;
                    elapsed.Restart();
                    scrollTimer.Start();
                    ScrollTo(offset);
                } else ScrollTo(target);
            }

            internal void Highlight(ScriptParagraph p, bool reveal, bool advancing = false) {
                scrollTimer.Stop();
                active = null;
                if (reveal) found = null;
                if (p != null) lookup.TryGetValue(p, out active);
                if (active != null && reveal) Reveal(active, advancing);
                else ScrollTo(offset);
            }

            static bool Contains(ScriptParagraph p, string query) {
                return p != null && p.Text.IndexOf(query, StringComparison.OrdinalIgnoreCase) >= 0;
            }

            internal void FindText(string query) {
                hits.Clear();
                found = null;
                HitNumber = 0;
                if (query.Length > 0) {
                    foreach (var row in rows)
                        if (Contains(row.First, query) || Contains(row.Second, query)) hits.Add(row);
                    if (hits.Count > 0) found = hits[0];
                }
                if (!owner.english) LayoutRows(true);
                if (found != null) Reveal(found); else ScrollTo(offset);
            }

            internal void Navigate(int direction) {
                if (owner.search.Text.Trim().Length > 0) {
                    if (hits.Count == 0) return;
                    HitNumber = (HitNumber + direction + hits.Count) % hits.Count;
                    found = hits[HitNumber];
                    Reveal(found);
                } else if (scenes.Count > 0) {
                    found = scenes[(SceneNumber + direction + scenes.Count) % scenes.Count];
                    EndSelection();
                    ScrollTo(found.Top - S(5));
                }
            }

            void Browse(int top) {
                EndSelection();
                owner.SetFollowing(false);
                found = null;
                ScrollTo(top);
            }
            internal bool ScrollByKey(Keys key) {
                int step = Math.Max(S(36), Height - S(40));
                switch (key) {
                    case Keys.PageDown: Browse(offset + step); break;
                    case Keys.PageUp: Browse(offset - step); break;
                    case Keys.Down: Browse(offset + S(35)); break;
                    case Keys.Up: Browse(offset - S(35)); break;
                    case Keys.Home: Browse(0); break;
                    case Keys.End: Browse(MaxScroll); break;
                    default: return false;
                }
                return true;
            }

            protected override void OnMouseWheel(MouseEventArgs e) {
                base.OnMouseWheel(e);
                if (MaxScroll == 0 || SystemInformation.MouseWheelScrollLines == 0) return;
                wheel += e.Delta;
                int lines = SystemInformation.MouseWheelScrollLines;
                int pixels = lines < 0 ? Height : owner.body.Height * lines;
                if (Math.Abs(wheel) >= 120) { Browse(offset - wheel / 120 * pixels); wheel %= 120; }
            }

            Rectangle Thumb {
                get {
                    if (MaxScroll == 0) return Rectangle.Empty;
                    int track = Math.Max(1, Height - S(12));
                    int h = Math.Min(track, Math.Max(S(28), (int)((long)track * Height / height)));
                    int y = S(6) + (int)((long)offset * (track - h) / MaxScroll);
                    return new Rectangle(Width - S(11), y, S(6), h);
                }
            }

            protected override void OnMouseDown(MouseEventArgs e) {
                base.OnMouseDown(e);
                Focus();
                if (e.Button != MouseButtons.Left) return;
                var thumb = Thumb;
                if (!thumb.IsEmpty && e.X >= Width - S(16)) {
                    if (e.Y >= thumb.Top && e.Y < thumb.Bottom) {
                        Browse(offset);
                        dragY = e.Y; dragOffset = offset;
                        Capture = dragging = true;
                    } else Browse(offset + (e.Y < thumb.Top ? -Height : Height));
                    return;
                }
                int index = FirstAt(e.Y + offset);
                if (index >= rows.Count) return;
                var row = rows[index];
                SelectParagraph(row, row.First, BoundsFor(row, false), e.Location);
                if (row.Second != null) SelectParagraph(row, row.Second, BoundsFor(row, true), e.Location);
            }

            protected override void OnMouseMove(MouseEventArgs e) {
                base.OnMouseMove(e);
                bool over = e.X >= Width - S(16) && !Thumb.IsEmpty;
                if (over != hovering) { hovering = over; Invalidate(); }
                Cursor = over ? Cursors.Default : Cursors.IBeam;
                if (!dragging) return;
                int travel = Math.Max(1, Height - S(12) - Thumb.Height);
                ScrollTo(dragOffset + (int)((long)(e.Y - dragY) * MaxScroll / travel));
            }
            protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); hovering = false; Invalidate(); }
            protected override void OnMouseUp(MouseEventArgs e) {
                base.OnMouseUp(e);
                if (dragging) Capture = false;
            }
            protected override void OnMouseCaptureChanged(EventArgs e) {
                base.OnMouseCaptureChanged(e);
                if (!Capture) { dragging = false; Invalidate(); }
            }

            Rectangle BoundsFor(Row row, bool second) {
                int y = row.Top - offset + PaddingY(row);
                if (second && row.FirstHeight > 0) y += row.FirstHeight + S(4);
                return new Rectangle(Indent(row), y, BodyWidth(row), second ? row.SecondHeight : row.FirstHeight);
            }

            internal void EndSelection() {
                if (selection.TextLength == 0) return;
                selection.Clear();
                selection.Hide();
                selection.Font = null;
            }

            void SelectParagraph(Row row, ScriptParagraph p, Rectangle bounds, Point click) {
                if (bounds.Height == 0 || !bounds.Contains(click)) return;
                owner.SetFollowing(false);
                selection.Font = FontFor(p);
                selection.BackColor = Fill(row);
                selection.ForeColor = Ink(p);
                selection.Text = p.Text;
                bounds.Height += S(3);
                selection.Bounds = bounds;
                selection.Show();
                selection.Focus();
                Capture = false;
                var local = selection.PointToClient(PointToScreen(click));
                SendMouse(selection.Handle, 0x201, (IntPtr)1, (IntPtr)((local.Y << 16) | (local.X & 65535)));
            }

            Color Ink(ScriptParagraph p) {
                if (p.Translation || p.Kind == ScriptParagraphKind.Cast) return owner.theme.Muted;
                if (p.Kind == ScriptParagraphKind.Scene || p.Kind == ScriptParagraphKind.Location ||
                    p.Kind == ScriptParagraphKind.Speaker) return owner.theme.AccentText;
                return p.Kind == ScriptParagraphKind.Action ? owner.theme.SecondaryText : owner.theme.Text;
            }
            Color Fill(Row row) {
                var theme = owner.theme;
                if (row == active || row == found)
                    return row == active && owner.Estimated ? ModernUI.ColorLerp(theme.Background, theme.IllustrationAccent, .15f) : theme.Selection;
                return row.Dialogue ? theme.Surface : theme.Background;
            }

            protected override void OnPaint(PaintEventArgs e) {
                base.OnPaint(e);
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var palette = owner.theme;
                for (int i = FirstAt(offset); i < rows.Count; i++) {
                    var row = rows[i];
                    int top = row.Top - offset;
                    if (top >= Height) break;
                    if (row.Height <= 0) continue;
                    var bounds = new Rectangle(S(6), top, Math.Max(1, Width - S(23)), row.Height);
                    bool lit = row == active || row == found;
                    if (row.Dialogue || lit) {
                        using (var shape = RoundedTrayMenu.Shape(bounds, S(9)))
                        using (var brush = new SolidBrush(Fill(row))) g.FillPath(brush, shape);
                    }
                    if (lit) {
                        var color = row == active && owner.Estimated ? palette.IllustrationAccent : palette.Accent;
                        using (var shape = RoundedTrayMenu.Shape(new Rectangle(bounds.X + S(2), top + S(6), S(3), Math.Max(S(4), bounds.Height - S(12))), S(2)))
                        using (var brush = new SolidBrush(color)) g.FillPath(brush, shape);
                    }
                    if (row.FirstHeight > 0)
                        TextRenderer.DrawText(g, row.First.Text, FontFor(row.First), BoundsFor(row, false), Ink(row.First), Wrap);
                    if (row.SecondHeight > 0)
                        TextRenderer.DrawText(g, row.Second.Text, FontFor(row.Second), BoundsFor(row, true), Ink(row.Second), Wrap);
                }
                var thumb = Thumb;
                if (!thumb.IsEmpty) {
                    Color ink = dragging ? palette.Accent : hovering ? ModernUI.ColorLerp(palette.Line, palette.Accent, .55f) :
                        ModernUI.ColorLerp(palette.Line, palette.Muted, .24f);
                    using (var path = RoundedTrayMenu.Shape(thumb, Math.Max(1, thumb.Width / 2)))
                    using (var brush = new SolidBrush(ink)) g.FillPath(brush, path);
                }
            }
        }
    }
}
