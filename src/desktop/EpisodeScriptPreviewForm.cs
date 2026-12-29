using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed class EpisodeScriptPreviewForm : Form {
        const TextFormatFlags SingleLine = TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix |
            TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis;
        static readonly Color PendingInk = Color.FromArgb(255, 211, 123);
        static readonly Color Pending = Color.FromArgb(242, 176, 65);
        static readonly Color CheckedInk = Color.FromArgb(110, 223, 176);
        const int WmNcHitTest = 0x0084;
        const int WmExitSizeMove = 0x0232;
        const TextFormatFlags WrapTextFlags = TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix;

        sealed class PreviewEntry {
            internal ScriptLine Line;
            internal int EpisodeSeq;
            internal int EpisodeTotal;
            internal bool IsVisited, Native;
            internal ScriptProof Proof;
            internal ScriptMatchMode Language;
            internal int DetailHeight;
            internal string Missing { get { return Review ? Proof.MissingText : ""; } }
            internal bool Review { get { return Proof != null && Proof.NeedsReview; } }
            Dictionary<string,SubtitleCue> fragments;
            internal void ResetProof() { Proof = null; fragments=null; LayoutWidth = 0; }
            internal bool HasStaleCue(HashSet<string> keys) {
                return Native && fragments!=null && fragments.Keys.Any(k=>!keys.Contains(k));
            }
            internal string Evidence(ScriptOcrStatus status) {
                if(!status.Native||status.Cue==null)return status.OcrText;
                if(fragments==null)fragments=new Dictionary<string,SubtitleCue>();
                fragments[status.Cue.Key]=status.Cue;
                bool zh=status.Match.Mode==ScriptMatchMode.ChineseOnly;
                return String.Join(" ",fragments.Values.OrderBy(c=>c.First)
                    .Select(c=>SubtitleAudit.Channel(c.Text,zh)));
            }
            internal bool IsActive;
            internal bool IsGap;
            internal int ZhHeight;
            internal int EnHeight;
            internal int TopY;
            internal int Height;
            internal int LayoutWidth, LayoutDpi;
            internal bool LayoutEnglish;
        }

        readonly Settings preferences;
        readonly Action onVisibilityChanged;
        readonly Action<ScriptLine> onAnchorLineSelected;
        readonly ToolTip tip = new ToolTip { AutoPopDelay = 12000, InitialDelay = 300, ReshowDelay = 100 };

        readonly HeaderStripPanel headerPanel;
        readonly ControlsStripPanel controlsPanel;
        readonly LiveBannerPanel bannerPanel;
        readonly PreviewListPanel listPanel;

        readonly SoftButton btnLocate, btnPin, btnClose, btnAudit, btnImport, btnReader;
        internal Action<string> OpenReader;
        readonly SoftComboBox epCombo;
        readonly RoundedInputFrame epFrame, searchFrame;
        readonly TextBox searchBox;
        readonly Label searchHint;
        readonly SoftButton btnClearSearch, btnFollow, btnBilingual, btnGapsOnly, btnClearVisited;
        readonly RoundedTrayMenu rowMenu = new RoundedTrayMenu();

        Palette hudPalette;
        ScriptDocument document;
        readonly List<PreviewEntry> allEntries = new List<PreviewEntry>();
        readonly Dictionary<string, List<PreviewEntry>> episodeEntries = new Dictionary<string, List<PreviewEntry>>(StringComparer.Ordinal);
        bool listDirty;
        int displayedVisited;
        internal int ReviewCount { get; private set; }
        bool suppressingEpisodeChange;
        bool allowRealClose;
        bool followMatch = true;
        bool showEnglish = true;
        bool onlyUnmatched;
        bool topMost = true;

        int activeLineIndex = -1;
        int selectedLineIndex = -1;
        readonly HashSet<int> visitedLineIndices = new HashSet<int>();
        ScriptOcrStatus lastStatus;

        bool dragging;
        Point dragCursorStart;
        Point dragWindowStart;

        Font bodyFont, smallFont, titleFont, speakerFont;

        internal bool FollowMatch { get { return followMatch; } }
        internal bool ShowEnglish { get { return showEnglish; } }
        internal bool OnlyUnmatchedFilter { get { return onlyUnmatched; } }
        internal int FilteredCountForTest { get { return listPanel.Entries.Count; } }
        internal int GapCountForTest { get { return listPanel.GapCount; } }
        internal int VisitedCountForTest { get { return displayedVisited; } }
        internal int ActiveLineIndexForTest { get { return activeLineIndex; } }
        internal string SelectedEpisodeForTest { get { return SelectedEpisode; } }
        internal SoftComboBox EpisodeSelector { get { return epCombo; } }

        internal EpisodeScriptPreviewForm(
            Settings prefs,
            Palette palette,
            Icon icon,
            Action onVisibilityChanged = null,
            Action<ScriptLine> onAnchorLineSelected = null) {
            preferences = prefs;
            this.onVisibilityChanged = onVisibilityChanged;
            this.onAnchorLineSelected = onAnchorLineSelected;

            Text = "全集台词预览";
            Icon = icon;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            KeyPreview = true;

            headerPanel = new HeaderStripPanel(this) { Dock = DockStyle.Top };
            btnReader = new SoftButton { Text = "剧本预览", Margin = Padding.Empty };
            tip.SetToolTip(btnReader, "另开剧本原文，跟随播放头查看场景、动作和台词");
            btnReader.Click += (s, e) => { if (OpenReader != null) OpenReader(SelectedEpisode); };
            btnLocate = new SoftButton { Text = "定位", Margin = Padding.Empty };
            tip.SetToolTip(btnLocate, "滚动定位到当前字幕命中的台词");
            btnLocate.Click += (s, e) => ScrollToActiveLine(true);

            btnPin = new SoftButton { Text = "置顶", Margin = Padding.Empty };
            tip.SetToolTip(btnPin, "切换全集预览窗口置顶显示");
            btnPin.Click += (s, e) => SetPinTopMost(!topMost);

            btnClose = new SoftButton { Text = "", Icon = Icons.Clear, Danger = true, Ghost = true, Margin = Padding.Empty };
            btnClose.AccessibleName = "关闭全集预览";
            tip.SetToolTip(btnClose, "关闭全集预览窗");
            btnClose.Click += (s, e) => HidePreview();
            headerPanel.Controls.AddRange(new Control[] { btnReader, btnLocate, btnPin, btnClose });

            controlsPanel = new ControlsStripPanel(this) { Dock = DockStyle.Top };
            epCombo = (SoftComboBox)UI.Combo(120, "全部集数");
            epCombo.Margin = Padding.Empty;
            epCombo.AccessibleName = "选择集数";
            epCombo.SelectedIndexChanged += (s, e) => OnEpisodeChanged();
            epFrame = new RoundedInputFrame(epCombo) { Margin = Padding.Empty, ManualHeight = true };

            searchBox = UI.Text(180);
            searchBox.AccessibleName = "搜索台词或说话人";
            searchFrame = new RoundedInputFrame(searchBox) { Margin = Padding.Empty, ManualHeight = true };
            // A system cue banner is drawn in dark gray even on a dark HUD.
            searchHint = new Label {
                Text = searchBox.AccessibleName, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft,
                Cursor = Cursors.IBeam, UseMnemonic = false, TabStop = false
            };
            searchFrame.Controls.Add(searchHint);
            searchHint.BringToFront();
            searchHint.Click += (s, e) => searchBox.Focus();
            searchFrame.MouseDown += (s, e) => searchBox.Focus();
            searchFrame.Layout += (s, e) => searchHint.Bounds = searchBox.Bounds;
            searchBox.GotFocus += (s, e) => searchHint.Hide();
            searchBox.LostFocus += (s, e) => searchHint.Visible = searchBox.TextLength == 0;
            tip.SetToolTip(searchHint, "搜索台词、说话人、标签或集数 (Ctrl+F)");
            btnClearSearch = new SoftButton {
                Text = "", AccessibleName = "清空搜索", Icon = Icons.Clear, Ghost = true, Visible = false, Margin = Padding.Empty
            };
            tip.SetToolTip(btnClearSearch, "清空搜索关键词 (Esc)");
            btnClearSearch.Click += (s, e) => { searchBox.Clear(); searchBox.Focus(); };
            searchBox.TextChanged += (s, e) => {
                searchHint.Visible = searchBox.TextLength == 0 && !searchBox.Focused;
                bool hasText = searchBox.TextLength > 0;
                if (!Visible || btnClearSearch.Visible != hasText) {
                    btnClearSearch.Visible = hasText;
                    LayoutTopControls();
                }
                RebuildList(false, true);
            };

            btnAudit = new SoftButton { Text = "核对本集", Primary = true, Margin = Padding.Empty };
            btnAudit.Click += (s, e) => { if (AuditEpisode != null) AuditEpisode(SelectedEpisode); };
            tip.SetToolTip(btnAudit, "核对所选集数与当前字幕轨的文字");

            btnFollow = new SoftButton { Text = "跟随当前", Margin = Padding.Empty };
            tip.SetToolTip(btnFollow, "字幕命中台词时自动滚动到该句位置");
            btnFollow.Click += (s, e) => SetFollowMatch(!followMatch);

            btnBilingual = new SoftButton { Text = "中英对照", Margin = Padding.Empty };
            tip.SetToolTip(btnBilingual, "在列表中同时显示英文原文，便于检查多句/漏句");
            btnBilingual.Click += (s, e) => SetShowEnglish(!showEnglish);

            btnGapsOnly = new SoftButton { Text = "待复核", Margin = Padding.Empty };
            tip.SetToolTip(btnGapsOnly, "查看疑错、分段未核完、疑漏和未对台词，保留当前行");
            btnGapsOnly.Click += (s, e) => SetOnlyUnmatched(!onlyUnmatched);

            btnClearVisited = new SoftButton { Text = "清空已对", Ghost = true, Margin = Padding.Empty };
            tip.SetToolTip(btnClearVisited, "清空所选集数的已对、待核和疑漏标记，不修改剧本");
            btnClearVisited.Click += (s, e) => ClearVisitedMarks();

            controlsPanel.Controls.AddRange(new Control[] {
                epFrame, searchFrame, btnClearSearch, btnAudit, btnFollow, btnBilingual, btnGapsOnly, btnClearVisited
            });

            bannerPanel = new LiveBannerPanel(this) { Dock = DockStyle.Top };
            bannerPanel.Click += (s, e) => ScrollToActiveLine(true);

            listPanel = new PreviewListPanel(this) { Dock = DockStyle.Fill };
            btnImport = new SoftButton { Text = "导入剧本", Icon = Icons.Folder, Primary = true, Visible = false, Margin = Padding.Empty };
            btnImport.Click += (s, e) => { if (!HasScript && ImportDocument != null) ImportDocument(null); };
            AllowDrop = true;
            DragEnter += (s, e) => {
                e.Effect = !HasScript && ImportDocument != null && (e.AllowedEffect & DragDropEffects.Copy) != 0 &&
                    ScriptOverlayForm.FirstDroppedScript(e.Data) != null ? DragDropEffects.Copy : DragDropEffects.None;
                SetDropHint(e.Effect == DragDropEffects.Copy);
            };
            DragLeave += (s, e) => SetDropHint(false);
            DragDrop += (s, e) => {
                SetDropHint(false);
                if (HasScript || ImportDocument == null || (e.AllowedEffect & DragDropEffects.Copy) == 0) return;
                var path = ScriptOverlayForm.FirstDroppedScript(e.Data);
                if (path != null) ImportDocument(path);
            };
            listPanel.Controls.Add(btnImport);
            listPanel.Resize += (s, e) => LayoutImportButton();

            Controls.Add(listPanel);
            Controls.Add(bannerPanel);
            Controls.Add(controlsPanel);
            Controls.Add(headerPanel);

            AttachDragHandlers(headerPanel);
            AttachDragHandlers(controlsPanel);
            followMatch = preferences.ScriptPreviewFollowMatch;
            showEnglish = preferences.ScriptPreviewShowEnglish;
            topMost = preferences.ScriptPreviewTopMost;
            Style(palette);
            RestorePreviewBounds(null);
            LayoutTopControls();
            RebuildList(false);
        }

        protected override CreateParams CreateParams {
            get {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e) {
            base.OnHandleCreated(e);
            EnsureVisibleOnAnyMonitor();
            TopMost = topMost;
            LayoutTopControls();
        }

        protected override void OnShown(EventArgs e) {
            base.OnShown(e);
            EnsureVisibleOnAnyMonitor();
            if (!HasScript && btnImport.CanSelect) btnImport.Focus();
            else listPanel.Focus();
            listPanel.Invalidate();
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData) {
            if (!epCombo.DroppedDown && !rowMenu.Visible) {
                if (HasScript && keyData == (Keys.Control | Keys.F)) {
                    searchBox.Focus();
                    searchBox.SelectAll();
                    return true;
                }
                if (keyData == Keys.Escape && (searchBox.Focused || listPanel.Focused) && searchBox.TextLength > 0) {
                    searchBox.Clear();
                    return true;
                }
                if (searchBox.Focused && (keyData == Keys.Enter || keyData == Keys.Escape)) {
                    listPanel.Focus();
                    return true;
                }
                if (listPanel.Focused && listPanel.ScrollByKey(keyData)) return true;
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        protected override void OnFormClosing(FormClosingEventArgs e) {
            if (!allowRealClose && e.CloseReason == CloseReason.UserClosing) {
                e.Cancel = true;
                HidePreview();
                return;
            }
            base.OnFormClosing(e);
        }

        internal void CloseForOwnerDispose() {
            allowRealClose = true;
            if (!IsDisposed) Close();
        }

        protected override void WndProc(ref Message m) {
            if (m.Msg == WmNcHitTest) {
                int hit = HitTestResizeBorder(PointToClient(CursorPositionFromLParam(m.LParam)));
                if (hit != 0) {
                    m.Result = new IntPtr(hit);
                    return;
                }
            } else if (m.Msg == WmExitSizeMove) {
                EnsureVisibleOnAnyMonitor();
                SaveGeometry();
                listPanel.RemeasureAndClamp();
            }
            base.WndProc(ref m);
        }

        static Point CursorPositionFromLParam(IntPtr lParam) {
            int raw = unchecked((int)lParam.ToInt64());
            return new Point((short)(raw & 0xFFFF), (short)((raw >> 16) & 0xFFFF));
        }

        internal int HitTestResizeBorder(Point clientPt) {
            int edge = S(7);
            int topEdge = S(4);
            int corner = S(15);
            bool left = clientPt.X >= 0 && clientPt.X < edge;
            bool right = clientPt.X <= ClientSize.Width && clientPt.X >= ClientSize.Width - edge;
            bool top = clientPt.Y >= 0 && clientPt.Y < topEdge;
            bool bottom = clientPt.Y <= ClientSize.Height && clientPt.Y >= ClientSize.Height - edge;

            if (clientPt.X >= ClientSize.Width - corner && clientPt.Y >= ClientSize.Height - corner) return 17;
            if (clientPt.X < corner && clientPt.Y >= ClientSize.Height - corner) return 16;
            if (clientPt.X < corner && clientPt.Y < topEdge + S(3)) return 13;
            if (clientPt.X >= ClientSize.Width - corner && clientPt.Y < topEdge + S(3)) return 14;
            if (left) return 10;
            if (right) return 11;
            if (top) return 12;
            if (bottom) return 15;
            return 0;
        }

        int S(int pixels) { return UI.Px(this, pixels); }

        internal void Style(Palette palette) {
            hudPalette = Palette.ScriptWindow(palette);
            BackColor = hudPalette.Background;
            ForeColor = hudPalette.Text;
            headerPanel.BackColor = hudPalette.Background;
            controlsPanel.BackColor = hudPalette.Background;
            bannerPanel.BackColor = hudPalette.Surface;
            listPanel.EndSelection();
            listPanel.BackColor = hudPalette.Background;
            hudPalette.Apply(headerPanel);
            hudPalette.Apply(controlsPanel);
            hudPalette.Apply(btnImport);
            searchHint.BackColor = hudPalette.Surface;
            searchHint.ForeColor = hudPalette.Muted;
            rowMenu.ApplyTheme(hudPalette);
            SyncToggleVisuals();
            headerPanel.Invalidate();
            bannerPanel.Invalidate();
            listPanel.Invalidate();
            Invalidate();
        }

        void SyncToggleVisuals() {
            btnPin.Active = topMost;
            btnPin.AccessibleDescription = topMost ? "已置顶" : "未置顶";
            SetToggle(btnFollow, followMatch);
            SetToggle(btnBilingual, showEnglish);
            SetToggle(btnGapsOnly, onlyUnmatched);
        }

        static void SetToggle(SoftButton button, bool active) {
            button.Icon = active && button.Width >= UI.Px(button, 88) ? Icons.Check : "";
            button.Active = active;
            button.AccessibleDescription = active ? "已开启" : "已关闭";
        }

        void RefreshFonts() {
            float size = UI.FontPoints(this, 10f);
            if (bodyFont != null && Math.Abs(bodyFont.Size - size) < .01f) return;
            var previous = new[] { bodyFont, smallFont, titleFont, speakerFont };
            bodyFont = new Font("Microsoft YaHei UI", size);
            smallFont = new Font(bodyFont.FontFamily, UI.FontPoints(this, 9f));
            titleFont = new Font(bodyFont.FontFamily, UI.FontPoints(this, 12f), FontStyle.Bold);
            speakerFont = new Font(bodyFont.FontFamily, size, FontStyle.Bold);
            Font = bodyFont;
            foreach (var font in previous) if (font != null) font.Dispose();
        }

        bool dropHint;
        void SetDropHint(bool active) {
            if (dropHint == active) return;
            dropHint = active;
            listPanel.Invalidate();
        }

        void LayoutImportButton() {
            int width = S(128), height = S(36);
            int top = listPanel.Height >= S(130) ? listPanel.Height / 2 + S(15) :
                listPanel.Height >= S(76) ? listPanel.Height / 2 : Math.Max(0, (listPanel.Height - height) / 2);
            btnImport.SetBounds((listPanel.Width - width) / 2, top, width, height);
        }

        void LayoutTopControls() {
            RefreshFonts();
            int w = ClientSize.Width;
            bool narrow = w < S(400), compact = ClientSize.Height < S(480);
            int pad = S(narrow ? 8 : 12), gap = S(narrow ? 6 : 8);
            int h = S(compact ? 30 : 32);
            headerPanel.Height = S(compact ? 50 : 56);
            bool tightHeader = w < S(500);
            int y = (headerPanel.Height - h) / 2, titleButtonW = S(tightHeader ? 50 : 74);
            btnPin.Icon = tightHeader ? "" : "\uE718";
            btnLocate.Icon = tightHeader ? "" : Icons.Screen;
            btnClose.SetBounds(w - pad - h, y, h, h);
            btnPin.SetBounds(btnClose.Left - gap - titleButtonW, y, titleButtonW, h);
            btnLocate.SetBounds(btnPin.Left - gap - titleButtonW, y, titleButtonW, h);
            int readerW = S(tightHeader ? 82 : 86);
            btnReader.SetBounds(btnLocate.Left - gap - readerW, y, readerW, h);

            int inputH = S(compact ? 32 : 36), firstY = S(2);
            int secondY = firstY + inputH + (compact ? S(6) : gap);
            int epW = Math.Max(S(narrow ? 100 : 106), Math.Min(S(144), (w - 2 * pad) / 4));
            epFrame.SetBounds(pad, firstY, epW, inputH);
            int auditW = S(narrow ? 80 : 92);
            btnAudit.SetBounds(w - pad - auditW, firstY, auditW, inputH);
            int searchX = epFrame.Right + gap;
            int searchRight = btnAudit.Left - gap;
            if (searchBox.TextLength > 0) {
                btnClearSearch.SetBounds(searchRight - h, firstY, h, inputH);
                searchRight = btnClearSearch.Left - S(4);
            }
            searchFrame.SetBounds(searchX, firstY, Math.Max(S(40), searchRight - searchX), inputH);
            searchHint.Text = searchFrame.Width < S(140) ? "搜索" : searchBox.AccessibleName;
            searchHint.Bounds = searchBox.Bounds;

            int btnW = (w - pad * 2 - gap * 3) / 4;
            bool wrap = btnW < S(78);
            if (wrap) btnW = (w - 2 * pad - gap) / 2;
            btnFollow.SetBounds(pad, secondY, btnW, h);
            btnBilingual.SetBounds(btnFollow.Right + gap, secondY, btnW, h);
            int filterY = wrap ? secondY + h + gap : secondY;
            btnGapsOnly.SetBounds(wrap ? pad : btnBilingual.Right + gap, filterY, btnW, h);
            int x = btnGapsOnly.Right + gap;
            btnClearVisited.SetBounds(x, filterY, w - pad - x, h);
            controlsPanel.Height = filterY + h + S(compact ? 8 : 10);
            SyncToggleVisuals();

            bannerPanel.Height = S(compact ? 30 : 32);
            LayoutImportButton();
            headerPanel.Invalidate();
            bannerPanel.Invalidate();
        }

        protected override void OnResize(EventArgs e) {
            base.OnResize(e);
            if (listPanel == null || Width < 80 || Height < 80) return;
            LayoutTopControls();
            int radius = S(12);
            using (var shape = RoundedTrayMenu.Shape(new Rectangle(0, 0, Width, Height), radius)) {
                var old = Region;
                Region = new Region(shape);
                if (old != null) old.Dispose();
            }
            listPanel.RemeasureAndClamp();
            Invalidate();
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e) {
            base.OnDpiChanged(e);
            EnsureVisibleOnAnyMonitor();
            LayoutTopControls();
            listPanel.RemeasureAndClamp();
        }

        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            var p = hudPalette ?? Palette.ScriptWindow(null);
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int radius = S(12);
            Color borderCol = ModernUI.ColorLerp(p.Line, p.Accent, 0.36f);
            using (var path = RoundedTrayMenu.Shape(new Rectangle(0, 0, Width - 1, Height - 1), radius))
            using (var pen = new Pen(borderCol, 1.2f)) {
                e.Graphics.DrawPath(pen, path);
            }
        }

        // Window settings and monitor work areas are already in device pixels.
        // Only scale the design defaults. Resizing during construction must never
        // replace the requested size with the temporary minimum.
        void RestorePreviewBounds(Rectangle? anchor) {
            int w = preferences.ScriptPreviewWinW >= S(420) ? Math.Min(S(1400), preferences.ScriptPreviewWinW) : S(500);
            int h = preferences.ScriptPreviewWinH >= S(380) ? Math.Min(S(1200), preferences.ScriptPreviewWinH) : S(660);
            if (preferences.ScriptPreviewHasPos) {
                FitToWorkArea(new Rectangle(preferences.ScriptPreviewWinX, preferences.ScriptPreviewWinY, w, h));
                return;
            }
            bool near = anchor.HasValue && !anchor.Value.IsEmpty;
            var work = near ? Screen.FromRectangle(anchor.Value).WorkingArea : Screen.PrimaryScreen.WorkingArea;
            int x = work.Right - w - S(36), y = work.Top + S(72);
            if (near) {
                int leftRoom = anchor.Value.Left - work.Left, rightRoom = work.Right - anchor.Value.Right;
                x = leftRoom >= w + S(14) || leftRoom > rightRoom
                    ? anchor.Value.Left - w - S(14) : anchor.Value.Right + S(14);
                y = Math.Max(work.Top + S(12), Math.Min(work.Bottom - h - S(12), anchor.Value.Bottom - h));
            }
            FitToWorkArea(new Rectangle(x, y, w, h), work);
        }

        void EnsureVisibleOnAnyMonitor() { FitToWorkArea(Bounds); }

        void FitToWorkArea(Rectangle requested, Rectangle? preferred = null) {
            var area = preferred ?? Screen.FromRectangle(requested).WorkingArea;
            MinimumSize = new Size(Math.Min(area.Width, S(420)), Math.Min(area.Height, S(380)));
            MaximumSize = new Size(Math.Min(area.Width, S(1400)), Math.Min(area.Height, S(1200)));
            int width = Math.Max(MinimumSize.Width, Math.Min(requested.Width, MaximumSize.Width));
            int height = Math.Max(MinimumSize.Height, Math.Min(requested.Height, MaximumSize.Height));
            int x = Math.Max(area.Left, Math.Min(requested.Left, area.Right - width));
            int y = Math.Max(area.Top, Math.Min(requested.Top, area.Bottom - height));
            Bounds = new Rectangle(x, y, width, height);
        }

        void SaveGeometry() {
            preferences.ScriptPreviewHasPos = true;
            preferences.ScriptPreviewWinX = Left;
            preferences.ScriptPreviewWinY = Top;
            preferences.ScriptPreviewWinW = Width;
            preferences.ScriptPreviewWinH = Height;
            SavePreferencesQuietly();
        }

        void SavePreferencesQuietly() {
            try { preferences.Save(); } catch { }
        }

        internal void ShowPreview(Rectangle? anchorNear = null) {
            if (!Visible) {
                if (!preferences.ScriptPreviewHasPos && anchorNear.HasValue) RestorePreviewBounds(anchorNear);
                Show();
            }
            EnsureVisibleOnAnyMonitor();
            WindowNative.SetWindowPos(Handle, topMost ? new IntPtr(-1) : IntPtr.Zero, Left, Top, Width, Height, WindowNative.KeepFocus);
            if (listDirty) RebuildList(followMatch);
            else listPanel.RemeasureAndClamp();
            if (followMatch && activeLineIndex >= 0) ScrollToActiveLine(false);
            if (onVisibilityChanged != null) onVisibilityChanged();
        }

        internal void HidePreview() {
            if (Visible && IsHandleCreated) SaveGeometry();
            if (rowMenu.Visible) rowMenu.Close();
            if (epCombo.IsHandleCreated && epCombo.DroppedDown) epCombo.DroppedDown = false;
            Hide();
            if (onVisibilityChanged != null) onVisibilityChanged();
        }

        internal void SetPinTopMost(bool pin) {
            topMost = pin;
            TopMost = pin;
            preferences.ScriptPreviewTopMost = pin;
            SavePreferencesQuietly();
            SyncToggleVisuals();
        }

        internal void SetFollowMatch(bool follow) {
            followMatch = follow;
            preferences.ScriptPreviewFollowMatch = follow;
            SavePreferencesQuietly();
            SyncToggleVisuals();
            if (follow && activeLineIndex >= 0) ScrollToActiveLine(true);
        }

        internal void SetShowEnglish(bool show) {
            showEnglish = show;
            preferences.ScriptPreviewShowEnglish = show;
            SavePreferencesQuietly();
            SyncToggleVisuals();
            RebuildList(false);
        }

        internal void SetOnlyUnmatched(bool unmatchedOnly) {
            onlyUnmatched = unmatchedOnly;
            SyncToggleVisuals();
            RebuildList(false, true);
        }

        internal void ClearVisitedMarks() {
            foreach (var entry in SelectedEntries()) {
                entry.ResetProof();
                visitedLineIndices.Remove(entry.Line.LineIndex);
                if (entry.Line.LineIndex == activeLineIndex) activeLineIndex = -1;
            }
            RebuildList(false);
        }

        internal void SetDocument(ScriptDocument doc, string selectedEpisode) {
            bool docChanged = !ReferenceEquals(document, doc);
            document = doc;
            if (docChanged) {
                if (rowMenu.Visible) rowMenu.Close();
                rowMenu.Items.Clear();
                visitedLineIndices.Clear();
                activeLineIndex = -1;
                selectedLineIndex = -1;
                lastStatus = null;
                allEntries.Clear();
                episodeEntries.Clear();
                listPanel.ResetEntries();
                displayedVisited = ReviewCount = 0;
                if (document != null) {
                    foreach (var line in document.Lines) {
                        string key = String.IsNullOrEmpty(line.Ep) ? "未分集" : line.Ep;
                        List<PreviewEntry> group;
                        if (!episodeEntries.TryGetValue(key, out group)) episodeEntries[key] = group = new List<PreviewEntry>();
                        var entry = new PreviewEntry { Line = line, EpisodeSeq = group.Count + 1 };
                        allEntries.Add(entry);
                        group.Add(entry);
                    }
                    foreach (var group in episodeEntries.Values) {
                        foreach (var entry in group) entry.EpisodeTotal = group.Count;
                    }
                }
            }
            suppressingEpisodeChange = true;
            try {
                if (epCombo.IsHandleCreated && epCombo.DroppedDown) epCombo.DroppedDown = false;
                epCombo.Items.Clear();
                epCombo.Items.Add("全部集数");
                if (document != null) {
                    foreach (string ep in document.Episodes) {
                        if (!String.IsNullOrEmpty(ep) && !epCombo.Items.Contains(ep)) epCombo.Items.Add(ep);
                    }
                }
                string target = String.IsNullOrWhiteSpace(selectedEpisode) ? "全部集数" : selectedEpisode;
                int idx = epCombo.Items.Contains(target) ? epCombo.Items.IndexOf(target) : 0;
                epCombo.SelectedIndex = Math.Max(0, idx);
            } finally {
                suppressingEpisodeChange = false;
            }
            SetDropHint(false);
            if (docChanged && searchBox.TextLength > 0) searchBox.Clear();
            else RebuildList(false);
        }

        internal void SyncEpisode(string episode) {
            string target = String.IsNullOrWhiteSpace(episode) ? "全部集数" : episode;
            int idx = epCombo.Items.Contains(target) ? epCombo.Items.IndexOf(target) : 0;
            if (epCombo.SelectedIndex != idx) {
                suppressingEpisodeChange = true;
                try {
                    epCombo.SelectedIndex = Math.Max(0, idx);
                } finally {
                    suppressingEpisodeChange = false;
                }
                RebuildList(followMatch, true);
            }
        }

        internal void ReconcileNativeProofs(string episode,SubtitleCue[] snapshot) {
            var keys=new HashSet<string>(snapshot.Select(c=>c.Key));
            bool changed=false;
            foreach(var entry in allEntries) {
                if(episode!="全部集数" && entry.Line.Ep!=episode)continue;
                if(!entry.HasStaleCue(keys))continue;
                // Explicit checkmarks have no fragments. Only retire stale live evidence.
                visitedLineIndices.Remove(entry.Line.LineIndex);
                entry.ResetProof();changed=true;
            }
            if(changed)RebuildList(false);
        }
        internal Action<string> ImportDocument;
        internal Action<string> AuditEpisode;
        bool HasScript { get { return document != null && document.Lines.Count > 0; } }
        internal void ApplyMonitorStatus(ScriptOcrStatus status) {
            if (IsDisposed || status == null) return;
            // A late read from a previous document may have the same line number.
            if (status.State == ScriptWatchState.Matched && status.Match != null && status.Match.Line != null) {
                int index = status.Match.Line.LineIndex;
                if (index < 0 || index >= allEntries.Count || !ReferenceEquals(allEntries[index].Line, status.Match.Line)) return;
            }
            lastStatus = status;
            if(status.Native && (status.Match==null||status.Match.Line==null)){
                activeLineIndex=-1;
                if(onlyUnmatched)RebuildList(false);
                else {RefreshMarks();listPanel.Invalidate();}
            }
            if (status.State == ScriptWatchState.Matched && status.Match != null && status.Match.Line != null) {
                int nextIdx = status.Match.Line.LineIndex;
                bool changed = false;
                if (!status.ManualAnchor) {
                    var entry = allEntries[nextIdx];
                    var mode = status.Match.Mode;
                    if(entry.Language!=mode||status.Native!=entry.Native)entry.ResetProof();
                    var proof=entry.Proof??new ScriptProof(entry.Line, mode == ScriptMatchMode.ChineseOnly);
                    if (proof.Update(entry.Evidence(status),status.Native)) {
                        entry.Native=status.Native;
                        entry.Language = mode;
                        entry.Proof = proof;
                        entry.LayoutWidth = 0;
                        changed = true;
                    }
                    status.Proof = entry.Proof;
                }
                bool isNew = changed || activeLineIndex != nextIdx || !visitedLineIndices.Contains(nextIdx);
                activeLineIndex = nextIdx;
                visitedLineIndices.Add(nextIdx);
                if (isNew) {
                    if (document != null && !String.IsNullOrEmpty(status.Match.Line.Ep) &&
                        SelectedEpisode != "全部集数" && SelectedEpisode != status.Match.Line.Ep) {
                        SyncEpisode(status.Match.Line.Ep);
                    } else if (changed || !Visible || listDirty || onlyUnmatched) {
                        RebuildList(followMatch);
                    } else {
                        RefreshMarks();
                        if (followMatch) listPanel.ScrollToLineIndex(activeLineIndex);
                        listPanel.Invalidate();
                    }
                }
            }
            if (!Visible) return;
            bannerPanel.Invalidate();
            headerPanel.Invalidate();
        }

        internal string SelectedEpisode {
            get { return epCombo.SelectedIndex >= 0 ? Convert.ToString(epCombo.SelectedItem) : "全部集数"; }
        }

        void OnEpisodeChanged() {
            if (!suppressingEpisodeChange) RebuildList(false, true);
        }

        void ScrollToActiveLine(bool allowResetFilter) {
            if (activeLineIndex < 0 || activeLineIndex >= allEntries.Count) return;
            if (listPanel.ScrollToLineIndex(activeLineIndex) || !allowResetFilter) return;

            // Explicit "定位" can return to another episode. The review filter
            // always keeps the current line, so only clear a blocking search.
            string episode = allEntries[activeLineIndex].Line.Ep;
            if (SelectedEpisode != "全部集数" && SelectedEpisode != episode) {
                SyncEpisode(episode);
                if (listPanel.ScrollToLineIndex(activeLineIndex)) return;
            }
            if (searchBox.TextLength > 0) {
                searchBox.Clear();
                listPanel.ScrollToLineIndex(activeLineIndex);
            }
        }

        List<PreviewEntry> SelectedEntries() {
            string episode = SelectedEpisode;
            if (episode == "全部集数") return allEntries;
            List<PreviewEntry> group;
            return episodeEntries.TryGetValue(episode, out group) ? group : new List<PreviewEntry>();
        }

        void RefreshMarks() {
            string episode = SelectedEpisode;
            displayedVisited = ReviewCount = 0;
            int gaps = 0;
            foreach (var pair in episodeEntries) {
                if (episode != "全部集数" && episode != pair.Key) continue;
                var group = pair.Value;
                int first = group.Count, last = -1;
                for (int index = 0; index < group.Count; index++) {
                    var entry = group[index];
                    entry.IsVisited = visitedLineIndices.Contains(entry.Line.LineIndex);
                    entry.IsActive = entry.Line.LineIndex == activeLineIndex;
                    entry.IsGap = false;
                    if (!entry.IsVisited) continue;
                    if (entry.Review) ReviewCount++;
                    else displayedVisited++;
                    if (last < 0) first = index;
                    last = index;
                }
                if(lastStatus!=null && lastStatus.Native)continue;
                for (int index = first + 1; index < last; index++) {
                    if (group[index].IsVisited) continue;
                    group[index].IsGap = true;
                    gaps++;
                }
            }
            listPanel.GapCount = gaps;
            btnLocate.Enabled = activeLineIndex >= 0;
            bannerPanel.Cursor = btnLocate.Enabled ? Cursors.Hand : Cursors.Default;
            btnClearVisited.Enabled = displayedVisited + ReviewCount > 0;
        }

        void RebuildList(bool scrollToActive, bool resetScroll = false) {
            listDirty = !Visible;
            if (listDirty) return;
            RefreshMarks();
            var selected = SelectedEntries();
            string query = (searchBox.Text ?? "").Trim();
            var built = selected;
            if (onlyUnmatched || query.Length > 0) {
                built = new List<PreviewEntry>();
                foreach (var entry in selected) {
                    if (onlyUnmatched && entry.IsVisited && !entry.Review && !entry.IsActive) continue;
                    var line = entry.Line;
                    if (query.Length > 0 && (line.Speaker ?? "").IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0 &&
                        (line.Tag ?? "").IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0 &&
                        (line.Zh ?? "").IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0 &&
                        (line.En ?? "").IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0 &&
                        (line.Ep ?? "").IndexOf(query, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    built.Add(entry);
                }
            }
            btnAudit.Enabled = selected.Count > 0;
            controlsPanel.Visible = btnLocate.Visible = HasScript;
            btnReader.Visible = OpenReader != null && HasScript;
            bannerPanel.Visible = selected.Count > 0;
            btnImport.Enabled = ImportDocument != null;
            btnImport.Visible = !HasScript;
            listPanel.SetEntries(built, selected.Count, scrollToActive ? activeLineIndex : -1, resetScroll);
            headerPanel.Invalidate();
            bannerPanel.Invalidate();
        }

        void ActivateEntry(PreviewEntry entry, bool setAnchor) {
            if (entry == null || entry.Line == null) return;
            selectedLineIndex = entry.Line.LineIndex;
            if (setAnchor && onAnchorLineSelected != null) {
                activeLineIndex = entry.Line.LineIndex;
                visitedLineIndices.Add(entry.Line.LineIndex);
                onAnchorLineSelected(entry.Line);
                RebuildList(false);
            } else {
                listPanel.Invalidate();
            }
        }

        void ToggleVisitedEntry(PreviewEntry entry) {
            if (entry == null || entry.Line == null) return;
            int idx = entry.Line.LineIndex;
            bool wasReviewed = entry.IsVisited && !entry.Review;
            entry.ResetProof();
            if (wasReviewed) visitedLineIndices.Remove(idx);
            else visitedLineIndices.Add(idx);
            RebuildList(false);
        }

        void ShowEntryContextMenu(PreviewEntry entry, Point screenPt, string selection = "") {
            if (entry == null || entry.Line == null) return;
            selectedLineIndex = entry.Line.LineIndex;
            listPanel.Invalidate();

            rowMenu.Items.Clear();
            var source = document;
            string episode = entry.Line.Ep;
            Action<string, Action> add = (text, run) => rowMenu.Items.Add(text, null, (s, e) => {
                if (IsDisposed || Disposing || !ReferenceEquals(document, source) || episode != entry.Line.Ep) return;
                run();
            });
            if (selection.Length > 0)
                add("复制选中文字", () => CopySafe(selection));
            string missing = entry.Missing;
            if (!String.IsNullOrEmpty(missing))
                add("复制待补原文", () => CopySafe(missing));
            if (AuditEpisode != null) add("一键核对本集 · 字幕文字", () => AuditEpisode(episode));
            add("从本行继续匹配（设为当前锚点）", () => ActivateEntry(entry, true));
            add(entry.IsVisited && !entry.Review ? "取消「已对 ✓」标记" : "手动标记为「已对 ✓」", () => ToggleVisitedEntry(entry));
            rowMenu.Items.Add(new ToolStripSeparator());
            if (!String.IsNullOrEmpty(entry.Line.Zh)) {
                add("复制中文台词", () => CopySafe(entry.Line.Zh));
            }
            if (!String.IsNullOrEmpty(entry.Line.En)) {
                add("复制英文台词", () => CopySafe(entry.Line.En));
            }
            if (!String.IsNullOrEmpty(entry.Line.Zh) && !String.IsNullOrEmpty(entry.Line.En)) {
                add("复制中英双语", () => CopySafe(entry.Line.Zh + Environment.NewLine + entry.Line.En));
            }
            rowMenu.ApplyTheme(hudPalette);
            rowMenu.Show(screenPt);
        }

        internal Action<string> WriteClipboard = Clipboard.SetText;

        void CopySafe(string text) {
            if (String.IsNullOrEmpty(text)) return;
            string message;
            try { WriteClipboard(text); message = "已复制"; }
            catch (ExternalException) { message = "剪贴板正忙，请重试"; }
            Point point = listPanel.PointToClient(Cursor.Position);
            tip.Show(message, listPanel, point.X + S(6), point.Y - S(30), 1000);
        }

        void AttachDragHandlers(Control surface) {
            surface.MouseDown += (s, e) => {
                if (e.Button != MouseButtons.Left) return;
                dragging = true;
                dragCursorStart = Cursor.Position;
                dragWindowStart = Location;
                surface.Capture = true;
                Cursor = Cursors.SizeAll;
            };
            surface.MouseMove += (s, e) => {
                if (!dragging) return;
                Point now = Cursor.Position;
                Location = new Point(dragWindowStart.X + (now.X - dragCursorStart.X), dragWindowStart.Y + (now.Y - dragCursorStart.Y));
            };
            surface.MouseUp += (s, e) => {
                if (!dragging) return;
                dragging = false;
                surface.Capture = false;
                Cursor = Cursors.Default;
                EnsureVisibleOnAnyMonitor();
                SaveGeometry();
            };
        }

        protected override void Dispose(bool disposing) {
            if (disposing) {
                rowMenu.Dispose();
                tip.Dispose();
                foreach (var font in new[] { bodyFont, smallFont, titleFont, speakerFont }) if (font != null) font.Dispose();
            }
            base.Dispose(disposing);
        }

        static int TextWidth(Graphics g, string text, Font font) {
            return TextRenderer.MeasureText(g, text, font, Size.Empty,
                TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width;
        }

        sealed class HeaderStripPanel : Panel {
            readonly EpisodeScriptPreviewForm owner;
            internal HeaderStripPanel(EpisodeScriptPreviewForm owner) {
                this.owner = owner;
                DoubleBuffered = true;
            }
            protected override void WndProc(ref Message m) {
                if (m.Msg == WmNcHitTest) {
                    Point pt = owner.PointToClient(CursorPositionFromLParam(m.LParam));
                    if (owner.HitTestResizeBorder(pt) != 0) { m.Result = new IntPtr(-1); return; }
                }
                base.WndProc(ref m);
            }
            protected override void OnPaint(PaintEventArgs e) {
                base.OnPaint(e);
                var g = e.Graphics;
                var p = owner.hudPalette;
                int x = owner.S(14), right = (owner.btnReader.Visible ? owner.btnReader.Left : owner.btnLocate.Left) - owner.S(8);
                int total = owner.listPanel.TotalEpisodeLines;
                int shown = owner.listPanel.Entries.Count;
                int titleH = owner.S(23), infoH = total == 0 ? 0 : owner.S(18);
                int y = (Height - titleH - infoH) / 2;
                TextRenderer.DrawText(g, owner.Text, owner.titleFont,
                    new Rectangle(x, y, right - x, titleH), p.Text, SingleLine);
                if (total == 0) return;
                int countX = x + TextWidth(g, owner.Text, owner.titleFont) + owner.S(10);
                var font = owner.smallFont;
                if (countX < right) {
                    string count = (shown == total ? "" : shown + " / ") + total + " 句";
                    if (TextWidth(g, count, font) > right - countX)
                        count = shown == total ? total + "句" : shown + "/" + total;
                    TextRenderer.DrawText(g, count, font, new Rectangle(countX, y, right - countX, titleH),
                        shown == total ? p.Muted : p.AccentText, SingleLine);
                }
                int gaps = owner.listPanel.GapCount;
                string summary = "已对 " + owner.displayedVisited;
                string alert = (owner.ReviewCount == 0 ? "" : "待核 " + owner.ReviewCount + "   ") +
                               (gaps == 0 ? "" : "疑漏 " + gaps);
                y += titleH;
                TextRenderer.DrawText(g, summary, font, new Rectangle(x, y, right - x, infoH),
                    owner.displayedVisited > 0 ? CheckedInk : p.Muted, SingleLine);
                x += TextWidth(g, summary, font) + owner.S(13);
                if (x < right && alert.Length > 0) {
                    TextRenderer.DrawText(g, alert, font, new Rectangle(x, y, right - x, infoH), PendingInk, SingleLine);
                    x += TextWidth(g, alert.TrimEnd(), font) + owner.S(13);
                }
                int unseen = total - owner.displayedVisited - owner.ReviewCount - gaps;
                string pending = "未对 " + unseen;
                if (unseen > 0 && TextWidth(g, pending, font) <= right - x)
                    TextRenderer.DrawText(g, pending, font, new Rectangle(x, y, right - x, infoH), p.Muted, SingleLine);
            }
        }

        sealed class ControlsStripPanel : Panel {
            readonly EpisodeScriptPreviewForm owner;
            internal ControlsStripPanel(EpisodeScriptPreviewForm owner) {
                this.owner = owner;
                DoubleBuffered = true;
            }
            protected override void WndProc(ref Message m) {
                if (m.Msg == WmNcHitTest) {
                    Point pt = owner.PointToClient(CursorPositionFromLParam(m.LParam));
                    if (owner.HitTestResizeBorder(pt) != 0) { m.Result = new IntPtr(-1); return; }
                }
                base.WndProc(ref m);
            }
        }

        sealed class LiveBannerPanel : Panel {
            readonly EpisodeScriptPreviewForm owner;
            internal LiveBannerPanel(EpisodeScriptPreviewForm owner) {
                this.owner = owner;
                DoubleBuffered = true;
                Cursor = Cursors.Hand;
            }
            protected override void WndProc(ref Message m) {
                if (m.Msg == WmNcHitTest) {
                    Point pt = owner.PointToClient(CursorPositionFromLParam(m.LParam));
                    if (owner.HitTestResizeBorder(pt) != 0) { m.Result = new IntPtr(-1); return; }
                }
                base.WndProc(ref m);
            }
            protected override void OnPaint(PaintEventArgs e) {
                base.OnPaint(e);
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var p = owner.hudPalette ?? Palette.ScriptWindow(null);
                int pad = owner.S(14), dot = owner.S(7);
                Color indicator = p.Muted;
                string label = "", preview = "", summary = "";
                var st = owner.lastStatus;
                if (st != null && st.State == ScriptWatchState.Unmatched && !String.IsNullOrWhiteSpace(st.OcrText)) {
                    indicator = PendingInk;
                    label = "未匹配";
                    preview = CaptionLayout.Normalize(st.OcrText).Replace("\n", " / ");
                } else if (st != null && st.State == ScriptWatchState.Matched && st.Match != null &&
                           st.Match.Line != null && owner.activeLineIndex == st.Match.Line.LineIndex) {
                    var line = st.Match.Line;
                    indicator = p.AccentText;
                    label = st.ManualAnchor ? "锚点" : "当前";
                    preview = (String.IsNullOrEmpty(line.Speaker) ? "旁白" : line.Speaker) +
                              (String.IsNullOrEmpty(line.Tag) ? "" : " [" + line.Tag + "]") + "  " +
                              (String.IsNullOrEmpty(line.Zh) ? line.En : line.Zh);
                } else if (st != null && st.State == ScriptWatchState.Paused) {
                    label = "已暂停";
                    preview = "恢复对照后继续跟随字幕";
                } else if (st != null && st.State == ScriptWatchState.Error) {
                    indicator = PendingInk;
                    label = "对照异常";
                    preview = st.Message;
                } else {
                    preview = owner.onlyUnmatched ? "显示疑错、分段、疑漏和未对台词，保留当前行" : "双击角色行设置锚点，右键标记或复制台词";
                }

                var layout = st == null || label.Length == 0 ? null : st.Layout;
                if (layout != null) summary = layout.Summary;
                int x = pad + dot + owner.S(8), right = Width - pad;
                var font = owner.smallFont;
                if (summary.Length > 0) {
                    int w = Math.Min(Width / 3, TextWidth(g, summary, font) + owner.S(2));
                    TextRenderer.DrawText(g, summary, font, new Rectangle(right - w, 0, w, Height), p.Muted, SingleLine | TextFormatFlags.Right);
                    right -= w + owner.S(12);
                }
                using (var brush = new SolidBrush(indicator)) g.FillEllipse(brush, pad, (Height - dot) / 2, dot, dot);
                if (label.Length > 0) {
                    int w = TextWidth(g, label, font) + owner.S(1);
                    TextRenderer.DrawText(g, label, font, new Rectangle(x, 0, w, Height), indicator, SingleLine);
                    x += w + owner.S(10);
                }
                TextRenderer.DrawText(g, preview, font, new Rectangle(x, 0, Math.Max(1, right - x), Height),
                    label.Length == 0 ? p.Muted : p.Text, SingleLine);
            }
        }

        sealed class PreviewListPanel : Panel {
            readonly EpisodeScriptPreviewForm owner;
            readonly List<PreviewEntry> entries = new List<PreviewEntry>();
            int totalEpisodeLines;
            int totalHeight;
            int scrollY;
            bool draggingThumb;
            int dragStartMouseY;
            int dragStartScrollY;

            // Reuse one native read-only editor so drag selection and Ctrl+C work
            // without creating a separate window for every line of the script.
            readonly TextBox reader = new TextBox {
                BorderStyle = BorderStyle.None, ReadOnly = true, Multiline = true,
                WordWrap = true, TabStop = false, Visible = false, HideSelection = false
            };
            PreviewEntry reading;
            [DllImport("user32.dll", EntryPoint = "SendMessageW")]
            static extern IntPtr SendMouse(IntPtr hwnd, int msg, IntPtr buttons, IntPtr point);

            internal void EndSelection() {
                reader.Hide();
                reader.Font = null;
                reading = null;
            }

            // Measurement, painting, hit testing and the native text editor share
            // the same logical edges, including at fractional scale factors.
            int CardLeft { get { return owner.S(10); } }
            int CardRight { get { return ClientSize.Width - owner.S(22); } }
            int BodyLeft(PreviewEntry entry) { return owner.S(entry.EpisodeTotal > 999 ? 60 : 46); }
            int BodyWidth(PreviewEntry entry) { return Math.Max(1, CardRight - owner.S(10) - BodyLeft(entry)); }
            int BodyTop { get { return owner.S(34); } }
            int RowGap { get { return owner.S(4); } }

            Rectangle CopyBounds(PreviewEntry entry) {
                return new Rectangle(BodyLeft(entry), entry.TopY - scrollY + entry.Height - owner.S(36), owner.S(108), owner.S(26));
            }

            Rectangle TextBounds(PreviewEntry entry, Point pt, out string text, out bool zh) {
                int y = entry.TopY - scrollY + BodyTop;
                int left = BodyLeft(entry), width = BodyWidth(entry);
                for (int i = 0; i < 2; i++) {
                    int h = i == 0 ? entry.ZhHeight : entry.EnHeight;
                    if (h == 0) continue;
                    var bounds = new Rectangle(left, y, width, h + owner.S(3));
                    if (bounds.Contains(pt)) {
                        zh = i == 0;
                        text = zh ? entry.Line.Zh : entry.Line.En;
                        return bounds;
                    }
                    y += h + RowGap;
                }
                text = "";
                zh = false;
                return Rectangle.Empty;
            }

            void StartSelection(PreviewEntry entry, Point pt) {
                string text;
                bool zh;
                var bounds = TextBounds(entry, pt, out text, out zh);
                if (bounds.IsEmpty) return;
                reading = entry;
                var palette = owner.hudPalette;
                reader.BackColor = CardFill(entry, palette);
                reader.ForeColor = zh ? palette.Text : palette.SecondaryText;
                reader.Font = zh ? owner.bodyFont : owner.smallFont;
                reader.Text = text;
                reader.Bounds = bounds;
                reader.Show();
                reader.Focus();
                Capture = false;
                var local = reader.PointToClient(PointToScreen(pt));
                SendMouse(reader.Handle, 0x0201, new IntPtr(1), new IntPtr((local.Y << 16) | (local.X & 65535)));
            }

            internal IList<PreviewEntry> Entries { get { return entries; } }
            internal int GapCount { get; set; }
            internal int TotalEpisodeLines { get { return totalEpisodeLines; } }

            internal PreviewListPanel(EpisodeScriptPreviewForm owner) {
                this.owner = owner;
                DoubleBuffered = true;
                ResizeRedraw = true;
                SetStyle(ControlStyles.Selectable, true);
                Controls.Add(reader);
                var readerMenu = new ContextMenuStrip();
                reader.ContextMenuStrip = readerMenu;
                reader.ContextMenuStrip.Opening += (s, e) => {
                    e.Cancel = true;
                    if (reading != null) owner.ShowEntryContextMenu(reading, Cursor.Position, reader.SelectedText);
                };
                reader.Disposed += (s, e) => readerMenu.Dispose();
                reader.MouseWheel += (s, e) => { Focus(); OnMouseWheel(e); };
                reader.KeyDown += (s, e) => {
                    if (e.KeyCode == Keys.Escape) { Focus(); e.SuppressKeyPress = true; }
                    if (e.Control && e.KeyCode == Keys.C && reader.SelectionLength > 0) {
                        owner.CopySafe(reader.SelectedText);
                        e.SuppressKeyPress = true;
                    }
                };
                reader.LostFocus += (s, e) => EndSelection();
            }

            protected override void WndProc(ref Message m) {
                if (m.Msg == WmNcHitTest) {
                    Point pt = owner.PointToClient(CursorPositionFromLParam(m.LParam));
                    if (owner.HitTestResizeBorder(pt) != 0) { m.Result = new IntPtr(-1); return; }
                }
                base.WndProc(ref m);
            }

            internal void ResetEntries() {
                EndSelection();
                entries.Clear();
                GapCount = totalEpisodeLines = totalHeight = scrollY = 0;
            }

            internal void SetEntries(List<PreviewEntry> next, int total, int scrollTargetLineIndex, bool resetScroll) {
                int index = FirstEntryAt(scrollY);
                var anchor = resetScroll || index >= entries.Count ? null : entries[index];
                int offset = anchor == null ? 0 : scrollY - anchor.TopY;
                entries.Clear();
                entries.AddRange(next);
                totalEpisodeLines = total;
                if (resetScroll) scrollY = 0;
                RemeasureAndClamp();
                if (scrollTargetLineIndex >= 0) ScrollToLineIndex(scrollTargetLineIndex);
                else if (anchor != null && entries.Contains(anchor)) {
                    // Expanding a translation or proof must not jump to a different line.
                    scrollY = Math.Max(0, Math.Min(totalHeight - Height, anchor.TopY + Math.Min(offset, anchor.Height - 1)));
                }
                Invalidate();
            }

            internal void RemeasureAndClamp() {
                EndSelection();
                if (!owner.Visible || owner.listDirty) return;
                using (var g = CreateGraphics()) {
                    int y = owner.S(8), spacing = owner.S(7), dpi = owner.S(96);
                    int top = BodyTop, bottom = owner.S(11), minimum = owner.S(16), gap = RowGap;
                    foreach (var entry in entries) {
                        entry.TopY = y;
                        int textW = BodyWidth(entry);
                        if (entry.LayoutWidth == textW && entry.LayoutDpi == dpi && entry.LayoutEnglish == owner.showEnglish) {
                            y += entry.Height + spacing;
                            continue;
                        }
                        var line = entry.Line;
                        Size proposed = new Size(textW, Int32.MaxValue);
                        entry.ZhHeight = String.IsNullOrEmpty(line.Zh) ? 0
                            : TextRenderer.MeasureText(g, line.Zh, owner.bodyFont, proposed, WrapTextFlags).Height;
                        entry.EnHeight = (owner.showEnglish || entry.ZhHeight == 0) && !String.IsNullOrEmpty(line.En)
                            ? TextRenderer.MeasureText(g, line.En, owner.smallFont, proposed, WrapTextFlags).Height : 0;
                        entry.DetailHeight = entry.Review
                            ? TextRenderer.MeasureText(g, entry.Proof.Detail, owner.smallFont, proposed, WrapTextFlags).Height : 0;
                        int bodyH = entry.ZhHeight + entry.EnHeight + (entry.ZhHeight > 0 && entry.EnHeight > 0 ? gap : 0);
                        if (entry.Review) bodyH += gap + entry.DetailHeight;
                        entry.Height = top + Math.Max(minimum, bodyH) + bottom + (String.IsNullOrEmpty(entry.Missing) ? 0 : owner.S(33));
                        entry.LayoutWidth = textW;
                        entry.LayoutDpi = dpi;
                        entry.LayoutEnglish = owner.showEnglish;
                        y += entry.Height + spacing;
                    }
                    totalHeight = y + owner.S(6);
                }
                int maxScroll = Math.Max(0, totalHeight - Math.Max(1, ClientSize.Height));
                scrollY = Math.Max(0, Math.Min(maxScroll, scrollY));
            }

            internal bool ScrollToLineIndex(int lineIndex) {
                EndSelection();
                foreach (var entry in entries) {
                    if (entry.Line.LineIndex != lineIndex) continue;
                    int viewH = Math.Max(1, ClientSize.Height);
                    int margin = owner.S(6);
                    if (entry.TopY >= scrollY + margin && entry.TopY + entry.Height <= scrollY + viewH - margin)
                        return true;
                    int target = entry.TopY - Math.Max(owner.S(16), (viewH - entry.Height) / 3);
                    int maxScroll = Math.Max(0, totalHeight - viewH);
                    scrollY = Math.Max(0, Math.Min(maxScroll, target));
                    Invalidate();
                    return true;
                }
                return false;
            }

            int FirstEntryAt(int contentY) {
                int low = 0, high = entries.Count;
                while (low < high) {
                    int middle = low + (high - low) / 2;
                    if (entries[middle].TopY + entries[middle].Height < contentY) low = middle + 1;
                    else high = middle;
                }
                return low;
            }

            PreviewEntry HitTestEntry(Point clientPt) {
                int contentY = clientPt.Y + scrollY;
                int index = FirstEntryAt(contentY);
                return index < entries.Count && entries[index].TopY <= contentY ? entries[index] : null;
            }

            Rectangle ScrollThumbRect() {
                int viewH = Math.Max(1, ClientSize.Height);
                if (totalHeight <= viewH) return Rectangle.Empty;
                int trackH = Math.Max(1, viewH - owner.S(20));
                int thumbH = Math.Min(trackH, Math.Max(owner.S(28), (int)Math.Round((double)viewH * trackH / totalHeight)));
                int maxScroll = Math.Max(1, totalHeight - viewH);
                int thumbTop = owner.S(6) + (int)Math.Round((double)scrollY * (trackH - thumbH) / maxScroll);
                int barW = Math.Max(5, owner.S(6));
                return new Rectangle(ClientSize.Width - barW - owner.S(8), thumbTop, barW, thumbH);
            }

            internal bool ScrollByKey(Keys key) {
                int page = Math.Max(owner.S(58), ClientSize.Height - owner.S(32));
                int max = Math.Max(0, totalHeight - ClientSize.Height);
                switch (key) {
                    case Keys.PageUp: scrollY -= page; break;
                    case Keys.PageDown: scrollY += page; break;
                    case Keys.Up: scrollY -= owner.S(36); break;
                    case Keys.Down: scrollY += owner.S(36); break;
                    case Keys.Home: scrollY = 0; break;
                    case Keys.End: scrollY = max; break;
                    default: return false;
                }
                scrollY = Math.Max(0, Math.Min(max, scrollY));
                Invalidate();
                return true;
            }

            protected override void OnMouseWheel(MouseEventArgs e) {
                EndSelection();
                base.OnMouseWheel(e);
                int maxScroll = Math.Max(0, totalHeight - Math.Max(1, ClientSize.Height));
                if (maxScroll == 0) return;
                int step = owner.S(58);
                int delta = (e.Delta / 120) * step;
                if (delta == 0) delta = Math.Sign(e.Delta) * step;
                scrollY = Math.Max(0, Math.Min(maxScroll, scrollY - delta));
                Invalidate();
            }

            protected override void OnMouseDown(MouseEventArgs e) {
                base.OnMouseDown(e);
                Focus();
                Rectangle thumb = ScrollThumbRect();
                if (e.Button == MouseButtons.Left && !thumb.IsEmpty && e.X >= thumb.Left - owner.S(4)) {
                    if (e.Y >= thumb.Top && e.Y <= thumb.Bottom) {
                        draggingThumb = true;
                        dragStartMouseY = e.Y;
                        dragStartScrollY = scrollY;
                        Capture = true;
                        return;
                    }
                    int viewH = Math.Max(1, ClientSize.Height);
                    int maxScroll = Math.Max(1, totalHeight - viewH);
                    double ratio = Math.Max(0.0, Math.Min(1.0, (double)(e.Y - owner.S(6) - thumb.Height / 2) / Math.Max(1, viewH - owner.S(20) - thumb.Height)));
                    scrollY = (int)Math.Round(ratio * maxScroll);
                    Invalidate();
                    return;
                }

                var hit = HitTestEntry(e.Location);
                if (hit == null) return;
                if (e.Button == MouseButtons.Right) {
                    owner.ShowEntryContextMenu(hit, PointToScreen(e.Location));
                } else if (e.Button == MouseButtons.Left) {
                    owner.ActivateEntry(hit, false);
                    if (!String.IsNullOrEmpty(hit.Missing) && CopyBounds(hit).Contains(e.Location))
                        owner.CopySafe(hit.Missing);
                    else StartSelection(hit, e.Location);
                }
            }

            protected override void OnMouseMove(MouseEventArgs e) {
                base.OnMouseMove(e);
                if (!draggingThumb) {
                    var hit = HitTestEntry(e.Location);
                    string text;
                    bool zh;
                    Cursor = hit != null && !String.IsNullOrEmpty(hit.Missing) && CopyBounds(hit).Contains(e.Location)
                        ? Cursors.Hand : hit != null && !TextBounds(hit, e.Location, out text, out zh).IsEmpty
                        ? Cursors.IBeam : Cursors.Default;
                    return;
                }
                int viewH = Math.Max(1, ClientSize.Height);
                Rectangle thumb = ScrollThumbRect();
                int trackSpan = Math.Max(1, viewH - owner.S(20) - thumb.Height);
                int maxScroll = Math.Max(0, totalHeight - viewH);
                int dy = e.Y - dragStartMouseY;
                scrollY = Math.Max(0, Math.Min(maxScroll, dragStartScrollY + (int)Math.Round((double)dy * maxScroll / trackSpan)));
                Invalidate();
            }

            protected override void OnMouseUp(MouseEventArgs e) {
                base.OnMouseUp(e);
                if (draggingThumb) {
                    draggingThumb = false;
                    Capture = false;
                }
            }

            protected override void OnMouseDoubleClick(MouseEventArgs e) {
                base.OnMouseDoubleClick(e);
                if (e.Button != MouseButtons.Left) return;
                var hit = HitTestEntry(e.Location);
                if (hit != null && e.Y < hit.TopY - scrollY + BodyTop) owner.ActivateEntry(hit, true);
            }

            protected override void OnPaint(PaintEventArgs e) {
                base.OnPaint(e);
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var p = owner.hudPalette ?? Palette.ScriptWindow(null);

                if (entries.Count == 0) DrawEmpty(g, p);
                bool allEpisodes = owner.SelectedEpisode == "全部集数";
                for (int index = FirstEntryAt(scrollY); index < entries.Count; index++) {
                    var entry = entries[index];
                    int y = entry.TopY - scrollY;
                    if (y > ClientSize.Height) break;
                    var card = new Rectangle(CardLeft, y, CardRight - CardLeft, entry.Height);
                    DrawCard(g, p, card, entry);
                    DrawHeading(g, p, card, entry, allEpisodes);
                    DrawBody(g, p, card, entry);
                }

                // Custom subtle scrollbar thumb
                Rectangle thumb = ScrollThumbRect();
                if (!thumb.IsEmpty) {
                    using (var trackPath = RoundedTrayMenu.Shape(new Rectangle(thumb.X, owner.S(6), thumb.Width, Math.Max(1, ClientSize.Height - owner.S(20))), thumb.Width / 2))
                    using (var trackBrush = new SolidBrush(Color.FromArgb(35, p.Line))) {
                        g.FillPath(trackBrush, trackPath);
                    }
                    using (var thumbPath = RoundedTrayMenu.Shape(thumb, thumb.Width / 2))
                    using (var thumbBrush = new SolidBrush(draggingThumb ? p.Accent : Color.FromArgb(135, p.Muted))) {
                        g.FillPath(thumbBrush, thumbPath);
                    }
                }

                DrawResizeGrip(g, p);
            }

            void DrawEmpty(Graphics g, Palette p) {
                const TextFormatFlags flags = SingleLine | TextFormatFlags.HorizontalCenter;
                if (!owner.HasScript) {
                    bool room = Height >= owner.S(130);
                    if (Height >= owner.S(76)) {
                        string prompt = owner.dropHint ? "松开鼠标导入剧本" : "选择或拖入剧本";
                        TextRenderer.DrawText(g, prompt, owner.titleFont,
                            new Rectangle(0, owner.btnImport.Top - owner.S(room ? 66 : 36), Width, owner.S(27)),
                            owner.dropHint ? p.AccentText : p.Text, flags);
                    }
                    if (room)
                        TextRenderer.DrawText(g, "支持 Word (.docx)、文本 (.txt) 和 Markdown (.md)", owner.smallFont,
                            new Rectangle(0, owner.btnImport.Top - owner.S(39), Width, owner.S(22)), p.Muted, flags);
                    return;
                }
                bool searching = !String.IsNullOrWhiteSpace(owner.searchBox.Text);
                string title = searching ? "没有匹配的台词" :
                    owner.onlyUnmatched ? "没有待复核的台词" : "本集还没有台词";
                string hint = searching ? "换个关键词，或按 Esc 清空搜索" :
                    owner.onlyUnmatched ? "关闭「待复核」即可查看全部台词" : "切换集数后再试";
                int h = owner.S(26), y = (Height - 2 * h) / 2;
                TextRenderer.DrawText(g, title, owner.speakerFont, new Rectangle(0, y, Width, h), p.Text, flags);
                TextRenderer.DrawText(g, hint, owner.smallFont, new Rectangle(0, y + h, Width, h), p.Muted, flags);
            }

            Color CardFill(PreviewEntry entry, Palette p) {
                if (entry.IsActive) return ModernUI.ColorLerp(p.Surface, p.Accent, .14f);
                if (entry.IsGap || entry.Review) return ModernUI.ColorLerp(p.Surface, Pending, .075f);
                return entry.Line.LineIndex == owner.selectedLineIndex ? ModernUI.ColorLerp(p.Surface, p.Line, .38f) : p.Surface;
            }

            void DrawCard(Graphics g, Palette p, Rectangle card, PreviewEntry entry) {
                bool selected = entry.Line.LineIndex == owner.selectedLineIndex;
                using (var path = RoundedTrayMenu.Shape(card, owner.S(9))) {
                    using (var fill = new SolidBrush(CardFill(entry, p))) g.FillPath(fill, path);
                    if (entry.IsActive || selected) {
                        using (var pen = new Pen(entry.IsActive ? p.Accent : p.Muted, UI.ScaleFor(owner)))
                            g.DrawPath(pen, path);
                    }
                }
                int left = card.Left + owner.S(4), width = BodyLeft(entry) - card.Left - owner.S(8);
                var rect = new Rectangle(left, card.Top + owner.S(7), width, owner.S(22));
                bool pending = entry.Review || entry.IsGap;
                Color ink = pending ? PendingInk : entry.IsVisited ? CheckedInk : p.Muted;
                const TextFormatFlags center = SingleLine | TextFormatFlags.HorizontalCenter;
                TextRenderer.DrawText(g, entry.EpisodeSeq.ToString("00"), owner.smallFont, rect,
                    entry.IsActive ? p.AccentText : ink, center);
                if (entry.IsVisited || pending) {
                    rect.Y = card.Top + BodyTop;
                    rect.Height = owner.S(18);
                    TextRenderer.DrawText(g, pending ? "!" : "✓", owner.speakerFont, rect, ink, center);
                }
            }

            void DrawHeading(Graphics g, Palette p, Rectangle card, PreviewEntry entry, bool allEpisodes) {
                int left = BodyLeft(entry) + owner.S(3), right = card.Right - owner.S(10);
                int y = card.Top + owner.S(7), h = owner.S(22), gap = owner.S(8);
                var line = entry.Line;
                string speaker = String.IsNullOrEmpty(line.Speaker) ? "旁白" : line.Speaker;
                string tag = String.IsNullOrEmpty(line.Tag) ? "开口" : line.Tag;
                string status = entry.IsGap ? "疑漏" : entry.Proof != null ? entry.Proof.Label : entry.IsVisited ? "已对" : "";
                if (entry.IsActive) status = status.Length == 0 ? "当前" : "当前 · " + status;
                if (allEpisodes && !String.IsNullOrEmpty(line.Ep))
                    status = status.Length == 0 ? line.Ep : status + " · " + line.Ep;
                if (status.Length > 0) {
                    var ink = entry.IsGap || entry.Review ? PendingInk : entry.IsActive ? p.AccentText :
                        entry.IsVisited ? CheckedInk : p.Muted;
                    int width = Math.Min((right - left) / 2, TextWidth(g, status, owner.smallFont) + owner.S(2));
                    TextRenderer.DrawText(g, status, owner.smallFont, new Rectangle(right - width, y, width, h),
                        ink, SingleLine | TextFormatFlags.Right);
                    right -= width + gap;
                }

                int tagWidth = Math.Min((right - left) / 2, TextWidth(g, tag, owner.smallFont) + owner.S(14));
                int speakerWidth = Math.Min(right - left - tagWidth - gap, TextWidth(g, speaker, owner.speakerFont) + owner.S(1));
                TextRenderer.DrawText(g, speaker, owner.speakerFont, new Rectangle(left, y, speakerWidth, h), p.Text, SingleLine);
                int tagH = owner.S(20);
                var badge = new Rectangle(left + speakerWidth + gap, y + (h - tagH) / 2, tagWidth, tagH);
                Color dot, fill, border, text;
                ScriptOverlayForm.TagVisualColors(tag, out dot, out fill, out border, out text);
                using (var path = RoundedTrayMenu.Shape(badge, owner.S(6)))
                using (var brush = new SolidBrush(fill)) g.FillPath(brush, path);
                badge.Inflate(-owner.S(4), 0);
                TextRenderer.DrawText(g, tag, owner.smallFont, badge, text, SingleLine | TextFormatFlags.HorizontalCenter);
            }

            void DrawBody(Graphics g, Palette p, Rectangle card, PreviewEntry entry) {
                int x = BodyLeft(entry), y = card.Top + BodyTop, width = BodyWidth(entry);
                if (entry.ZhHeight > 0) {
                    TextRenderer.DrawText(g, entry.Line.Zh, owner.bodyFont, new Rectangle(x, y, width, entry.ZhHeight), p.Text, WrapTextFlags);
                    y += entry.ZhHeight + RowGap;
                }
                if (entry.EnHeight > 0) {
                    TextRenderer.DrawText(g, entry.Line.En, owner.smallFont, new Rectangle(x, y, width, entry.EnHeight), p.SecondaryText, WrapTextFlags);
                    y += entry.EnHeight + RowGap;
                }
                if (entry.Review)
                    TextRenderer.DrawText(g, entry.Proof.Detail, owner.smallFont, new Rectangle(x, y, width, entry.DetailHeight), PendingInk, WrapTextFlags);
                if (String.IsNullOrEmpty(entry.Missing)) return;
                var button = CopyBounds(entry);
                using (var path = RoundedTrayMenu.Shape(button, owner.S(7)))
                using (var fill = new SolidBrush(Color.FromArgb(40, Pending))) g.FillPath(fill, path);
                TextRenderer.DrawText(g, "复制待补原文", owner.smallFont, button, PendingInk, SingleLine | TextFormatFlags.HorizontalCenter);
            }

            void DrawResizeGrip(Graphics g, Palette p) {
                using (var pen = new Pen(Color.FromArgb(120, p.Muted), Math.Max(1f, owner.S(1)))) {
                    int x2 = Width - owner.S(4), y2 = Height - owner.S(4);
                    g.DrawLine(pen, x2 - owner.S(8), y2, x2, y2 - owner.S(8));
                    g.DrawLine(pen, x2 - owner.S(4), y2, x2, y2 - owner.S(4));
                }
            }
        }
    }
}
