using System;
using System.Drawing;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class ScriptOverlayForm {
        // This borderless form opts out of WinForms autoscaling. Its children
        // still draw using GDI's system DPI, even when DeviceDpi reports 96.
        int S(int value) { return UI.Px(this, value); }
        float Pt(float points) { return UI.FontPoints(this, points); }

        const int DefaultOverlayWidth = 700, DefaultFocusWidth = 340;
        int buttonWidth, lockWidth, shortWidth, episodeWidth;
        bool sizingByUser;
        int MinWidth {
            get {
                if (focusMode) return S(220);
                int first = buttonWidth + episodeWidth + 3 * S(32) + 4 * S(4);
                int second = 2 * buttonWidth + shortWidth + lockWidth + 3 * S(4);
                return Math.Max(S(304), 2 * S(8) + Math.Max(first, second));
            }
        }
        int ActiveWidth { get { return Math.Max(MinWidth, focusMode ? focusWidth : customWidth); } }
        int BaseRowHeight { get { return S(focusMode ? 36 : 44); } }

        int LabelWidth(string text) {
            // SoftButton has 6 logical pixels of padding on each side.
            return TextRenderer.MeasureText(text, barFont, Size.Empty,
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix).Width + S(14);
        }

        void EnsureBarFont() {
            float scale = UI.ScaleFor(this);
            if (barFont != null && Math.Abs(barFontScale - scale) < .01f) return;
            var previous = barFont;
            barFontScale = scale;
            barFont = new Font(Font.FontFamily, Pt(10f));
            foreach (Control item in topBar.Controls) item.Font = barFont;
            buttonWidth = Math.Max(S(76), LabelWidth("核对本集"));
            lockWidth = Math.Max(S(60), LabelWidth("已穿透"));
            shortWidth = Math.Max(S(48), LabelWidth("全集"));
            episodeWidth = Math.Max(S(98), S(40) + TextRenderer.MeasureText("全部集数", barFont, Size.Empty,
                TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding).Width);
            if (previous != null) previous.Dispose();
        }

        // Nine targets, eight gaps. The first group is the script and episode,
        // followed by capture controls, review actions, and the two window actions.
        int OneRowWidth {
            get { return 2 * S(10) + 8 * S(6) + 3 * buttonWidth + shortWidth + lockWidth + episodeWidth + 3 * S(32); }
        }
        int BarHeight(int width) {
            if (focusMode) return S(36);
            return 2 * S(8) + S(32) + (width < OneRowWidth ? S(6) + S(32) : 0) + S(1);
        }
        int CompactWindowHeight() { return BarHeight(ActiveWidth) + BaseRowHeight; }

        void ApplyMinimumSize() {
            EnsureBarFont();
            bool previous = autoSizing;
            autoSizing = true;
            try {
                MaximumSize = new Size(S(1600), S(760));
                // Assigning MinimumSize may synchronously resize the form. That
                // resize must never overwrite the saved normal or focus width.
                MinimumSize = new Size(MinWidth, CompactWindowHeight());
            } finally { autoSizing = previous; }
        }

        static int Place(Control control, int left, int y, int width, int height, int gap) {
            control.SetBounds(left, y, width, height);
            return left + width + gap;
        }

        void LayoutTopBar() {
            if (topBar == null || bodyPanel == null) return;
            EnsureBarFont();
            int width = ClientSize.Width;
            if (width < MinWidth) return;
            int pad = S(10), gap = S(6), y = S(8), h = S(32);
            bool stack = !focusMode && width < OneRowWidth;
            if (stack && width < S(336)) { pad = S(8); gap = S(4); }
            topBar.SuspendLayout();
            try {
                topBar.Height = BarHeight(width);
                btnImport.Visible = epFrame.Visible = btnAutoMatch.Visible = !focusMode;
                btnRegion.Visible = btnLock.Visible = btnPreview.Visible = btnAudit.Visible = !focusMode;
                if (focusMode) { h = S(28); y = S(4); pad = S(8); gap = S(4); }
                int right = width - pad;
                btnClose.SetBounds(right - h, y, h, h);
                btnMore.SetBounds(btnClose.Left - gap - h, y, h, h);
                if (focusMode) return;

                int row2 = stack ? y + h + S(6) : y;
                int leftGroup = stack ? btnMore.Left - pad - gap : width - 2 * pad;
                int remaining = stack ? leftGroup - (buttonWidth + episodeWidth + h + gap * 2)
                                      : width - OneRowWidth;
                int actions = width - 2 * pad - gap * 3;
                int spare = stack ? actions - (2 * buttonWidth + shortWidth + lockWidth) : remaining;
                int previewW = spare >= buttonWidth - shortWidth ? buttonWidth : shortWidth;
                btnPreview.Text = previewW == buttonWidth ? "全集预览" : "全集";
                if (!stack) remaining -= previewW - shortWidth;
                spare -= previewW - shortWidth;
                int icon = S(22);
                bool showIcons = stack ? spare >= 2 * icon && remaining >= icon : remaining >= 3 * icon + S(10);
                btnImport.Icon = showIcons ? Icons.Folder : "";
                btnRegion.Icon = showIcons ? Icons.Screen : "";
                btnPreview.Icon = showIcons ? Icons.Tracks : "";
                btnLock.Icon = "";
                int importW = buttonWidth + (showIcons ? icon : 0);
                int regionW = importW;
                if (showIcons) {
                    previewW += icon;
                    remaining -= stack ? icon : 3 * icon;
                }
                int epW = episodeWidth + Math.Min(S(64), Math.Max(0, remaining / (stack ? 2 : 3)));
                int x = Place(btnImport, pad, y, importW, h, gap);
                x = Place(epFrame, x, y, epW, h, gap);
                x = Place(btnAutoMatch, x, y, h, h, gap);
                int auditRight = stack ? right : btnMore.Left - gap;
                if (stack) x = pad;
                int extra = auditRight - x - (regionW + lockWidth + buttonWidth + previewW + 3 * gap);
                // Keep the pair of review actions next to each other. Any surplus
                // space becomes a drag surface between groups, not oversized text.
                int grow = Math.Min(S(34), Math.Max(0, extra / (stack ? 4 : 7)));
                if (!stack) x += Math.Min(S(10), Math.Max(0, extra - 4 * grow) / 2);
                x = Place(btnRegion, x, row2, regionW + grow, h, gap);
                Place(btnLock, x, row2, lockWidth + grow, h, gap);
                int auditW = buttonWidth + grow;
                btnAudit.SetBounds(auditRight - auditW, row2, auditW, h);
                btnPreview.SetBounds(btnAudit.Left - gap - previewW - grow, row2, previewW + grow, h);
                btnMore.TabIndex = stack ? 3 : 7;
                btnClose.TabIndex = btnMore.TabIndex + 1;
                btnRegion.TabIndex = stack ? 5 : 3;
                btnLock.TabIndex = btnRegion.TabIndex + 1;
                btnPreview.TabIndex = btnRegion.TabIndex + 2;
                btnAudit.TabIndex = btnRegion.TabIndex + 3;
            } finally {
                topBar.ResumeLayout(true);
                topBar.Invalidate();
            }
        }

        protected override void OnResize(EventArgs e) {
            base.OnResize(e);
            if (bodyPanel == null || Width < 60 || Height < 40 || WindowState == FormWindowState.Minimized) return;
            if (!autoSizing && Width >= MinWidth && Width != ActiveWidth) {
                if (focusMode) focusWidth = Width;
                else customWidth = Width;
                ApplyMinimumSize();
                if (!sizingByUser) UpdateWindowSizeAndPosition(true);
            }
            LayoutTopBar();
            using (var shape = RoundedTrayMenu.Shape(ClientRectangle, S(12))) {
                var old = Region;
                Region = new Region(shape);
                if (old != null) old.Dispose();
            }
            bodyPanel.Invalidate();
            Invalidate();
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e) {
            autoSizing = true;
            try { base.OnDpiChanged(e); }
            finally { autoSizing = false; }
            ApplyMinimumSize();
            LayoutTopBar();
            UpdateWindowSizeAndPosition(true);
            EnsureVisibleOnAnyMonitor();
        }

        void EnsureVisibleOnAnyMonitor() {
            if (dragging || sizingByUser || WindowState == FormWindowState.Minimized) return;
            var area = Screen.FromRectangle(Bounds).WorkingArea;
            int w = Math.Min(Width, area.Width), h = Math.Min(Height, area.Height);
            int x = Math.Max(area.Left, Math.Min(Left, area.Right - w));
            int y = Math.Max(area.Top, Math.Min(Top, area.Bottom - h));
            if (Left != x || Top != y || Width != w || Height != h) SetBounds(x, y, w, h);
        }
    }
}
