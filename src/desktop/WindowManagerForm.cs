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
        Label windowRunState, windowHint, windowDisplays, windowOpacityLabel, windowFeedback;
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
            var layout = UI.Stack(Page("窗口管理"), 50, 54, 40, 0, 48, 46, 34, 48);
            windowSwitch = WindowCheck("启用窗口管理", windowManager.Options.Enabled);
            windowSwitch.Name = "WindowManagerEnabled";
            windowRunState = WindowLabel();
            var header = UI.FlexRow(new Control[] { windowSwitch, windowRunState,
                UI.Button("全局快捷键", (s,e) => WindowKeysDialog(), 116), UI.Button("自动规则", (s,e) => WindowRulesDialog(), 105),
                UI.Button("提示与后台", (s,e) => WindowEffectsDialog(), 118) }, 0,100,0,0,0);
            windowSwitch.Anchor = AnchorStyles.Left;
            windowRunState.Dock = DockStyle.Fill;
            windowRunState.Margin = new Padding(0, 0, windowRunState.Margin.Right, 0);
            layout.Controls.Add(header, 0,0);
            windowHide = UI.Button("隐藏置顶窗口", (s,e) => WindowCommand(() => windowManager.Batch(WindowAction.Hide)), 126);
            windowShow = UI.Button("恢复隐藏窗口", (s,e) => WindowCommand(() => windowManager.Batch(WindowAction.Show)), 126);
            windowUnpin = UI.Button("全部取消置顶", (s,e) => WindowCommand(() => windowManager.Batch(WindowAction.UnpinAll)), 126);
            layout.Controls.Add(UI.Row(UI.Button("刷新列表", (s,e) => { windowManager.RefreshMonitors(); windowManager.Refresh(); UpdateWindowView(); }, 105),
                windowHide, windowShow, windowUnpin), 0,1);
            windowHint = WindowLabel(); layout.Controls.Add(windowHint, 0,2);
            windowGrid = UI.Grid(); windowGrid.Name = "ManagedWindows"; windowGrid.MultiSelect = false;
            windowGrid.Columns.Add(new DataGridViewImageColumn { Name = "icon", HeaderText = "", Width = 36, AutoSizeMode = DataGridViewAutoSizeColumnMode.None, ImageLayout = DataGridViewImageCellLayout.Zoom });
            UI.Column(windowGrid,"app","应用",115); UI.Column(windowGrid,"title","窗口标题",210); UI.Column(windowGrid,"monitor","显示器",73);
            UI.Column(windowGrid,"state","状态",76); UI.Column(windowGrid,"alpha","透明度",66);
            foreach (var name in new[] { "unpin", "locate" }) windowGrid.Columns.Add(new DataGridViewButtonColumn {
                Name = name, HeaderText = name == "unpin" ? "置顶操作" : "位置", FillWeight = name == "unpin" ? 84 : 56,
                SortMode = DataGridViewColumnSortMode.NotSortable });
            foreach (var col in new[] { "monitor", "state", "alpha", "unpin", "locate" }) windowGrid.Columns[col].AutoSizeMode=DataGridViewAutoSizeColumnMode.None;
            windowGrid.Columns["monitor"].Width=80;windowGrid.Columns["state"].Width=82;windowGrid.Columns["alpha"].Width=67;
            windowGrid.Columns["unpin"].Width=100;windowGrid.Columns["locate"].Width=68;
            windowGrid.Columns["app"].FillWeight=100;windowGrid.Columns["title"].FillWeight=230;
            windowGrid.CellContentClick += (s,e) => {
                if (e.RowIndex < 0 || e.ColumnIndex < 0) return;
                var w = windowGrid.Rows[e.RowIndex].Tag as ManagedWindow;
                string name = windowGrid.Columns[e.ColumnIndex].Name;
                if (w != null && name == "locate") WindowCommand(() => windowManager.Locate(w));
                if (w != null && name == "unpin" && w.PinManaged) WindowCommand(() => windowManager.Unpin(w));
            };
            windowGrid.SelectionChanged += (s,e) => { if (!updatingWindows) UpdateWindowSelection(); };
            layout.Controls.Add(windowGrid, 0,3);
            windowOpacity = new WindowOpacitySlider { Name = "WindowOpacity", AccessibleName = "所选窗口透明度", Minimum = 30, Maximum = 100, Value = 100,
                TickStyle = TickStyle.None, AutoSize = false, Height = 32, Width = 210, SmallChange = 1, LargeChange = 10, Margin = new Padding(0,6,6,0) };
            windowOpacityLabel = UI.Label("100%",60);
            windowResetAlpha = UI.Button("还原透明度", (s,e) => WithWindow(w => windowManager.ResetOpacity(w)), 120);
            layout.Controls.Add(UI.Row(UI.Label("所选窗口透明度",115), windowOpacity, windowOpacityLabel, windowResetAlpha),0,4);
            windowOpacity.ValueChanged += (s,e) => { if (!updatingWindows && windowOpacity.Enabled) WithWindow(w => windowManager.Opacity(w, windowOpacity.Value)); };
            windowMove = UI.Button("移至下一显示器", (s,e) => WithWindow(w => windowManager.MoveNext(w)), 146);
            windowSavePosition = UI.Button("保存位置为规则", (s,e) => WithWindow(w => WindowRuleDialog(w, -1, true)), 156);
            windowNewRule = UI.Button("从所选窗口建规则", (s,e) => WithWindow(w => WindowRuleDialog(w, -1, false)), 170);
            layout.Controls.Add(UI.Row(windowMove, windowSavePosition, windowNewRule),0,5);
            windowDisplays = WindowLabel(); layout.Controls.Add(windowDisplays,0,6);
            windowFeedback = WindowLabel(); layout.Controls.Add(windowFeedback,0,7);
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
        void WindowCommand(Action command) {
            try { command(); } catch (Exception e) { windowManager.LastMessage = e.Message; SetStatus(e.Message); UpdateWindowView(); }
        }
        ManagedWindow SelectedWindow { get { return windowGrid.CurrentRow == null ? null : windowGrid.CurrentRow.Tag as ManagedWindow; } }
        void WithWindow(Action<ManagedWindow> command) {
            var w = SelectedWindow;
            if (w != null) WindowCommand(() => command(w));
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
                var manager = windowManager; var opt = manager.Options;
                windowSwitch.Checked = opt.Enabled;
                windowRunState.Text = !opt.Enabled ? "已关闭" : !manager.Running ? "后台快捷键与规则已暂停" : "运行中　·　" + manager.RegisteredCount + " 个快捷键";
                var live = manager.Windows.Where(manager.Valid).ToList();
                foreach (DataGridViewRow row in windowGrid.Rows.Cast<DataGridViewRow>().ToArray())
                    if (!live.Contains(row.Tag as ManagedWindow)) windowGrid.Rows.Remove(row);
                foreach (var old in windowImages.Keys.Except(live).ToArray()) { windowImages[old].Dispose(); windowImages.Remove(old); }
                var rows = windowGrid.Rows.Cast<DataGridViewRow>().ToDictionary(row => (ManagedWindow)row.Tag);
                foreach (var w in live) {
                    DataGridViewRow row;
                    if (!rows.TryGetValue(w,out row)) { row = windowGrid.Rows[windowGrid.Rows.Add()]; row.Tag = w; }
                    AppImage app; if (!windowImages.TryGetValue(w,out app)) { app = new AppImage(w.Id); windowImages.Add(w,app); }
                    int percent = WindowAlpha.Read(w.Handle).Percent;
                    var display = manager.Monitor(w.Handle);
                    string state = w.Hidden ? "已隐藏" : WindowNative.IsIconic(w.Handle) ? "已最小化" : WindowNative.IsTop(w.Handle) ? "已置顶" : "普通";
                    object[] values = { app.Image, app.Name, w.Id.Title, display == null ? "未知" : display.Label, state,
                        percent < 0 ? "应用控制" : percent + "%", w.PinManaged ? "取消置顶" : "", "定位" };
                    for (int i=0;i<values.Length;i++) if (!Object.Equals(row.Cells[i].Value, values[i])) row.Cells[i].Value = values[i];
                    row.Cells["app"].ToolTipText = w.Id.Path; row.Cells["title"].ToolTipText = w.Id.Title;
                }
                windowHint.Text = live.Count > 0 ? "受管窗口　" + live.Count + "　·　当前窗口快捷键　" + WindowChord.Describe(opt.KeysByAction[0]) : !opt.Enabled ? "启用后，在要置顶的应用里按下绑定的快捷键。" :
                    "暂无受管窗口　·　当前窗口置顶快捷键　" + WindowChord.Describe(opt.KeysByAction[0]);
                windowDisplays.Text = String.Join("　　 ",manager.Monitors.Select(m => m.Label + (m.Primary ? "（主屏）" : "") + "　" +
                    m.Bounds.Width + " × " + m.Bounds.Height + "　" + Math.Round(m.Dpi * 100.0 / 96) + "%"));
                windowFeedback.Text = String.Join("　",new[] { manager.KeyWarning, manager.LastMessage }.Where(s => s.Length > 0).Distinct());
                statusTip.SetToolTip(windowFeedback, windowFeedback.Text);
                windowHide.Enabled = live.Any(w => w.PinManaged && !w.Hidden && !WindowNative.IsIconic(w.Handle));
                windowUnpin.Enabled = live.Any(w => w.PinManaged); windowShow.Enabled = live.Any(w => w.Hidden);
                UpdateWindowSelection();
            } finally { updatingWindows = false; }
        }
        void UpdateWindowSelection() {
            bool before = updatingWindows; updatingWindows = true;
            try {
                var w = SelectedWindow; bool valid = windowManager.Valid(w);
                int percent = valid ? WindowAlpha.Read(w.Handle).Percent : 100;
                windowOpacity.Enabled = valid && percent >= 0;
                windowOpacity.Value = Math.Max(30, Math.Min(100, percent));
                windowOpacityLabel.Text = !valid ? "—" : percent < 0 ? "应用控制" : percent + "%";
                windowResetAlpha.Enabled = valid && w.OriginalAlpha.HasValue;
                windowMove.Enabled = valid && windowManager.Monitors.Count > 1;
                windowSavePosition.Enabled = windowNewRule.Enabled = valid;
            } finally { updatingWindows = before; }
        }
    }
}
