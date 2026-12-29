using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed class ScriptHotkeyHost : NativeWindow, IDisposable {
        const int HotkeyId = 0x5851;
        [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
        [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr hwnd, int id);

        readonly Action onPressed;
        bool registered;
        bool disposed;

        internal ScriptHotkeyHost(Action onPressed) {
            this.onPressed = onPressed;
            CreateHandle(new CreateParams { Caption = "Xiaolu Script Overlay Hotkey", Parent = new IntPtr(-3) });
        }

        internal bool Registered { get { return registered; } }

        internal bool RegisterAltL() {
            Unregister();
            // MOD_ALT = 0x0001, MOD_NOREPEAT = 0x4000
            registered = RegisterHotKey(Handle, HotkeyId, 0x4001u, (uint)Keys.L);
            return registered;
        }

        internal void Unregister() {
            if (registered && Handle != IntPtr.Zero) {
                UnregisterHotKey(Handle, HotkeyId);
            }
            registered = false;
        }

        protected override void WndProc(ref Message m) {
            if (m.Msg == 0x0312 && m.WParam.ToInt32() == HotkeyId) {
                if (onPressed != null) onPressed();
                return;
            }
            base.WndProc(ref m);
        }

        public void Dispose() {
            if (disposed) return;
            disposed = true;
            Unregister();
            if (Handle != IntPtr.Zero) DestroyHandle();
        }
    }

    internal sealed partial class ScriptOverlayForm : Form {
        [DllImport("user32.dll")] static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);
        [DllImport("user32.dll", ExactSpelling = true)] static extern int GetWindowLongW(IntPtr hwnd, int index);
        [DllImport("user32.dll", ExactSpelling = true)] static extern int SetWindowLongW(IntPtr hwnd, int index, int value);

        const int GwlExStyle = -20;
        const int WsExTransparent = 0x00000020;
        const int WsExToolWindow = 0x00000080;
        const int WsExLayered = 0x00080000;
        const int WmNcHitTest = 0x0084;
        const int WmEnterSizeMove = 0x0231;
        const int WmExitSizeMove = 0x0232;

        readonly Settings preferences;
        readonly bool excludeFromCapture;
        readonly bool offlineLayout;
        readonly Action onVisibilityChanged;
        readonly Action onRestoreMain;
        readonly Func<Task> onRequestAutoMatch;
        readonly Func<string> getCurrentProjectName;
        readonly Func<string> getCurrentTimelineName;
        readonly Action<string, string, bool> onScriptSelection;
        readonly ScriptOcrMonitor monitor;
        readonly ScriptHotkeyHost hotkeyHost;
        readonly ToolTip tip = new ToolTip { AutoPopDelay = 12000, InitialDelay = 300, ReshowDelay = 100 };

        readonly HudTopBar topBar;
        readonly SoftButton btnImport, btnRegion, btnLock, btnAudit, btnPreview, btnAutoMatch, btnMore, btnClose;
        readonly SoftComboBox epCombo;
        readonly RoundedInputFrame epFrame;
        EpisodeScriptPreviewForm previewForm;
        readonly HudBodyPanel bodyPanel;

        Palette sourcePalette;
        Palette hudPalette;
        ScriptDocument scriptDoc;
        Rectangle savedRegion;
        int ocrModel = 6;
        int opacityPercent = 90;
        int fontSizeMode = 1; // 0=小(10.5), 1=标准(12), 2=大(14)
        bool showOcrPreview;
        bool autoEpisodeByTimeline = true;
        bool bilingualMode;
        bool focusMode;
        bool hideFromCapture;
        string lastTimelineSynced = "";
        bool clickThrough;
        bool paused;
        bool dragDropHover;
        bool suppressingEpisodeSave;
        bool pickingRegion;
        bool hotkeyAvailable;
        bool autoSizing;
        int customWidth;
        int focusWidth;
        int userExpandedHeight = 0;
        int resizeStartWidth;
        int resizeStartHeight;

        bool dragging;
        Point dragCursorStart;
        Point dragWindowStart;
        Font barFont;
        float barFontScale = -1f;

        ScriptOcrStatus currentStatus = new ScriptOcrStatus {
            State = ScriptWatchState.MissingScript,
            Message = "请导入 / 拖入 .docx 剧本，或点击右侧自动匹配"
        };

        internal bool ClickThrough { get { return clickThrough; } }
        internal bool Paused { get { return paused; } }
        internal bool BilingualDisplay { get { return bilingualMode; } }
        internal bool FocusMode { get { return focusMode; } }
        internal bool HideFromCapture { get { return hideFromCapture; } }
        internal EpisodeScriptPreviewForm PreviewWindow { get { return EnsurePreviewForm(); } }
        internal int VisibleTopBarControlCountForTest {
            get {
                int c = 0;
                foreach (Control ctl in topBar.Controls) if (ctl.Visible) c++;
                return c;
            }
        }
        internal int OcrModel { get { return ocrModel; } }
        internal ScriptDocument Document { get { return scriptDoc; } }
        internal Rectangle CaptureRegion { get { return savedRegion; } }
        internal bool TranslationVisible {
            get {
                if (currentStatus == null ||
                    currentStatus.State != ScriptWatchState.Matched ||
                    currentStatus.Match == null ||
                    currentStatus.Match.Line == null) return false;
                var line = currentStatus.Match.Line;
                bool hasZh = !String.IsNullOrEmpty(line.Zh);
                bool hasEn = !String.IsNullOrEmpty(line.En);
                if (bilingualMode || currentStatus.Native) return hasZh || hasEn;
                return currentStatus.Match.Mode == ScriptMatchMode.EnglishWithZh && hasZh;
            }
        }

        internal ScriptOverlayForm(
            Settings prefs,
            Palette palette,
            Icon icon,
            bool excludeCapture = true,
            Action onVisibilityChanged = null,
            Action onRestoreMain = null,
            Func<Task> onRequestAutoMatch = null,
            Func<string> getCurrentProjectName = null,
            Action<string, string, bool> onScriptSelection = null,
            Func<string> getCurrentTimelineName = null,
            bool restoreLastScript = true,
            bool offlineLayout = false) {
            preferences = prefs;
            this.offlineLayout = offlineLayout;
            excludeFromCapture = excludeCapture;
            this.onVisibilityChanged = onVisibilityChanged;
            this.onRestoreMain = onRestoreMain;
            this.onRequestAutoMatch = onRequestAutoMatch;
            this.getCurrentProjectName = getCurrentProjectName;
            this.onScriptSelection = onScriptSelection;
            this.getCurrentTimelineName = getCurrentTimelineName;

            Text = "达芬奇剧本对照悬浮窗";
            Icon = icon;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = !offlineLayout;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            AllowDrop = true;
            Font = new Font("Microsoft YaHei UI", 10f);

            topBar = new HudTopBar(this) { Dock = DockStyle.Top, Padding = Padding.Empty, Margin = Padding.Empty };
            btnImport = new SoftButton { Text = "导入剧本", Primary = true, Margin = Padding.Empty };
            btnImport.AccessibleName = "导入剧本";
            tip.SetToolTip(btnImport, "选择或拖入 .docx、.txt、.md 剧本");
            btnImport.Click += (s, e) => ImportUserScript();

            epCombo = (SoftComboBox)UI.Combo(98, "全部集数");
            epCombo.AccessibleName = "选择集数";
            epCombo.Margin = Padding.Empty;
            tip.SetToolTip(epCombo, "筛选当前集数（默认随达芬奇当前时间线自动切换）");
            epCombo.SelectedIndexChanged += (s, e) => OnEpisodeChanged();
            epFrame = new RoundedInputFrame(epCombo) { Margin = Padding.Empty, ManualHeight = true };

            btnRegion = new SoftButton { Text = "框选字幕", Margin = Padding.Empty };
            btnRegion.AccessibleName = "框选字幕区";
            tip.SetToolTip(btnRegion, "框选达芬奇预览画面中的字幕区域（支持多显示器）");
            btnRegion.Click += (s, e) => PickSubtitleRegion();

            btnLock = new SoftButton { Text = "穿透", Margin = Padding.Empty };
            btnLock.AccessibleName = "切换鼠标穿透";
            btnLock.Click += (s, e) => SetClickThrough(!clickThrough);

            btnAutoMatch = new SoftButton { Text = "", Icon = Icons.Refresh, Ghost = true, Margin = Padding.Empty };
            btnAutoMatch.AccessibleName = "自动匹配当前项目剧本";
            tip.SetToolTip(btnAutoMatch, "按当前达芬奇项目名称自动扫描并匹配剧本");
            btnAutoMatch.Click += async (s, e) => await TriggerAutoMatchAsync();

            btnAudit = new SoftButton { Text = "核对本集", AccessibleName = "核对本集字幕", Margin = Padding.Empty };
            tip.SetToolTip(btnAudit,"读取当前字幕轨，核对本集字幕文字");
            btnAudit.Click += (s, e) => ReviewSelectedEpisode();

            btnPreview = new SoftButton { Text = "全集", Margin = Padding.Empty };
            btnPreview.AccessibleName = "全集台词预览";
            btnPreview.Click += (s, e) => TogglePreviewWindow();

            btnMore = new SoftButton { Text = "", Icon = Icons.Settings, Ghost = true, Margin = Padding.Empty };
            btnMore.AccessibleName = "悬浮窗设置";
            tip.SetToolTip(btnMore, "切换字幕来源、专注模式或显示设置");
            btnMore.Click += (s, e) => {
                if (moreMenu.Visible) moreMenu.Close();
                else moreMenu.Show(btnMore, new Point(0, btnMore.Height), ToolStripDropDownDirection.BelowRight);
            };

            btnClose = new SoftButton { Text = "", Icon = Icons.Clear, Danger = true, Ghost = true, Margin = Padding.Empty };
            btnClose.AccessibleName = "关闭悬浮窗";
            tip.SetToolTip(btnClose, "关闭剧本对照悬浮窗");
            btnClose.Click += (s, e) => HideOverlay();

            topBar.Controls.AddRange(new Control[] { btnImport, epFrame, btnAutoMatch, btnRegion, btnLock, btnPreview, btnAudit, btnMore, btnClose });

            btnImport.TabIndex = 0;
            epFrame.TabIndex = 1;
            btnAutoMatch.TabIndex = 2;
            bodyPanel = new HudBodyPanel(this) { Dock = DockStyle.Fill, AllowDrop = true };
            Controls.Add(bodyPanel);
            Controls.Add(topBar);

            BuildMoreMenu();
            AttachDragHandlers(topBar);
            AttachDragHandlers(bodyPanel);

            DragEnter += OnScriptDragEnter;
            DragLeave += OnScriptDragLeave;
            DragDrop += OnScriptDragDrop;
            bodyPanel.DragEnter += OnScriptDragEnter;
            bodyPanel.DragLeave += OnScriptDragLeave;
            bodyPanel.DragDrop += OnScriptDragDrop;
            topBar.DragEnter += OnScriptDragEnter;
            topBar.DragLeave += OnScriptDragLeave;
            topBar.DragDrop += OnScriptDragDrop;

            monitor = new ScriptOcrMonitor(status => {
                if (IsDisposed || !IsHandleCreated) return;
                try { BeginInvoke((Action)(() => {
                    if (!IsDisposed && WatchingScript && monitor.IsCurrent(status)) ApplyMonitorStatus(status);
                })); } catch (InvalidOperationException) { }
            });

            if (!offlineLayout) {
                hotkeyHost = new ScriptHotkeyHost(() => {
                    if (!IsDisposed && Visible) SetClickThrough(!clickThrough);
                });
            }

            Style(palette ?? Palette.Find("浅樱粉"));
            LoadFromPreferences(restoreLastScript && !offlineLayout);
            ApplyMinimumSize();
            LayoutTopBar();
            UpdateWindowSizeAndPosition(false);
        }

        protected override CreateParams CreateParams {
            get {
                var cp = base.CreateParams;
                cp.ExStyle |= WsExToolWindow | WsExLayered;
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e) {
            base.OnHandleCreated(e);
            ApplyMinimumSize();
            LayoutTopBar();
            UpdateWindowSizeAndPosition(false);
            ApplyCaptureVisibility();
            ApplyClickThroughStyle();
        }

        void ApplyCaptureVisibility() {
            if (!IsHandleCreated) return;
            if (!excludeFromCapture) {
                try { SetWindowDisplayAffinity(Handle, 0x00u); } catch { }
                return;
            }
            try { SetWindowDisplayAffinity(Handle, hideFromCapture ? 0x11u : 0x00u); } catch { }
        }

        protected override void OnShown(EventArgs e) {
            base.OnShown(e);
            RestoreSavedLocation();
            EnsureVisibleOnAnyMonitor();
        }

        protected override void OnVisibleChanged(EventArgs e) {
            base.OnVisibleChanged(e);
            if (Visible) {
                hotkeyAvailable = hotkeyHost != null && hotkeyHost.RegisterAltL();
                UpdateLockButtonVisual();
                PushMonitorConfig();
            } else {
                if (hotkeyHost != null) hotkeyHost.Unregister();
                if (clickThrough) SetClickThrough(false);
                monitor.Stop();
                ResetSource();
            }
            if (onVisibilityChanged != null) onVisibilityChanged();
        }

        protected override void WndProc(ref Message m) {
            if (m.Msg == WmNcHitTest) {
                if (clickThrough) {
                    m.Result = new IntPtr(-1); // HTTRANSPARENT
                    return;
                }
                int hit = HitTestResizeBorder(PointToClient(CursorPositionFromLParam(m.LParam)));
                if (hit != 0) {
                    m.Result = new IntPtr(hit);
                    return;
                }
            } else if (m.Msg == WmEnterSizeMove && !autoSizing) {
                sizingByUser = true;
                resizeStartWidth = Width;
                resizeStartHeight = Height;
            } else if (m.Msg == WmExitSizeMove && !autoSizing) {
                sizingByUser = false;
                bool widthChanged = Width != resizeStartWidth;
                if (Math.Abs(Height - resizeStartHeight) > S(3) && TranslationVisible) {
                    userExpandedHeight = Height;
                } else if (widthChanged) userExpandedHeight = 0;
                if (widthChanged || Height != resizeStartHeight) UpdateWindowSizeAndPosition(true);
                EnsureVisibleOnAnyMonitor();
                SaveWindowGeometry();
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

            if (clientPt.X >= ClientSize.Width - corner && clientPt.Y >= ClientSize.Height - corner) return 17; // HTBOTTOMRIGHT
            if (clientPt.X < corner && clientPt.Y >= ClientSize.Height - corner) return 16; // HTBOTTOMLEFT
            if (clientPt.X < corner && clientPt.Y < topEdge + 3) return 13; // HTTOPLEFT
            if (clientPt.X >= ClientSize.Width - corner && clientPt.Y < topEdge + 3) return 14; // HTTOPRIGHT
            if (left) return 10; // HTLEFT
            if (right) return 11; // HTRIGHT
            if (top) return 12; // HTTOP
            if (bottom) return 15; // HTBOTTOM
            return 0;
        }

        protected override void OnFormClosing(FormClosingEventArgs e) {
            if (e.CloseReason == CloseReason.UserClosing) {
                e.Cancel = true;
                HideOverlay();
                return;
            }
            base.OnFormClosing(e);
        }

        internal void Style(Palette palette) {
            sourcePalette = palette ?? Palette.Find("浅樱粉");
            hudPalette = Palette.ScriptWindow(sourcePalette);
            BackColor = hudPalette.Background;
            ForeColor = hudPalette.Text;
            topBar.BackColor = hudPalette.Background;
            bodyPanel.BackColor = hudPalette.Background;
            hudPalette.Apply(topBar);
            moreMenu.ApplyTheme(hudPalette);
            if (auditChoices != null) auditChoices.ApplyTheme(hudPalette);
            if (previewForm != null && !previewForm.IsDisposed) previewForm.Style(sourcePalette);
            if (ReaderExists) readerForm.Style(sourcePalette);
            if(auditWindow!=null&&!auditWindow.IsDisposed){
                sourcePalette.Apply(auditWindow);((ThemedForm)auditWindow).ApplyWindowTheme(sourcePalette);
            }
            UpdateLockButtonVisual();
            SyncPreviewButtonVisual();
            bodyPanel.Invalidate();
            Invalidate();
        }

        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            var p = hudPalette ?? Palette.ScriptWindow(Palette.Find("浅樱粉"));
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int radius = S(12);
            Color borderCol = dragDropHover || clickThrough ? p.Accent : ModernUI.ColorLerp(p.Line, p.Accent, 0.36f);
            using (var path = RoundedTrayMenu.Shape(new Rectangle(0, 0, Width - 1, Height - 1), radius))
            using (var pen = new Pen(borderCol, dragDropHover ? 2f : 1.2f)) {
                e.Graphics.DrawPath(pen, path);
            }
        }

        void LoadFromPreferences(bool restoreLastScript) {
            ocrModel = preferences.ScriptOverlayOcrModel == 5 ? 5 : 6;
            opacityPercent = Math.Max(70, Math.Min(95, preferences.ScriptOverlayOpacity));
            fontSizeMode = Math.Max(0, Math.Min(2, preferences.ScriptOverlayFontMode));
            showOcrPreview = preferences.ScriptOverlayShowOcr;
            autoEpisodeByTimeline = preferences.ScriptOverlayAutoEpisode;
            bilingualMode = preferences.ScriptOverlayBilingualMode;
            focusMode = preferences.ScriptOverlayFocusMode;
            hideFromCapture = excludeFromCapture && preferences.ScriptOverlayExcludeCapture;
            EnsureBarFont();
            // Older builds persisted physical geometry without a DPI tag. Keep
            // custom widths intact, including 628px windows on 200% displays.
            customWidth = preferences.ScriptOverlayWinW > 0
                ? Math.Max(S(304), Math.Min(S(1600), preferences.ScriptOverlayWinW)) : S(DefaultOverlayWidth);
            focusWidth = preferences.ScriptOverlayFocusW > 0
                ? Math.Max(S(220), Math.Min(S(1600), preferences.ScriptOverlayFocusW)) : S(DefaultFocusWidth);
            if (preferences.ScriptOverlayWinH > CompactWindowHeight() + S(12)) {
                userExpandedHeight = Math.Min(S(760), preferences.ScriptOverlayWinH);
            }
            ApplyOpacity();

            if (preferences.ScriptOverlayRegionW >= 16 && preferences.ScriptOverlayRegionH >= 16) {
                var loaded = new Rectangle(
                    preferences.ScriptOverlayRegionX,
                    preferences.ScriptOverlayRegionY,
                    preferences.ScriptOverlayRegionW,
                    preferences.ScriptOverlayRegionH);
                var clamped = ScreenRegionPicker.ClampToMonitors(loaded);
                if (!clamped.IsEmpty) savedRegion = clamped;
            }

            if (restoreLastScript && !String.IsNullOrWhiteSpace(preferences.ScriptOverlayFile) && File.Exists(preferences.ScriptOverlayFile)) {
                try {
                    LoadScriptFile(preferences.ScriptOverlayFile, preferences.ScriptOverlayEpisode, false);
                } catch {
                    // Keep HUD usable even if old file became unreadable.
                }
            }
        }

        void RestoreSavedLocation() {
            if (preferences.ScriptOverlayHasPos) {
                Location = new Point(preferences.ScriptOverlayWinX, preferences.ScriptOverlayWinY);
            } else {
                var area = Screen.PrimaryScreen.WorkingArea;
                Location = new Point(area.Right - Width - S(32), area.Bottom - Height - S(72));
            }
        }

        void ResetGeometryToDefault() {
            preferences.ScriptOverlayHasPos = false;
            preferences.ScriptOverlayWinW = 0;
            preferences.ScriptOverlayFocusW = 0;
            preferences.ScriptOverlayWinH = 0;
            customWidth = S(DefaultOverlayWidth);
            focusWidth = S(DefaultFocusWidth);
            userExpandedHeight = 0;
            SavePreferencesQuietly();
            ApplyMinimumSize();
            UpdateWindowSizeAndPosition(false);
            var area = Screen.FromPoint(new Point(Left + Width / 2, Top + Height / 2)).WorkingArea;
            Location = new Point(area.Right - Width - S(32), area.Bottom - Height - S(72));
            EnsureVisibleOnAnyMonitor();
        }

        void SaveWindowGeometry() {
            preferences.ScriptOverlayHasPos = true;
            preferences.ScriptOverlayWinX = Location.X;
            preferences.ScriptOverlayWinY = Location.Y;
            preferences.ScriptOverlayWinW = customWidth;
            preferences.ScriptOverlayFocusW = focusWidth;
            preferences.ScriptOverlayWinH = userExpandedHeight;
            SavePreferencesQuietly();
        }

        void SavePreferencesQuietly() {
            try { preferences.Save(); } catch { }
        }

        void ApplyOpacity() {
            double baseAlpha = Math.Max(0.65, Math.Min(0.98, opacityPercent / 100.0));
            Opacity = clickThrough ? Math.Max(0.55, baseAlpha - 0.10) : baseAlpha;
        }

        internal void SetOpacityPercent(int pct) {
            opacityPercent = Math.Max(70, Math.Min(95, pct));
            preferences.ScriptOverlayOpacity = opacityPercent;
            SavePreferencesQuietly();
            ApplyOpacity();
        }

        internal void SetFontSizeMode(int mode) {
            fontSizeMode = Math.Max(0, Math.Min(2, mode));
            preferences.ScriptOverlayFontMode = fontSizeMode;
            SavePreferencesQuietly();
            UpdateWindowSizeAndPosition(true);
            bodyPanel.Invalidate();
        }

        internal void SetBilingualMode(bool enabled) {
            if (bilingualMode == enabled) return;
            bilingualMode = enabled;
            preferences.ScriptOverlayBilingualMode = bilingualMode;
            userExpandedHeight = 0;
            SavePreferencesQuietly();
            UpdateWindowSizeAndPosition(true);
            bodyPanel.Invalidate();
        }

        internal void SetFocusMode(bool enabled) {
            if (focusMode == enabled) return;
            focusMode = enabled;
            preferences.ScriptOverlayFocusMode = focusMode;
            preferences.ScriptOverlayWinW = customWidth;
            preferences.ScriptOverlayFocusW = focusWidth;
            userExpandedHeight = 0;
            SavePreferencesQuietly();
            if (epCombo.IsHandleCreated && epCombo.DroppedDown) epCombo.DroppedDown = false;
            // Change the child handles and the layered window's size in one
            // layout pass, then repaint the newly exposed surface immediately.
            SuspendLayout();
            try {
                ApplyMinimumSize();
                UpdateWindowSizeAndPosition(true);
                LayoutTopBar();
            } finally { ResumeLayout(true); }
            if (Visible) Refresh();
        }

        void ToggleShowOcrPreview() {
            showOcrPreview = !showOcrPreview;
            preferences.ScriptOverlayShowOcr = showOcrPreview;
            userExpandedHeight = 0;
            SavePreferencesQuietly();
            UpdateWindowSizeAndPosition(true);
            bodyPanel.Invalidate();
        }

        void ToggleHideFromCapture() {
            if (!excludeFromCapture) return;
            hideFromCapture = !hideFromCapture;
            preferences.ScriptOverlayExcludeCapture = hideFromCapture;
            SavePreferencesQuietly();
            ApplyCaptureVisibility();
        }

        void ToggleAutoEpisodeByTimeline() {
            autoEpisodeByTimeline = !autoEpisodeByTimeline;
            preferences.ScriptOverlayAutoEpisode = autoEpisodeByTimeline;
            SavePreferencesQuietly();
            if (autoEpisodeByTimeline && getCurrentTimelineName != null) {
                SyncEpisodeFromTimeline(getCurrentTimelineName(), true);
            }
        }

        static string ShortLabel(string text, int maxChars) {
            if (String.IsNullOrEmpty(text)) return "";
            string s = text.Trim();
            return s.Length > maxChars ? s.Substring(0, maxChars) + "…" : s;
        }

        internal bool SyncEpisodeFromTimeline(string timelineName, bool force = false) {
            string nextTl = timelineName ?? "";
            if (!force && String.Equals(nextTl, lastTimelineSynced, StringComparison.Ordinal)) return false;
            lastTimelineSynced = nextTl;
            if (!autoEpisodeByTimeline || scriptDoc == null || scriptDoc.Paragraphs.Count == 0 || epCombo.IsDisposed) return false;

            int epNum;
            string epLabel;
            if (!ScriptParser.TryExtractEpisodeFromTimelineName(nextTl, out epNum, out epLabel)) return false;

            int targetIdx = epCombo.Items.IndexOf(epLabel);
            if (targetIdx < 0) return false;

            if (epCombo.SelectedIndex != targetIdx) {
                suppressingEpisodeSave = true;
                try {
                    epCombo.SelectedIndex = targetIdx;
                } finally {
                    suppressingEpisodeSave = false;
                }
                preferences.ScriptOverlayEpisode = SelectedEpisode;
                if (onScriptSelection != null && !String.IsNullOrEmpty(scriptDoc.FilePath)) {
                    onScriptSelection(scriptDoc.FilePath, SelectedEpisode, false);
                }
                SavePreferencesQuietly();
                if (previewForm != null && !previewForm.IsDisposed) {
                    previewForm.SyncEpisode(SelectedEpisode);
                }
                if (ReaderExists) readerForm.SetLiveEpisode(SelectedEpisode);
                ApplyMonitorStatus(new ScriptOcrStatus {
                    State = savedRegion.Width >= 16 ? ScriptWatchState.WaitingSubtitle : ScriptWatchState.MissingRegion,
                    Message = savedRegion.Width >= 16
                        ? "时间线「" + ShortLabel(nextTl, 12) + "」→ 自动切至 " + epLabel + " · 等待字幕…"
                        : "时间线「" + ShortLabel(nextTl, 12) + "」→ 自动切至 " + epLabel + " · 请点击「框选字幕」"
                });
                PushMonitorConfig();
            }
            return true;
        }

        internal void SetOcrModel(int model) {
            ocrModel = model == 5 ? 5 : 6;
            preferences.ScriptOverlayOcrModel = ocrModel;
            SavePreferencesQuietly();
            PushMonitorConfig();
            bodyPanel.Invalidate();
        }

        void TogglePaused() {
            paused = !paused;
            PushMonitorConfig();
        }

        internal void SetClickThrough(bool enabled) {
            if (clickThrough == enabled) return;
            clickThrough = enabled;
            ApplyClickThroughStyle();
            ApplyOpacity();
            UpdateLockButtonVisual();
            UpdateWindowSizeAndPosition(true);
            bodyPanel.Invalidate();
            Invalidate();
            if (onVisibilityChanged != null) onVisibilityChanged();
        }

        void ApplyClickThroughStyle() {
            if (!IsHandleCreated) return;
            int style = GetWindowLongW(Handle, GwlExStyle);
            style |= WsExLayered | WsExToolWindow;
            if (clickThrough) style |= WsExTransparent;
            else style &= ~WsExTransparent;
            SetWindowLongW(Handle, GwlExStyle, style);
            WindowNative.SetWindowPos(Handle, TopMost ? new IntPtr(-1) : IntPtr.Zero, 0, 0, 0, 0, 0x0020u | 0x0001u | 0x0002u | 0x0010u | 0x0200u);
        }

        void UpdateLockButtonVisual() {
            tip.SetToolTip(btnLock, hotkeyAvailable
                ? "点击或按 Alt+L 切换鼠标穿透" : "开启后可从工具箱托盘菜单取消鼠标穿透");
            btnLock.Active = clickThrough;
            btnLock.Text = clickThrough ? "已穿透" : "穿透";
            topBar.Invalidate();
        }

        internal void ShowOverlay() {
            if (!Visible) Show();
            EnsureVisibleOnAnyMonitor();
            if (TopMost) WindowNative.SetWindowPos(Handle, new IntPtr(-1), Left, Top, Width, Height, WindowNative.KeepFocus);
            if (onVisibilityChanged != null) onVisibilityChanged();
        }

        internal void RecoverOnScreen(Screen screen) {
            if (hideFromCapture) ToggleHideFromCapture();
            if (clickThrough) SetClickThrough(false);
            var area = screen.WorkingArea;
            Location = new Point(Math.Max(area.Left, area.Right - Width - S(32)),
                                 Math.Max(area.Top, area.Top + (area.Height - Height) / 2));
            EnsureVisibleOnAnyMonitor();
            SaveWindowGeometry();
        }

        internal void HideOverlay() {
            if (Visible && IsHandleCreated) SaveWindowGeometry();
            if (clickThrough) SetClickThrough(false);
            Hide();
            if (onVisibilityChanged != null) onVisibilityChanged();
        }

        async Task TriggerAutoMatchAsync() {
            if (!btnAutoMatch.Enabled || IsDisposed) return;
            btnAutoMatch.Enabled = false;
            try {
                if (onRequestAutoMatch != null) await onRequestAutoMatch();
                else await MatchLocalScriptAsync();
            } catch (Exception error) {
                if (!IsDisposed) ApplyMonitorStatus(new ScriptOcrStatus { State = ScriptWatchState.Error, Message = error.Message });
            } finally {
                if (!IsDisposed) btnAutoMatch.Enabled = true;
            }
        }

        async Task MatchLocalScriptAsync() {
            string proj = getCurrentProjectName != null ? getCurrentProjectName() : "";
            if (String.IsNullOrWhiteSpace(proj)) {
                ApplyMonitorStatus(new ScriptOcrStatus { State = ScriptWatchState.MissingScript, Message = "请先连接达芬奇项目，或直接拖入 .docx 剧本" });
                return;
            }
            var roots = ScriptAutoMatcher.BuildSearchRoots(preferences);
            var matched = await Task.Run(() => ScriptAutoMatcher.FindAndParseBest(proj, roots));
            if (IsDisposed) return;
            if (matched == null) {
                ApplyMonitorStatus(new ScriptOcrStatus { State = ScriptWatchState.MissingScript, Message = "未在本地目录找到「" + proj + "」对应剧本" });
                return;
            }
            LoadParsedDocument(matched.Document, null, true, false);
        }

        async void ConfigureScriptSearchDirs() {
            try {
                string start = String.IsNullOrWhiteSpace(preferences.ScriptSearchDirs)
                    ? preferences.XingJiangProjectsRoot
                    : preferences.ScriptSearchDirs.Split(';')[0];
                string folder = await PathPicker.ChooseFolderAsync(this, "选择剧本存放根目录（用于按项目名自动扫描）", start, preferences.LastDirectory);
                if (String.IsNullOrWhiteSpace(folder)) return;
                var existing = (preferences.ScriptSearchDirs ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries).ToList();
                if (!existing.Any(x => String.Equals(x, folder, StringComparison.OrdinalIgnoreCase))) {
                    existing.Insert(0, folder);
                }
                preferences.ScriptSearchDirs = String.Join(";", existing);
                SavePreferencesQuietly();
                await TriggerAutoMatchAsync();
            } catch (Exception error) {
                ApplyMonitorStatus(new ScriptOcrStatus { State = ScriptWatchState.Error, Message = error.Message });
            }
        }

        void ImportUserScript(Form owner = null, string path = null) {
            var target = owner ?? this;
            if (target.IsDisposed || target.Disposing) return;
            try {
                if (path == null) {
                    string start = !String.IsNullOrEmpty(preferences.ScriptOverlayFile)
                        ? Path.GetDirectoryName(preferences.ScriptOverlayFile)
                        : (!String.IsNullOrEmpty(preferences.XingJiangProjectsRoot) ? preferences.XingJiangProjectsRoot : preferences.LastDirectory);
                    path = PathPicker.ChooseFile(target, "导入剧本文件", "剧本文件 (*.docx;*.txt;*.md)|*.docx;*.txt;*.md|Word 剧本 (*.docx)|*.docx|文本剧本 (*.txt;*.md)|*.txt;*.md", start);
                }
                if (path == null || target.IsDisposed || IsDisposed) return;
                LoadScriptFile(path, allowReaderText: target == readerForm);
            } catch (Exception error) {
                if (target.IsDisposed || IsDisposed) return;
                if (target != this) UI.ShowInfo(target, sourcePalette, "导入剧本失败", error.Message);
                else ApplyMonitorStatus(new ScriptOcrStatus { State = ScriptWatchState.Error, Message = "导入失败：" + error.Message });
            }
        }

        internal void LoadScriptFile(string path, string preferredEpisode = null, bool persist = true, bool manualPick = true, bool allowReaderText = false) {
            ScriptDocument doc = ScriptParser.ParseFile(path);
            // Reject an accidental empty import before replacing the project binding or review marks.
            if (manualPick && doc.Lines.Count == 0 && !(allowReaderText && doc.Paragraphs.Count > 0))
                throw new InvalidDataException("没有找到有效台词。请检查剧本中的说话人和台词格式。");
            LoadParsedDocument(doc, preferredEpisode, persist, manualPick);
        }

        internal void ClearProjectScript() {
            lastTimelineSynced = "";
            LoadParsedDocument(null, "", false, false);
        }

        internal void LoadParsedDocument(ScriptDocument doc, string preferredEpisode = null, bool persist = true, bool manualPick = true) {
            suppressingEpisodeSave = true;
            string tlEpHint = "";
            try {
                if (moreMenu.Visible) moreMenu.Close();
                if (auditChoices != null) auditChoices.Close();
                epMenuRoot.DropDownItems.Clear();
                if (epCombo.IsHandleCreated && epCombo.DroppedDown) epCombo.DroppedDown = false;
                scriptDoc = doc ?? new ScriptDocument();
                btnImport.Primary = scriptDoc.Lines.Count == 0;
                btnAudit.Primary = !btnImport.Primary;
                epCombo.Items.Clear();
                epCombo.Items.Add("全部集数");
                foreach (string ep in scriptDoc.Episodes) {
                    if (!String.IsNullOrEmpty(ep) && !epCombo.Items.Contains(ep)) epCombo.Items.Add(ep);
                }
                string want = preferredEpisode ?? preferences.ScriptOverlayEpisode;
                string tlNow = getCurrentTimelineName != null ? getCurrentTimelineName() : "";
                if (autoEpisodeByTimeline && !String.IsNullOrWhiteSpace(tlNow)) {
                    int tlEpNum;
                    string tlEpLabel;
                    if (ScriptParser.TryExtractEpisodeFromTimelineName(tlNow, out tlEpNum, out tlEpLabel) && epCombo.Items.Contains(tlEpLabel)) {
                        want = tlEpLabel;
                        tlEpHint = tlEpLabel;
                        lastTimelineSynced = tlNow;
                    }
                }
                int idx = !String.IsNullOrEmpty(want) && epCombo.Items.Contains(want) ? epCombo.Items.IndexOf(want) : 0;
                if (idx == 0 && scriptDoc.Episodes.Count == 1) idx = epCombo.Items.Count - 1;
                epCombo.SelectedIndex = Math.Max(0, idx);
            } finally {
                suppressingEpisodeSave = false;
            }

            if (persist) {
                preferences.ScriptOverlayFile = scriptDoc.FilePath;
                preferences.ScriptOverlayEpisode = SelectedEpisode;
                if (!String.IsNullOrEmpty(scriptDoc.FilePath)) {
                    preferences.LastDirectory = Path.GetDirectoryName(scriptDoc.FilePath);
                }
                if (onScriptSelection != null && !String.IsNullOrEmpty(scriptDoc.FilePath)) {
                    onScriptSelection(scriptDoc.FilePath, SelectedEpisode, manualPick);
                }
                SavePreferencesQuietly();
            }

            string fileLabel = ShortLabel(String.IsNullOrEmpty(scriptDoc.FilePath) ? "剧本" : Path.GetFileNameWithoutExtension(scriptDoc.FilePath), 18);
            string epNote = !String.IsNullOrEmpty(tlEpHint) ? " · 已锁 " + tlEpHint : "";
            if (ReaderExists) readerForm.SetDocument(scriptDoc, SelectedEpisode);

            if (scriptDoc.Lines.Count == 0) {
                ApplyMonitorStatus(new ScriptOcrStatus {
                    State = ScriptWatchState.MissingScript,
                    Message = doc == null ? "请导入当前项目的剧本，或使用自动匹配" : "未解析到有效台词，请检查剧本格式"
                });
            } else {
                string prefix = manualPick ? "已载入" : "已自动匹配";
                ApplyMonitorStatus(new ScriptOcrStatus {
                    State = savedRegion.Width >= 16 ? ScriptWatchState.WaitingSubtitle : ScriptWatchState.MissingRegion,
                    Message = savedRegion.Width >= 16
                        ? prefix + "「" + fileLabel + "」(" + scriptDoc.Lines.Count + "句)" + epNote + " · 等待字幕…"
                        : prefix + "「" + fileLabel + "」(" + scriptDoc.Lines.Count + "句)" + epNote + " · 请点击「框选字幕」"
                });
            }
            PushMonitorConfig();
            if (previewForm != null && !previewForm.IsDisposed) {
                previewForm.SetDocument(scriptDoc, SelectedEpisode);
            }
        }

        string SelectedEpisode {
            get { return epCombo.SelectedIndex >= 0 ? Convert.ToString(epCombo.SelectedItem) : "全部集数"; }
        }

        void OnEpisodeChanged() {
            topBar.Invalidate();
            if (suppressingEpisodeSave) return;
            preferences.ScriptOverlayEpisode = SelectedEpisode;
            if (onScriptSelection != null && scriptDoc != null && !String.IsNullOrEmpty(scriptDoc.FilePath)) {
                onScriptSelection(scriptDoc.FilePath, SelectedEpisode, false);
            }
            SavePreferencesQuietly();
            PushMonitorConfig();
            if (previewForm != null && !previewForm.IsDisposed) {
                previewForm.SyncEpisode(SelectedEpisode);
            }
            if (ReaderExists) readerForm.SetLiveEpisode(SelectedEpisode);
        }

        void PickSubtitleRegion() {
            if (pickingRegion) return;
            pickingRegion = true;
            bool wasTop = TopMost;
            try {
                monitor.Stop();
                Hide();
                Rectangle? picked = ScreenRegionPicker.Pick(null, (hudPalette ?? sourcePalette).Accent, savedRegion.Width >= 16 ? (Rectangle?)savedRegion : null);
                if (picked.HasValue && picked.Value.Width >= 16 && picked.Value.Height >= 16) {
                    savedRegion = picked.Value;
                    preferences.ScriptOverlayRegionX = savedRegion.X;
                    preferences.ScriptOverlayRegionY = savedRegion.Y;
                    preferences.ScriptOverlayRegionW = savedRegion.Width;
                    preferences.ScriptOverlayRegionH = savedRegion.Height;
                    SavePreferencesQuietly();
                    ApplyMonitorStatus(new ScriptOcrStatus {
                        State = scriptDoc != null && scriptDoc.Lines.Count > 0 ? ScriptWatchState.WaitingSubtitle : ScriptWatchState.MissingScript,
                        Message = scriptDoc != null && scriptDoc.Lines.Count > 0
                            ? "已框选 " + savedRegion.Width + "×" + savedRegion.Height + " · 正在识别…"
                            : "已框选字幕区，请再导入或匹配剧本"
                    });
                }
            } finally {
                pickingRegion = false;
                TopMost = wasTop;
                ShowOverlay();
                PushMonitorConfig();
            }
        }

        void PushMonitorConfig() {
            if (offlineLayout) return;
            IList<ScriptLine> list = scriptDoc != null ? (IList<ScriptLine>)scriptDoc.Lines : new ScriptLine[0];
            monitor.Configure(savedRegion, list, SelectedEpisode, ocrModel, paused);
            ResetSource();
        }

        internal EpisodeScriptPreviewForm EnsurePreviewForm() {
            if (previewForm == null || previewForm.IsDisposed) {
                previewForm = new EpisodeScriptPreviewForm(
                    preferences,
                    sourcePalette ?? Palette.Find("浅樱粉"),
                    Icon,
                    () => {
                        SyncPreviewButtonVisual();
                        if(!Visible && !ReaderVisible && subtitleBackend!=null && !Disposing && !IsDisposed)ResetSource();
                        if (onVisibilityChanged != null) onVisibilityChanged();
                    },
                    line => {
                        if (line == null) return;
                        if (SelectedEpisode != "全部集数" && SelectedEpisode != line.Ep && epCombo.Items.Contains(line.Ep))
                            epCombo.SelectedItem = line.Ep;
                        manualLine=line.LineIndex;
                        monitor.SetAnchorLine(line.LineIndex);
                        ApplyMonitorStatus(new ScriptOcrStatus {
                            State = ScriptWatchState.Matched, ManualAnchor = true,
                            OcrText = !String.IsNullOrEmpty(line.En) ? line.En : line.Zh,
                            Match = new ScriptMatchResult {
                                Line = line,
                                Score = 100.0,
                                Mode = !String.IsNullOrEmpty(line.En) ? ScriptMatchMode.EnglishWithZh : ScriptMatchMode.ChineseOnly,
                                OcrText = !String.IsNullOrEmpty(line.En) ? line.En : line.Zh
                            }
                        });
                    });
                previewForm.ImportDocument = path => ImportUserScript(previewForm, path);
                previewForm.AuditEpisode = OpenPreviewAudit;
                previewForm.OpenReader = episode => ShowReader(episode);
                previewForm.SetDocument(scriptDoc, SelectedEpisode);
                if (currentStatus != null) previewForm.ApplyMonitorStatus(currentStatus);
            }
            return previewForm;
        }

        internal void ReviewSelectedEpisode() { OpenAudit(SelectedEpisode); }

        internal bool PreviewVisible {
            get { return previewForm != null && !previewForm.IsDisposed && previewForm.Visible; }
        }

        internal void TogglePreviewWindow() {
            var pv = EnsurePreviewForm();
            if (pv.Visible) pv.HidePreview();
            else pv.ShowPreview(Visible ? (Rectangle?)Bounds : null);
            SyncPreviewButtonVisual();
        }

        void SyncPreviewButtonVisual() {
            if (btnPreview == null) return;
            btnPreview.Active = PreviewVisible;
            tip.SetToolTip(btnPreview, PreviewVisible ? "关闭全集台词预览" : "打开全集台词预览，查看疑漏和待复核台词");
        }

        internal void ApplyMonitorStatus(ScriptOcrStatus status, bool fromPlayhead = false) {
            if (IsDisposed || status == null) return;
            if (status.State == ScriptWatchState.Matched && status.Match != null && scriptDoc != null &&
                (previewForm == null || previewForm.IsDisposed)) EnsurePreviewForm();
            if (currentStatus.State != status.State || currentStatus.Message != status.Message ||
                currentStatus.OcrText != status.OcrText || currentStatus.Match != status.Match) bodyPanel.ResetScroll();
            currentStatus = status;
            if (previewForm != null && !previewForm.IsDisposed) {
                previewForm.ApplyMonitorStatus(status);
            }
            // A frame update resolves both dialogue and the actions between cues in one pass.
            if (!fromPlayhead) UpdateReaderStatus(status);
            UpdateWindowSizeAndPosition(true);
            bodyPanel.Invalidate();
        }

        void UpdateWindowSizeAndPosition(bool keepInsideScreen) {
            int width = Math.Max(MinimumSize.Width, Math.Min(S(1600), ActiveWidth));
            if (keepInsideScreen && Visible && !sizingByUser)
                width = Math.Max(MinWidth, Math.Min(width, Screen.FromRectangle(Bounds).WorkingArea.Width));
            int topH = BarHeight(width);
            int targetHeight = topH + bodyPanel.NaturalHeight(width);
            if (TranslationVisible) targetHeight = Math.Max(targetHeight, userExpandedHeight);
            targetHeight = Math.Min(S(760), targetHeight);
            if (keepInsideScreen && Visible && !sizingByUser)
                targetHeight = Math.Min(Screen.FromRectangle(Bounds).WorkingArea.Height, targetHeight);
            if (Width != width || Height != targetHeight || MinimumSize.Height != topH + BaseRowHeight) {
                autoSizing = true;
                try {
                    MinimumSize = new Size(MinWidth, topH + BaseRowHeight);
                    Size = new Size(width, targetHeight);
                    if (keepInsideScreen) EnsureVisibleOnAnyMonitor();
                    if (IsHandleCreated && Visible && TopMost) {
                        WindowNative.SetWindowPos(Handle, TopMost ? new IntPtr(-1) : IntPtr.Zero, Left, Top, Width, Height, WindowNative.KeepFocus);
                    }
                } finally {
                    autoSizing = false;
                }
            }
        }

        void AttachDragHandlers(Control surface) {
            surface.MouseDown += (s, e) => {
                if (clickThrough) return;
                if (e.Button == MouseButtons.Right) {
                    moreMenu.Show(Cursor.Position);
                    return;
                }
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
                // Allow smooth cross-monitor dragging without snapping to a single monitor edge.
                Location = new Point(dragWindowStart.X + (now.X - dragCursorStart.X), dragWindowStart.Y + (now.Y - dragCursorStart.Y));
            };
            surface.MouseUp += (s, e) => {
                if (!dragging) return;
                dragging = false;
                surface.Capture = false;
                Cursor = Cursors.Default;
                EnsureVisibleOnAnyMonitor();
                SaveWindowGeometry();
            };
            surface.MouseCaptureChanged += (s, e) => {
                if (!surface.Capture && dragging) {
                    dragging = false;
                    Cursor = Cursors.Default;
                    EnsureVisibleOnAnyMonitor();
                    SaveWindowGeometry();
                }
            };
        }

        internal static string FirstDroppedScript(IDataObject data) {
            if (data == null || !data.GetDataPresent(DataFormats.FileDrop)) return null;
            var files = data.GetData(DataFormats.FileDrop) as string[];
            if (files == null) return null;
            foreach (string f in files) {
                string ext = Path.GetExtension(f);
                if (String.Equals(ext, ".docx", StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(ext, ".txt", StringComparison.OrdinalIgnoreCase) ||
                    String.Equals(ext, ".md", StringComparison.OrdinalIgnoreCase)) {
                    return f;
                }
            }
            return null;
        }

        void OnScriptDragEnter(object sender, DragEventArgs e) {
            if (FirstDroppedScript(e.Data) != null) {
                e.Effect = DragDropEffects.Copy;
                dragDropHover = true;
                Invalidate();
            } else {
                e.Effect = DragDropEffects.None;
            }
        }

        void OnScriptDragLeave(object sender, EventArgs e) {
            if (dragDropHover) {
                dragDropHover = false;
                Invalidate();
            }
        }

        void OnScriptDragDrop(object sender, DragEventArgs e) {
            dragDropHover = false;
            Invalidate();
            string path = FirstDroppedScript(e.Data);
            if (path != null) ImportUserScript(this, path);
        }

        internal static void TagVisualColors(string tag, out Color dot, out Color fill, out Color border, out Color text) {
            switch (tag) {
                case "OS":
                    dot = Color.FromArgb(168, 85, 247);
                    fill = Color.FromArgb(56, 168, 85, 247);
                    border = Color.FromArgb(155, 168, 85, 247);
                    text = Color.FromArgb(228, 198, 255);
                    break;
                case "VO":
                    dot = Color.FromArgb(245, 158, 11);
                    fill = Color.FromArgb(56, 245, 158, 11);
                    border = Color.FromArgb(155, 245, 158, 11);
                    text = Color.FromArgb(253, 218, 120);
                    break;
                case "电话音":
                    dot = Color.FromArgb(59, 130, 246);
                    fill = Color.FromArgb(56, 59, 130, 246);
                    border = Color.FromArgb(155, 59, 130, 246);
                    text = Color.FromArgb(162, 208, 255);
                    break;
                default: // 开口
                    dot = Color.FromArgb(34, 197, 94);
                    fill = Color.FromArgb(52, 34, 197, 94);
                    border = Color.FromArgb(145, 34, 197, 94);
                    text = Color.FromArgb(152, 244, 184);
                    break;
            }
        }

        protected override void Dispose(bool disposing) {
            if (disposing) {
                if (auditWindow != null && !auditWindow.IsDisposed) auditWindow.Dispose();
                if (ReaderExists) readerForm.Dispose();
                if (previewForm != null && !previewForm.IsDisposed) previewForm.CloseForOwnerDispose();
                sourceTimer.Dispose();
                sourceVersion++;
                monitor.Dispose();
                if (hotkeyHost != null) hotkeyHost.Dispose();
                if (auditChoices != null) auditChoices.Dispose();
                moreMenu.Dispose();
                tip.Dispose();
                if (barFont != null) { barFont.Dispose(); barFont = null; }
            }
            base.Dispose(disposing);
        }

        sealed class HudTopBar : Panel {
            readonly ScriptOverlayForm owner;
            internal HudTopBar(ScriptOverlayForm owner) {
                this.owner = owner;
                DoubleBuffered = true;
            }
            protected override void WndProc(ref Message m) {
                if (m.Msg == WmNcHitTest) {
                    if (owner.clickThrough) { m.Result = new IntPtr(-1); return; }
                    Point formPt = owner.PointToClient(CursorPositionFromLParam(m.LParam));
                    if (owner.HitTestResizeBorder(formPt) != 0) {
                        m.Result = new IntPtr(-1); // Pass edge hits up to ScriptOverlayForm for resizing.
                        return;
                    }
                }
                base.WndProc(ref m);
            }
            protected override void OnPaint(PaintEventArgs e) {
                base.OnPaint(e);
                var p = owner.hudPalette ?? Palette.ScriptWindow(Palette.Find("浅樱粉"));
                int inset = owner.S(12);
                using (var divider = new Pen(Color.FromArgb(175, p.Line), Math.Max(1f, UI.ScaleFor(this) * .75f)))
                    e.Graphics.DrawLine(divider, inset, Height - owner.S(1), Width - inset, Height - owner.S(1));
                if (!owner.focusMode) return;
                int rightLimit = Math.Max(owner.S(80), owner.btnMore.Left - owner.S(8));
                string caption = owner.clickThrough
                    ? (owner.hotkeyAvailable ? "穿透 · Alt+L解锁" : "穿透中")
                    : (owner.SelectedEpisode != "全部集数" ? "专注 · " + owner.SelectedEpisode : "专注模式");
                using (var f = new Font(owner.Font.FontFamily, owner.Pt(9f))) {
                    TextRenderer.DrawText(
                        e.Graphics,
                        caption,
                        f,
                        new Rectangle(owner.S(12), 0, rightLimit - owner.S(12), Height),
                        p.Muted,
                        TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                }
            }
        }
    }
}
