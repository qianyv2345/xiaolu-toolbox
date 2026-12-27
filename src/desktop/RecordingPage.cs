#if RECORDING
using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        SoftButton captureRefreshAudio;
        Control recordingSystemRow, recordingAppRow;

        void BuildRecordingPage() {
            var layout = UI.Stack(Page("录屏"), 0, 98);
            layout.Padding = new Padding(18, 10, 18, 10);
            var settings = new TableLayoutPanel { ColumnCount = 1, RowCount = 2, Margin = Padding.Empty };
            settings.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            settings.RowStyles.Add(new RowStyle(SizeType.Absolute, 54));
            settings.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            settings.Controls.Add(RecordingDestination(), 0, 0);
            var body = new TableLayoutPanel {
                ColumnCount = 2, RowCount = 2, Margin = Padding.Empty, Dock = DockStyle.Fill
            };
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46));
            var options = RecordingOptions();
            var monitor = RecordingMonitor();
            body.Controls.Add(options, 0, 0);
            body.Controls.Add(monitor, 1, 0);
            settings.Controls.Add(body, 0, 1);
            // Keep Stop available even on a short screen with the status panel expanded.
            var viewport = new LayoutViewport(settings) { Name = "RecordingSettings" };
            viewport.SetContentMinimum(new Size(0, UI.Px(this, 396)));
            bool stacked = false;
            EventHandler reflow = (s, e) => {
                if (!LayoutPrepared || viewport.Width < 1 || !viewport.Visible) return;
                bool narrow = viewport.Width < UI.Px(this, 810);
                if (narrow == stacked) return;
                stacked = narrow;
                body.SuspendLayout();
                try {
                    viewport.SetContentMinimum(new Size(0, UI.Px(this, stacked ? 696 : 396)));
                    body.ColumnStyles[0].Width = stacked ? 100 : 54;
                    body.ColumnStyles[1].Width = stacked ? 0 : 46;
                    body.RowStyles[0].SizeType = stacked ? SizeType.Absolute : SizeType.Percent;
                    body.RowStyles[0].Height = stacked ? UI.Px(this, 354) : 100;
                    body.RowStyles[1].SizeType = stacked ? SizeType.Percent : SizeType.Absolute;
                    body.RowStyles[1].Height = stacked ? 100 : 0;
                    body.SetCellPosition(monitor, stacked ? new TableLayoutPanelCellPosition(0, 1)
                        : new TableLayoutPanelCellPosition(1, 0));
                    options.Margin = stacked ? new Padding(0, 0, 0, UI.Px(this, 10))
                        : new Padding(0, 0, UI.Px(this, 7), 0);
                    monitor.Margin = stacked ? Padding.Empty : new Padding(UI.Px(this, 7), 0, 0, 0);
                } finally { body.ResumeLayout(true); }
            };
            viewport.SizeChanged += reflow;
            viewport.VisibleChanged += reflow;
            layout.Controls.Add(viewport, 0, 0);
            layout.Controls.Add(RecordingActions(), 0, 1);
        }

        Control RecordingDestination() {
            captureFolder = UI.Text(300);
            captureFolder.Name = "CaptureFolder";
            captureFolder.Text = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "小鹿录屏");
            var browse = UI.Button("选择文件夹", async (s, e) => {
                if (capturePreparing || (capture != null && capture.Active)) return;
                string before = captureFolder.Text;
                try {
                    string path = await PathPicker.ChooseFolderAsync(this, "选择录屏保存目录", before);
                    if (!IsDisposed && captureFolder.Enabled && captureFolder.Text == before && path != null)
                        captureFolder.Text = path;
                } catch (Exception error) {
                    if (!IsDisposed) SetStatus(error.Message);
                }
            }, 130);
            browse.Icon = Icons.Folder;
            var open = UI.Button("打开目录", (s, e) => OpenFolder(captureFolder.Text), 110);
            open.Icon = Icons.Folder;
            open.Ghost = true;
            captureInputs.AddRange(new Control[] { captureFolder, browse });
            return UI.FlexRow(new Control[] { UI.Label("保存位置", 84), captureFolder, browse, open }, 0, 100, 0, 0);
        }

        Control RecordingOptions() {
            RoundCardPanel card;
            var table = UI.CardStack(out card, 14, 9, true, 12, 46, 46, 46, 46, 46, 46, 46);
            card.Margin = new Padding(0, 0, 7, 0);
            // Share extra space between option rows at large window sizes.
            foreach (RowStyle row in table.RowStyles) {
                row.SizeType = SizeType.Percent;
                row.Height = 100f / table.RowCount;
            }
            captureMode = UI.Combo(150, "整屏录制", "指定窗口", "屏幕区域");
            captureTarget = UI.Combo(260);
            captureTarget.Name = "CaptureTarget";
            captureRefresh = UI.Button("刷新列表", (s, e) => RefreshCaptureTargets(), 106);
            captureRefresh.Icon = Icons.Refresh;
            captureRegion = UI.Button("框选区域", (s, e) => ChooseCaptureRegion(), 100);
            captureRegion.Icon = Icons.Screen;
            captureCursor = new SoftCheckBox { Text = "录制鼠标", Checked = true, AutoSize = true };
            table.Controls.Add(UI.FlexRow(new Control[] {
                UI.Label("采集方式", 68), captureMode, captureRegion, captureCursor
            }, 0, 100, 0, 0), 0, 0);
            captureCursor.Anchor = AnchorStyles.Left;
            table.Controls.Add(UI.FlexRow(new Control[] {
                UI.Label("录制目标", 68), captureTarget, captureRefresh
            }, 0, 100, 0), 0, 1);

            captureResolution = UI.Combo(180, "原始尺寸", "720p（等比）", "1080p（等比）", "1440p（等比）", "2160p / 4K（等比）", "4320p / 8K（等比）");
            captureBitrate = UI.Combo(120, "4 Mbps", "8 Mbps", "12 Mbps", "20 Mbps", "30 Mbps", "50 Mbps", "80 Mbps", "100 Mbps", "150 Mbps", "200 Mbps");
            captureBitrate.SelectedIndex = 1;
            captureFps = UI.Combo(100, "24 FPS", "25 FPS", "30 FPS", "50 FPS", "60 FPS", "120 FPS");
            SelectCaptureFps(30);
            table.Controls.Add(UI.FlexRow(new Control[] {
                UI.Label("分辨率", 68), captureResolution, UI.Label("帧率", 42), captureFps
            }, 0, 100, 0, 0), 0, 2);
            captureWake = UI.Button("唤醒 OBS", (s, e) => MaintainCaptureBackend(true), 96);
            var encoding = UI.Button("编码设置", (s, e) => ConfigureCaptureEncoding(), 96);
            table.Controls.Add(UI.FlexRow(new Control[] {
                UI.Label("视频码率", 68), captureBitrate, encoding, captureWake
            }, 0, 100, 0, 0), 0, 3);

            captureSystem = UI.Combo(240, "不录制", "默认播放设备");
            captureMic = UI.Combo(240, "不录制", "默认麦克风");
            captureSystem.SelectedIndex = 1;
            BuildCaptureApplicationAudio();
            captureRefreshAudio = UI.Button("刷新声音", async (s, e) => await RefreshCaptureAudio(), 106);
            captureRefreshAudio.Icon = Icons.Refresh;
            table.Controls.Add(UI.FlexRow(new Control[] {
                UI.Label("声音来源", 68), captureAudioMode, captureRefreshAudio
            }, 0, 100, 0), 0, 4);
            var sound = new BufferedPanel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            recordingSystemRow = UI.FlexRow(new Control[] { UI.Label("系统声音", 68), captureSystem }, 0, 100);
            recordingAppRow = UI.FlexRow(new Control[] { UI.Label("声音应用", 68), captureAudioApp }, 0, 100);
            sound.Controls.Add(recordingSystemRow);
            sound.Controls.Add(recordingAppRow);
            ShowCaptureAudioSource();
            table.Controls.Add(sound, 0, 5);
            table.Controls.Add(UI.FlexRow(new Control[] { UI.Label("麦克风", 68), captureMic }, 0, 100), 0, 6);
            captureInputs.AddRange(new Control[] { captureMode, captureTarget, captureFps, captureCursor,
                captureSystem, captureMic, captureResolution, captureBitrate, captureRefresh, captureRegion,
                captureRefreshAudio, captureWake, encoding });
            return card;
        }

        void ShowCaptureAudioSource() {
            bool app = captureAudioMode.SelectedIndex == 1;
            recordingAppRow.Visible = app;
            recordingSystemRow.Visible = !app;
            if (!app && (captureNotice == captureAppsError || captureNotice.StartsWith("未找到声音应用")
                    || captureNotice.StartsWith("请选择声音应用"))) captureNotice = "";
        }

        Control RecordingMonitor() {
            RoundCardPanel card;
            var panel = UI.CardStack(out card, 14, 10, true, 12, 40, 0, 44, 42, 38);
            card.Margin = new Padding(7, 0, 0, 0);
            capturePreviewHint = UI.Label("全屏预览时可拖动框选区域。");
            capturePreviewHint.AutoEllipsis = true;
            capturePreviewToggle = new SoftCheckBox { Text = "显示预览", Checked = true, AutoSize = true };
            capturePreview = new PictureBox { Name = "CapturePreview", Dock = DockStyle.Fill,
                SizeMode = PictureBoxSizeMode.Zoom, Margin = Padding.Empty };
            captureResult = new Label {
                Name = "CaptureResult", Text = "", Dock = DockStyle.Fill, AutoEllipsis = true,
                UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft, Margin = Padding.Empty
            };
            panel.Controls.Add(UI.FlexRow(new Control[] { capturePreviewToggle, capturePreviewHint }, 0, 100), 0, 0);
            capturePreviewToggle.Anchor = AnchorStyles.Left;
            panel.Controls.Add(capturePreview, 0, 1);
            panel.Controls.Add(captureResult, 0, 2);
            BuildCaptureFloatingControls();
            panel.Controls.Add(UI.FlexRow(new Control[] { captureFloatingAuto, captureFloatingToggle }, 100, 0), 0, 3);
            captureFloatingAuto.Anchor = AnchorStyles.Left;
            captureHideMain.Anchor = AnchorStyles.Left;
            captureHideMain.Margin = Padding.Empty;
            panel.Controls.Add(captureHideMain, 0, 4);
            TrackFullText(capturePreviewHint);
            TrackFullText(captureResult);
            captureResult.DoubleClick += (s, e) => ShowRecordingDetail(captureResult);
            capturePreview.Paint += (s, e) => {
                if (capturePreview.Image != null || capturePreview.Width < 12 || capturePreview.Height < 12) return;
                var p = CurrentPalette;
                var bounds = capturePreview.ClientRectangle;
                bounds.Inflate(-1, -1);
                using (var outline = RoundedTrayMenu.Shape(bounds, UI.Px(capturePreview, 8)))
                using (var fill = new SolidBrush(ModernUI.ColorLerp(p.Surface, p.Background, .7f)))
                    e.Graphics.FillPath(fill, outline);
                string message = !capturePreviewToggle.Checked ? "预览已关闭" :
                    captureTarget.SelectedIndex < 0 ? "请选择录制目标" : "等待预览画面";
                TextRenderer.DrawText(e.Graphics, message, Font, bounds, p.SecondaryText,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix);
            };
            return card;
        }

        void ShowRecordingDetail(Label label) {
            if (label.Text.Length > 0) UI.ShowInfo(this, CurrentPalette, "录屏详情", label.Text);
        }

        Control RecordingActions() {
            captureStart = UI.Button("开始录制", async (s, e) => await StartCapture(), 120, true);
            captureStart.Name = "CaptureStart";
            captureStart.Icon = Icons.Record;
            capturePause = UI.Button("暂停", (s, e) => PauseCapture(), 92);
            capturePause.Icon = Icons.Pause;
            captureStop = UI.Button("停止并保存", async (s, e) => await StopCapture(), 132);
            captureStop.Name = "CaptureStop";
            captureStop.Icon = Icons.Stop;
            captureStop.Danger = true;
            var openFile = UI.Button("查看录制文件", (s, e) => OpenCaptureFile(), 146);
            openFile.Icon = Icons.Video;
            var hotkeys = UI.Button("快捷键设置", (s, e) => ConfigureCaptureKeys(), 130);
            hotkeys.Icon = Icons.Settings;
            captureStatus = UI.Label("就绪");
            captureStatus.AutoEllipsis = true;
            captureTime = UI.Label("00:00:00", 135);
            captureTime.Font = new Font(Font.FontFamily, 17, FontStyle.Bold);
            captureTime.Height = 38;
            captureKeys = UI.Label("");
            captureKeys.AutoEllipsis = true;
            var layout = new TableLayoutPanel { ColumnCount = 1, RowCount = 2, Dock = DockStyle.Fill,
                Margin = Padding.Empty, Padding = new Padding(0, 6, 0, 0) };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
            layout.Controls.Add(UI.FlexRow(new Control[] {
                captureTime, captureStatus, captureStart, capturePause, captureStop
            }, 0, 100, 0, 0, 0), 0, 0);
            layout.Controls.Add(UI.FlexRow(new Control[] {
                captureKeys, hotkeys, openFile
            }, 100, 0, 0), 0, 1);
            captureStatus.DoubleClick += (s, e) => ShowRecordingDetail(captureStatus);
            captureFolder.TextChanged += (s, e) => UpdateCaptureUi();
            TrackFullText(captureStatus);
            TrackFullText(captureKeys);
            return layout;
        }
    }
}
#endif
