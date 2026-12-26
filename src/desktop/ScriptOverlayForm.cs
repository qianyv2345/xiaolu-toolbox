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
        readonly RoundedTrayMenu moreMenu = new RoundedTrayMenu();
        ToolStripMenuItem modelV6Item, modelV5Item, pauseItem, showOcrItem, excludeCaptureItem, autoMatchItem, autoEpisodeItem, bilingualItem, focusModeItem, previewWindowItem, clickThroughItem, epMenuRoot;
        EpisodeScriptPreviewForm previewForm;
        readonly List<ToolStripMenuItem> opacityItems = new List<ToolStripMenuItem>();
        readonly List<ToolStripMenuItem> fontItems = new List<ToolStripMenuItem>();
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
        int customWidth = 640;
        int focusWidth = 340;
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
            bool restoreLastScript = true) {
            preferences = prefs;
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
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            DoubleBuffered = true;
            AllowDrop = true;
            Font = new Font("Microsoft YaHei UI", 10f);

            topBar = new HudTopBar(this) { Dock = DockStyle.Top, Padding = Padding.Empty, Margin = Padding.Empty };
            btnImport = new SoftButton { Text = "导入剧本", Icon = Icons.Manage, Margin = Padding.Empty };
            btnImport.AccessibleName = "导入剧本";
            tip.SetToolTip(btnImport, "导入 .docx 剧本（也支持直接把 .docx 拖入悬浮窗）");
            btnImport.Click += (s, e) => ImportScriptWithDialog();

            epCombo = (SoftComboBox)UI.Combo(98, "全部集数");
            epCombo.AccessibleName = "选择集数";
            epCombo.Margin = Padding.Empty;
            tip.SetToolTip(epCombo, "筛选当前集数（默认随达芬奇当前时间线自动切换）");
            epCombo.SelectedIndexChanged += (s, e) => OnEpisodeChanged();
            epFrame = new RoundedInputFrame(epCombo) { Margin = Padding.Empty };

            btnRegion = new SoftButton { Text = "框选字幕", Icon = Icons.Screen, Margin = Padding.Empty };
            btnRegion.AccessibleName = "框选字幕区";
            tip.SetToolTip(btnRegion, "框选达芬奇预览画面中的字幕区域（支持多显示器）");
            btnRegion.Click += (s, e) => PickSubtitleRegion();

            btnLock = new SoftButton { Text = "穿透", Icon = Icons.Check, Margin = Padding.Empty };
            btnLock.AccessibleName = "切换鼠标穿透";
            tip.SetToolTip(btnLock, "开启鼠标穿透，点击直接操作达芬奇（Alt+L 切换）");
            btnLock.Click += (s, e) => SetClickThrough(!clickThrough);

            btnAutoMatch = new SoftButton { Text = "", Icon = Icons.Refresh, Ghost = true, Margin = Padding.Empty };
            btnAutoMatch.AccessibleName = "自动匹配当前项目剧本";
            tip.SetToolTip(btnAutoMatch, "按当前达芬奇项目名称自动扫描并匹配剧本");
            btnAutoMatch.Click += async (s, e) => await TriggerAutoMatchAsync();

            btnAudit = new SoftButton { Text="核对本集", Primary=true, Margin=Padding.Empty };
            tip.SetToolTip(btnAudit,"读取当前字幕轨，核对本集字幕文字");
            btnAudit.Click+=(s,e)=>OpenAudit(SelectedEpisode);

            btnPreview = new SoftButton { Text = "全集", Icon = Icons.Tracks, Margin = Padding.Empty };
            btnPreview.AccessibleName = "全集台词预览";
            tip.SetToolTip(btnPreview, "打开/关闭全集台词预览独立悬浮窗（实时标注已对与疑漏行）");
            btnPreview.Click += (s, e) => TogglePreviewWindow();

            btnMore = new SoftButton { Text = "", Icon = Icons.Settings, Ghost = true, Margin = Padding.Empty };
            btnMore.AccessibleName = "悬浮窗设置";
            tip.SetToolTip(btnMore, "字幕来源 / 一键核对本集 / OCR 模型 / 字号 / 透明度 / 搜索目录");
            btnMore.Click += (s, e) => {
                if (moreMenu.Visible) moreMenu.Close();
                else moreMenu.Show(btnMore, new Point(0, btnMore.Height), ToolStripDropDownDirection.BelowRight);
            };

            btnClose = new SoftButton { Text = "", Icon = Icons.Clear, Danger = true, Ghost = true, Margin = Padding.Empty };
            btnClose.AccessibleName = "关闭悬浮窗";
            tip.SetToolTip(btnClose, "关闭剧本对照悬浮窗");
            btnClose.Click += (s, e) => HideOverlay();

            topBar.Controls.AddRange(new Control[] { btnImport, epFrame, btnRegion, btnLock, btnAudit, btnPreview, btnAutoMatch, btnMore, btnClose });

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
                    if (!IsDisposed && (Visible || PreviewVisible) && monitor.IsCurrent(status)) ApplyMonitorStatus(status);
                })); } catch (InvalidOperationException) { }
            });

            hotkeyHost = new ScriptHotkeyHost(() => {
                if (!IsDisposed && Visible) SetClickThrough(!clickThrough);
            });

            Style(palette ?? Palette.Find("浅樱粉"));
            LoadFromPreferences(restoreLastScript);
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
                hotkeyAvailable = hotkeyHost.RegisterAltL();
                UpdateLockButtonVisual();
                PushMonitorConfig();
            } else {
                hotkeyHost.Unregister();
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
                resizeStartWidth = Width;
                resizeStartHeight = Height;
            } else if (m.Msg == WmExitSizeMove && !autoSizing) {
                if (focusMode) focusWidth = Math.Max(MinimumSize.Width, Width);
                else customWidth = Math.Max(MinimumSize.Width, Width);
                if (Math.Abs(Height - resizeStartHeight) > 3 && (TranslationVisible || Height > CompactWindowHeight() + S(6))) {
                    userExpandedHeight = Height;
                } else if (Width != resizeStartWidth) {
                    userExpandedHeight = 0;
                    UpdateWindowSizeAndPosition(true);
                }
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

        void BuildMoreMenu() {
            previewWindowItem = new ToolStripMenuItem("全集台词预览（独立悬浮窗）", null, (s, e) => TogglePreviewWindow());
            moreMenu.Items.Add(previewWindowItem);
            focusModeItem = new ToolStripMenuItem("专注模式（仅留设置与退出）", null, (s, e) => SetFocusMode(!focusMode));
            moreMenu.Items.Add(focusModeItem);
            bilingualItem = new ToolStripMenuItem("同时显示中英文对照", null, (s, e) => SetBilingualMode(!bilingualMode));
            moreMenu.Items.Add(bilingualItem);
            moreMenu.Items.Add(new ToolStripSeparator());

            autoMatchItem = new ToolStripMenuItem("按当前项目自动匹配剧本", null, async (s, e) => await TriggerAutoMatchAsync());
            moreMenu.Items.Add(autoMatchItem);
            moreMenu.Items.Add("导入 / 更换剧本…", null, (s, e) => ImportScriptWithDialog());
            moreMenu.Items.Add("框选字幕区域…", null, (s, e) => PickSubtitleRegion());
            epMenuRoot = new ToolStripMenuItem("选择集数");
            epMenuRoot.DropDown = new RoundedTrayMenu();
            moreMenu.Items.Add(epMenuRoot);
            clickThroughItem = new ToolStripMenuItem("鼠标穿透（Alt+L）", null, (s, e) => SetClickThrough(!clickThrough));
            moreMenu.Items.Add(clickThroughItem);
            moreMenu.Items.Add(new ToolStripSeparator());

            autoEpisodeItem = new ToolStripMenuItem("根据时间线自动切集", null, (s, e) => ToggleAutoEpisodeByTimeline());
            moreMenu.Items.Add(autoEpisodeItem);
            moreMenu.Items.Add("设置剧本扫描目录…", null, (s, e) => ConfigureScriptSearchDirs());

            AddSourceMenu();
            var modelRoot = new ToolStripMenuItem("OCR 识别模型");
            var modelDrop = new RoundedTrayMenu();
            modelRoot.DropDown = modelDrop;
            modelV6Item = new ToolStripMenuItem("PP-OCRv6-small（默认）", null, (s, e) => SetOcrModel(6));
            modelV5Item = new ToolStripMenuItem("PP-OCRv5-mobile（备选）", null, (s, e) => SetOcrModel(5));
            modelDrop.Items.Add(modelV6Item);
            modelDrop.Items.Add(modelV5Item);
            moreMenu.Items.Add(modelRoot);

            var fontRoot = new ToolStripMenuItem("台词字号");
            var fontDrop = new RoundedTrayMenu();
            fontRoot.DropDown = fontDrop;
            var fontLabels = new[] { "紧凑（10.5pt）", "标准（12pt · 默认）", "放大（14pt）" };
            for (int i = 0; i < fontLabels.Length; i++) {
                int idx = i;
                var item = new ToolStripMenuItem(fontLabels[i], null, (s, e) => SetFontSizeMode(idx)) { Tag = idx };
                fontItems.Add(item);
                fontDrop.Items.Add(item);
            }
            moreMenu.Items.Add(fontRoot);

            var opacityRoot = new ToolStripMenuItem("悬浮窗透明度");
            var opacityDrop = new RoundedTrayMenu();
            opacityRoot.DropDown = opacityDrop;
            foreach (int pct in new[] { 95, 90, 80, 70 }) {
                int chosen = pct;
                var item = new ToolStripMenuItem(pct + "%" + (pct == 90 ? "（默认）" : ""), null, (s, e) => SetOpacityPercent(chosen)) { Tag = pct };
                opacityItems.Add(item);
                opacityDrop.Items.Add(item);
            }
            moreMenu.Items.Add(opacityRoot);

            showOcrItem = new ToolStripMenuItem("显示识别原文预览", null, (s, e) => ToggleShowOcrPreview());
            moreMenu.Items.Add(showOcrItem);
            excludeCaptureItem = new ToolStripMenuItem("截图时隐藏（远控也可能看不到）", null, (s, e) => ToggleHideFromCapture());
            moreMenu.Items.Add(excludeCaptureItem);
            moreMenu.Items.Add(new ToolStripSeparator());

            pauseItem = new ToolStripMenuItem("暂停识别", null, (s, e) => TogglePaused());
            moreMenu.Items.Add(pauseItem);
            if (onRestoreMain != null) {
                moreMenu.Items.Add("打开工具箱主窗", null, (s, e) => onRestoreMain());
            }
            moreMenu.Items.Add("重置大小与位置", null, (s, e) => ResetGeometryToDefault());
            moreMenu.Items.Add("关闭悬浮窗", null, (s, e) => HideOverlay());
            moreMenu.Opening += (s, e) => SyncMoreMenuState();
        }

        void SyncMoreMenuState() {
            RefreshSourceMenu();
            string proj = getCurrentProjectName != null ? getCurrentProjectName() : "";
            if (previewWindowItem != null) {
                previewWindowItem.Text = (PreviewVisible ? "✓ " : "   ") + "全集台词预览（独立悬浮窗）";
            }
            focusModeItem.Text = (focusMode ? "✓ " : "   ") + "专注模式（仅留设置与退出）";
            bilingualItem.Text = (bilingualMode ? "✓ " : "   ") + "同时显示中英文对照";
            clickThroughItem.Text = (clickThrough ? "✓ " : "   ") + "鼠标穿透（Alt+L）";
            autoMatchItem.Text = String.IsNullOrWhiteSpace(proj) ? "自动匹配剧本（请先连接达芬奇）" : "自动匹配「" + proj + "」剧本";

            epMenuRoot.Text = "集数筛选（" + SelectedEpisode + "）";
            var epDrop = (RoundedTrayMenu)epMenuRoot.DropDown;
            epDrop.Items.Clear();
            string curEp = SelectedEpisode;
            int totalEp = epCombo.Items.Count;
            if (totalEp <= 26) {
                for (int i = 0; i < totalEp; i++) {
                    string epName = Convert.ToString(epCombo.Items[i]);
                    int chosenIdx = i;
                    epDrop.Items.Add(new ToolStripMenuItem((epName == curEp ? "✓ " : "   ") + epName, null, (s, e) => { epCombo.SelectedIndex = chosenIdx; }));
                }
            } else {
                // Always show "全部集数", current episode, and nearby window on very long series.
                int curIdx = Math.Max(0, epCombo.SelectedIndex);
                var shown = new HashSet<int> { 0, curIdx };
                for (int i = Math.Max(1, curIdx - 8); i <= Math.Min(totalEp - 1, curIdx + 8); i++) shown.Add(i);
                foreach (int idx in shown.OrderBy(v => v)) {
                    string epName = Convert.ToString(epCombo.Items[idx]);
                    int chosenIdx = idx;
                    epDrop.Items.Add(new ToolStripMenuItem((epName == curEp ? "✓ " : "   ") + epName, null, (s, e) => { epCombo.SelectedIndex = chosenIdx; }));
                }
            }

            if (autoEpisodeItem != null) {
                string tlNow = getCurrentTimelineName != null ? getCurrentTimelineName() : "";
                autoEpisodeItem.Text = (autoEpisodeByTimeline ? "✓ " : "   ") + "根据时间线自动切集" +
                    (!String.IsNullOrWhiteSpace(tlNow) ? "（" + ShortLabel(tlNow, 10) + "）" : "");
            }
            modelV6Item.Text = (ocrModel == 6 ? "✓ " : "   ") + "PP-OCRv6-small（默认）";
            modelV5Item.Text = (ocrModel == 5 ? "✓ " : "   ") + "PP-OCRv5-mobile（备选）";
            pauseItem.Text = paused ? "恢复识别" : "暂停识别";
            showOcrItem.Text = (showOcrPreview ? "✓ " : "   ") + "显示识别原文预览";
            if (excludeCaptureItem != null) {
                excludeCaptureItem.Enabled = excludeFromCapture;
                excludeCaptureItem.Text = (hideFromCapture ? "✓ " : "   ") + "截图时隐藏（远控也可能看不到）";
            }
            foreach (var item in opacityItems) {
                int pct = Convert.ToInt32(item.Tag);
                item.Text = (pct == opacityPercent ? "✓ " : "   ") + pct + "%" + (pct == 90 ? "（默认）" : "");
            }
            var fontBase = new[] { "紧凑（10.5pt）", "标准（12pt · 默认）", "放大（14pt）" };
            foreach (var item in fontItems) {
                int idx = Convert.ToInt32(item.Tag);
                item.Text = (idx == fontSizeMode ? "✓ " : "   ") + fontBase[idx];
            }
            moreMenu.ApplyTheme(hudPalette);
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
            topBar.BackColor = hudPalette.Background;
            bodyPanel.BackColor = hudPalette.Background;
            hudPalette.Apply(topBar);
            moreMenu.ApplyTheme(hudPalette);
            if (previewForm != null && !previewForm.IsDisposed) previewForm.Style(sourcePalette);
            if(auditWindow!=null&&!auditWindow.IsDisposed){
                sourcePalette.Apply(auditWindow);((ThemedForm)auditWindow).ApplyWindowTheme(sourcePalette);
            }
            UpdateLockButtonVisual();
            SyncPreviewButtonVisual();
            bodyPanel.Invalidate();
            Invalidate();
        }

        float ScaleFactor { get { return Math.Max(1f, (IsHandleCreated ? DeviceDpi : 96) / 96f); } }
        int S(int px) { return Math.Max(1, (int)Math.Round(px * ScaleFactor)); }

        void ApplyMinimumSize() {
            MinimumSize = new Size(focusMode ? S(220) : S(628), CompactWindowHeight());
            MaximumSize = new Size(S(1600), S(760));
        }

        int CompactWindowHeight() {
            return (focusMode ? S(32) : S(42)) + (focusMode ? S(38) : S(44)) + S(8);
        }

        int ActiveWidth {
            get {
                return focusMode
                    ? Math.Max(S(220), focusWidth > 0 ? focusWidth : S(340))
                    : Math.Max(S(628), customWidth > 0 ? customWidth : S(640));
            }
        }

        void LayoutTopBar() {
            if (focusMode) {
                int barH = S(32);
                topBar.Height = barH;
                btnImport.Visible = false;
                epFrame.Visible = false;
                btnRegion.Visible = false;
                btnLock.Visible = false;
                btnAudit.Visible = false;
                btnPreview.Visible = false;
                btnAutoMatch.Visible = false;
                btnMore.Visible = true;
                btnClose.Visible = true;

                int right = Math.Max(S(200), ClientSize.Width) - S(8);
                int y = S(5), h = S(22), bw = S(24);
                btnClose.SetBounds(right - bw, y, bw, h);
                btnMore.SetBounds(btnClose.Left - S(4) - bw, y, bw, h);
                topBar.Invalidate();
                return;
            }

            int fullH = S(42);
            topBar.Height = fullH;
            btnImport.Visible = true;
            epFrame.Visible = true;
            btnRegion.Visible = true;
            btnLock.Visible = true;
            btnAudit.Visible = true;
            btnPreview.Visible = true;
            btnAutoMatch.Visible = true;
            btnMore.Visible = true;
            btnClose.Visible = true;

            int padX = S(10), fy = S(7), fh = S(28), gap = S(6);
            int x = padX;

            if (barFont == null || Math.Abs(barFontScale - ScaleFactor) > 0.01f) {
                var old = barFont;
                barFont = new Font(Font.FontFamily, 9f);
                barFontScale = ScaleFactor;
                btnImport.Font = barFont;
                btnRegion.Font = barFont;
                btnLock.Font = barFont;
                btnAudit.Font = barFont;
                btnPreview.Font = barFont;
                epCombo.Font = barFont;
                if (old != null) old.Dispose();
            }

            int fRight = Math.Max(S(604), ClientSize.Width) - padX;
            btnClose.SetBounds(fRight - S(28), fy, S(28), fh);
            btnMore.SetBounds(btnClose.Left - S(4) - S(28), fy, S(28), fh);
            btnAutoMatch.SetBounds(btnMore.Left - S(4) - S(28), fy, S(28), fh);
            btnPreview.SetBounds(btnAutoMatch.Left - S(6) - S(76), fy, S(76), fh);

            btnAudit.SetBounds(btnPreview.Left-gap-S(78),fy,S(78),fh);
            bool compact=ClientSize.Width<S(704);
            btnRegion.Icon=compact?"":Icons.Screen;
            btnImport.Icon=compact?"":Icons.Manage;
            btnLock.Icon=compact?"":Icons.Check;
            int maxLeftArea = btnAudit.Left - gap - padX;
            int epW = Math.Max(S(92), Math.Min(S(150), S(96) + Math.Max(0, (ClientSize.Width - S(640)) / 3)));

            btnImport.SetBounds(x, fy, S(compact?78:100), fh); x += btnImport.Width + gap;
            epFrame.SetBounds(x, fy, epW, fh); x += epFrame.Width + gap;
            btnRegion.SetBounds(x, fy, S(compact?78:100), fh); x += btnRegion.Width + gap;
            int lockW = Math.Min(S(86), Math.Max(S(54), padX + maxLeftArea - x));
            btnLock.SetBounds(x, fy, lockW, fh);
            topBar.Invalidate();
        }

        protected override void OnResize(EventArgs e) {
            base.OnResize(e);
            if (Width < 60 || Height < 40) return;
            LayoutTopBar();
            int radius = S(12);
            using (var shape = RoundedTrayMenu.Shape(new Rectangle(0, 0, Width, Height), radius)) {
                var old = Region;
                Region = new Region(shape);
                if (old != null) old.Dispose();
            }
            if (!autoSizing && Width >= MinimumSize.Width) {
                if (focusMode) focusWidth = Width;
                else customWidth = Width;
            }
            bodyPanel.Invalidate();
            Invalidate();
        }

        protected override void OnDpiChanged(DpiChangedEventArgs e) {
            base.OnDpiChanged(e);
            ApplyMinimumSize();
            LayoutTopBar();
            UpdateWindowSizeAndPosition(true);
        }

        protected override void OnPaint(PaintEventArgs e) {
            base.OnPaint(e);
            var p = hudPalette ?? CreateHudPalette(Palette.Find("浅樱粉"));
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            int radius = S(12);
            Color borderCol = dragDropHover || clickThrough ? p.Accent : ModernUI.ColorLerp(p.Line, p.Accent, 0.36f);
            using (var path = RoundedTrayMenu.Shape(new Rectangle(0, 0, Width - 1, Height - 1), radius))
            using (var pen = new Pen(borderCol, dragDropHover ? 2f : 1.2f)) {
                e.Graphics.DrawPath(pen, path);
            }
            using (var div = new Pen(Color.FromArgb(110, p.Line), 1f)) {
                e.Graphics.DrawLine(div, S(10), topBar.Bottom, Width - S(10), topBar.Bottom);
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
            if (preferences.ScriptOverlayWinW >= S(628)) {
                customWidth = Math.Min(S(1600), preferences.ScriptOverlayWinW);
            } else {
                customWidth = S(640);
            }
            if (preferences.ScriptOverlayFocusW >= S(220)) {
                focusWidth = Math.Min(S(1600), preferences.ScriptOverlayFocusW);
            } else {
                focusWidth = S(340);
            }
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
            customWidth = S(640);
            focusWidth = S(340);
            userExpandedHeight = 0;
            SavePreferencesQuietly();
            UpdateWindowSizeAndPosition(false);
            var area = Screen.FromPoint(new Point(Left + Width / 2, Top + Height / 2)).WorkingArea;
            Location = new Point(area.Right - Width - S(32), area.Bottom - Height - S(72));
            EnsureVisibleOnAnyMonitor();
        }

        void EnsureVisibleOnAnyMonitor() {
            Rectangle bounds = Bounds;
            foreach (var screen in Screen.AllScreens) {
                Rectangle inter = Rectangle.Intersect(screen.WorkingArea, bounds);
                if (inter.Width >= Math.Min(Width, S(120)) && inter.Height >= Math.Min(Height, S(48))) {
                    return;
                }
            }
            var target = Screen.FromPoint(new Point(Left + Width / 2, Top + Height / 2)).WorkingArea;
            int x = Math.Max(target.Left, Math.Min(Location.X, target.Right - Width));
            int y = Math.Max(target.Top, Math.Min(Location.Y, target.Bottom - Height));
            Location = new Point(x, y);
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
            ApplyMinimumSize();
            LayoutTopBar();
            UpdateWindowSizeAndPosition(true);
            bodyPanel.Invalidate();
            Invalidate();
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
            if (!autoEpisodeByTimeline || scriptDoc == null || scriptDoc.Lines.Count == 0 || epCombo.IsDisposed) return false;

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
                PushMonitorConfig();
                if (previewForm != null && !previewForm.IsDisposed) {
                    previewForm.SyncEpisode(SelectedEpisode);
                }
                ApplyMonitorStatus(new ScriptOcrStatus {
                    State = savedRegion.Width >= 16 ? ScriptWatchState.WaitingSubtitle : ScriptWatchState.MissingRegion,
                    Message = savedRegion.Width >= 16
                        ? "时间线「" + ShortLabel(nextTl, 12) + "」→ 自动切至 " + epLabel + " · 等待字幕…"
                        : "时间线「" + ShortLabel(nextTl, 12) + "」→ 自动切至 " + epLabel + " · 请点击「框选字幕」"
                });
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
            btnLock.Primary = clickThrough;
            btnLock.Text = clickThrough ? "已穿透" : "穿透";
            btnLock.Invalidate();
        }

        internal void ShowOverlay() {
            if (!Visible) {
                Show();
                WindowNative.SetWindowPos(Handle, new IntPtr(-1), Left, Top, Width, Height, WindowNative.KeepFocus);
            } else {
                WindowNative.SetWindowPos(Handle, new IntPtr(-1), Left, Top, Width, Height, WindowNative.KeepFocus);
            }
            if (onVisibilityChanged != null) onVisibilityChanged();
        }

        internal void RecoverOnScreen(Screen screen) {
            if (hideFromCapture) ToggleHideFromCapture();
            if (clickThrough) SetClickThrough(false);
            var area = screen.WorkingArea;
            Location = new Point(Math.Max(area.Left, area.Right - Width - S(32)),
                                 Math.Max(area.Top, area.Top + (area.Height - Height) / 2));
            SaveWindowGeometry();
        }

        internal void HideOverlay() {
            if (Visible && IsHandleCreated) SaveWindowGeometry();
            if (clickThrough) SetClickThrough(false);
            Hide();
            if (onVisibilityChanged != null) onVisibilityChanged();
        }

        async Task TriggerAutoMatchAsync() {
            if (onRequestAutoMatch != null) {
                await onRequestAutoMatch();
                return;
            }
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

        void ImportScriptWithDialog() {
            try {
                string start = !String.IsNullOrEmpty(preferences.ScriptOverlayFile)
                    ? Path.GetDirectoryName(preferences.ScriptOverlayFile)
                    : (!String.IsNullOrEmpty(preferences.XingJiangProjectsRoot) ? preferences.XingJiangProjectsRoot : preferences.LastDirectory);
                string path = PathPicker.ChooseFile(this, "导入剧本文件", "Word 剧本 (*.docx)|*.docx|文本剧本 (*.txt;*.md)|*.txt;*.md", start);
                if (path == null) return;
                LoadScriptFile(path, null, true);
            } catch (Exception error) {
                ApplyMonitorStatus(new ScriptOcrStatus { State = ScriptWatchState.Error, Message = "导入失败：" + error.Message });
            }
        }

        internal void LoadScriptFile(string path, string preferredEpisode = null, bool persist = true, bool manualPick = true) {
            ScriptDocument doc = ScriptParser.ParseFile(path);
            LoadParsedDocument(doc, preferredEpisode, persist, manualPick);
        }

        internal void ClearProjectScript() {
            lastTimelineSynced = "";
            LoadParsedDocument(null, "", false, false);
        }

        internal void LoadParsedDocument(ScriptDocument doc, string preferredEpisode = null, bool persist = true, bool manualPick = true) {
            scriptDoc = doc ?? new ScriptDocument();
            suppressingEpisodeSave = true;
            string tlEpHint = "";
            try {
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
                        if(!Visible && subtitleBackend!=null && !Disposing && !IsDisposed)ResetSource();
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
                previewForm.AuditEpisode=OpenAudit;
                previewForm.SetDocument(scriptDoc, SelectedEpisode);
                if (currentStatus != null) previewForm.ApplyMonitorStatus(currentStatus);
            }
            return previewForm;
        }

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
            bool pvOpen = PreviewVisible;
            btnPreview.Primary = pvOpen;
            btnPreview.Invalidate();
        }

        internal void ApplyMonitorStatus(ScriptOcrStatus status) {
            if (IsDisposed || status == null) return;
            if (status.State == ScriptWatchState.Matched && status.Match != null && scriptDoc != null &&
                (previewForm == null || previewForm.IsDisposed)) EnsurePreviewForm();
            currentStatus = status;
            if (previewForm != null && !previewForm.IsDisposed) {
                previewForm.ApplyMonitorStatus(status);
            }
            UpdateWindowSizeAndPosition(true);
            bodyPanel.Invalidate();
        }

        const TextFormatFlags WrapTextFlags = TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak | TextFormatFlags.TextBoxControl | TextFormatFlags.NoPrefix;

        float TranslationFontPt {
            get { return fontSizeMode == 0 ? 10.5f : fontSizeMode == 2 ? 14f : 12f; }
        }

        float EnglishFontPt {
            get { return Math.Max(9f, TranslationFontPt - 1.2f); }
        }

        int TextLeftOffset {
            get { return S(12) + Math.Max(3, S(3)) + S(8); }
        }

        int BodyTextWidth(int winWidth) {
            return Math.Max(S(120), winWidth - TextLeftOffset - S(12));
        }

        string CaptionFooter(ScriptOcrStatus status) {
            var layout=status==null?null:status.Layout;
            if(layout==null)return "";
            string summary=(status.Native?"":"OCR 估算 · ")+layout.Summary;
            return showOcrPreview?summary+Environment.NewLine+String.Join(Environment.NewLine,layout.Lines):summary;
        }

        void MeasureBodyHeights(Graphics g, int textW, ScriptOcrStatus st, out int zhH, out int enGap, out int enH, out int ocrGap, out int ocrH) {
            zhH = 0; enGap = 0; enH = 0; ocrGap = 0; ocrH = 0;
            if (st == null || st.Match == null || st.Match.Line == null) return;
            var line = st.Match.Line;
            Size proposed = new Size(textW, Int32.MaxValue);
            if (!String.IsNullOrEmpty(line.Zh)) {
                using (var zhFont = new Font(Font.FontFamily, TranslationFontPt)) {
                    zhH = TextRenderer.MeasureText(g, line.Zh, zhFont, proposed, WrapTextFlags).Height;
                }
            }
            if ((bilingualMode || (st.Native && zhH==0)) && !String.IsNullOrEmpty(line.En)) {
                using (var enFont = new Font(Font.FontFamily, EnglishFontPt)) {
                    enH = TextRenderer.MeasureText(g, line.En, enFont, proposed, WrapTextFlags).Height;
                    if (zhH > 0) enGap = S(5);
                }
            }
            if (st.Layout!=null) {
                using (var ocrFont = new Font(Font.FontFamily, 8.5f)) {
                    ocrH = Math.Min(S(180), TextRenderer.MeasureText(g, CaptionFooter(st), ocrFont, proposed, WrapTextFlags).Height);
                    if (zhH + enH > 0) ocrGap = S(5);
                }
            }
        }

        void UpdateWindowSizeAndPosition(bool keepInsideScreen) {
            int width = Math.Max(MinimumSize.Width, Math.Min(S(1600), ActiveWidth));
            int topH = focusMode ? S(32) : S(42);
            int headerRowH = focusMode ? S(38) : S(44);
            int bottomPad = S(8);
            int targetHeight = topH + headerRowH + bottomPad;

            if (TranslationVisible) {
                int textW = BodyTextWidth(width);
                int zhH, enGap, enH, ocrGap, ocrH;
                using (var mg = CreateGraphics()) {
                    MeasureBodyHeights(mg, textW, currentStatus, out zhH, out enGap, out enH, out ocrGap, out ocrH);
                }
                int contentH = zhH + enGap + enH + ocrGap + ocrH;
                int maxBody = S(420);
                int bodyH = Math.Min(maxBody, Math.Max(S(26), contentH + S(12)));
                int minExpanded = topH + headerRowH + bodyH + S(2);
                targetHeight = Math.Max(minExpanded, userExpandedHeight);
            }

            if(!TranslationVisible && currentStatus!=null && currentStatus.Layout!=null) {
                using(var f=new Font(Font.FontFamily,8.5f))
                    targetHeight+=Math.Min(S(180),TextRenderer.MeasureText(CaptionFooter(currentStatus),f,
                        new Size(BodyTextWidth(width),Int32.MaxValue),WrapTextFlags).Height)+S(6);
            }
            if (Width != width || Height != targetHeight) {
                autoSizing = true;
                try {
                    Size = new Size(width, targetHeight);
                    if (keepInsideScreen) EnsureVisibleOnAnyMonitor();
                    if (IsHandleCreated && Visible) {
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

        static string FirstDroppedScript(IDataObject data) {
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
            if (path == null) return;
            try {
                LoadScriptFile(path, null, true);
            } catch (Exception error) {
                ApplyMonitorStatus(new ScriptOcrStatus { State = ScriptWatchState.Error, Message = "拖入解析失败：" + error.Message });
            }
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
                if (previewForm != null && !previewForm.IsDisposed) previewForm.CloseForOwnerDispose();
                sourceTimer.Dispose();
                sourceVersion++;
                monitor.Dispose();
                hotkeyHost.Dispose();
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
                if (!owner.focusMode) return;
                var p = owner.hudPalette ?? CreateHudPalette(Palette.Find("浅樱粉"));
                int rightLimit = Math.Max(owner.S(80), owner.btnMore.Left - owner.S(8));
                string caption = owner.clickThrough
                    ? (owner.hotkeyAvailable ? "穿透 · Alt+L解锁" : "穿透中")
                    : (owner.SelectedEpisode != "全部集数" ? "专注 · " + owner.SelectedEpisode : "专注模式");
                using (var f = new Font(owner.Font.FontFamily, 8.5f)) {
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

        sealed class HudBodyPanel : Panel {
            readonly ScriptOverlayForm owner;
            internal HudBodyPanel(ScriptOverlayForm owner) {
                this.owner = owner;
                DoubleBuffered = true;
                ResizeRedraw = true;
                Padding = Padding.Empty;
                Margin = Padding.Empty;
            }

            protected override void WndProc(ref Message m) {
                if (m.Msg == WmNcHitTest) {
                    if (owner.clickThrough) { m.Result = new IntPtr(-1); return; }
                    Point formPt = owner.PointToClient(CursorPositionFromLParam(m.LParam));
                    if (owner.HitTestResizeBorder(formPt) != 0) {
                        m.Result = new IntPtr(-1); // Pass edge/corner hits up to ScriptOverlayForm for resizing.
                        return;
                    }
                }
                base.WndProc(ref m);
            }

            protected override void OnPaint(PaintEventArgs e) {
                base.OnPaint(e);
                var g = e.Graphics;
                g.SmoothingMode = SmoothingMode.AntiAlias;
                var p = owner.hudPalette ?? CreateHudPalette(Palette.Find("浅樱粉"));
                var st = owner.currentStatus;
                int padX = owner.S(12);
                int rowY = owner.S(4);
                int rowH = owner.focusMode ? owner.S(30) : owner.S(34);
                bool narrow = Width < owner.S(340);

                Rectangle region = owner.savedRegion;
                string rightHint = owner.clickThrough
                    ? (owner.hotkeyAvailable ? "穿透 · Alt+L" : "穿透中")
                    : owner.sourceHint.Length>0 ? owner.sourceHint : (narrow ? "" : "v" + owner.ocrModel + (region.Width >= 16 ? " · " + region.Width + "×" + region.Height : ""));

                using (var hintFont = new Font(owner.Font.FontFamily, 8.5f))
                using (var speakerFont = new Font(owner.Font.FontFamily, owner.focusMode ? 12f : 13.5f, FontStyle.Bold))
                using (var badgeFont = new Font(owner.Font.FontFamily, owner.focusMode ? 8.5f : 9f, FontStyle.Bold))
                using (var zhFont = new Font(owner.Font.FontFamily, owner.TranslationFontPt))
                using (var enFont = new Font(owner.Font.FontFamily, owner.EnglishFontPt))
                using (var ocrFont = new Font(owner.Font.FontFamily, 8.5f))
                using (var statusFont = new Font(owner.Font.FontFamily, owner.focusMode ? 9.5f : 10f)) {
                    int hintW = 0;
                    if (!String.IsNullOrEmpty(rightHint)) {
                        Size hintSz = TextRenderer.MeasureText(g, rightHint, hintFont, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                        hintW = Math.Min(owner.S(165), hintSz.Width + owner.S(6));
                    }
                    Rectangle hintRect = new Rectangle(Width - padX - hintW, rowY, hintW, rowH);

                    if (st != null && st.State == ScriptWatchState.Matched && st.Match != null && st.Match.Line != null) {
                        var line = st.Match.Line;
                        string speaker = String.IsNullOrEmpty(line.Speaker) ? "旁白" : line.Speaker;
                        string tag = String.IsNullOrEmpty(line.Tag) ? "开口" : line.Tag;
                        string matchText = st.ManualAnchor ? "手动定位" : st.Proof != null ? st.Proof.Label : "已定位";
                        string metaText = (narrow || String.IsNullOrEmpty(line.Ep) ? "" : line.Ep + " · ") + matchText;
                        if(owner.sourceHint.Length>0)metaText=owner.sourceHint+" · "+matchText;
                        if (owner.clickThrough) metaText = owner.hotkeyAvailable ? "穿透 · Alt+L" : "穿透";

                        Size metaSz = TextRenderer.MeasureText(g, metaText, hintFont, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                        int metaW = Math.Min(Math.Min(Width/2,owner.S(210)), metaSz.Width + owner.S(4));
                        Rectangle metaRect = new Rectangle(Width - padX - metaW, rowY, metaW, rowH);
                        TextRenderer.DrawText(g, metaText, hintFont, metaRect, st.Proof != null && st.Proof.NeedsReview ? Color.FromArgb(253, 218, 120) : p.Muted, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

                        Size badgeTextSz = TextRenderer.MeasureText(g, tag, badgeFont, Size.Empty, TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                        int dotSz = owner.S(7);
                        int badgeH = owner.focusMode ? owner.S(22) : owner.S(26);
                        int badgeW = owner.S(8) + dotSz + owner.S(5) + badgeTextSz.Width + owner.S(10);
                        int maxSpeakerW = Math.Max(owner.S(36), metaRect.Left - padX - badgeW - owner.S(12));
                        Size speakerSz = TextRenderer.MeasureText(g, speaker, speakerFont, new Size(maxSpeakerW, rowH), TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                        int speakerW = Math.Min(maxSpeakerW, speakerSz.Width + owner.S(2));

                        Rectangle speakerRect = new Rectangle(padX, rowY, speakerW, rowH);
                        TextRenderer.DrawText(g, speaker, speakerFont, speakerRect, Color.FromArgb(248, 250, 252), TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

                        Rectangle badgeRect = new Rectangle(speakerRect.Right + owner.S(8), rowY + (rowH - badgeH) / 2, badgeW, badgeH);
                        Color dot, fill, border, bText;
                        TagVisualColors(tag, out dot, out fill, out border, out bText);
                        using (var path = RoundedTrayMenu.Shape(badgeRect, badgeH / 2)) {
                            using (var br = new SolidBrush(fill)) g.FillPath(br, path);
                            using (var pen = new Pen(border, 1.1f)) g.DrawPath(pen, path);
                        }
                        Rectangle dotRect = new Rectangle(badgeRect.X + owner.S(8), badgeRect.Y + (badgeH - dotSz) / 2, dotSz, dotSz);
                        using (var db = new SolidBrush(dot)) g.FillEllipse(db, dotRect);
                        Rectangle btRect = new Rectangle(dotRect.Right + owner.S(5), badgeRect.Y, badgeRect.Right - dotRect.Right - owner.S(10), badgeH);
                        TextRenderer.DrawText(g, tag, badgeFont, btRect, bText, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);

                        if (owner.TranslationVisible) {
                            int transTop = rowY + rowH + owner.S(4);
                            int textLeft = owner.TextLeftOffset;
                            int textW = owner.BodyTextWidth(Width);
                            int zhH, enGap, enH, ocrGap, ocrH;
                            owner.MeasureBodyHeights(g, textW, st, out zhH, out enGap, out enH, out ocrGap, out ocrH);

                            int availH = Math.Max(owner.S(24), Height - transTop - owner.S(8));
                            int blockH = Math.Max(owner.S(16), Math.Min(availH, zhH + enGap + enH));
                            int barW = Math.Max(3, owner.S(3));
                            Rectangle accentBar = new Rectangle(padX, transTop + owner.S(3), barW, Math.Max(owner.S(14), blockH - owner.S(4)));
                            using (var barPath = RoundedTrayMenu.Shape(accentBar, Math.Max(1, barW / 2)))
                            using (var barBrush = new SolidBrush(p.Accent)) {
                                g.FillPath(barBrush, barPath);
                            }

                            int yCursor = transTop;
                            if (zhH > 0) {
                                int drawZhH = Math.Min(zhH, Math.Max(0, Height - yCursor - owner.S(6)));
                                if (drawZhH > 0) {
                                    TextRenderer.DrawText(g, line.Zh, zhFont, new Rectangle(textLeft, yCursor, textW, drawZhH + owner.S(2)), Color.FromArgb(245, 248, 252), WrapTextFlags);
                                    yCursor += zhH + enGap;
                                }
                            }
                            if (enH > 0) {
                                int drawEnH = Math.Min(enH, Math.Max(0, Height - yCursor - owner.S(6)));
                                if (drawEnH > 0) {
                                    TextRenderer.DrawText(g, line.En, enFont, new Rectangle(textLeft, yCursor, textW, drawEnH + owner.S(2)), Color.FromArgb(182, 206, 238), WrapTextFlags);
                                    yCursor += enH;
                                }
                            }
                            if (ocrH > 0) {
                                yCursor += ocrGap;
                                int drawOcrH = Math.Min(ocrH, Math.Max(0, Height - yCursor - owner.S(4)));
                                if (drawOcrH > 0) {
                                    TextRenderer.DrawText(g, owner.CaptionFooter(st), ocrFont, new Rectangle(textLeft, yCursor, textW, drawOcrH + owner.S(2)), p.Muted, WrapTextFlags);
                                }
                            }
                        }
                    } else {
                        if (hintW > 0) {
                            TextRenderer.DrawText(g, rightHint, hintFont, hintRect, p.Muted, TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                        }
                        string msg = st == null || String.IsNullOrEmpty(st.Message) ? "监听中 · 等待画面字幕…" : st.Message;
                        Color msgColor = (st != null && (st.State == ScriptWatchState.Error || st.State == ScriptWatchState.MissingRuntime))
                            ? Color.FromArgb(255, 140, 140)
                            : (st != null && st.State == ScriptWatchState.Unmatched ? Color.FromArgb(252, 211, 77) : p.Muted);
                        int dotSize = owner.S(7);
                        Color dotCol = (st != null && st.State == ScriptWatchState.WaitingSubtitle) ? Color.FromArgb(34, 197, 94) : p.Accent;
                        using (var db = new SolidBrush(dotCol)) g.FillEllipse(db, padX, rowY + (rowH - dotSize) / 2, dotSize, dotSize);
                        int msgRight = hintW > 0 ? hintRect.Left - owner.S(8) : Width - padX;
                        Rectangle msgRect = new Rectangle(padX + dotSize + owner.S(8), rowY, Math.Max(owner.S(50), msgRight - (padX + dotSize + owner.S(8))), rowH);
                        TextRenderer.DrawText(g, msg, statusFont, msgRect, msgColor, TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
                    }
                }

                if(!owner.TranslationVisible && st!=null && st.Layout!=null) {
                    using(var f=new Font(owner.Font.FontFamily,8.5f))
                        TextRenderer.DrawText(g,owner.CaptionFooter(st),f,new Rectangle(owner.TextLeftOffset,
                            rowY+rowH+owner.S(4),owner.BodyTextWidth(Width),Math.Max(1,Height-rowY-rowH-owner.S(6))),p.Muted,WrapTextFlags);
                }
                // Bottom-right subtle resize grip when unlocked
                if (!owner.clickThrough) {
                    using (var pen = new Pen(Color.FromArgb(120, p.Muted), Math.Max(1f, owner.S(1)))) {
                        int x2 = Width - owner.S(5), y2 = Height - owner.S(5);
                        g.DrawLine(pen, x2 - owner.S(8), y2, x2, y2 - owner.S(8));
                        g.DrawLine(pen, x2 - owner.S(4), y2, x2, y2 - owner.S(4));
                    }
                }
            }
        }
    }
}
