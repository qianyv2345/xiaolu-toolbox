using System;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        TextBox syncSource;
        ComboBox syncTarget;
        NumericUpDown syncInterval;
        SoftButton syncStart, syncStop, syncNow, syncBrowse, syncRefresh;
        DataGridView syncGrid;
        Label syncMessage;
        string syncState = "stopped", syncStateMessage = "未启动", syncPendingMessage = "";
        string syncTargetId = "", syncConfigurationError = "";
        bool omittedFolders, refreshingFolders;
        bool fillingSyncTarget, syncFoldersDeferred;
        SyncRequest checkingSources;

        void BuildSync() {
            var layout = UI.Stack(ResolvePage("文件夹同步"), 174, 0, 46);
            layout.Padding = new Padding(0, 10, 0, 10);
            RoundCardPanel card;
            var options = UI.CardStack(out card, 16, 10, true, 12, 48, 48, 50);
            card.Margin = new Padding(0, 0, 0, 8);
            syncSource = UI.Text(300);
            syncSource.Name = "SyncSource";
            syncSource.ReadOnly = true;
            syncSource.TextChanged += (s, e) => statusTip.SetToolTip(syncSource, syncSource.Text);
            syncBrowse = UI.Button("选择源文件夹", (s, e) => EditSyncSources(), 156);
            syncBrowse.Icon = Icons.Folder;
            options.Controls.Add(UI.FlexRow(new Control[] {
                UI.Label("源文件夹", 124), syncSource, syncBrowse
            }, 0, 100, 0), 0, 0);

            syncTarget = UI.Combo(300);
            syncTarget.Name = "SyncTarget";
            syncTarget.SelectedIndexChanged += (s, e) => {
                if (fillingSyncTarget) return;
                var selected = syncTarget.SelectedItem as MediaFolder;
                if (selected != null) syncTargetId = selected.Id;
                UpdateSyncControls();
            };
            syncTarget.DropDownClosed += (s, e) => {
                if (!syncFoldersDeferred || fillingSyncTarget) return;
                Dispatch(() => { RefreshSyncFolders(false); UpdateSyncControls(); });
            };
            syncRefresh = UI.Button("刷新文件夹", async (s, e) => {
                refreshingFolders = true;
                syncRefresh.Enabled = false;
                syncRefresh.Text = "正在刷新…";
                try { await RefreshCatalog(true); }
                finally {
                    refreshingFolders = false;
                    if (!IsDisposed) { syncRefresh.Text = "刷新文件夹"; UpdateSyncControls(); }
                }
            }, 156);
            syncRefresh.Icon = Icons.Refresh;
            options.Controls.Add(UI.FlexRow(new Control[] {
                UI.Label("媒体池父文件夹", 124), syncTarget, syncRefresh
            }, 0, 100, 0), 0, 1);

            syncInterval = UI.Number(5, 2, 300, 90);
            syncStart = UI.Button("开始自动同步", async (s, e) => await StartSync(false), 156, true);
            syncStart.Icon = Icons.Play;
            syncNow = UI.Button("立即同步", async (s, e) => await StartSync(true), 126);
            syncStop = UI.Button("停止同步", async (s, e) => await StopSync(), 126);
            syncStop.Danger = true;
            syncStop.Icon = Icons.Stop;
            options.Controls.Add(UI.FlexRow(new Control[] {
                UI.Label("检查间隔（秒）", 124), syncInterval, new Panel(), syncStart, syncNow, syncStop
            }, 0, 0, 100, 0, 0, 0), 0, 2);
            layout.Controls.Add(card, 0, 0);

            syncGrid = UI.Grid();
            syncGrid.Name = "SyncItems";
            UI.Column(syncGrid, "kind", "类型", 55);
            UI.Column(syncGrid, "path", "相对路径", 200);
            UI.Column(syncGrid, "target", "媒体池位置", 220);
            UI.Column(syncGrid, "state", "状态", 130);
            layout.Controls.Add(syncGrid, 0, 1);
            InitializeSyncGrid();
            syncMessage = new Label {
                Name = "SyncStatus", Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true, UseMnemonic = false
            };
            layout.Controls.Add(syncMessage, 0, 2);
            TrackFullText(syncMessage);
            UpdateSyncControls();
        }

        void RefreshSyncFolders(bool projectChanged) {
            fillingSyncTarget = true;
            try {
                syncFoldersDeferred = !MediaFolderPicker.Refresh(syncTarget, Folders, syncTargetId, projectChanged, !omittedFolders);
                var selected = syncTarget.SelectedItem as MediaFolder;
                if (!syncFoldersDeferred && selected != null) syncTargetId = selected.Id;
            } finally { fillingSyncTarget = false; }
        }

        void ReadSyncSources(object state, bool running) {
            try {
                var mappings = SyncSources.ReadTargets(state, running ? "mappings" : "syncMappings");
                var sources = SyncSources.Read(state, running ? "sources" : "syncSources", running ? "source" : "syncSource");
                foreach (var source in sources) SyncSources.Key(source);
                syncSourceTargets = mappings;
                SetSyncSources(sources);
                syncConfigurationError = "";
            } catch (Exception error) {
                // A damaged saved path must not leave another project's inputs
                // attached to the newly loaded id. Leave the original file alone.
                syncSourceTargets.Clear();
                SetSyncSources(new string[0]);
                syncConfigurationError = "同步路径不可用，请重新选择源文件夹。" + error.Message;
            }
        }

        void LoadProjectSync(bool projectChanged, bool unavailableFolders) {
            omittedFolders = unavailableFolders;
            if (projectChanged) {
                checkingSources = null;
                var saved = Preferences.Project(CurrentId);
                syncTargetId = Data.Text(saved, "syncTarget");
                ReadSyncSources(saved, false);
                syncInterval.Value = Math.Max(2, Math.Min(300, Data.Number(saved, "syncInterval", 5)));
                if (syncGridItems.Length > 0) UpdateSyncRows(new object[0]);
            }
            RefreshSyncFolders(projectChanged);
        }

        SyncRequest CurrentSyncRequest() {
            return new SyncRequest(CurrentId, syncTargetId, (int)syncInterval.Value, syncSources, syncSourceTargets);
        }

        async Task StartSync(bool once) {
            if (checkingSources != null || syncPendingMessage != "" || exiting || upgradeExitRequested) return;
            if (busy) { SetStatus("请等待当前达芬奇操作完成，再启动文件夹同步。"); return; }
            if (CurrentId == "" || syncTarget.SelectedIndex < 0) {
                SetStatus("请连接达芬奇并选择媒体池父文件夹。");
                return;
            }
            bool running = syncState == "running";
            if (running && !once) return;
            var request = CurrentSyncRequest();
            checkingSources = request;
            UpdateSyncControls();
            try {
                request.CheckTargets(Folders, true);
                var args = await Task.Run(() => request.ValidateAndBuild());
                if (IsDisposed || exiting || upgradeExitRequested || checkingSources != request) return;
                if (busy || !request.SameAs(CurrentSyncRequest()) || running != (syncState == "running"))
                    throw new InvalidOperationException("检查期间同步配置或任务状态已变化，请确认后重试。");
                request.CheckTargets(Folders, true);
                request.Save(Preferences);
                checkingSources = null;
                await RunCommand(once ? "sync_now" : "sync_start", args, false);
            } catch (Exception error) {
                if (checkingSources == request) SetStatus(error.Message);
            } finally {
                if (checkingSources == request) checkingSources = null;
                if (!IsDisposed && !exiting) UpdateSyncControls();
            }
        }

        async Task StopSync() {
            if (checkingSources != null) {
                checkingSources = null;
                SetStatus("已取消本次文件夹检查，未提交新请求。");
                UpdateSyncControls();
                return;
            }
            if (syncState == "running") await RunCommand("sync_stop", Data.Map(), false);
        }

        void UpdateSyncControls() {
            bool running = syncState == "running", checking = checkingSources != null;
            bool pending = syncPendingMessage != "" || checking;
            bool connected = CurrentId != "";
            bool hasTarget = connected && syncTarget.SelectedIndex >= 0 && !syncFoldersDeferred;
            bool ready = !busy && !pending && hasTarget && syncSources.Count > 0;
            string message = syncStateMessage;
            if (syncPendingMessage != "") message = syncPendingMessage;
            else if (checking) message = "正在检查源文件夹，可随时取消…";
            else if (syncConfigurationError != "") message = syncConfigurationError;
            else if (!running && connected && omittedFolders && !hasTarget)
                message = "已隐藏缺少标识或标识重复的媒体池目录，请刷新后重新选择。";
            else if (!running && connected && !hasTarget && !syncFoldersDeferred && syncTargetId != "")
                message = "原媒体池父文件夹不可用，请重新选择目标。";
            if (syncMessage.Text != message) syncMessage.Text = message;

            syncStart.Enabled = ready && !running;
            syncNow.Enabled = ready;
            syncStop.Text = checking ? "取消检查" : "停止同步";
            syncStop.Enabled = checking || (running && !busy && !pending);
            syncRefresh.Enabled = !busy && !pending && !refreshingFolders;
            syncSource.Enabled = syncTarget.Enabled = syncBrowse.Enabled = syncInterval.Enabled =
                connected && !running && !busy && !pending;
            ((RoundedGrid)syncGrid).EmptyMessage = !connected ? "请在达芬奇中打开项目，然后点击「连接达芬奇」。"
                : pending ? message : running ? "正在监控源文件夹，发现文件后会显示在这里。"
                : !hasTarget ? "请选择媒体池父文件夹，或刷新文件夹列表。"
                : syncSources.Count == 0 ? "选择一个或多个源文件夹，可以为每个源文件夹单独指定目标。"
                : "点击「立即同步」检查一次，或启动自动同步以持续监控。";
        }

        void UpdateSync(object state) {
            int interval = Data.Bool(state, "checking") ? 250 : 1000;
            if (timer != null && timer.Interval != interval) timer.Interval = interval;
            syncState = Data.Text(state, "state");
            string message = Data.Text(state, "message");
            syncStateMessage = String.IsNullOrEmpty(message) ? "未启动" : message;
            if (syncState == "running") {
                ReadSyncSources(state, true);
                syncInterval.Value = Math.Max(2, Math.Min(300, Data.Number(state, "interval", 5)));
                string id = Data.Text(state, "targetId");
                if (id != "" && syncTargetId != id) {
                    syncTargetId = id;
                    RefreshSyncFolders(false);
                }
            }
            if (!Data.Bool(state, "rowsOmitted")) UpdateSyncRows(Data.Items(Data.Get(state, "rows")));
            UpdateSyncControls();
        }
    }
}
