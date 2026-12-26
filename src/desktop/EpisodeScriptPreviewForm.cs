using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed class EpisodeScriptPreviewForm : Form {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, string lParam);

        const int EmSetCueBanner = 0x1501;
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

        readonly SoftButton btnLocate, btnPin, btnClose, btnAudit;
        readonly SoftComboBox epCombo;
        readonly RoundedInputFrame epFrame, searchFrame;
        readonly TextBox searchBox;
        readonly SoftButton btnClearSearch, btnFollow, btnBilingual, btnGapsOnly, btnClearVisited;
        readonly RoundedTrayMenu rowMenu = new RoundedTrayMenu();

        Palette sourcePalette;
        Palette hudPalette;
        ScriptDocument document;
        readonly List<PreviewEntry> allEntries = new List<PreviewEntry>();
        readonly Dictionary<string, List<PreviewEntry>> episodeEntries = new Dictionary<string, List<PreviewEntry>>(StringComparer.Ordinal);
        bool listDirty;
        int displayedVisited;
        internal int ReviewCount { get; private set; }
        bool suppressingEpisodeChange;
        bool autoSizing;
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

        int savedWidth = 500;
        int savedHeight = 660;
        Font uiSmallFont;
        float uiSmallFontScale = -1f;

        internal bool FollowMatch { get { return followMatch; } }
        internal bool ShowEnglish { get { return showEnglish; } }
        internal bool OnlyUnmatchedFilter { get { return onlyUnmatched; } }
        internal int FilteredCountForTest { get { return listPanel.Entries.Count; } }
        internal int GapCountForTest { get { return listPanel.GapCount; } }
        internal int VisitedCountForTest { get { return displayedVisited; } }
        internal int ActiveLineIndexForTest { get { return activeLineIndex; } }
        internal string SelectedEpisodeForTest { get { return SelectedEpisode; } }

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
            Font = new Font("Microsoft YaHei UI", 10f);

            headerPanel = new HeaderStripPanel(this) { Dock = DockStyle.Top };
            btnLocate = new SoftButton { Text = "定位", Icon = Icons.Screen, Margin = Padding.Empty };
            tip.SetToolTip(btnLocate, "滚动定位到当前字幕命中的台词");
            btnLocate.Click += (s, e) => ScrollToActiveLine(true);

            btnPin = new SoftButton { Text = "置顶", Icon = Icons.Check, Margin = Padding.Empty };
            tip.SetToolTip(btnPin, "切换全集预览窗口置顶显示");
            btnPin.Click += (s, e) => SetPinTopMost(!topMost);

            btnClose = new SoftButton { Text = "", Icon = Icons.Clear, Danger = true, Ghost = true, Margin = Padding.Empty };
            tip.SetToolTip(btnClose, "关闭全集预览窗");
            btnClose.Click += (s, e) => HidePreview();
            headerPanel.Controls.AddRange(new Control[] { btnLocate, btnPin, btnClose });

            controlsPanel = new ControlsStripPanel(this) { Dock = DockStyle.Top };
            epCombo = (SoftComboBox)UI.Combo(120, "全部集数");
            epCombo.Margin = Padding.Empty;
            epCombo.SelectedIndexChanged += (s, e) => OnEpisodeChanged();
            epFrame = new RoundedInputFrame(epCombo) { Margin = Padding.Empty };

            searchBox = UI.Text(180);
            searchBox.Margin = Padding.Empty;
            searchBox.TextChanged += (s, e) => {
                btnClearSearch.Visible = !String.IsNullOrEmpty(searchBox.Text);
                LayoutTopControls();
                RebuildList(false);
            };
            searchFrame = new RoundedInputFrame(searchBox) { Margin = Padding.Empty };

            btnClearSearch = new SoftButton { Text = "", Icon = Icons.Clear, Ghost = true, Visible = false, Margin = Padding.Empty };
            tip.SetToolTip(btnClearSearch, "清空搜索关键词");
            btnClearSearch.Click += (s, e) => searchBox.Text = "";

            btnAudit=new SoftButton{Text="核对本集",Primary=true,Margin=Padding.Empty};
            btnAudit.Click+=(s,e)=>{if(AuditEpisode!=null)AuditEpisode(SelectedEpisode);};
            tip.SetToolTip(btnAudit,"核对所选集数与当前字幕轨的文字");

            btnFollow = new SoftButton { Text = "跟随当前", Margin = Padding.Empty };
            tip.SetToolTip(btnFollow, "字幕命中台词时自动滚动到该句位置");
            btnFollow.Click += (s, e) => SetFollowMatch(!followMatch);

            btnBilingual = new SoftButton { Text = "中英对照", Margin = Padding.Empty };
            tip.SetToolTip(btnBilingual, "在列表中同时显示英文原文，便于检查多句/漏句");
            btnBilingual.Click += (s, e) => SetShowEnglish(!showEnglish);

            btnGapsOnly = new SoftButton { Text = "待复核", Margin = Padding.Empty };
            tip.SetToolTip(btnGapsOnly, "查看疑错、分段未核完、疑漏和未对台词，保留当前行");
            btnGapsOnly.Click += (s, e) => SetOnlyUnmatched(!onlyUnmatched);

            btnClearVisited = new SoftButton { Text = "清空已对", Margin = Padding.Empty };
            tip.SetToolTip(btnClearVisited, "清空本轮已对到的 ✓ 标记并重新检测疑漏行");
            btnClearVisited.Click += (s, e) => ClearVisitedMarks();

            controlsPanel.Controls.AddRange(new Control[] {
                epFrame, searchFrame, btnClearSearch, btnAudit, btnFollow, btnBilingual, btnGapsOnly, btnClearVisited
            });

            bannerPanel = new LiveBannerPanel(this) { Dock = DockStyle.Top };
            bannerPanel.Click += (s, e) => ScrollToActiveLine(true);

            listPanel = new PreviewListPanel(this) { Dock = DockStyle.Fill };

            Controls.Add(listPanel);
            Controls.Add(bannerPanel);
            Controls.Add(controlsPanel);
            Controls.Add(headerPanel);

            AttachDragHandlers(headerPanel);
            AttachDragHandlers(controlsPanel);
            LoadPreferences();
            Style(palette ?? Palette.Find("浅樱粉"));
            ApplyMinimumSize();
            ApplyGeometryFromPreferences();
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
            ApplyMinimumSize();
            try { SendMessage(searchBox.Handle, EmSetCueBanner, IntPtr.Zero, "搜索台词或说话人…"); } catch { }
            TopMost = topMost;
            LayoutTopControls();
        }

        protected override void OnShown(EventArgs e) {
            base.OnShown(e);
            RestoreSavedLocation();
            EnsureVisibleOnAnyMonitor();
            listPanel.Focus();
            listPanel.Invalidate();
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
            } else if (m.Msg == WmExitSizeMove && !autoSizing) {
                savedWidth = Math.Max(MinimumSize.Width, Width);
                savedHeight = Math.Max(MinimumSize.Height, Height);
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
            if (clientPt.X < corner && clientPt.Y < topEdge + 3) return 13;
            if (clientPt.X >= ClientSize.Width - corner && clientPt.Y < topEdge + 3) return 14;
            if (left) return 10;
            if (right) return 11;
            if (top) return 12;
            if (bottom) return 15;
            return 0;
        }

        float ScaleFactor { get { return Math.Max(1f, (IsHandleCreated ? DeviceDpi : 96) / 96f); } }
        int S(int px) { return Math.Max(1, (int)Math.Round(px * ScaleFactor)); }

        void ApplyMinimumSize() {
            MinimumSize = new Size(S(420), S(380));
            MaximumSize = new Size(S(1400), S(1200));
        }

        static Palette CreateHudPalette(Palette theme) {
            Palette baseTheme = theme ?? Palette.Find("浅樱粉");
            return new Palette(
                baseTheme.Name,
                "#181B23",
                "#232734",
                "#F3F5FA",
                "#98A2B5",
                "#363D4E",
                ColorTranslator.ToHtml(baseTheme.Accent),
                ColorTranslator.ToHtml(ModernUI.ColorLerp(ColorTranslator.FromHtml("#232734"), baseTheme.Accent, 0.28f)));
        }

        internal void Style(Palette palette) {
            sourcePalette = palette ?? Palette.Find("浅樱粉");
            hudPalette = CreateHudPalette(sourcePalette);
            BackColor = hudPalette.Background;
            ForeColor = hudPalette.Text;
            headerPanel.BackColor = hudPalette.Background;
            controlsPanel.BackColor = hudPalette.Background;
            bannerPanel.BackColor = hudPalette.Surface;
            listPanel.EndSelection();
            listPanel.BackColor = hudPalette.Background;
            hudPalette.Apply(headerPanel);
            hudPalette.Apply(controlsPanel);
            rowMenu.ApplyTheme(hudPalette);
            SyncToggleVisuals();
            headerPanel.Invalidate();
            bannerPanel.Invalidate();
            listPanel.Invalidate();
            Invalidate();
        }

        void SyncToggleVisuals() {
            btnPin.Primary = topMost;
            btnFollow.Primary = followMatch;
            btnBilingual.Primary = showEnglish;
            btnGapsOnly.Primary = onlyUnmatched;
            btnPin.Invalidate();
            btnFollow.Invalidate();
            btnBilingual.Invalidate();
            btnGapsOnly.Invalidate();
        }

        void LayoutTopControls() {
            int w = Math.Max(S(400), ClientSize.Width);
            int padX = S(12);

            if (uiSmallFont == null || Math.Abs(uiSmallFontScale - ScaleFactor) > 0.01f) {
                var old = uiSmallFont;
                uiSmallFont = new Font(Font.FontFamily, 9f);
                uiSmallFontScale = ScaleFactor;
                btnLocate.Font = uiSmallFont;
                btnAudit.Font = uiSmallFont;
                btnPin.Font = uiSmallFont;
                epCombo.Font = uiSmallFont;
                searchBox.Font = uiSmallFont;
                btnFollow.Font = uiSmallFont;
                btnBilingual.Font = uiSmallFont;
                btnGapsOnly.Font = uiSmallFont;
                btnClearVisited.Font = uiSmallFont;
                if (old != null) old.Dispose();
            }

            headerPanel.Height = S(42);
            int hy = S(7), hh = S(28);
            btnClose.SetBounds(w - padX - S(28), hy, S(28), hh);
            btnPin.SetBounds(btnClose.Left - S(6) - S(76), hy, S(76), hh);
            btnLocate.SetBounds(btnPin.Left - S(6) - S(76), hy, S(76), hh);

            controlsPanel.Height = S(76);
            int r1y = S(4), rh = S(28);
            int epW = Math.Max(S(96), Math.Min(S(142), w / 3));
            epFrame.SetBounds(padX, r1y, epW, rh);
            int clearW = btnClearSearch.Visible ? S(28) + S(4) : 0;
            int searchX = epFrame.Right + S(6);
            btnAudit.SetBounds(w-padX-S(84),r1y,S(84),rh);
            int searchW = Math.Max(S(90), btnAudit.Left-S(6)-searchX-clearW);
            searchFrame.SetBounds(searchX, r1y, searchW, rh);
            if (btnClearSearch.Visible) {
                btnClearSearch.SetBounds(searchFrame.Right + S(4), r1y, S(28), rh);
            }

            int r2y = S(39), gap = S(6);
            int availW = w - padX * 2 - gap * 3;
            int btnW = Math.Max(S(78), availW / 4);
            int x = padX;
            btnFollow.SetBounds(x, r2y, btnW, rh); x += btnW + gap;
            btnBilingual.SetBounds(x, r2y, btnW, rh); x += btnW + gap;
            btnGapsOnly.SetBounds(x, r2y, btnW, rh); x += btnW + gap;
            btnClearVisited.SetBounds(x, r2y, Math.Max(S(74), w - padX - x), rh);

            bannerPanel.Height = S(28);
            headerPanel.Invalidate();
            bannerPanel.Invalidate();
        }

        protected override void OnResize(EventArgs e) {
            base.OnResize(e);
            if (Width < 80 || Height < 80) return;
            LayoutTopControls();
            int radius = S(12);
            using (var shape = RoundedTrayMenu.Shape(new Rectangle(0, 0, Width, Height), radius)) {
                var old = Region;
                Region = new Region(shape);
                if (old != null) old.Dispose();
            }
            if (!autoSizing && Width >= MinimumSize.Width && Height >= MinimumSize.Height) {
                savedWidth = Width;
                savedHeight = Height;
            }
            listPanel.RemeasureAndClamp();
            Invalidate();
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e) {
            base.OnDpiChanged(e);
            ApplyMinimumSize();
            LayoutTopControls();
            listPanel.RemeasureAndClamp();
        }

        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            var p = hudPalette ?? CreateHudPalette(Palette.Find("浅樱粉"));
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int radius = S(12);
            Color borderCol = ModernUI.ColorLerp(p.Line, p.Accent, 0.36f);
            using (var path = RoundedTrayMenu.Shape(new Rectangle(0, 0, Width - 1, Height - 1), radius))
            using (var pen = new Pen(borderCol, 1.2f)) {
                e.Graphics.DrawPath(pen, path);
            }
        }

        void LoadPreferences() {
            followMatch = preferences.ScriptPreviewFollowMatch;
            showEnglish = preferences.ScriptPreviewShowEnglish;
            topMost = preferences.ScriptPreviewTopMost;
            savedWidth = preferences.ScriptPreviewWinW >= S(420) ? Math.Min(S(1400), preferences.ScriptPreviewWinW) : S(500);
            savedHeight = preferences.ScriptPreviewWinH >= S(380) ? Math.Min(S(1200), preferences.ScriptPreviewWinH) : S(660);
        }

        void ApplyGeometryFromPreferences() {
            autoSizing = true;
            try {
                Size = new Size(Math.Max(MinimumSize.Width, savedWidth), Math.Max(MinimumSize.Height, savedHeight));
            } finally {
                autoSizing = false;
            }
        }

        void RestoreSavedLocation() {
            if (preferences.ScriptPreviewHasPos) {
                Location = new Point(preferences.ScriptPreviewWinX, preferences.ScriptPreviewWinY);
            } else {
                var area = Screen.PrimaryScreen.WorkingArea;
                Location = new Point(area.Right - Width - S(36), area.Top + S(72));
            }
        }

        void EnsureVisibleOnAnyMonitor() {
            Rectangle bounds = Bounds;
            foreach (var screen in Screen.AllScreens) {
                Rectangle inter = Rectangle.Intersect(screen.WorkingArea, bounds);
                if (inter.Width >= Math.Min(Width, S(120)) && inter.Height >= Math.Min(Height, S(80))) return;
            }
            var target = Screen.FromPoint(new Point(Left + Width / 2, Top + Height / 2)).WorkingArea;
            int x = Math.Max(target.Left, Math.Min(Location.X, target.Right - Width));
            int y = Math.Max(target.Top, Math.Min(Location.Y, target.Bottom - Height));
            Location = new Point(x, y);
        }

        void SaveGeometry() {
            preferences.ScriptPreviewHasPos = true;
            preferences.ScriptPreviewWinX = Location.X;
            preferences.ScriptPreviewWinY = Location.Y;
            preferences.ScriptPreviewWinW = savedWidth;
            preferences.ScriptPreviewWinH = savedHeight;
            SavePreferencesQuietly();
        }

        void SavePreferencesQuietly() {
            try { preferences.Save(); } catch { }
        }

        internal void ShowPreview(Rectangle? anchorNear = null) {
            if (!preferences.ScriptPreviewHasPos && anchorNear.HasValue && !anchorNear.Value.IsEmpty) {
                var area = Screen.FromRectangle(anchorNear.Value).WorkingArea;
                int x = anchorNear.Value.Left - Width - S(14);
                if (x < area.Left) x = Math.Min(area.Right - Width, anchorNear.Value.Right + S(14));
                int y = Math.Max(area.Top + S(12), Math.Min(area.Bottom - Height - S(12), anchorNear.Value.Bottom - Height));
                Location = new Point(x, y);
            }
            if (!Visible) {
                Show();
                WindowNative.SetWindowPos(Handle, topMost ? new IntPtr(-1) : IntPtr.Zero, Left, Top, Width, Height, WindowNative.KeepFocus);
            } else {
                WindowNative.SetWindowPos(Handle, topMost ? new IntPtr(-1) : IntPtr.Zero, Left, Top, Width, Height, WindowNative.KeepFocus);
            }
            EnsureVisibleOnAnyMonitor();
            if (listDirty) RebuildList(followMatch);
            else listPanel.RemeasureAndClamp();
            if (followMatch && activeLineIndex >= 0) ScrollToActiveLine(false);
            if (onVisibilityChanged != null) onVisibilityChanged();
        }

        internal void HidePreview() {
            if (Visible && IsHandleCreated) SaveGeometry();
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
            RebuildList(false);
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
            RebuildList(false);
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
                RebuildList(false);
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
        internal Action<string> AuditEpisode;
        internal void ApplyMonitorStatus(ScriptOcrStatus status) {
            if (IsDisposed || status == null) return;
            lastStatus = status;
            if(status.Native && (status.Match==null||status.Match.Line==null)){
                activeLineIndex=-1;
                if(onlyUnmatched)RebuildList(false);
                else {RefreshMarks();listPanel.Invalidate();}
            }
            if (status.State == ScriptWatchState.Matched && status.Match != null && status.Match.Line != null) {
                int nextIdx = status.Match.Line.LineIndex;
                bool changed = false;
                if (!status.ManualAnchor && nextIdx >= 0 && nextIdx < allEntries.Count &&
                    ReferenceEquals(allEntries[nextIdx].Line, status.Match.Line)) {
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

        string SelectedEpisode {
            get { return epCombo.SelectedIndex >= 0 ? Convert.ToString(epCombo.SelectedItem) : "全部集数"; }
        }

        void OnEpisodeChanged() {
            if (suppressingEpisodeChange) return;
            RebuildList(false);
        }

        void ScrollToActiveLine(bool allowResetFilter) {
            if (activeLineIndex < 0) return;
            if (listPanel.ScrollToLineIndex(activeLineIndex)) return;
            if (allowResetFilter && (onlyUnmatched || !String.IsNullOrWhiteSpace(searchBox.Text))) {
                onlyUnmatched = false;
                SyncToggleVisuals();
                searchBox.Text = "";
                RebuildList(true);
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
        }

        void RebuildList(bool scrollToActive) {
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
            listPanel.SetEntries(built, selected.Count, scrollToActive ? activeLineIndex : -1);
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
            if (selection.Length > 0)
                rowMenu.Items.Add("复制选中文字", null, (s, e) => CopySafe(selection));
            string missing = entry.Missing;
            if (!String.IsNullOrEmpty(missing))
                rowMenu.Items.Add("复制待补原文", null, (s, e) => CopySafe(missing));
            if(AuditEpisode!=null)rowMenu.Items.Add("一键核对本集 · 字幕文字",null,(s,e)=>AuditEpisode(entry.Line.Ep));
            rowMenu.Items.Add("从本行继续匹配（设为当前锚点）", null, (s, e) => ActivateEntry(entry, true));
            rowMenu.Items.Add(entry.IsVisited && !entry.Review ? "取消「已对 ✓」标记" : "手动标记为「已对 ✓」", null, (s, e) => ToggleVisitedEntry(entry));
            rowMenu.Items.Add(new ToolStripSeparator());
            if (!String.IsNullOrEmpty(entry.Line.Zh)) {
                rowMenu.Items.Add("复制中文台词", null, (s, e) => CopySafe(entry.Line.Zh));
            }
            if (!String.IsNullOrEmpty(entry.Line.En)) {
                rowMenu.Items.Add("复制英文台词", null, (s, e) => CopySafe(entry.Line.En));
            }
            if (!String.IsNullOrEmpty(entry.Line.Zh) && !String.IsNullOrEmpty(entry.Line.En)) {
                rowMenu.Items.Add("复制中英双语", null, (s, e) => CopySafe(entry.Line.Zh + Environment.NewLine + entry.Line.En));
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
                if (uiSmallFont != null) { uiSmallFont.Dispose(); uiSmallFont = null; }
            }
            base.Dispose(disposing);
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
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var p = owner.hudPalette ?? CreateHudPalette(Palette.Find("浅樱粉"));
                int padX = owner.S(12);
                int maxRight = owner.btnLocate.Left - owner.S(8);
                int total = owner.document == null ? 0 : owner.listPanel.TotalEpisodeLines;
                int shown = owner.listPanel.Entries.Count;
                int gaps = owner.listPanel.GapCount;

                string title = "全集台词预览";
                string summary = owner.document == null || owner.document.Lines.Count == 0
                    ? "未载入剧本"
                    : (owner.SelectedEpisode + " · " + (shown == total ? total + "句" : shown + "/" + total + "句") +
                       (owner.displayedVisited > 0 ? " · 已对" + owner.displayedVisited : ""));
                using (var tf = new Font(owner.Font.FontFamily, 10.5f, FontStyle.Bold))
                using (var sf = new Font(owner.Font.FontFamily, 8.5f)) {
                    Size tSz = TextRenderer.MeasureText(g, title, tf, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                    TextRenderer.DrawText(g, title, tf, new Rectangle(padX, 0, Math.Min(tSz.Width + 4, Math.Max(40, maxRight - padX)), Height), p.Text, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

                    int left = padX + tSz.Width + owner.S(8);
                    int gapBadgeW = 0;
                    if (gaps + owner.ReviewCount > 0 && maxRight - left > owner.S(90)) {
                        string gText = (owner.ReviewCount > 0 ? "待核 " + owner.ReviewCount : "") +
                            (gaps > 0 ? " 疑漏 " + gaps : "");
                        Size gSz = TextRenderer.MeasureText(g, gText, sf, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                        gapBadgeW = gSz.Width + owner.S(12);
                        int bh = owner.S(20);
                        Rectangle brect = new Rectangle(maxRight - gapBadgeW, (Height - bh) / 2, gapBadgeW, bh);
                        using (var path = RoundedTrayMenu.Shape(brect, bh / 2))
                        using (var br = new SolidBrush(Color.FromArgb(48, 245, 158, 11)))
                        using (var pen = new Pen(Color.FromArgb(165, 245, 158, 11), 1f)) {
                            g.FillPath(br, path);
                            g.DrawPath(pen, path);
                        }
                        TextRenderer.DrawText(g, gText, sf, brect, Color.FromArgb(253, 218, 120), TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                        gapBadgeW += owner.S(6);
                    }
                    int sumW = Math.Max(0, maxRight - gapBadgeW - left);
                    if (sumW > owner.S(36)) {
                        TextRenderer.DrawText(g, summary, sf, new Rectangle(left, 0, sumW, Height), p.Muted, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                    }
                }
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
                var p = owner.hudPalette ?? CreateHudPalette(Palette.Find("浅樱粉"));
                using (var topPen = new Pen(Color.FromArgb(90, p.Line), 1f)) {
                    g.DrawLine(topPen, 0, 0, Width, 0);
                    g.DrawLine(topPen, 0, Height - 1, Width, Height - 1);
                }

                int padX = owner.S(12);
                int dotSz = owner.S(7);
                Color dotCol = p.Muted;
                Color textCol = p.Muted;
                string text = "点「待复核」查看疑错、分段、疑漏和未对台词";

                var st = owner.lastStatus;
                if (st != null && st.State == ScriptWatchState.Unmatched && !String.IsNullOrWhiteSpace(st.OcrText)) {
                    dotCol = Color.FromArgb(245, 158, 11);
                    textCol = Color.FromArgb(253, 218, 120);
                    text = "未匹配（可能多出一句）：" + CaptionLayout.Normalize(st.OcrText).Replace("\n"," / ");
                } else if (st != null && st.State == ScriptWatchState.Matched && st.Match != null && st.Match.Line != null) {
                    dotCol = p.Accent;
                    textCol = p.Text;
                    var ln = st.Match.Line;
                    string preview = !String.IsNullOrEmpty(ln.Zh) ? ln.Zh : ln.En;
                    text = "当前命中：" + (String.IsNullOrEmpty(ln.Speaker) ? "旁白" : ln.Speaker) + " [" + ln.Tag + "] " + preview;
                }

                if(st!=null && st.Layout!=null)text=st.Layout.Summary+"　"+text;
                using (var db = new SolidBrush(dotCol)) g.FillEllipse(db, padX, (Height - dotSz) / 2, dotSz, dotSz);
                using (var f = new Font(owner.Font.FontFamily, 8.5f)) {
                    Rectangle rect = new Rectangle(padX + dotSz + owner.S(7), 0, Math.Max(40, Width - padX * 2 - dotSz - owner.S(7)), Height);
                    TextRenderer.DrawText(g, text, f, rect, textCol, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                }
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
            Font readerFont;
            [DllImport("user32.dll", EntryPoint = "SendMessageW")]
            static extern IntPtr SendMouse(IntPtr hwnd, int msg, IntPtr buttons, IntPtr point);

            internal void EndSelection() {
                reader.Hide();
                reading = null;
            }

            protected override void Dispose(bool disposing) {
                if (disposing && readerFont != null) { readerFont.Dispose(); readerFont = null; }
                base.Dispose(disposing);
            }

            Rectangle CopyBounds(PreviewEntry entry) {
                return new Rectangle(owner.S(46), entry.TopY - scrollY + entry.Height - owner.S(32), owner.S(108), owner.S(24));
            }

            Rectangle TextBounds(PreviewEntry entry, Point pt, out string text, out bool zh) {
                int y = entry.TopY - scrollY + owner.S(7) + owner.S(22) + owner.S(3);
                int left = owner.S(46), width = ClientSize.Width - owner.S(20) - owner.S(12) - owner.S(46);
                for (int i = 0; i < 2; i++) {
                    int h = i == 0 ? entry.ZhHeight : entry.EnHeight;
                    if (h == 0) continue;
                    var bounds = new Rectangle(left, y, width, h + owner.S(3));
                    if (bounds.Contains(pt)) {
                        zh = i == 0;
                        text = zh ? entry.Line.Zh : entry.Line.En;
                        return bounds;
                    }
                    y += h + owner.S(4);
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
                reader.BackColor = entry.IsActive ? ModernUI.ColorLerp(palette.Surface, palette.Accent, 0.20f)
                    : entry.IsGap ? ModernUI.ColorLerp(palette.Surface, Color.FromArgb(245, 158, 11), 0.10f)
                    : ModernUI.ColorLerp(palette.Surface, palette.Line, 0.30f);
                reader.ForeColor = zh ? Color.FromArgb(236, 242, 249) : Color.FromArgb(166, 192, 224);
                var old = readerFont;
                reader.Font = readerFont = new Font(owner.Font.FontFamily, zh ? 10f : 9f);
                if (old != null) old.Dispose();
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

            internal void SetEntries(List<PreviewEntry> next, int total, int scrollTargetLineIndex) {
                entries.Clear();
                entries.AddRange(next);
                totalEpisodeLines = total;
                RemeasureAndClamp();
                if (scrollTargetLineIndex >= 0) ScrollToLineIndex(scrollTargetLineIndex);
                Invalidate();
            }

            internal void RemeasureAndClamp() {
                EndSelection();
                if (!owner.Visible || owner.listDirty) return;
                int listW = Math.Max(owner.S(200), ClientSize.Width);
                int scrollTrackW = owner.S(12);
                int cardPadX = owner.S(10);
                int textLeft = cardPadX + owner.S(36);
                int textW = Math.Max(owner.S(100), listW - scrollTrackW - cardPadX * 2 - textLeft);

                using (var g = CreateGraphics())
                using (var zhFont = new Font(owner.Font.FontFamily, 10f))
                using (var enFont = new Font(owner.Font.FontFamily, 9f)) {
                    int y = owner.S(6), spacing = owner.S(5), dpi = owner.DeviceDpi;
                    int headerH = owner.S(24), top = owner.S(8), bottom = owner.S(10), minimum = owner.S(16), bilingualGap = owner.S(4);
                    Size proposed = new Size(textW, Int32.MaxValue);
                    foreach (var entry in entries) {
                        entry.TopY = y;
                        if (entry.LayoutWidth == textW && entry.LayoutDpi == dpi && entry.LayoutEnglish == owner.showEnglish) {
                            y += entry.Height + spacing;
                            continue;
                        }
                        var line = entry.Line;
                        entry.ZhHeight = String.IsNullOrEmpty(line.Zh)
                            ? 0
                            : TextRenderer.MeasureText(g, line.Zh, zhFont, proposed, WrapTextFlags).Height;
                        entry.EnHeight = (owner.showEnglish && !String.IsNullOrEmpty(line.En))
                            ? TextRenderer.MeasureText(g, line.En, enFont, proposed, WrapTextFlags).Height
                            : 0;
                        int gap = (entry.ZhHeight > 0 && entry.EnHeight > 0) ? bilingualGap : 0;
                        entry.DetailHeight = entry.Review ? TextRenderer.MeasureText(g, entry.Proof.Detail, enFont, proposed, WrapTextFlags).Height : 0;
                        int bodyH = entry.ZhHeight + gap + entry.EnHeight + (entry.Review ? bilingualGap + entry.DetailHeight : 0);
                        entry.Height = top + headerH + Math.Max(minimum, bodyH) + bottom + (String.IsNullOrEmpty(entry.Missing) ? 0 : owner.S(30));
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
                int trackH = Math.Max(20, viewH - owner.S(12));
                int thumbH = Math.Max(owner.S(28), (int)Math.Round((double)viewH * trackH / totalHeight));
                int maxScroll = Math.Max(1, totalHeight - viewH);
                int thumbTop = owner.S(6) + (int)Math.Round((double)scrollY * (trackH - thumbH) / maxScroll);
                int barW = Math.Max(5, owner.S(6));
                return new Rectangle(ClientSize.Width - barW - owner.S(4), thumbTop, barW, thumbH);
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
                    double ratio = Math.Max(0.0, Math.Min(1.0, (double)(e.Y - thumb.Height / 2) / Math.Max(1, viewH - thumb.Height)));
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
                int trackSpan = Math.Max(1, viewH - owner.S(12) - thumb.Height);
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
                if (hit != null && e.Y < hit.TopY - scrollY + owner.S(32)) owner.ActivateEntry(hit, true);
            }

            protected override void OnPaint(PaintEventArgs e) {
                base.OnPaint(e);
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var p = owner.hudPalette ?? CreateHudPalette(Palette.Find("浅樱粉"));

                if (entries.Count == 0) {
                    string emptyMsg = owner.document == null || owner.document.Lines.Count == 0
                        ? "请先在悬浮窗导入或自动匹配剧本"
                        : "当前筛选条件下没有可显示的台词";
                    using (var ef = new Font(owner.Font.FontFamily, 10f)) {
                        TextRenderer.DrawText(g, emptyMsg, ef, ClientRectangle, p.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
                    }
                    DrawResizeGrip(g, p);
                    return;
                }

                int viewH = ClientSize.Height;
                int padX = owner.S(10);
                int scrollTrackW = owner.S(12);
                int cardW = Math.Max(owner.S(120), ClientSize.Width - padX * 2 - scrollTrackW);
                int innerLeft = padX + owner.S(36);
                int textW = Math.Max(owner.S(100), cardW - owner.S(46));

                using (var numFont = new Font(owner.Font.FontFamily, 8.5f, FontStyle.Bold))
                using (var spFont = new Font(owner.Font.FontFamily, 10f, FontStyle.Bold))
                using (var badgeFont = new Font(owner.Font.FontFamily, 8f, FontStyle.Bold))
                using (var zhFont = new Font(owner.Font.FontFamily, 10f))
                using (var enFont = new Font(owner.Font.FontFamily, 9f)) {
                    for (int index = FirstEntryAt(scrollY); index < entries.Count; index++) {
                        var entry = entries[index];
                        int y = entry.TopY - scrollY;
                        if (y > viewH) break;

                        bool isSelected = entry.Line.LineIndex == owner.selectedLineIndex;
                        Rectangle cardRect = new Rectangle(padX, y, cardW, entry.Height);
                        Color cardFill = entry.IsActive
                            ? ModernUI.ColorLerp(p.Surface, p.Accent, 0.20f)
                            : entry.IsGap
                                ? ModernUI.ColorLerp(p.Surface, Color.FromArgb(245, 158, 11), 0.10f)
                                : isSelected
                                    ? ModernUI.ColorLerp(p.Surface, p.Line, 0.30f)
                                    : p.Surface;
                        Color cardBorder = entry.IsActive
                            ? p.Accent
                            : entry.IsGap
                                ? Color.FromArgb(140, 245, 158, 11)
                                : isSelected
                                    ? ModernUI.ColorLerp(p.Line, p.Accent, 0.45f)
                                    : Color.FromArgb(95, p.Line);

                        using (var cardPath = RoundedTrayMenu.Shape(cardRect, owner.S(8))) {
                            using (var br = new SolidBrush(cardFill)) g.FillPath(br, cardPath);
                            using (var pen = new Pen(cardBorder, entry.IsActive ? 1.5f : 1f)) g.DrawPath(pen, cardPath);
                        }

                        // Ordinal + visited / gap indicator column
                        string seqText = "#" + entry.EpisodeSeq;
                        Rectangle numRect = new Rectangle(padX + owner.S(6), y + owner.S(8), owner.S(28), owner.S(18));
                        Color numCol = entry.Review ? Color.FromArgb(253, 218, 120) : entry.IsActive ? p.Accent : (entry.IsVisited ? Color.FromArgb(74, 222, 128) : (entry.IsGap ? Color.FromArgb(253, 218, 120) : p.Muted));
                        TextRenderer.DrawText(g, seqText, numFont, numRect, numCol, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

                        if (entry.IsVisited || entry.IsGap) {
                            string markText = entry.IsVisited && !entry.Review ? "✓" : "!";
                            Color markCol = entry.IsVisited && !entry.Review ? Color.FromArgb(74, 222, 128) : Color.FromArgb(251, 191, 36);
                            Rectangle markRect = new Rectangle(padX + owner.S(6), numRect.Bottom + owner.S(2), owner.S(24), owner.S(18));
                            TextRenderer.DrawText(g, markText, spFont, markRect, markCol, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                        }

                        // Header line inside card: Speaker + Status badge + optional Ep / Gap pill
                        int headY = y + owner.S(7);
                        int headH = owner.S(22);
                        string speaker = String.IsNullOrEmpty(entry.Line.Speaker) ? "旁白" : entry.Line.Speaker;
                        string tag = String.IsNullOrEmpty(entry.Line.Tag) ? "开口" : entry.Line.Tag;

                        string stateBadge = entry.IsActive ? "当前" : (entry.IsGap ? "疑漏" : (owner.SelectedEpisode == "全部集数" ? entry.Line.Ep : ""));
                        if (entry.Proof != null) stateBadge = (stateBadge.Length > 0 ? stateBadge + " · " : "") + entry.Proof.Label;
                        int rightPillW = 0;
                        if (!String.IsNullOrEmpty(stateBadge)) {
                            Size sbSz = TextRenderer.MeasureText(g, stateBadge, badgeFont, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                            rightPillW = sbSz.Width + owner.S(12);
                            Rectangle rPill = new Rectangle(cardRect.Right - owner.S(8) - rightPillW, headY + owner.S(2), rightPillW, owner.S(18));
                            Color rFill = entry.IsActive ? Color.FromArgb(60, p.Accent) : (entry.IsGap ? Color.FromArgb(52, 245, 158, 11) : Color.FromArgb(70, p.Line));
                            Color rFg = entry.IsActive ? Color.FromArgb(255, 220, 228) : (entry.IsGap ? Color.FromArgb(253, 218, 120) : p.Muted);
                            if (entry.Review) {
                                rFg = Color.FromArgb(253, 218, 120);
                                rFill = Color.FromArgb(52, 245, 158, 11);
                            }
                            using (var rp = RoundedTrayMenu.Shape(rPill, owner.S(9)))
                            using (var rb = new SolidBrush(rFill)) g.FillPath(rb, rp);
                            TextRenderer.DrawText(g, stateBadge, badgeFont, rPill, rFg, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                            rightPillW += owner.S(6);
                        }

                        Size tSz = TextRenderer.MeasureText(g, tag, badgeFont, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                        int dotSz = owner.S(6);
                        int tagW = owner.S(7) + dotSz + owner.S(4) + tSz.Width + owner.S(8);
                        int maxSpW = Math.Max(owner.S(36), cardRect.Right - owner.S(10) - rightPillW - innerLeft - tagW - owner.S(8));
                        Size spSz = TextRenderer.MeasureText(g, speaker, spFont, new Size(maxSpW, headH), TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                        int spW = Math.Min(maxSpW, spSz.Width + 2);
                        TextRenderer.DrawText(g, speaker, spFont, new Rectangle(innerLeft, headY, spW, headH), Color.FromArgb(246, 248, 252), TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

                        int tagH = owner.S(19);
                        Rectangle tagRect = new Rectangle(innerLeft + spW + owner.S(7), headY + (headH - tagH) / 2, tagW, tagH);
                        Color dot, fill, border, bText;
                        ScriptOverlayForm.TagVisualColors(tag, out dot, out fill, out border, out bText);
                        using (var tp = RoundedTrayMenu.Shape(tagRect, tagH / 2)) {
                            using (var br = new SolidBrush(fill)) g.FillPath(br, tp);
                            using (var pen = new Pen(border, 1f)) g.DrawPath(pen, tp);
                        }
                        using (var db = new SolidBrush(dot)) g.FillEllipse(db, tagRect.X + owner.S(6), tagRect.Y + (tagH - dotSz) / 2, dotSz, dotSz);
                        TextRenderer.DrawText(g, tag, badgeFont, new Rectangle(tagRect.X + owner.S(6) + dotSz + owner.S(4), tagRect.Y, tagW - owner.S(12) - dotSz, tagH), bText, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

                        int ty = headY + headH + owner.S(3);
                        if (entry.ZhHeight > 0) {
                            TextRenderer.DrawText(g, entry.Line.Zh, zhFont, new Rectangle(innerLeft, ty, textW, entry.ZhHeight + 2), Color.FromArgb(236, 242, 249), WrapTextFlags);
                            ty += entry.ZhHeight + owner.S(4);
                        }
                        if (entry.EnHeight > 0) {
                            TextRenderer.DrawText(g, entry.Line.En, enFont, new Rectangle(innerLeft, ty, textW, entry.EnHeight + 2), Color.FromArgb(166, 192, 224), WrapTextFlags);
                            ty += entry.EnHeight + owner.S(4);
                        }
                        if (!String.IsNullOrEmpty(entry.Missing)) {
                            var button = CopyBounds(entry);
                            using (var path = RoundedTrayMenu.Shape(button, owner.S(8)))
                            using (var buttonFill = new SolidBrush(Color.FromArgb(50, 245, 158, 11))) g.FillPath(buttonFill, path);
                            TextRenderer.DrawText(g, "复制待补原文", enFont, button, Color.FromArgb(253, 218, 120),
                                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine);
                        }
                        if (entry.Review) {
                            TextRenderer.DrawText(g, entry.Proof.Detail, enFont, new Rectangle(innerLeft, ty, textW, entry.DetailHeight + 2), Color.FromArgb(253, 218, 120), WrapTextFlags);
                        }
                    }
                }

                // Custom subtle scrollbar thumb
                Rectangle thumb = ScrollThumbRect();
                if (!thumb.IsEmpty) {
                    using (var trackPath = RoundedTrayMenu.Shape(new Rectangle(thumb.X, owner.S(6), thumb.Width, Math.Max(12, ClientSize.Height - owner.S(12))), thumb.Width / 2))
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
