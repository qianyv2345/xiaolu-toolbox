using System;
using System.Drawing;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    // Composition and lifetime of the standalone desktop. Pages own their
    // controls, and the Resolve session owns the project and command state.
    internal sealed partial class MainForm : ThemedForm {
        const string ToolboxName = "小鹿的妙妙工具箱";
        internal readonly Settings Preferences;
        internal readonly ResolveBackend Backend;
        internal Palette CurrentPalette;
        internal event Action<object> OperationProgress;

        readonly EventWaitHandle wake;
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 1000 };
        NotifyIcon tray;
        RoundedTrayMenu trayMenu;
        bool polling, exiting, testMode, tickInProgress;
        FormWindowState restoreState = FormWindowState.Normal;

        static Icon LoadToolboxIcon() {
            using (var data = typeof(MainForm).Assembly.GetManifestResourceStream("Payload.toolbox-icon.ico")) {
                if (data == null) return Icon.ExtractAssociatedIcon(Application.ExecutablePath);
                using (var icon = new Icon(data, SystemInformation.IconSize)) return (Icon)icon.Clone();
            }
        }

        internal MainForm(EventWaitHandle wakeEvent, bool test = false) {
            wake = wakeEvent;
            testMode = test;
            Preferences = Settings.Load();
            CurrentPalette = Palette.Find(Preferences.Theme);
            Backend = new ResolveBackend(Preferences);
            Text = ToolboxName + " · " + Application.ProductVersion;
            Icon = LoadToolboxIcon();
            Font = new Font("Microsoft YaHei UI", 10);
            TopMost = Preferences.AlwaysOnTop;

            SuspendLayout();
            try {
                Size = new Size(1360, 880);
                MinimumSize = new Size(1100, 720);
                StartPosition = FormStartPosition.CenterScreen;
                AutoScaleMode = AutoScaleMode.Dpi;
                BuildWorkspace();
            } finally { ResumeLayout(false); }
            PrepareDesktopLayout();
            workspaceReady = true;
            ClientSizeChanged += (s, e) => FitWorkspace();
            FitWorkspace();
            captionPin = new CaptionPin(this, TogglePin);
            UpdatePin();
            content.PreparePages();
            BuildTray();

            Backend.Progress += data => {
                int revision = commandRevision;
                Dispatch(() => { if (revision == commandRevision) ReportProgress(data); });
            };
            Backend.Disconnected += message => Dispatch(() => {
                if (exiting) return;
                PauseSort("连接中断，轮询已暂停");
                SetConnectionState("连接已断开", BadgeTone.Danger);
                SetStatus(message);
            });
            if (!testMode) {
                XingJiangBridge = new XingJiangBridgeService();
                XingJiangBridge.StartHttp(ImportXingJiangOutputsFromBridge, SubtitleReceiver().Receive);
                SyncXingJiangContext();
            }
            Resize += (s, e) => {
                if (WindowState != FormWindowState.Minimized) restoreState = WindowState;
            };
            VisibleChanged += (s, e) => FitStatusBar();
            Shown += async (s, e) => await StartServices();
            FormClosing += (s, e) => {
                if (!exiting && e.CloseReason != CloseReason.WindowsShutDown) {
                    e.Cancel = true;
                    Hide();
                }
            };
            FormClosed += (s, e) => ReleaseServices();
            timer.Tick += async (s, e) => await DesktopTick();
            timer.Start();
        }

        void BuildTray() {
            trayMenu = new RoundedTrayMenu();
            trayMenu.Items.Add("打开工具箱", null, (s, e) => Restore());
            trayMenu.Items.Add("隐藏到托盘", null, (s, e) => Hide());
            trayMenu.Items.Add("查看日志", null, (s, e) => OpenLogs());
            trayMenu.Items.Add(new ToolStripSeparator());
            trayMenu.Items.Add("退出工具箱", null, async (s, e) => await ExitAsync()).Tag = "exit";
            tray = new NotifyIcon { Icon = Icon, Text = ToolboxName, ContextMenuStrip = trayMenu, Visible = !testMode };
            tray.DoubleClick += (s, e) => Restore();
            ConfigureRecordingTray();
            ConfigureWindowTray();
            ConfigureScriptOverlayTray();
            trayMenu.ApplyTheme(CurrentPalette);
        }

        async Task StartServices() {
            if (testMode) return;
            StartReleaseChecks();
            await Task.WhenAll(CheckRelease(false), PollAsync());
            if (!exiting && !IsDisposed && Preferences.LoadWarning != "") SetStatus(Preferences.LoadWarning);
        }

        async Task DesktopTick() {
            if (exiting || IsDisposed) return;
            if (wake != null && wake.WaitOne(0)) Restore();
            if (testMode || tickInProgress || upgradeExitRequested) return;
            tickInProgress = true;
            try {
                DeliveryReports.ScheduleCleanup();
                await ProcessExplorerImport();
                if (!exiting && !IsDisposed) await PollAsync();
            } finally { tickInProgress = false; }
        }

        void ReportProgress(object data) {
            int value = Math.Max(0, Data.Number(data, "index"));
            int total = Data.Number(data, "total");
            string message = Data.Text(data, "message");
            progress.Style = total > 0 ? ProgressBarStyle.Continuous : ProgressBarStyle.Marquee;
            progress.Value = total > 0 ? (int)Math.Min(100, (long)value * 100 / total) : 0;
            progress.Visible = commandShowsProgress;
            SetStatus(total > 0 ? value + " / " + total + "　" + message : message);
            UpdateTimelineProgress(Data.Text(data, "timelineId"), message);
            var handler = OperationProgress;
            if (handler != null) handler(data);
        }

        void Dispatch(Action action) {
            if (IsDisposed || Disposing || !IsHandleCreated) return;
            try {
                BeginInvoke(new Action(() => {
                    if (!IsDisposed && !Disposing && !exiting) action();
                }));
            } catch (InvalidOperationException) {
                // The handle can disappear between the check and BeginInvoke.
            }
        }

        internal async Task Pick(TextBox target, string title) {
            try {
                string path = await PathPicker.ChooseFolderAsync(this, title, target.Text, Preferences.LastDirectory);
                if (path == null || IsDisposed || target.IsDisposed) return;
                target.Text = path;
                Preferences.LastDirectory = path;
                Preferences.Save();
            } catch (Exception error) {
                if (!IsDisposed) SetStatus("无法打开文件夹选择器：" + error.Message);
            }
        }

        void OpenFolder(string path) {
            try { FolderLauncher.Open(path); }
            catch (Exception error) { SetStatus("无法打开目录：" + error.Message); }
        }
        void OpenLogs() { OpenFolder(ResolveBackend.Logs); }

        internal void Restore() {
            var target = restoreState;
            Show();
            WindowState = target;
            Activate();
        }

        internal async Task ExitAsync() {
            if (exitInProgress || exiting) return;
            if (busy || jianyingRunning || batchRunning) {
                Notify(ToolboxName, "任务正在处理中，请完成后退出。");
                return;
            }
            exitInProgress = true;
            try {
                if (!await StopRecordingBeforeExit()) return;
                timer.Stop();
                exiting = true;
                if (notification != null) notification.Close();
                if (activeDelivery != "" && deliveryFollowTask != null) {
                    pauseDelivery = true;
                    await deliveryFollowTask;
                }
                try { await Backend.Stop(); } catch { }
                Close();
            } finally { exitInProgress = false; }
        }

        void ReleaseServices() {
            exiting = true;
            timer.Stop();
            timer.Dispose();
            if (releaseTimer != null) releaseTimer.Dispose();
            if (scriptOverlayForm != null && !scriptOverlayForm.IsDisposed) scriptOverlayForm.Dispose();
            windowManager.Dispose();
            DisposeWindowImages();
            if (notification != null) notification.Close();
            if (XingJiangBridge != null) XingJiangBridge.Dispose();
            captionPin.Dispose();
            statusTip.Dispose();
            shortcutTip.Dispose();
            StopJianyingBatch();
            if (jianyingWorkspace != null) jianyingWorkspace.Dispose();
            DisposeRecording();
            tray.Visible = false;
            tray.Dispose();
            trayMenu.Dispose();
            Backend.Dispose();
        }

        internal void TestClose() { exiting = true; Close(); }
    }
}
