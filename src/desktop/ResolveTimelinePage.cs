using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        internal DataGridView TimelineGrid;
        internal ComboBox FolderFilter;
        internal TextBox Search;
        string currentResolveView = "时间线";
        static readonly string[] resolveViewOrder = { "时间线", "文件夹同步", "星酱联动" };

        bool suppressFilterBuild, dragging, dragValue;
        TimelineGridRows timelineRows;
        SoftButton connectResolve, clearFilters, checkListed, uncheckListed, invertListed, checkMarked, uncheckMarked, clearAllChecks;
        SoftCheckBox checkedOnly;
        Label selectionLabel;
        StatusBadge hiddenCount;
        Control hiddenNotice;

        string[] deferredTimelineFolders;

        void RefreshTimelineFolders(string[] folders, bool changed) {
            if (FolderFilter.DroppedDown && !changed) {
                deferredTimelineFolders = folders;
                return;
            }
            deferredTimelineFolders = null;
            suppressFilterBuild = true;
            try {
                if (FolderFilter.DroppedDown) FolderFilter.DroppedDown = false;
                string selected = changed ? "" : Convert.ToString(FolderFilter.SelectedItem);
                if (!folders.SequenceEqual(FolderFilter.Items.Cast<string>())) {
                    FolderFilter.BeginUpdate();
                    try {
                        FolderFilter.Items.Clear();
                        FolderFilter.Items.AddRange(folders);
                    } finally { FolderFilter.EndUpdate(); }
                }
                int index = String.IsNullOrEmpty(selected) ? 0 : Math.Max(0, Array.IndexOf(folders, selected));
                if (FolderFilter.SelectedIndex != index) FolderFilter.SelectedIndex = index;
                if (changed && Search.Text != "") Search.Text = "";
            } finally { suppressFilterBuild = false; }
        }

        void CommitTimelineFolderRefresh(object sender, EventArgs args) {
            if (deferredTimelineFolders == null) return;
            Dispatch(() => {
                if (deferredTimelineFolders == null) return;
                RefreshTimelineFolders(deferredTimelineFolders, false);
                BuildTimelineRows();
            });
        }

        void ChooseRuntime() {
            string original = Preferences.RuntimePath;
            try {
                string path = PathPicker.ChooseFile(this, "选择达芬奇安装目录中的 fuscript.exe", "达芬奇脚本运行库|fuscript.exe");
                if (path == null) return;
                Preferences.RuntimePath = path;
                Preferences.Save();
                SetStatus("运行库位置已保存");
            } catch (Exception error) {
                Preferences.RuntimePath = original;
                SetStatus(error.Message);
            }
        }

        void BuildResolveModule() {
            var layout = UI.Stack(Page("达芬奇"), 56, 0);
            layout.Padding = new Padding(18, 10, 18, 0);
            var bar = new SplitToolbarPanel { BaseRowHeight = 56 };
            AddResolveTab(bar, "时间线", "时间线工具", Icons.Tracks, 132);
            AddResolveTab(bar, "文件夹同步", "文件夹同步", Icons.Refresh, 132);
            AddResolveTab(bar, "星酱联动", "星酱联动", Icons.Export, 120);

            scriptOverlayBtn = UI.Button("剧本对照", (s, e) => ToggleScriptOverlay(), 120);
            scriptOverlayBtn.Name = "OpenScriptOverlay";
            scriptOverlayBtn.Icon = Icons.Manage;
            scriptOverlayBtn.Navigation = true;
            scriptOverlayBtn.Margin = new Padding(0, 0, 8, 4);
            statusTip.SetToolTip(scriptOverlayBtn, "左键开关剧本对照，右键查看完整剧本、全集台词或核对本集");
            var recoveryMenu = new RoundedTrayMenu();
            recoveryMenu.Items.Add("移到本屏并允许远控显示", null, (s, e) => {
                var screen = Screen.FromControl(scriptOverlayBtn);
                var hud = EnsureScriptOverlay();
                if (!hud.Visible) ToggleScriptOverlay();
                hud.RecoverOnScreen(screen);
            });
            recoveryMenu.Items.Add(new ToolStripSeparator());
            recoveryMenu.Items.Add("全集台词预览", null, (s, e) => ShowEpisodePreview());
            recoveryMenu.Items.Add("剧本预览", null, (s, e) => ShowScriptReader());
            recoveryMenu.Items.Add("核对本集", null, (s, e) => ReviewCurrentScriptEpisode());
            recoveryMenu.Opening += (s, e) => recoveryMenu.ApplyTheme(CurrentPalette);
            scriptOverlayBtn.ContextMenuStrip = recoveryMenu;
            scriptOverlayBtn.Disposed += (s, e) => recoveryMenu.Dispose();
            bar.LeftBar.Controls.Add(scriptOverlayBtn);

            connectResolve = UI.Button("连接达芬奇", async (s, e) => await RefreshTimelines(), 126);
            connectResolve.Name = "ConnectResolve";
            connectResolve.Icon = Icons.Refresh;
            connectResolve.Margin = new Padding(0, 0, 8, 4);
            var settingsMenu = new RoundedTrayMenu();
            settingsMenu.Items.Add("选择运行库", null, (s, e) => ChooseRuntime());
            settingsMenu.Items.Add("音乐／音效目录", null, (s, e) => OpenImportTargets());
            var settings = UI.MenuButton("达芬奇设置", 134, settingsMenu);
            settings.Margin = new Padding(0, 0, 0, 4);
            bar.RightBar.Controls.Add(connectResolve);
            bar.RightBar.Controls.Add(settings);
            layout.Controls.Add(bar, 0, 0);
            resolveContent = new PageHost { Dock = DockStyle.Fill };
            layout.Controls.Add(resolveContent, 0, 1);
        }

        void AddResolveTab(SplitToolbarPanel bar, string view, string title, string icon, int width) {
            var tab = UI.Button(title, (s, e) => SelectResolveView(view), width);
            tab.Icon = icon;
            tab.Navigation = true;
            tab.Margin = new Padding(0, 0, 8, 4);
            resolveTabs[view] = tab;
            bar.LeftBar.Controls.Add(tab);
        }

        async Task RefreshTimelines() {
            if (busy) {
                SetStatus("请等待当前达芬奇操作完成后再刷新。");
                return;
            }
            connectResolve.Enabled = false;
            connectResolve.Text = CurrentId == "" ? "正在连接" : "正在刷新";
            ((RoundedGrid)TimelineGrid).EmptyMessage = "正在读取达芬奇项目…";
            try {
                await RefreshCatalog(true);
            } finally {
                if (!IsDisposed && !exiting) {
                    connectResolve.Enabled = true;
                    UpdateTimelineContext();
                }
            }
        }

        Panel ResolvePage(string name) {
            var panel = new Panel { Dock = DockStyle.Fill, Visible = false };
            resolvePages[name] = panel;
            resolveContent.Controls.Add(panel);
            return panel;
        }

        internal void SelectResolveView(string name) {
            Panel next;
            if (name == null || !resolvePages.TryGetValue(name, out next)) return;
            int previous = Array.IndexOf(resolveViewOrder, currentResolveView);
            int index = Array.IndexOf(resolveViewOrder, name);
            currentResolveView = name;
            resolveContent.Switch(next, NavigationMotion, index < previous ? -1 : 1);
            foreach (var pair in resolveTabs) pair.Value.Active = pair.Key == name;
            if (name == "星酱联动") SyncXingJiangContext();
        }

        void BuildTimelines() {
            var layout = UI.Stack(ResolvePage("时间线"), 124, 0, 0, 0);
            layout.Padding = new Padding(0, 10, 0, 12);
            layout.RowStyles[1].SizeType = layout.RowStyles[2].SizeType = SizeType.AutoSize;

            RoundCardPanel card;
            var tools = UI.CardStack(out card, 14, 10, true, 12, 48, 46);
            tools.Controls.Add(TimelineCommands(), 0, 0);
            tools.Controls.Add(TimelineFilters(), 0, 1);
            layout.Controls.Add(card, 0, 0);
            hiddenNotice = HiddenSelectionNotice();
            layout.Controls.Add(hiddenNotice, 0, 1);
            layout.Controls.Add(TimelineSelectionBar(), 0, 2);
            BuildTimelineGrid();
            layout.Controls.Add(TimelineGrid, 0, 3);
            BuildTimelineRows();
        }

        Control TimelineCommands() {
            var manage = UI.Button("时间线管理", (s, e) => OpenManagement(), 128);
            manage.Icon = Icons.Manage;
            var overlay = UI.Button("素材上轨", (s, e) => OpenVideoOverlay(), 114);
            overlay.Name = "OpenVideoOverlay";
            overlay.Icon = Icons.Video;
            var render = UI.Button("批量渲染", (s, e) => OpenRender(), 114);
            render.Icon = Icons.Play;
            var export = UI.Button("批量导出", (s, e) => OpenExport(), 114);
            export.Icon = Icons.Export;
            var delivery = UI.Button("一键交付", (s, e) => OpenDelivery(), 124, true);
            delivery.Name = "OpenDelivery";
            delivery.Icon = Icons.Export;

            var tools = new RoundedTrayMenu();
            tools.Items.Add("轨道管理", null, (s, e) => OpenTracks());
            tools.Items.Add("音轨角色", null, (s, e) => OpenAudioRoles());
            tools.Items.Add(new ToolStripSeparator());
            tools.Items.Add("分集时长", null, (s, e) => OpenEpisodeDuration()).Name = "OpenEpisodeDuration";
            tools.Items.Add("当前帧接片尾", null, (s, e) => OpenFreezeFrame());
            tools.Items.Add("无余帧转场", null, (s, e) => OpenCutHandles());
            tools.Items.Add(new ToolStripSeparator());
            tools.Items.Add("时间线质检", null, (s, e) => OpenTimelineQuality());
            tools.Items.Add("查找媒体池素材", null, (s, e) => OpenMediaBin());
            tools.Items.Add("任务记录", null, (s, e) => OpenTaskHistory());
            var more = UI.MenuButton("更多工具", 116, tools);
            // Give the primary action the trailing edge without a second row.
            // The workspace scrolls below its minimum width, so all six commands
            // have room even on a portrait display.
            var commands = new Control[] { manage, overlay, render, export, more, delivery };
            var actions = UI.FlexRow(new Control[] { manage, overlay, render, export, more,
                new BufferedPanel { TabStop = false }, delivery }, 0, 0, 0, 0, 0, 100, 0);
            bool compact = false;
            EventHandler fitCommands = (s, e) => {
                if (!LayoutPrepared || !actions.Visible || actions.Width < 1) return;
                bool narrow = actions.ClientSize.Width < UI.Px(this, 758);
                if (compact == narrow) return;
                compact = narrow;
                int[] widths = narrow ? new int[] { 108, 96, 96, 96, 100, 104 }
                    : new int[] { 128, 114, 114, 114, 116, 124 };
                actions.SuspendLayout();
                try {
                    for (int i = 0; i < commands.Length; ++i) {
                        commands[i].Width = UI.Px(this, widths[i]);
                        int column = actions.GetColumn(commands[i]);
                        actions.ColumnStyles[column].Width = commands[i].Width + commands[i].Margin.Horizontal;
                    }
                } finally { actions.ResumeLayout(true); }
            };
            actions.SizeChanged += fitCommands;
            actions.VisibleChanged += fitCommands;
            return actions;
        }

        Control TimelineFilters() {
            FolderFilter = UI.Combo(240, "全部文件夹");
            FolderFilter.DropDownClosed += CommitTimelineFolderRefresh;
            FolderFilter.AccessibleName = "时间线所在文件夹";
            Search = UI.Text(240);
            Search.AccessibleName = "查找时间线";
            Search.KeyDown += TimelineSearchKeyDown;
            statusTip.SetToolTip(Search, "Ctrl+F 查找时间线，回车定位到第一条，Esc 清空搜索");
            checkedOnly = new SoftCheckBox {
                Name = "TimelineCheckedOnly", Text = "仅看勾选", Width = 102, Height = 38
            };
            clearFilters = UI.Button("清除筛选", (s, e) => ResetTimelineFilters(false), 116);
            clearFilters.Icon = Icons.Clear;
            clearFilters.Ghost = true;
            EventHandler filter = (s, e) => { if (!suppressFilterBuild) RefreshTimelineRows(true); };
            FolderFilter.SelectedIndexChanged += filter;
            Search.TextChanged += filter;
            checkedOnly.CheckedChanged += filter;
            return UI.FlexRow(new Control[] {
                UI.Label("文件夹", 52), FolderFilter, UI.Label("查找时间线", 80), Search, checkedOnly, clearFilters
            }, 0, 46, 0, 54, 0, 0);
        }

        Control HiddenSelectionNotice() {
            hiddenCount = new StatusBadge { Name = "TimelineHiddenCount", Height = 30,
                Tone = BadgeTone.Warning, Margin = new Padding(0, 4, 8, 0) };
            var review = UI.Button("查看全部勾选", (s, e) => ResetTimelineFilters(true), 120);
            var discard = UI.Button("取消勾选隐藏项", (s, e) => {
                timelineRows.ClearHidden();
                UpdateTimelineContext();
                UpdateTimelineSelection();
            }, 132);
            statusTip.SetToolTip(discard, "仅取消筛选范围外的勾选，保留当前列表的勾选");
            var row = UI.WrapRow(46, hiddenCount, review, discard);
            row.AutoSize = true;
            row.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            row.Dock = DockStyle.Top;
            row.Visible = false;
            return row;
        }

        Control TimelineSelectionBar() {
            checkListed = UI.Button("勾选当前列表", (s, e) => CheckVisible(true), 108);
            uncheckListed = UI.Button("取消当前列表", (s, e) => CheckVisible(false), 108);
            invertListed = UI.Button("反选当前列表", (s, e) => CheckVisible(null), 108);
            checkMarked = UI.Button("勾选高亮行", (s, e) => CheckHighlighted(true), 94);
            uncheckMarked = UI.Button("取消高亮行", (s, e) => CheckHighlighted(false), 94);
            clearAllChecks = UI.Button("清空全部勾选", (s, e) => {
                timelineRows.ClearHidden();
                CheckVisible(false);
            }, 108);
            checkMarked.Margin = new Padding(8, 0, 8, 0);
            checkMarked.Ghost = uncheckMarked.Ghost = clearAllChecks.Ghost = true;
            statusTip.SetToolTip(checkMarked, "按住 Ctrl 或 Shift 高亮多行，再按空格切换勾选");
            statusTip.SetToolTip(clearAllChecks, "取消当前项目的全部勾选，包括被筛选隐藏的时间线");
            selectionLabel = UI.Label("", 180);
            selectionLabel.Name = "TimelineSelection";
            selectionLabel.AutoSize = true;
            selectionLabel.Padding = new Padding(2, 8, 0, 0);
            var row = UI.WrapRow(48, checkListed, uncheckListed, invertListed, checkMarked,
                uncheckMarked, clearAllChecks, selectionLabel);
            row.AutoSize = true;
            row.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            row.Dock = DockStyle.Top;
            return row;
        }

        void BuildTimelineGrid() {
            TimelineGrid = UI.Grid();
            TimelineGrid.Name = "TimelineList";
            TimelineGrid.AccessibleName = "时间线列表";
            TimelineGrid.AccessibleDescription = "空格切换高亮行的勾选，Ctrl+F 查找时间线";
            UI.CheckColumn(TimelineGrid);
            UI.Column(TimelineGrid, "index", "编号", 72);
            UI.Column(TimelineGrid, "name", "时间线 ↑", 165);
            UI.Column(TimelineGrid, "folder", "所在文件夹", 160);
            UI.Column(TimelineGrid, "tracks", "字幕轨数", 88);
            UI.Column(TimelineGrid, "output", "导出文件名", 154);
            UI.Column(TimelineGrid, "result", "结果", 151);
            TimelineGrid.Columns[0].ToolTipText = "切换当前列表的全部勾选";
            TimelineGrid.Columns[1].ToolTipText = "按编号排序";
            TimelineGrid.Columns[2].ToolTipText = "按时间线名称排序";
            timelineRows = new TimelineGridRows(TimelineGrid, Timelines);
            TimelineGrid.KeyDown += TimelineGridKeyDown;
            TimelineGrid.ColumnHeaderMouseClick += (s, e) => {
                if (e.Button != MouseButtons.Left) return;
                if (e.ColumnIndex == 0) CheckVisible(!timelineRows.AllVisibleChecked);
                else if (timelineRows.ChangeSort(e.ColumnIndex)) RefreshTimelineRows(true);
            };
            TimelineGrid.CellMouseDown += (s, e) => {
                if (e.RowIndex < 0 || e.ColumnIndex != 0 || e.Button != MouseButtons.Left || checkedOnly.Checked) return;
                dragging = true;
                dragValue = !((Timeline)TimelineGrid.Rows[e.RowIndex].Tag).Checked;
                SetChecked(e.RowIndex, dragValue);
            };
            TimelineGrid.CellMouseEnter += (s, e) => {
                if (dragging && Control.MouseButtons == MouseButtons.Left && e.RowIndex >= 0 && e.ColumnIndex == 0)
                    SetChecked(e.RowIndex, dragValue);
            };
            // In the checked-only view, changing a check removes its row. Wait
            // until release so the next row cannot move under a held mouse.
            TimelineGrid.CellMouseClick += (s, e) => {
                if (checkedOnly.Checked && e.Button == MouseButtons.Left && e.RowIndex >= 0 && e.ColumnIndex == 0)
                    SetChecked(e.RowIndex, false);
            };
            TimelineGrid.MouseUp += (s, e) => dragging = false;
            TimelineGrid.MouseCaptureChanged += (s, e) => { if (!TimelineGrid.Capture) dragging = false; };
            TimelineGrid.SelectionChanged += (s, e) => {
                if (!timelineRows.IsBinding) UpdateHighlightedActions();
            };
        }

        bool TryTimelineShortcut(Keys keys) {
            if (keys != (Keys.Control | Keys.F) || Search == null || !Search.CanFocus) return false;
            Search.Focus();
            Search.SelectAll();
            return true;
        }

        void TimelineSearchKeyDown(object sender, KeyEventArgs e) {
            if (e.KeyData == Keys.Escape && Search.TextLength > 0) {
                Search.Clear();
                e.SuppressKeyPress = true;
            } else if (e.KeyData == Keys.Enter) {
                e.SuppressKeyPress = true;
                if (TimelineGrid.RowCount == 0) return;
                TimelineGrid.Focus();
                TimelineGrid.CurrentCell = TimelineGrid.Rows[0].Cells[2];
                TimelineGrid.ClearSelection();
                TimelineGrid.Rows[0].Selected = true;
            }
        }

        void TimelineGridKeyDown(object sender, KeyEventArgs e) {
            if (e.KeyData != Keys.Space) return;
            e.SuppressKeyPress = true;
            var selected = TimelineGrid.SelectedRows.Cast<DataGridViewRow>();
            if (!selected.Any()) {
                if (TimelineGrid.CurrentRow != null) {
                    var row = TimelineGrid.CurrentRow;
                    row.Selected = true;
                    SetChecked(row.Index, !((Timeline)row.Tag).Checked);
                }
                return;
            }
            CheckHighlighted(!selected.All(row => ((Timeline)row.Tag).Checked));
        }

        void ResetTimelineFilters(bool reviewChecks) {
            suppressFilterBuild = true;
            try {
                Search.Clear();
                FolderFilter.SelectedIndex = 0;
                checkedOnly.Checked = reviewChecks;
            } finally {
                suppressFilterBuild = false;
            }
            RefreshTimelineRows(true);
        }

        IEnumerable<Timeline> VisibleTimelines() {
            string folder = FolderFilter.SelectedIndex <= 0 ? null : Convert.ToString(FolderFilter.SelectedItem);
            string search = Search.Text.Trim();
            bool onlyChecked = checkedOnly.Checked;
            return Timelines.Where(t => (folder == null || t.Folder == folder)
                && (search == "" || t.Name.IndexOf(search, StringComparison.OrdinalIgnoreCase) >= 0)
                && (!onlyChecked || t.Checked));
        }

        internal void BuildTimelineRows() {
            if (timelineRows == null) return;
            timelineRows.IndexSource();
            if (timelineRows.ProjectId != CurrentId) {
                suppressFilterBuild = true;
                try { checkedOnly.Checked = false; }
                finally { suppressFilterBuild = false; }
            }
            RefreshTimelineRows(false);
        }

        internal void UpdateTimelineProgress(string id, string message) {
            timelineRows.UpdateProgress(id, message);
        }

        void RefreshTimelineRows(bool resetScroll) {
            dragging = false;
            timelineRows.Bind(CurrentId, VisibleTimelines(), resetScroll);
            clearFilters.Enabled = FolderFilter.SelectedIndex > 0 || Search.TextLength > 0 || checkedOnly.Checked;
            UpdateTimelineContext();
            UpdateTimelineSelection();
        }

        void UpdateTimelineContext() {
            if (connectResolve.Enabled) connectResolve.Text = CurrentId == "" ? "连接达芬奇" : "刷新列表";
            var grid = (RoundedGrid)TimelineGrid;
            if (CurrentId == "") grid.EmptyMessage = "请在达芬奇中打开项目，然后点击「连接达芬奇」。";
            else if (Timelines.Count == 0) grid.EmptyMessage = "当前项目还没有时间线。新建时间线后，点击「刷新列表」。";
            else if (checkedOnly.Checked && timelineRows.CheckedCount == 0) grid.EmptyMessage = "暂无勾选。取消「仅看勾选」即可返回列表。";
            else grid.EmptyMessage = "没有符合条件的时间线。可更换文件夹或清除筛选。";
        }

        void SetChecked(int row, bool value) {
            timelineRows.SetChecked(TimelineGrid.Rows[row], value);
            ChecksChanged();
        }

        void CheckVisible(bool? value) {
            foreach (DataGridViewRow row in TimelineGrid.Rows)
                timelineRows.SetChecked(row, value ?? !((Timeline)row.Tag).Checked);
            ChecksChanged();
        }

        void CheckHighlighted(bool value) {
            foreach (DataGridViewRow row in TimelineGrid.SelectedRows) timelineRows.SetChecked(row, value);
            ChecksChanged();
        }

        void ChecksChanged() {
            if (checkedOnly.Checked) RefreshTimelineRows(false);
            else UpdateTimelineSelection();
        }

        void UpdateHighlightedActions() {
            bool highlighted = TimelineGrid.Rows.GetRowCount(DataGridViewElementStates.Selected) > 0;
            checkMarked.Enabled = uncheckMarked.Enabled = highlighted;
        }

        void UpdateTimelineSelection() {
            bool listed = TimelineGrid.RowCount > 0;
            checkListed.Enabled = listed && !timelineRows.AllVisibleChecked;
            uncheckListed.Enabled = timelineRows.VisibleCheckedCount > 0;
            invertListed.Enabled = listed;
            clearAllChecks.Enabled = timelineRows.CheckedCount > 0;
            UpdateHighlightedActions();
            string scope = TimelineGrid.RowCount == Timelines.Count ? "共 " + Timelines.Count + " 条"
                : TimelineGrid.RowCount + " / " + Timelines.Count;
            selectionLabel.Text = scope + "　已勾选 " + timelineRows.CheckedCount;
            var header = timelineRows.AllVisibleChecked ? "取消" : "全选";
            if (TimelineGrid.Columns[0].HeaderText != header) TimelineGrid.Columns[0].HeaderText = header;
            if (timelineRows.HiddenCheckedCount > 0)
                hiddenCount.Text = "批量操作还会处理被筛选隐藏的 " + timelineRows.HiddenCheckedCount + " 条已勾选时间线";
            hiddenNotice.Visible = timelineRows.HiddenCheckedCount > 0;
        }

        internal List<Timeline> Chosen() {
            var chosen = Timelines.Where(t => t.Checked).ToList();
            if (chosen.Count == 0) throw new InvalidOperationException("请先在时间线列表中勾选时间线。");
            return chosen;
        }
    }
}
