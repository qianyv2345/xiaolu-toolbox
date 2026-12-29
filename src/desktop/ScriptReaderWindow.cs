using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class ScriptReaderForm {
        protected override CreateParams CreateParams {
            get { var cp = base.CreateParams; cp.ExStyle |= 0x80; return cp; }
        }

        void LayoutReader() {
            if (page == null || regular == null || Width < 100) return;
            int w = ClientSize.Width, pad = S(12), gap = S(6), row = S(32), y = S(11);
            close.SetBounds(w - pad - row, y, row, row);
            more.SetBounds(close.Left - gap - row, y, row, row);
            pin.SetBounds(more.Left - gap - S(72), y, S(72), row);
            follow.SetBounds(pin.Left - gap - S(100), y, S(100), row);
            follow.Visible = episodeFrame.Visible = searchFrame.Visible = up.Visible = down.Visible =
                bilingual.Visible = page.Visible = Loaded;
            open.Visible = !Loaded;
            open.SetBounds((w - S(128)) / 2, Height / 2 + S(16), S(128), S(36));
            y = S(55);
            row = S(34);
            episodeFrame.SetBounds(pad, y, Math.Max(S(102), Math.Min(S(142), w / 4)), row);
            int wide = w >= S(490) ? S(86) : S(52);
            bilingual.Text = w >= S(490) ? "中英对照" : "中英";
            bilingual.SetBounds(w - pad - wide, y, wide, row);
            down.SetBounds(bilingual.Left - gap - row, y, row, row);
            up.SetBounds(down.Left - gap - row, y, row, row);
            int end = up.Left - gap;
            clear.Visible = Loaded && search.TextLength > 0;
            if (search.TextLength > 0) {
                clear.SetBounds(end - S(26), y, S(26), row);
                end = clear.Left - S(3);
            }
            searchFrame.SetBounds(episodeFrame.Right + gap, y, Math.Max(S(50), end - episodeFrame.Right - gap), row);
            hint.Text = searchFrame.Width < S(166) ? "搜索剧本" : search.AccessibleName;
            hint.Bounds = search.Bounds;
            hint.Visible = search.TextLength == 0 && !search.Focused;
            bannerTop = y + row + S(9);
            banner = new Rectangle(pad, bannerTop, w - 2 * pad, S(33));
            page.SetBounds(S(6), banner.Bottom + S(5), w - S(12), Math.Max(1, Height - banner.Bottom - S(12)));
            Invalidate();
        }

        string PositionLabel() {
            if (!following) return "手动浏览";
            switch (position.Kind) {
                case ScriptPositionKind.Subtitle: return "字幕定位";
                case ScriptPositionKind.Ocr: return "画面字幕";
                case ScriptPositionKind.Manual: return "手动锚点";
                case ScriptPositionKind.Action: return "动作估算";
                case ScriptPositionKind.Nearby: return "邻近台词";
                case ScriptPositionKind.Duration: return "按时长估算";
                case ScriptPositionKind.SharedCue: return "合句估算";
                default: return message;
            }
        }

        internal bool Estimated {
            get { return position.Kind == ScriptPositionKind.Action || position.Kind == ScriptPositionKind.Duration ||
                position.Kind == ScriptPositionKind.Nearby || position.Kind == ScriptPositionKind.SharedCue; }
        }

        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            if (theme == null || page == null || Width < 10 || Height < 10) return;
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int left = S(14), right = (Loaded ? follow.Left : pin.Left) - S(6);
            TextRenderer.DrawText(g, Text, title, new Rectangle(left, S(6), right - left, S(23)), theme.Text, Single);
            string status = Loaded ? PositionLabel() : "原文对照";
            if (following && Loaded && timecode.Length > 0) status += "  " + timecode;
            var color = !following || position.Paragraph == null ? theme.Muted :
                Estimated ? theme.IllustrationAccent : theme.AccentText;
            TextRenderer.DrawText(g, status, small, new Rectangle(left, S(29), right - left, S(19)), color, Single);
            if (Loaded) {
                using (var path = RoundedTrayMenu.Shape(banner, S(8)))
                using (var brush = new SolidBrush(theme.Surface)) g.FillPath(brush, path);
                string counter = search.Text.Trim().Length > 0
                    ? (page.HitCount == 0 ? "无匹配" : (page.HitNumber + 1) + " / " + page.HitCount + " 处")
                    : page.SceneCount > 0 ? (page.SceneNumber + 1) + " / " + page.SceneCount + " 场" : "";
                int counterW = TextRenderer.MeasureText(g, counter, small, Size.Empty, Single).Width;
                var bounds = Rectangle.Inflate(banner, -S(11), 0);
                TextRenderer.DrawText(g, counter, small, bounds, theme.Muted, Single | TextFormatFlags.Right);
                bounds.Width -= counterW + S(8);
                TextRenderer.DrawText(g, page.Caption, regular, bounds, theme.AccentText, Single);
            } else {
                TextRenderer.DrawText(g, dropHint ? "松开鼠标导入剧本" : "打开或拖入剧本", title,
                    new Rectangle(0, Height / 2 - S(56), Width, S(30)), dropHint ? theme.AccentText : theme.Text, Single | TextFormatFlags.HorizontalCenter);
                TextRenderer.DrawText(g, "支持 Word (.docx)、文本 (.txt) 和 Markdown (.md)", small,
                    new Rectangle(0, Height / 2 - S(24), Width, S(24)), theme.Muted, Single | TextFormatFlags.HorizontalCenter);
            }
            using (var pen = new Pen(ModernUI.ColorLerp(theme.Line, theme.Accent, .36f)))
            using (var outline = RoundedTrayMenu.Shape(new Rectangle(0, 0, Width - 1, Height - 1), S(12)))
                g.DrawPath(pen, outline);
            using (var pen = new Pen(theme.Line, Math.Max(1, S(1))))
                for (int j = 7; j <= 11; j += 4)
                    g.DrawLine(pen, Width - S(5 + j), Height - S(5), Width - S(5), Height - S(5 + j));
        }

        protected override void OnResize(EventArgs e) {
            base.OnResize(e);
            if (page == null || Width < 80 || Height < 80) return;
            LayoutReader();
            using (var path = RoundedTrayMenu.Shape(ClientRectangle, S(12))) {
                var old = Region;
                Region = new Region(path);
                if (old != null) old.Dispose();
            }
        }

        void Fit(Rectangle requested, Rectangle area) {
            MinimumSize = new Size(Math.Min(area.Width, S(420)), Math.Min(area.Height, S(380)));
            MaximumSize = new Size(Math.Min(area.Width, S(1400)), Math.Min(area.Height, S(1400)));
            int w = Math.Max(MinimumSize.Width, Math.Min(MaximumSize.Width, requested.Width));
            int h = Math.Max(MinimumSize.Height, Math.Min(MaximumSize.Height, requested.Height));
            SetBounds(Math.Max(area.Left, Math.Min(area.Right - w, requested.Left)),
                Math.Max(area.Top, Math.Min(area.Bottom - h, requested.Top)), w, h);
        }

        void RestoreBoundsNear(Rectangle? near) {
            var saved = preferences.ScriptReader;
            int w = Data.Number(saved, "width", S(512)), h = Data.Number(saved, "height", S(700));
            if (saved.ContainsKey("x") && saved.ContainsKey("y")) {
                var requested = new Rectangle(Data.Number(saved, "x"), Data.Number(saved, "y"), w, h);
                Fit(requested, Screen.FromRectangle(requested).WorkingArea);
                return;
            }
            var area = near.HasValue ? Screen.FromRectangle(near.Value).WorkingArea : Screen.PrimaryScreen.WorkingArea;
            int x = area.Right - w - S(36), y = area.Top + S(70);
            if (near.HasValue) {
                Rectangle other = near.Value;
                x = other.Left - area.Left > area.Right - other.Right ? other.Left - w - S(12) : other.Right + S(12);
                y = other.Top;
            }
            Fit(new Rectangle(x, y, w, h), area);
        }

        void SaveView() {
            var saved = preferences.ScriptReader;
            saved["x"] = Left; saved["y"] = Top;
            saved["width"] = Width; saved["height"] = Height;
            saved["english"] = english; saved["pinned"] = pinned; saved["font"] = fontMode;
            try { preferences.Save(); } catch (System.IO.IOException) { } catch (UnauthorizedAccessException) { }
        }

        internal void ShowReader(Rectangle? near) {
            if (!Visible) {
                RestoreBoundsNear(near);
                TopMost = pinned;
                Show();
                page.LayoutRows(true);
                if (Loaded) page.Focus(); else open.Focus();
                if (following) FollowPosition();
                visibility();
            }
        }

        internal void HideReader() {
            if (!Visible) return;
            SaveView();
            if (options.Visible) options.Close();
            if (episodes.IsHandleCreated && episodes.DroppedDown) episodes.DroppedDown = false;
            page.EndSelection();
            Hide();
            visibility();
        }

        protected override void OnFormClosing(FormClosingEventArgs e) {
            if (e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; HideReader(); return; }
            base.OnFormClosing(e);
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e) {
            base.OnDpiChanged(e);
            UpdateFonts();
            Fit(Bounds, Screen.FromRectangle(Bounds).WorkingArea);
            LayoutReader();
            page.LayoutRows(true);
        }

        protected override void WndProc(ref Message m) {
            if (m.Msg == 0x84) { // WM_NCHITTEST. Leave the native window manager in charge of drag and resize.
                int packed = unchecked((int)m.LParam.ToInt64());
                Point pt = PointToClient(new Point((short)packed, (short)(packed >> 16)));
                bool left = pt.X < S(6), right = pt.X >= Width - S(6), top = pt.Y < S(5), bottom = pt.Y >= Height - S(7);
                int hit = top ? (left ? 13 : right ? 14 : 12) : bottom ? (left ? 16 : right ? 17 : 15) :
                    left ? 10 : right ? 11 : pt.Y < S(53) ? 2 : 0;
                if (hit != 0) { m.Result = (IntPtr)hit; return; }
            } else if (m.Msg == 0x232) {
                Fit(Bounds, Screen.FromRectangle(Bounds).WorkingArea);
                SaveView();
            }
            base.WndProc(ref m);
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys key) {
            if (Loaded && !episodes.DroppedDown && !options.Visible) {
                if (key == (Keys.Control | Keys.F)) { search.Focus(); search.SelectAll(); return true; }
                if (key == Keys.Escape && (search.Focused || search.TextLength > 0)) {
                    search.Clear(); page.Focus(); return true;
                }
                if (key == Keys.F3 || (search.Focused && key == Keys.Enter)) { Navigate(1); return true; }
                if (key == (Keys.Shift | Keys.F3) || (search.Focused && key == (Keys.Shift | Keys.Enter))) { Navigate(-1); return true; }
                if (page.Focused && page.ScrollByKey(key)) return true;
            }
            return base.ProcessCmdKey(ref msg, key);
        }

        protected override void Dispose(bool disposing) {
            if (disposing) {
                tips.Dispose();
                options.Dispose();
                foreach (var f in new[] { regular, title, small, body, heading, translation }) if (f != null) f.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
