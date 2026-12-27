using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        readonly Dictionary<string, Panel> pages = new Dictionary<string, Panel>();
        readonly Dictionary<string, SoftButton> navigation = new Dictionary<string, SoftButton>();
        readonly Dictionary<string, Panel> resolvePages = new Dictionary<string, Panel>();
        readonly Dictionary<string, SoftButton> resolveTabs = new Dictionary<string, SoftButton>();
        readonly ToolTip statusTip = new ToolTip { AutoPopDelay = 30000, InitialDelay = 350, ReshowDelay = 100 };
        readonly ToolTip shortcutTip = new ToolTip { AutoPopDelay = 2800, InitialDelay = 650, ReshowDelay = 350 };
        const int NavigationSpacing = 8;
        PageHost content, resolveContent;
        LayoutViewport workspace;
        bool workspaceReady, slimNavigation, shortNavigation;
        NavigationRail navigationRail;
        string currentPage;
        CaptionPin captionPin;
        bool navigationMotionForTest;
        Label pageHeading, projectLabel, statusLabel, versionLabel;
        StatusBadge connectionBadge;
        ModernHomeCard resolveCard;
        TableLayoutPanel shell;
        SoftButton statusDetails, dismissStatus;
        SoftProgressBar progress;

        void BuildShell() {
            shell = new TableLayoutPanel {
                Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 3, Margin = Padding.Empty
            };
            shell.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 192));
            shell.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 80));
            shell.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            shell.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
            Controls.Add(shell);

            var sidebar = BuildSidebar();
            shell.Controls.Add(sidebar, 0, 0);
            shell.SetRowSpan(sidebar, 3);
            shell.Controls.Add(BuildHeader(), 1, 0);
            content = new PageHost { Dock = DockStyle.Fill, Margin = Padding.Empty };
            workspace = new LayoutViewport(content);
            shell.Controls.Add(workspace, 1, 1);
            shell.Controls.Add(BuildFooter(), 1, 2);
        }

        void FitWorkspace() {
            if (!workspaceReady || IsDisposed || WindowState == FormWindowState.Minimized) return;
            bool slim = ClientSize.Width < UI.Px(this, 1060);
            bool compact = ClientSize.Height < UI.Px(this, 508);
            if (slimNavigation != slim || shortNavigation != compact) {
                slimNavigation = slim;
                shortNavigation = compact;
                shell.SuspendLayout();
                navigationRail.SuspendLayout();
                try {
                    shell.ColumnStyles[0].Width = UI.Px(this, slim ? 66 : 192);
                    var size = new Size(UI.Px(this, slim ? 46 : 166), UI.Px(this, compact ? 38 : 46));
                    var margin = new Padding(0, 0, 0, UI.Px(this, compact ? 5 : NavigationSpacing));
                    foreach (var button in navigation.Values) {
                        button.Size = size;
                        button.Margin = margin;
                    }
                } finally {
                    navigationRail.ResumeLayout(true);
                    shell.ResumeLayout(true);
                }
            }
            int height = currentPage == "文件工具" ? 310 : currentPage == "录屏" ? 270
                : currentPage == "设置" ? 462
                : currentPage == "首页" ? 380 : 514;
            int width = currentPage == "首页" ? 640 : 722;
            workspace.SetContentMinimum(new Size(UI.Px(this, width), UI.Px(this, height)));
        }

        void SetShortcutHint(SoftButton button, string title, string shortcut) {
            button.AccessibleName = button.Text;
            button.AccessibleDescription = "快捷键 " + shortcut;
            shortcutTip.SetToolTip(button, title + "    " + shortcut);
        }

        Control BuildSidebar() {
            var sidebar = new ChromePanel {
                Dock = DockStyle.Fill, RightDivider = true, Margin = Padding.Empty, Padding = new Padding(0, 0, 1, 0)
            };
            var table = UI.Stack(sidebar, 80, 0);
            table.Padding = Padding.Empty;
            var brand = new TableLayoutPanel {
                Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Margin = Padding.Empty,
                Padding = new Padding(14, 14, 4, 14)
            };
            brand.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 48));
            brand.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            brand.RowStyles.Add(new RowStyle(SizeType.Percent, 55));
            brand.RowStyles.Add(new RowStyle(SizeType.Percent, 45));
            var avatar = new PictureBox {
                Image = Icon.ToBitmap(), SizeMode = PictureBoxSizeMode.Zoom, Size = new Size(38, 38),
                Anchor = AnchorStyles.Left, Margin = Padding.Empty
            };
            avatar.Disposed += (s, e) => avatar.Image.Dispose();
            EventHandler shapeAvatar = (s, e) => {
                var old = avatar.Region;
                using (var path = RoundedTrayMenu.Shape(avatar.ClientRectangle, Math.Max(4, avatar.Width / 4)))
                    avatar.Region = new Region(path);
                if (old != null) old.Dispose();
            };
            avatar.SizeChanged += shapeAvatar;
            shapeAvatar(avatar, EventArgs.Empty);
            brand.Controls.Add(avatar, 0, 0);
            brand.SetRowSpan(avatar, 2);
            var title = UI.Label(ToolboxName);
            title.Margin = Padding.Empty;
            title.Dock = DockStyle.Fill;
            title.TextAlign = ContentAlignment.BottomLeft;
            title.Font = new Font(Font.FontFamily, 10.5f, FontStyle.Bold);
            brand.Controls.Add(title, 1, 0);
            versionLabel = new Label {
                Name = "BrandVersionTag", Text = "v" + Application.ProductVersion, UseMnemonic = false,
                Font = new Font(Font.FontFamily, 9f), Dock = DockStyle.Fill, Margin = new Padding(0, 2, 0, 0)
            };
            brand.Controls.Add(versionLabel, 1, 1);
            brand.SizeChanged += (s, e) => {
                title.Visible = versionLabel.Visible = !slimNavigation;
            };
            table.Controls.Add(brand, 0, 0);

            navigationRail = new NavigationRail {
                Dock = DockStyle.Fill, Padding = new Padding(12, 10, 6, 12), Margin = Padding.Empty,
                FlowDirection = FlowDirection.TopDown, WrapContents = false
            };
            for (int i = 0; i < modules.Count; i++) {
                var module = modules[i];
                var button = UI.Button(module.Name, (s, e) => Navigate(module.Name), 166);
                button.Name = "Navigate" + i;
                button.Navigation = button.ExternalIndicator = true;
                button.SelectionProgress = 0;
                button.TabIndex = i;
                button.Height = 46;
                button.Margin = new Padding(0, 0, 0, NavigationSpacing);
                button.Icon = module.Icon;
                SetShortcutHint(button, module.Title, "Ctrl+" + (i + 1));
                navigationRail.Controls.Add(button);
                navigation.Add(module.Name, button);
            }
            table.Controls.Add(navigationRail, 0, 1);
            return sidebar;
        }

        TableLayoutPanel ShellBar(string name, bool header) {
            var bar = new TableLayoutPanel {
                Name = name, Dock = DockStyle.Fill, RowCount = 1, Margin = Padding.Empty,
                Padding = header ? new Padding(18, 10, 18, 10) : new Padding(18, 8, 18, 8)
            };
            bar.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            bar.Paint += (s, e) => {
                if (CurrentPalette == null || bar.Height < 2) return;
                int y = header ? bar.Height - 1 : 0;
                using (var pen = new Pen(CurrentPalette.Line))
                    e.Graphics.DrawLine(pen, bar.Padding.Left, y, bar.Width - bar.Padding.Right, y);
            };
            return bar;
        }

        Control BuildHeader() {
            var bar = ShellBar("MainHeader", true);
            bar.ColumnCount = 4;
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            pageHeading = new Label {
                Name = "PageHeading", AutoSize = true, UseMnemonic = false, Anchor = AnchorStyles.Left,
                Font = new Font(Font.FontFamily, 18, FontStyle.Bold), Margin = Padding.Empty
            };
            projectLabel = new Label {
                Name = "ProjectContext", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true, UseMnemonic = false, Margin = new Padding(18, 0, 12, 0)
            };
            TrackFullText(projectLabel);
            connectionBadge = new StatusBadge {
                Name = "ConnectionStatus", Text = "未连接达芬奇", Tone = BadgeTone.Neutral, Height = 30,
                Anchor = AnchorStyles.Right, Margin = new Padding(0, 0, 16, 0)
            };
            var search = UI.Button("查找工具", (s, e) => ShowToolFinder(), 118);
            search.Name = "FindTool";
            SetShortcutHint(search, search.Text, "Ctrl+K");
            search.Icon = Icons.Search;
            search.Anchor = AnchorStyles.Right;
            search.Margin = Padding.Empty;
            bar.Controls.Add(pageHeading, 0, 0);
            bar.Controls.Add(projectLabel, 1, 0);
            bar.Controls.Add(connectionBadge, 2, 0);
            bar.Controls.Add(search, 3, 0);
            return bar;
        }

        Control BuildFooter() {
            var bar = ShellBar("MainFooter", false);
            bar.ColumnCount = 4;
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            bar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            statusLabel = new Label {
                Name = "MainStatus", Dock = DockStyle.Fill, Margin = Padding.Empty,
                TextAlign = ContentAlignment.MiddleLeft, AutoEllipsis = true, UseMnemonic = false
            };
            progress = new SoftProgressBar {
                Width = 160, Height = 36, Anchor = AnchorStyles.Right, Visible = false, Style = ProgressBarStyle.Continuous
            };
            progress.VisibleChanged += (s, e) => FitStatusBar();
            statusDetails = UI.Button("查看详情", (s, e) =>
                UI.ShowInfo(this, CurrentPalette, "操作详情", statusLabel.Text), 100);
            statusDetails.Anchor = AnchorStyles.Right;
            statusDetails.Margin = new Padding(12, 0, 0, 0);
            statusDetails.Visible = false;
            dismissStatus = UI.Button("收起", (s, e) => SetStatus(""), 68);
            dismissStatus.Anchor = AnchorStyles.Right;
            dismissStatus.Visible = false;
            dismissStatus.Ghost = true;
            dismissStatus.Margin = new Padding(6, 0, 0, 0);
            statusTip.SetToolTip(dismissStatus, "收起当前消息，不影响任务运行");
            bar.Controls.Add(statusLabel, 0, 0);
            bar.Controls.Add(progress, 1, 0);
            bar.Controls.Add(statusDetails, 2, 0);
            bar.Controls.Add(dismissStatus, 3, 0);
            return bar;
        }

        void FitStatusBar() {
            if (shell == null || shell.IsDisposed || statusDetails == null || !Visible) return;
            bool message = statusLabel.Text.Length != 0;
            statusDetails.Visible = message;
            dismissStatus.Visible = message && !progress.Visible;
            int height = message || progress.Visible ? UI.Px(this, 82) : 0;
            if (shell.RowStyles[2].Height != height) shell.RowStyles[2].Height = height;
        }

        void TrackFullText(Label label) {
            statusTip.SetToolTip(label, label.Text);
            label.TextChanged += (s, e) => {
                if (!IsDisposed && !Disposing && !exiting) statusTip.SetToolTip(label, label.Text);
            };
        }

        internal void SetStatus(string message) {
            if (exiting || IsDisposed || Disposing) return;
            string next = (message ?? "").Replace("\r\n", "\n").Replace("\r", "\n");
            if (statusLabel.Text == next) return;
            statusLabel.Text = next;
            statusTip.SetToolTip(statusLabel, next);
            FitStatusBar();
        }

        void UpdatePin() {
            if (captionPin != null) captionPin.SetState(CurrentPalette, TopMost);
        }

        void TogglePin() {
            bool next = !TopMost, previous = Preferences.AlwaysOnTop;
            Preferences.AlwaysOnTop = next;
            try { Preferences.Save(); }
            catch (Exception error) {
                Preferences.AlwaysOnTop = previous;
                SetStatus("置顶设置保存失败：" + error.Message);
                return;
            }
            TopMost = next;
            UpdatePin();
        }

        Panel Page(string name) {
            var page = new BufferedPanel { Name = name, Dock = DockStyle.Fill, Visible = false };
            pages.Add(name, page);
            content.Controls.Add(page);
            return page;
        }

        internal void Navigate(string name) {
            Panel next;
            if (name == null || !pages.TryGetValue(name, out next) || name == currentPage) return;
            int direction = currentPage == null ? 1 : Math.Sign(navigation[name].TabIndex - navigation[currentPage].TabIndex);
            bool animate = currentPage != null && NavigationMotion;
            currentPage = name;
            FitWorkspace();
            workspace.ResetPosition();
            pageHeading.Text = name == "首页" ? "工作台" : name;
            content.Switch(next, animate, direction);
            navigationRail.Select(navigation[name], animate);
            if (name == "窗口管理") {
                if (!testMode) {
                    windowManager.PrepareDefault();
                    windowManager.RefreshMonitors();
                    windowManager.Refresh();
                }
                UpdateWindowView();
            }
#if RECORDING
            SyncCaptureTimers();
#endif
        }

        bool NavigationMotion {
            get {
                return (!testMode || navigationMotionForTest) && Visible && WindowState != FormWindowState.Minimized
                    && (navigationMotionForTest || NavigationEffects.Enabled);
            }
        }

        protected override bool ProcessCmdKey(ref Message msg, Keys keys) {
            if (keys == (Keys.Control | Keys.K)) {
                ShowToolFinder();
                return true;
            }
            if ((keys & Keys.Modifiers) == Keys.Control) {
                int index = (int)(keys & Keys.KeyCode) - (int)Keys.D1;
                if (index >= 0 && index < modules.Count) {
                    Navigate(modules[index].Name);
                    navigation[currentPage].Focus();
                    return true;
                }
            }
            if (currentPage == "达芬奇" && currentResolveView == "时间线" && TryTimelineShortcut(keys))
                return true;
            return base.ProcessCmdKey(ref msg, keys);
        }

        void ShowToolFinder() {
            if (exiting || upgradeExitRequested) return;
            ToolDestination choice;
            using (var finder = new ToolFinder(this, tools)) {
                if (finder.ShowDialog(this) != DialogResult.OK) return;
                choice = finder.Destination;
            }
            if (!IsDisposed && !exiting && choice != null) choice.Open();
        }

        void BuildHome() {
            var grid = new TableLayoutPanel {
                Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(11),
                ColumnCount = RecordingBuild ? 3 : 2, RowCount = 2
            };
            for (int i = 0; i < grid.ColumnCount; i++)
                grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / grid.ColumnCount));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 52));
            grid.RowStyles.Add(new RowStyle(SizeType.Percent, 48));
            Page("首页").Controls.Add(grid);
            int slot = 0;
            foreach (var module in modules.Where(item => item.Description != "")) {
                var item = module;
                var card = new ModernHomeCard {
                    Dock = DockStyle.Fill, Margin = new Padding(7), Name = "Home" + item.Name,
                    CardIcon = item.Icon, CardTitle = item.Title, CardDescription = item.Description,
                    TabIndex = slot
                };
                card.Click += (s, e) => Navigate(item.Name);
                shortcutTip.SetToolTip(card, shortcutTip.GetToolTip(navigation[item.Name]));
                grid.Controls.Add(card, slot % grid.ColumnCount, slot / grid.ColumnCount);
                if (item.Name == "达芬奇") {
                    resolveCard = card;
                    if (RecordingBuild) {
                        grid.SetColumnSpan(card, 2);
                        slot++;
                    }
                }
                slot++;
            }
        }

        void SetConnectionState(string text, BadgeTone tone) {
            if (connectionBadge == null) return;
            if (connectionBadge.Text != text) connectionBadge.Text = text;
            if (connectionBadge.Tone != tone) connectionBadge.Tone = tone;
            if (tone != BadgeTone.Success) {
                projectLabel.Text = "";
                if (resolveCard != null) resolveCard.ContextText = "";
            }
        }

        internal void ApplyTheme() {
            content.Finish();
            resolveContent.Finish();
            navigationRail.Palette = CurrentPalette;
            navigationRail.Finish();
            CurrentPalette.Apply(this);
            if (trayMenu != null) trayMenu.ApplyTheme(CurrentPalette);
            ApplyWindowTheme(CurrentPalette);
            UpdateCaptureFloatingTheme();
            if (scriptOverlayForm != null && !scriptOverlayForm.IsDisposed) scriptOverlayForm.Style(CurrentPalette);
            UpdatePin();
            if (windowManager != null && windowManager.Options.Border) windowManager.Refresh();
            versionLabel.ForeColor = projectLabel.ForeColor = statusLabel.ForeColor = CurrentPalette.SecondaryText;
            if (selectionLabel != null) selectionLabel.ForeColor = CurrentPalette.SecondaryText;
            if (fileTools != null) fileTools.ApplyTheme(CurrentPalette);
            var note = Controls.Find("SettingsNote", true).FirstOrDefault();
            if (note != null) note.ForeColor = CurrentPalette.SecondaryText;
            Invalidate(true);
        }
    }
}
