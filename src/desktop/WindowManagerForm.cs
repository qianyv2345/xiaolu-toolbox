using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        WindowManager windowManager;
        DataGridView windowGrid;
        SoftCheckBox windowSwitch;
        Label windowRunState, windowHint, windowShortcut, windowSelection, windowDisplays, windowOpacityLabel, windowFeedback;
        TrackBar windowOpacity;
        SoftButton windowMove, windowSavePosition, windowNewRule, windowResetAlpha, windowHide, windowShow, windowUnpin;
        bool updatingWindows, windowStarted;
        sealed class AppImage : IDisposable {
            internal Bitmap Image;
            internal string Name;
            internal AppImage(WindowIdentity id) {
                Name = id.ProcessName;
                if (id.Path.Length > 0) try {
                    using (var icon = Icon.ExtractAssociatedIcon(id.Path)) if (icon != null) Image = icon.ToBitmap();
                    var info = FileVersionInfo.GetVersionInfo(id.Path);
                    if (!String.IsNullOrWhiteSpace(info.FileDescription)) Name = info.FileDescription;
                } catch (Exception e) { if (!(e is IOException || e is UnauthorizedAccessException || e is ArgumentException || e is System.ComponentModel.Win32Exception)) throw; }
                if (Image == null) Image = SystemIcons.Application.ToBitmap();
            }
            public void Dispose() { Image.Dispose(); }
        }
        readonly Dictionary<ManagedWindow,AppImage> windowImages = new Dictionary<ManagedWindow,AppImage>();
        bool WindowBackground { get { return !Visible || WindowState == FormWindowState.Minimized; } }
        string WindowToolboxConflict(int chord) {
            if (chord == Preferences.ImportShortcut) return "此组合已用于素材导入。";
            if (chord == Preferences.FreezeShortcut) return "此组合已用于片尾定格。";
#if RECORDING
            if (chord == (int)captureStartKey || chord == (int)capturePauseKey) return "此组合已用于录屏。";
#endif
            return "";
        }
        static SoftCheckBox WindowCheck(string label, bool value) {
            return new SoftCheckBox { Text = label, Checked = value, AutoSize = true, Margin = new Padding(0,6,14,0) };
        }
        static Label WindowLabel(string text = "") {
            return new Label { Text = text, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft, UseMnemonic = false, AutoEllipsis = true, Margin = Padding.Empty };
        }
        void BuildWindowManagement() {
            windowManager = new WindowManager(Preferences, this, WindowToolboxConflict, () => FreezeConfigPath, () => CurrentPalette);
            var layout = UI.Stack(Page("窗口管理"), 68, 46, 0, 108, 58);
            layout.Padding = new Padding(18, 10, 18, 10);
            layout.Controls.Add(BuildWindowSettings(), 0, 0);
            layout.Controls.Add(BuildWindowActions(), 0, 1);
            layout.Controls.Add(BuildWindowGrid(), 0, 2);
            layout.Controls.Add(BuildWindowSelection(), 0, 3);
            layout.Controls.Add(BuildWindowFeedback(), 0, 4);

            windowSwitch.CheckedChanged += (s,e) => {
                if (updatingWindows) return;
                try { var next = windowManager.Options.Copy(); next.Enabled = windowSwitch.Checked; windowManager.Configure(next, WindowBackground); }
                catch (Exception error) { windowManager.LastMessage = error.Message; SetStatus(error.Message); }
                UpdateWindowView();
            };
            windowManager.Changed += UpdateWindowView;
            bool lastBackground = true;
            Shown += (s,e) => {
                windowStarted = true; lastBackground = WindowBackground;
                if (!testMode) WindowCommand(() => windowManager.Start(WindowBackground));
            };
            EventHandler background = (s,e) => {
                bool now = WindowBackground;
                if (!windowStarted || exiting || lastBackground == now) return;
                lastBackground = now; WindowCommand(() => windowManager.BackgroundChanged(now)); if (!now) UpdateWindowView();
            };
            VisibleChanged += background; Resize += background;
        }

        Control BuildWindowSettings() {
            var card = UI.Card(16, 8);
            card.Margin = new Padding(0, 0, 0, 6);
            windowSwitch = WindowCheck("启用窗口管理", windowManager.Options.Enabled);
            windowSwitch.Name = "WindowManagerEnabled";
            windowSwitch.Margin = new Padding(0, 0, 14, 0);
            windowSwitch.Anchor = AnchorStyles.Left;
            windowRunState = WindowLabel();
            windowRunState.Name = "WindowRunState";
            var state = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 1, ColumnCount = 2, Margin = Padding.Empty };
            state.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            state.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            state.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            state.Controls.Add(windowSwitch, 0, 0);
            state.Controls.Add(windowRunState, 1, 0);
            var header = UI.FlexRow(new Control[] { state,
                UI.Button("全局快捷键", (s, e) => WindowKeysDialog(), 116),
                UI.Button("自动规则", (s, e) => WindowRulesDialog(), 104),
                UI.Button("提示与后台", (s, e) => WindowEffectsDialog(), 116) }, 100);
            state.Dock = DockStyle.Fill;
            header.Padding = Padding.Empty;
            card.Controls.Add(header);
            return card;
        }

        Control BuildWindowActions() {
            windowHint = UI.Label("受管窗口", 128);
            windowShortcut = UI.Label("", 180);
            windowShortcut.Name = "WindowShortcut";
            windowShortcut.AutoEllipsis = true;
            windowHint.Font = new Font(Font.FontFamily, 12.5f, FontStyle.Bold);
            var refresh = UI.Button("刷新列表", (s, e) => WindowCommand(() => {
                windowManager.RefreshMonitors();
                windowManager.Refresh();
            }, "窗口列表和显示器信息已刷新。"), 92);
            refresh.Name = "WindowRefresh";
            refresh.Ghost = true;
            windowHide = UI.Button("隐藏置顶窗口", (s, e) => WindowCommand(() => RunWindowBatch(WindowAction.Hide)), 112);
            windowShow = UI.Button("恢复隐藏窗口", (s, e) => WindowCommand(() => RunWindowBatch(WindowAction.Show)), 112);
            windowUnpin = UI.Button("全部取消置顶", (s, e) => WindowCommand(UnpinAllWindows), 114);
            windowHide.Name = "WindowHide";
            windowShow.Name = "WindowRestore";
            windowUnpin.Name = "WindowUnpinAll";
            windowUnpin.Danger = true;
            statusTip.SetToolTip(windowHide, "仅隐藏由工具箱置顶、当前可见且未最小化的窗口。");
            statusTip.SetToolTip(windowShow, "仅恢复此前由工具箱隐藏的窗口。");
            statusTip.SetToolTip(windowUnpin, "取消全部受管窗口的置顶，同时恢复其中已隐藏的窗口。");
            var actions = UI.FlexRow(new Control[] { windowHint, windowShortcut, refresh, windowHide, windowShow, windowUnpin }, 0, 100);
            actions.ColumnStyles[4].Width += 12;
            windowShow.Margin = new Padding(0, 0, 20, 0);
            // Keep both horizontal anchors. With Dock=Fill, a WinForms Label
            // may restore its requested size when the caption changes.
            windowShortcut.SizeChanged += (s, e) => {
                if (LayoutPrepared && windowShortcut.Visible) FitForegroundShortcut();
            };
            windowShortcut.VisibleChanged += (s, e) => {
                if (windowShortcut.Visible) FitForegroundShortcut();
            };
            return actions;
        }

        void RunWindowBatch(WindowAction action) {
            // Batch notifies once per affected window. Reconcile icons and rows only after the last change.
            if (updatingWindows) return;
            updatingWindows = true;
            try { windowManager.Batch(action); }
            finally { updatingWindows = false; UpdateWindowView(); }
        }

        IEnumerable<ManagedWindow> ManagedPins() {
            return windowManager.Windows.Where(w => w.PinManaged && windowManager.Valid(w));
        }

        void UnpinAllWindows() {
            var targets = new HashSet<ManagedWindow>(ManagedPins());
            if (targets.Count == 0) { UpdateWindowView(); return; }
            using (var dialog = CreateWindowUnpinDialog(targets.Count)) {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
            }
            // Other windows can be pinned or closed via hotkeys while the dialog is open.
            if (!targets.SetEquals(ManagedPins())) {
                windowManager.LastMessage = "置顶窗口列表已变化。请核对后重新操作。";
                UpdateWindowView();
                return;
            }
            RunWindowBatch(WindowAction.UnpinAll);
        }

        Form CreateWindowUnpinDialog(int count) {
            var dialog = UI.Dialog(this, "取消全部受管窗口置顶", 520, 210);
            dialog.MaximizeBox = dialog.MinimizeBox = false;
            var layout = UI.Stack(dialog, 0, 46);
            layout.Controls.Add(WindowLabel("即将取消 " + count + " 个受管窗口的置顶。\r\n其中由工具箱隐藏的窗口也会恢复显示。"), 0, 0);
            var back = UI.Button("返回", (s, e) => dialog.DialogResult = DialogResult.Cancel, 104);
            var apply = UI.Button("全部取消置顶", (s, e) => dialog.DialogResult = DialogResult.OK, 132);
            apply.Danger = true;
            layout.Controls.Add(UI.Row(back, apply), 0, 1);
            dialog.CancelButton = dialog.AcceptButton = back;
            dialog.ActiveControl = back;
            StyleDialog(dialog);
            return dialog;
        }

        Control BuildWindowGrid() {
            windowGrid = UI.Grid();
            windowGrid.Name = "ManagedWindows";
            windowGrid.AccessibleName = "受管窗口";
            windowGrid.MultiSelect = false;
            windowGrid.Columns.Add(new DataGridViewImageColumn {
                Name = "icon", HeaderText = "", Width = 36, AutoSizeMode = DataGridViewAutoSizeColumnMode.None,
                ImageLayout = DataGridViewImageCellLayout.Zoom
            });
            UI.Column(windowGrid, "app", "应用", 100);
            UI.Column(windowGrid, "title", "窗口标题", 224);
            foreach (var column in new DataGridViewColumn[] {
                new DataGridViewTextBoxColumn { Name = "monitor", HeaderText = "显示器", Width = 82 },
                new DataGridViewTextBoxColumn { Name = "state", HeaderText = "状态", Width = 86 },
                new DataGridViewTextBoxColumn { Name = "alpha", HeaderText = "透明度", Width = 88 },
                new DataGridViewButtonColumn { Name = "unpin", HeaderText = "置顶操作", Width = 100 },
                new DataGridViewButtonColumn { Name = "locate", HeaderText = "位置", Width = 68 }
            }) {
                column.AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
                column.SortMode = DataGridViewColumnSortMode.NotSortable;
                windowGrid.Columns.Add(column);
            }
            windowGrid.CellContentClick += (s, e) => {
                if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
                var w = windowGrid.Rows[e.RowIndex].Tag as ManagedWindow;
                string name = windowGrid.Columns[e.ColumnIndex].Name;
                if (w != null && name == "locate") WindowCommand(() => windowManager.Locate(w));
                if (w != null && name == "unpin" && w.PinManaged)
                    WindowCommand(() => windowManager.Unpin(w), "已取消置顶　" + w.Id.Title);
            };
            windowGrid.SelectionChanged += (s, e) => { if (!updatingWindows) UpdateWindowSelection(); };
            return windowGrid;
        }

        Control BuildWindowSelection() {
            RoundCardPanel card;
            var layout = UI.CardStack(out card, 16, 8, true, 12, 46, 46);
            card.Margin = Padding.Empty;
            var title = UI.Label("所选窗口", 90);
            title.Font = new Font(Font.FontFamily, 12.5f, FontStyle.Bold);
            windowSelection = UI.Label("", 160);
            windowSelection.Height = 24;
            windowSelection.AutoEllipsis = true;
            windowMove = UI.Button("移至下一显示器", (s, e) => WithWindow(w => windowManager.MoveNext(w)), 144);
            windowSavePosition = UI.Button("保存位置为规则", (s, e) => WithWindow(w => WindowRuleDialog(w, -1, true)), 148);
            windowNewRule = UI.Button("从所选窗口建规则", (s, e) => WithWindow(w => WindowRuleDialog(w, -1, false)), 158);
            var actions = UI.FlexRow(new Control[] { title, windowSelection, windowMove, windowSavePosition, windowNewRule }, 0, 100);
            layout.Controls.Add(actions, 0, 0);

            windowOpacity = new WindowOpacitySlider {
                Name = "WindowOpacity", AccessibleName = "所选窗口透明度", Minimum = 30, Maximum = 100, Value = 100,
                TickStyle = TickStyle.None, AutoSize = false, Height = 32, SmallChange = 1, LargeChange = 10
            };
            windowOpacityLabel = UI.Label("—", 88);
            windowOpacityLabel.TextAlign = ContentAlignment.MiddleCenter;
            windowResetAlpha = UI.Button("还原透明度", (s, e) => WithWindow(w => windowManager.ResetOpacity(w), "已还原所选窗口的透明度。"), 158);
            var opacity = UI.FlexRow(new Control[] { UI.Label("透明度", 90), windowOpacity, windowOpacityLabel, windowResetAlpha }, 0, 100);
            windowOpacity.Dock = DockStyle.Fill;
            layout.Controls.Add(opacity, 0, 1);
            windowOpacity.ValueChanged += (s, e) => {
                if (!updatingWindows && windowOpacity.Enabled) WithWindow(w => windowManager.Opacity(w, windowOpacity.Value));
            };
            return card;
        }

        Control BuildWindowFeedback() {
            windowDisplays = WindowLabel();
            windowFeedback = WindowLabel();
            windowFeedback.Name = "WindowFeedback";
            var messages = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
            messages.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            messages.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            messages.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            messages.Controls.Add(windowFeedback, 0, 0);
            messages.Controls.Add(windowDisplays, 0, 1);
            var details = UI.Button("窗口详情", (s, e) => UI.ShowInfo(this, CurrentPalette, "窗口管理详情", WindowDetails()), 104);
            details.Name = "WindowDetails";
            details.Ghost = true;
            var row = UI.FlexRow(new Control[] { messages, details }, 100);
            messages.Dock = DockStyle.Fill;
            return row;
        }

        string WindowDetails() {
            var lines = new List<string> { windowRunState.Text, "置顶快捷键　" + foregroundShortcutLabel, windowFeedback.Text, windowDisplays.Text };
            var row = windowGrid.CurrentRow;
            if (row != null) {
                lines.Add("所选窗口");
                lines.Add(Convert.ToString(row.Cells["app"].Value));
                lines.Add(Convert.ToString(row.Cells["title"].Value));
                lines.Add(row.Cells["app"].ToolTipText);
            }
            return String.Join(Environment.NewLine, lines.Where(line => !String.IsNullOrWhiteSpace(line)));
        }

        void ConfigureWindowTray() {
            var menu = new RoundedTrayMenu();
            var group = new ToolStripMenuItem("窗口管理") { DropDown = menu };
            menu.Items.Add("打开窗口管理", null, (s,e) => { Restore(); Navigate("窗口管理"); });
            var toggle = menu.Items.Add("启用窗口管理", null, (s,e) => WindowCommand(() => {
                var next = windowManager.Options.Copy(); next.Enabled = !next.Enabled; windowManager.Configure(next, WindowBackground);
            }));
            var hide = menu.Items.Add("隐藏受管置顶窗口", null, (s,e) => WindowCommand(() => windowManager.Batch(WindowAction.Hide)));
            var show = menu.Items.Add("恢复此前隐藏的窗口", null, (s,e) => WindowCommand(() => windowManager.Batch(WindowAction.Show)));
            var unpin = menu.Items.Add("取消全部受管置顶", null, (s,e) => WindowCommand(() => windowManager.Batch(WindowAction.UnpinAll)));
            group.DropDownOpening += (s,e) => {
                toggle.Text = windowManager.Options.Enabled ? "禁用窗口管理" : "启用窗口管理";
                hide.Enabled = unpin.Enabled = windowManager.Windows.Any(w => w.PinManaged);
                show.Enabled = windowManager.Windows.Any(w => w.Hidden);
            };
            trayMenu.Items.Insert(2, group); trayMenu.ApplyTheme(CurrentPalette);
        }
        void WindowCommand(Action command, string success = null) {
            try {
                if (success != null) windowManager.LastMessage = "";
                command();
                if (success == null) return;
                // A more specific result or warning reported by the manager takes priority.
                if (String.IsNullOrEmpty(windowManager.LastMessage)) windowManager.LastMessage = success;
                UpdateWindowView();
            } catch (Exception error) {
                windowManager.LastMessage = error.Message;
                SetStatus(error.Message);
                UpdateWindowView();
            }
        }
        ManagedWindow SelectedWindow { get { return windowGrid.CurrentRow == null ? null : windowGrid.CurrentRow.Tag as ManagedWindow; } }
        void WithWindow(Action<ManagedWindow> command, string success = null) {
            var w = SelectedWindow;
            if (w != null) WindowCommand(() => command(w), success);
            else { windowManager.LastMessage = "请先在列表中选择窗口。"; UpdateWindowView(); }
        }
        void DisposeWindowImages() { foreach (var img in windowImages.Values) img.Dispose(); windowImages.Clear(); }
        void UpdateWindowView() {
            if (updatingWindows || windowGrid == null || IsDisposed) return;
            if (currentPage != "窗口管理" || WindowBackground) {
                if (!windowManager.Options.Enabled && windowImages.Count > 0) { windowGrid.Rows.Clear(); DisposeWindowImages(); }
                return;
            }
            updatingWindows = true;
            try {
                var manager = windowManager;
                var live = new HashSet<ManagedWindow>(manager.Windows.Where(manager.Valid));
                foreach (DataGridViewRow row in windowGrid.Rows.Cast<DataGridViewRow>().ToArray())
                    if (!live.Contains(row.Tag as ManagedWindow)) windowGrid.Rows.Remove(row);
                foreach (var old in windowImages.Keys.Except(live).ToArray()) { windowImages[old].Dispose(); windowImages.Remove(old); }
                var rows = windowGrid.Rows.Cast<DataGridViewRow>().ToDictionary(row => (ManagedWindow)row.Tag);
                bool canHide = false;
                foreach (var w in live) {
                    DataGridViewRow row;
                    if (!rows.TryGetValue(w, out row)) { row = windowGrid.Rows[windowGrid.Rows.Add()]; row.Tag = w; }
                    AppImage app;
                    if (!windowImages.TryGetValue(w, out app)) { app = new AppImage(w.Id); windowImages.Add(w, app); }
                    int percent = WindowAlpha.Read(w.Handle).Percent;
                    var display = manager.Monitor(w.Handle);
                    bool minimized = WindowNative.IsIconic(w.Handle);
                    bool pinned = WindowNative.IsTop(w.Handle);
                    if (w.PinManaged && !w.Hidden && !minimized && pinned && WindowNative.IsWindowVisible(w.Handle)) canHide = true;
                    string state = w.Hidden ? "已隐藏" : minimized ? "已最小化" : pinned ? "已置顶" : "普通";
                    object[] values = { app.Image, app.Name, w.Id.Title, display == null ? "未知" : display.Label, state,
                        percent < 0 ? "应用控制" : percent + "%", w.PinManaged ? "取消置顶" : "", "定位" };
                    for (int i = 0; i < values.Length; i++) if (!Object.Equals(row.Cells[i].Value, values[i])) row.Cells[i].Value = values[i];
                    row.Cells["app"].ToolTipText = w.Id.Path;
                    row.Cells["title"].ToolTipText = w.Id.Title;
                }
                ApplyWindowActions(canHide, live.Any(w => w.Hidden), live.Any(w => w.PinManaged));
                ApplyWindowStatus(manager.Options, manager.Running, manager.RegisteredCount, manager.KeyWarning, manager.LastMessage);
                windowDisplays.Text = String.Join("　　 ", manager.Monitors.Select(m => m.Label + (m.Primary ? "（主屏）" : "") + "　" +
                    m.Bounds.Width + " × " + m.Bounds.Height + "　" + Math.Round(m.Dpi * 100.0 / 96) + "%"));
                statusTip.SetToolTip(windowDisplays, windowDisplays.Text);
                UpdateWindowSelection();
            } finally { updatingWindows = false; }
        }

        void ApplyWindowActions(bool canHide, bool canRestore, bool canUnpin) {
            windowHide.Enabled = canHide;
            windowShow.Enabled = canRestore;
            windowUnpin.Enabled = canUnpin;
        }

        string foregroundShortcutLabel = "";

        void FitForegroundShortcut() {
            string label = windowShortcut.Width < UI.Px(this, 154) ? foregroundShortcutLabel
                : "置顶快捷键　" + foregroundShortcutLabel;
            if (windowShortcut.Text != label) windowShortcut.Text = label;
        }

        void ApplyWindowStatus(WindowOptions options, bool running, int registered, string warning, string message) {
            windowSwitch.Checked = options.Enabled;
            windowRunState.Text = !options.Enabled ? "已关闭" : !running ? "后台快捷键与规则已暂停" : "运行中　·　" + registered + " 个快捷键";
            windowHint.Text = "受管窗口　" + windowGrid.RowCount;
            int foreground = options.KeysByAction[(int)WindowAction.Foreground];
            string key = WindowChord.Describe(foreground);
            foregroundShortcutLabel = key;
            FitForegroundShortcut();
            statusTip.SetToolTip(windowShortcut, "当前窗口置顶 / 取消　" + key);
            string empty;
            if (!options.Enabled) empty = foreground == 0
                ? "窗口管理已关闭\r\n可先在「全局快捷键」中设置置顶键，再启用窗口管理。"
                : "窗口管理已关闭\r\n勾选「启用窗口管理」后，即可使用快捷键置顶窗口。";
            else if (!running) empty = "快捷键和自动规则已暂停。";
            else if (foreground == 0 || registered == 0)
                empty = "暂无受管窗口\r\n请在「全局快捷键」中设置当前窗口置顶快捷键。";
            else if (!String.IsNullOrEmpty(warning))
                empty = "暂无受管窗口\r\n部分快捷键不可用，请在「全局快捷键」中检查设置。";
            else empty = "暂无受管窗口\r\n切换到目标窗口，按 " + key + " 置顶。再次按下可取消置顶。";
            ((RoundedGrid)windowGrid).EmptyMessage = empty;
            var notices = new[] { warning, message }.Where(s => !String.IsNullOrWhiteSpace(s)).Distinct();
            string hint = options.Enabled ? "隐藏操作仅针对当前可见且未最小化的受管置顶窗口。" : "可先设置快捷键和自动规则，启用窗口管理后生效。";
            windowFeedback.Text = String.Join("　", notices.DefaultIfEmpty(hint));
            statusTip.SetToolTip(windowFeedback, windowFeedback.Text);
        }

        void UpdateWindowSelection() {
            bool before = updatingWindows;
            updatingWindows = true;
            try {
                var w = SelectedWindow;
                bool valid = windowManager.Valid(w);
                ApplyWindowSelection(valid, valid ? WindowAlpha.Read(w.Handle).Percent : 100,
                    valid && w.OriginalAlpha.HasValue, windowManager.Monitors.Count);
            } finally { updatingWindows = before; }
        }

        void ApplyWindowSelection(bool valid, int percent, bool canReset, int monitors) {
            var row = windowGrid.CurrentRow;
            string caption = valid && row != null ? Convert.ToString(row.Cells["title"].Value) : "";
            if (valid && row != null && String.IsNullOrWhiteSpace(caption)) caption = Convert.ToString(row.Cells["app"].Value);
            windowSelection.Text = valid ? caption : "未选择窗口";
            statusTip.SetToolTip(windowSelection, caption);
            windowOpacity.Enabled = valid && percent >= 0;
            windowOpacity.Value = Math.Max(30, Math.Min(100, percent));
            windowOpacityLabel.Text = !valid ? "—" : percent < 0 ? "应用控制" : percent + "%";
            windowResetAlpha.Enabled = valid && canReset;
            windowMove.Enabled = valid && monitors > 1;
            windowSavePosition.Enabled = windowNewRule.Enabled = valid;
        }
    }
}
