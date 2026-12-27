using System;
using System.IO;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        readonly TaskHistory taskHistory = new TaskHistory(Path.Combine(Settings.Folder, "任务记录.json"));
        readonly ResolveReadinessGate resolveReadiness = new ResolveReadinessGate();
        internal readonly List<Timeline> Timelines = new List<Timeline>();
        internal readonly List<MediaFolder> Folders = new List<MediaFolder>();
        internal string[] Presets = new string[0];
        internal string CurrentId = "", CurrentName = "", CurrentTimelineId = "", CurrentTimelineName = "";
        DateTime nextPollUtc = DateTime.MinValue;
        int pollFailures, probedPid;
        string deferredCatalogId;

        volatile int commandRevision;
        bool commandShowsProgress, refreshQueued, resolveBusy;
        // Some integrations also acquire the Resolve connection outside
        // RunCommand. All acquisitions and releases update the same controls.
        bool busy {
            get { return resolveBusy; }
            set {
                if (resolveBusy == value) return;
                resolveBusy = value;
                ++commandRevision;
                if (syncMessage != null && !SessionClosed) UpdateSyncControls();
            }
        }
        event Action CatalogProjectChanged;
        bool SessionClosed { get { return exiting || IsDisposed || Disposing || upgradeExitRequested; } }
        internal event Action<string> OperationError;

        static string PendingSyncAction(string action) {
            switch (action) {
                case "sync_start": return "正在启动自动同步…";
                case "sync_now": return "正在请求检查文件夹…";
                case "sync_stop": return "正在停止同步…";
                default: return "";
            }
        }

        internal async Task<object> RunCommand(string action, object args, bool refresh = true,
            Func<Task<object>> submit = null) {
            string pending = PendingSyncAction(action);
            bool isSync = pending != "";
            if (SessionClosed || (isSync && (syncPendingMessage != "" || checkingSources != null))) return null;
            if (busy) { SetStatus("任务正在处理中，请等待完成。"); return null; }
            if (CurrentId == "") { SetStatus("请先连接达芬奇并打开项目。"); return null; }

            string id = CurrentId, name = CurrentName, taskId = null, failure = null;
            object outcome = null;
            bool record = TaskHistory.Supports(action);
            commandShowsProgress = !isSync;
            syncPendingMessage = pending;
            busy = true;
            try {
                progress.Style = ProgressBarStyle.Marquee;
                progress.Value = 0;
                progress.Visible = commandShowsProgress;
                SetStatus("");
                try {
                    if (record) {
                        taskId = await Task.Run(() => taskHistory.Begin(action, id, name, args));
                        CheckContext(id);
                    }
                    if (SessionClosed) throw new OperationCanceledException("已取消提交。");
                    try {
                        outcome = await (submit == null ? Backend.Call(action, id, args) : submit());
                    } finally {
                        // Invalidate progress posted to the UI queue before
                        // applying the final response or persisting history.
                        ++commandRevision;
                    }
                    if (CurrentId != id || (isSync && Data.Get(outcome, "projectId") != null
                            && Data.Text(outcome, "projectId") != id)) {
                        // A stop request targets the old session but the bridge
                        // may already report the newly opened project's state.
                        refreshQueued = true;
                        nextPollUtc = DateTime.MinValue;
                        throw new InvalidOperationException("项目已切换，请回到原项目核对本次处理结果。");
                    }
                    if (!SessionClosed) {
                        if (isSync) UpdateSync(Data.Get(outcome, "sync"));
                        else {
                            ApplyResults(Data.Get(outcome, "results"));
                            if (refresh) await RefreshCatalog(false);
                        }
                        if (CurrentId != id)
                            throw new InvalidOperationException("项目已切换，请回到原项目核对本次处理结果。");
                        SetStatus(Data.Text(outcome, "message"));
                    }
                } catch (Exception error) {
                    failure = error.Message;
                    SetStatus(failure);
                }
                if (taskId != null) await Task.Run(() => taskHistory.Finish(taskId, outcome, failure));
                if (SessionClosed) return null;
                if (record && !String.IsNullOrEmpty(taskHistory.Notice))
                    SetStatus(statusLabel.Text + "　" + taskHistory.Notice);
                if (failure != null && OperationError != null) OperationError(failure);
                return failure == null ? outcome : null;
            } finally {
                syncPendingMessage = "";
                commandShowsProgress = false;
                busy = false;
                if (!SessionClosed) progress.Visible = false;
            }
        }

        void ApplyResults(object values) {
            foreach (var result in Data.Items(values))
                UpdateTimelineProgress(Data.Text(result, "id"), Data.Text(result, "message"));
        }

        internal async Task RefreshCatalog(bool report) {
            if (SessionClosed) return;
            if (report && busy) { SetStatus("请等待当前达芬奇操作完成后再刷新。"); return; }
            if (polling) {
                if (report) SetStatus("正在刷新连接，请稍候。");
                else refreshQueued = true;
                return;
            }
            int revision = commandRevision;
            polling = true;
            try {
                if (!testMode && report) {
                    var ready = await Task.Run(() => resolveReadiness.EvaluateSystem());
                    if (SessionClosed || revision != commandRevision) return;
                    if (ready.State != ResolveLaunchState.Ready) {
                        SetStatus("请打开项目并等待达芬奇窗口稳定后再连接。");
                        return;
                    }
                    Backend.ManualConnectPending = false;
                    if (await ProbeResolve(ready.ActiveProcessId)) {
                        if (!SessionClosed && revision == commandRevision) SetStatus("正在确认项目，稍后自动刷新。");
                        return;
                    }
                }
                await ReadProjectCatalog(revision, report);
            } catch (Exception error) {
                if (SessionClosed || revision != commandRevision) return;
                SetConnectionState("未连接达芬奇", BadgeTone.Neutral);
                if (report || CurrentId == "") SetStatus(error.Message);
            } finally { polling = false; }
        }

        async Task ReadProjectCatalog(int revision, bool report) {
            refreshQueued = false;
            var snapshot = await Backend.Call("snapshot", "");
            if (SessionClosed || revision != commandRevision) return;
            ApplySnapshot(snapshot);
            pollFailures = 0;
            nextPollUtc = DateTime.UtcNow.AddSeconds(1);
            string replacement = Data.Text(snapshot, "renderOverwriteProgress");
            if (replacement != "") SetStatus(replacement);
            else if (report) SetStatus(CurrentId == "" ? "已连接达芬奇，请打开项目。" :
                currentResolveView == "文件夹同步" ? "媒体池文件夹已刷新。" : "时间线已刷新");
        }

        async Task<bool> ProbeResolve(int pid) {
            if (!ResolveReadinessGate.NeedsProbe(Backend.IsRunning, probedPid, pid)) return false;
            if (Backend.IsRunning && probedPid != 0 && probedPid != pid) Backend.Reset("resolve process changed");
            var watch = Stopwatch.StartNew();
            var probe = await Backend.Call("probe", "");
            if (Data.Text(probe, "projectId") != "") probedPid = pid;
            nextPollUtc = DateTime.UtcNow.AddMilliseconds(ResolveReadinessGate.AfterResponseMs(2000, watch.ElapsedMilliseconds));
            return true;
        }

        void ResetCatalog(string message) {
            if (CurrentId != "") {
                ApplySnapshot(Data.Map("connected", false, "projectId", "", "projectName", "",
                    "timelines", new object[0], "folders", new object[0], "presets", new object[0],
                    "sync", Data.Map("state", "paused", "message", message, "rows", new object[0])));
            }
            SetConnectionState("未连接达芬奇", BadgeTone.Neutral);
        }

        bool WaitForResolve(ResolveLaunchState state) {
            if (state == ResolveLaunchState.Ready) return false;
            pollFailures = 0;
            if (state == ResolveLaunchState.NotRunning) {
                probedPid = 0;
                if (Backend.IsRunning) Backend.Reset("resolve process exited");
                if (CurrentId != "") PauseSort("达芬奇已关闭，轮询已暂停");
                ResetCatalog("达芬奇已关闭，重新打开原项目后自动恢复同步");
            } else if (CurrentId == "") {
                SetConnectionState(state == ResolveLaunchState.Settling ? "等待达芬奇稳定" : "等待打开项目", BadgeTone.Neutral);
            }
            if (timer.Interval != 1000) timer.Interval = 1000;
            nextPollUtc = DateTime.UtcNow.AddMilliseconds(
                ResolveReadinessGate.NextPollDelayMs(state, false, false, false, false, false, 0));
            return true;
        }

        async Task PollAsync() {
            if (polling || busy || SessionClosed || DateTime.UtcNow < nextPollUtc) return;
            int revision = commandRevision;
            polling = true;
            try {
                var readiness = await Task.Run(() => resolveReadiness.EvaluateSystem());
                if (busy || SessionClosed || revision != commandRevision || WaitForResolve(readiness.State)) return;
                if (Backend.ManualConnectPending) { SetConnectionState("等待手动连接", BadgeTone.Neutral); return; }
                if (await ProbeResolve(readiness.ActiveProcessId)) return;
                if (busy || SessionClosed || revision != commandRevision) return;
                if (refreshQueued) { await ReadProjectCatalog(revision, false); return; }

                var watch = Stopwatch.StartNew();
                var state = await Backend.Call("tick", "", Data.Map("omitSyncRows", !SyncGridVisible, "background", true));
                watch.Stop();
                if (busy || SessionClosed || revision != commandRevision) return;
                string id = Data.Text(state, "projectId");
                string replacement = Data.Text(state, "renderOverwriteProgress");
                pollFailures = 0;
                if (id != CurrentId && deferredCatalogId != id && watch.ElapsedMilliseconds >= 1000) {
                    deferredCatalogId = id;
                    nextPollUtc = DateTime.UtcNow.AddMilliseconds(
                        ResolveReadinessGate.AfterResponseMs(2000, watch.ElapsedMilliseconds));
                    return;
                }
                deferredCatalogId = null;
                if (id != CurrentId) {
                    PauseSort("项目已切换，轮询已暂停");
                    await ReadProjectCatalog(revision, false);
                    if (revision == commandRevision && id == CurrentId && replacement != "") SetStatus(replacement);
                    return;
                }

                await PollSort(id);
                if (busy || SessionClosed || revision != commandRevision || id != CurrentId) return;
                UpdateCurrentTimelineFromState(state);
                UpdateStatus(state);
                var sync = Data.Get(state, "sync");
                UpdateSync(sync);
                await HandleResolveTickForXingJiang(state);
                if (busy || SessionClosed || revision != commandRevision || id != CurrentId) return;
                string exportProgress = Data.Text(state, "exportProgress");
                if (exportProgress != "") SetStatus(exportProgress);
                if (replacement != "") SetStatus(replacement);
                int delay = Data.Bool(sync, "rowsOmitted") && SyncGridVisible ? 0 :
                    ResolveReadinessGate.NextPollDelayMs(ResolveLaunchState.Ready, Data.Bool(sync, "checking"),
                        Data.Text(sync, "state") == "running", Data.Bool(state, "rendering"),
                        Data.Text(state, "exportJob") != "", watchedBin != null, 0);
                nextPollUtc = DateTime.UtcNow.AddMilliseconds(
                    ResolveReadinessGate.AfterResponseMs(delay, watch.ElapsedMilliseconds));
            } catch (Exception error) {
                if (SessionClosed || busy || revision != commandRevision) return;
                pollFailures = Math.Min(pollFailures + 1, 10);
                nextPollUtc = DateTime.UtcNow.AddMilliseconds(ResolveReadinessGate.NextPollDelayMs(
                    ResolveLaunchState.Ready, false, false, false, false, false, pollFailures));
                if (error is TimeoutException) nextPollUtc = DateTime.UtcNow.AddSeconds(15);
                PauseSort("连接中断，轮询已暂停");
                if (error is BackendCommandException) {
                    SetStatus("达芬奇暂时无法响应，稍后重试。" + error.Message);
                    return;
                }
                Backend.Reset("poll failure: " + error.GetType().Name + ": " + error.Message);
                ResetCatalog("连接中断，等待重新连接后恢复本次自动同步");
            } finally { polling = false; }
        }

        void UpdateStatus(object state) {
            bool connected = Data.Bool(state, "connected");
            SetConnectionState(connected ? "达芬奇已连接" : "未连接达芬奇", connected ? BadgeTone.Success : BadgeTone.Neutral);
            string name = !connected ? "" : CurrentId == "" ? "尚未打开项目" : CurrentName;
            if (projectLabel.Text != name) projectLabel.Text = name;
            resolveCard.ContextText = connected && CurrentId != "" ? "项目中有 " + Timelines.Count + " 条时间线" : "";
#if RECORDING
            if (capture != null && capture.Active) return;
#endif
            var sync = Data.Get(state, "sync");
            string activity = Data.Text(sync, "state") == "running"
                ? (Data.Bool(sync, "checking") ? "正在检查文件夹" : "自动监控中，等待变化")
                : Data.Number(state, "paused") > 0 ? "原项目同步已暂停" : "后台运行";
            string label = ToolboxName + " · " + activity;
            if (tray != null && tray.Text != label) tray.Text = label;
        }

        internal void ApplySnapshot(object state) {
            var catalog = new ResolveProjectCatalog(state, CurrentId, Timelines);
            bool changed = CurrentId != catalog.Id;
            CurrentId = catalog.Id;
            CurrentName = catalog.Name;
            Timelines.Clear();
            Timelines.AddRange(catalog.Timelines);
            Folders.Clear();
            Folders.AddRange(catalog.Folders);
            Presets = catalog.Presets;
            RefreshTimelineFolders(catalog.FolderNames, changed);
            LoadProjectSync(changed, catalog.OmittedFolders);
            BuildTimelineRows();
            UpdateSync(Data.Get(state, "sync"));
            RefreshXingJiangTargetBins(changed);
            SyncXingJiangContext();
            HandleSnapshotXingJiangPresets(state);
            UpdateStatus(state);
            UpdateCurrentTimelineFromState(state, changed);
            OnResolveProjectChangedForScriptOverlay();
            if (changed && CatalogProjectChanged != null) CatalogProjectChanged();
        }
    }
}
