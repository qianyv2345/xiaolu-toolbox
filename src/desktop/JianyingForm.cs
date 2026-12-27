using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xiaolu.Jianying;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        TextBox jianyingSource, jianyingManuscripts, jianyingOutput;
        ComboBox jianyingMode, jianyingProfile;
        RoundedGrid jianyingJobs;
        Label jianyingMessage, jianyingBackgroundHint, jianyingSummary, jianyingModeHint;
        SoftCheckBox jianyingBackgroundRecognition, jianyingAutoStart;
        SoftButton jianyingPickManuscripts, jianyingStart, jianyingStop, jianyingScan, jianyingRetry;
        SoftButton jianyingCheckAll, jianyingUncheck, jianyingOpen, jianyingDetails, jianyingFold;
        SoftProgressBar jianyingProgress;
        TableLayoutPanel jianyingLayout, jianyingSettings;
        readonly List<Control> jianyingInputs = new List<Control>();
        readonly Dictionary<SubtitleJob, DataGridViewRow> jianyingRows = new Dictionary<SubtitleJob, DataGridViewRow>();
        bool jianyingFoldersDirty, jianyingPicking, jianyingCollapsed;
        JianyingScan jianyingScanInFlight;
        JianyingQueue jianyingQueue;

        bool JianyingIdle {
            get { return !jianyingRunning && !jianyingPicking && jianyingScanInFlight == null && !upgradeExitRequested && !exitInProgress && !exiting; }
        }

        JianyingScan JianyingInput() {
            return new JianyingScan(jianyingSource.Text, jianyingManuscripts.Text, jianyingOutput.Text,
                jianyingMode.SelectedIndex == 1 ? SubtitleMode.Manuscript : SubtitleMode.Speech);
        }

        void BuildJianying() {
            var page = Page("剪映");
            jianyingLayout = UI.Stack(page, 46, 240, 46, 0, 46);
            jianyingLayout.Padding = new Padding(18, 10, 18, 10);
            jianyingLayout.Controls.Add(BuildJianyingHeading(), 0, 0);
            jianyingLayout.Controls.Add(BuildJianyingSettings(), 0, 1);
            jianyingLayout.Controls.Add(BuildJianyingActions(), 0, 2);
            jianyingLayout.Controls.Add(BuildJianyingJobs(), 0, 3);
            jianyingLayout.Controls.Add(BuildJianyingFeedback(), 0, 4);

            jianyingMode.SelectedIndexChanged += (s, e) => {
                UpdateJianyingMode();
                ClearJianyingPreview();
            };
            foreach (var field in new[] { jianyingSource, jianyingManuscripts, jianyingOutput }) {
                field.TextChanged += (s, e) => { jianyingFoldersDirty = true; ClearJianyingPreview(); };
                field.Validated += (s, e) => SaveJianyingFolders();
            }
            FormClosing += (s, e) => SaveJianyingFolders();
            jianyingProgressTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            jianyingProgressTimer.Tick += (s, e) => RefreshJianyingProgress();
            Disposed += (s, e) => jianyingProgressTimer.Dispose();
            Resize += (s, e) => SyncJianyingProgressTimer();
            page.VisibleChanged += (s, e) => {
                SyncJianyingProgressTimer();
                if (page.Visible) {
                    FitJianyingFeedback();
                }
            };
            UpdateJianyingMode();
            ClearJianyingPreview();
        }

        Control BuildJianyingHeading() {
            var title = UI.Label("批量字幕", 98);
            title.Font = new Font(Font.FontFamily, 13, FontStyle.Bold);
            var badge = new StatusBadge { Text = "试验功能", Anchor = AnchorStyles.Left };
            jianyingModeHint = UI.Label("", 320);
            jianyingModeHint.AutoEllipsis = true;
            jianyingOpen = UI.Button("打开输出目录", (s, e) => OpenFolder(JianyingInput().Output), 146);
            jianyingOpen.Name = "JianyingOpenOutput";
            jianyingOpen.Icon = Icons.Folder;
            jianyingOpen.Ghost = true;
            jianyingFold = UI.Button("收起设置", (s, e) => {
                jianyingCollapsed = !jianyingCollapsed;
                UpdateJianyingMode();
            }, 116);
            jianyingFold.Name = "JianyingFold";
            jianyingFold.Ghost = true;
            var heading = UI.FlexRow(new Control[] { title, badge, jianyingModeHint, jianyingFold, jianyingOpen }, 0, 0, 100, 0, 0);
            heading.ColumnStyles[1].SizeType = SizeType.AutoSize;
            return heading;
        }

        Control BuildJianyingSettings() {
            RoundCardPanel card;
            jianyingSettings = UI.CardStack(out card, 16, 8, true, 12, 46, 46, 46, 46, 34);
            card.Margin = new Padding(0, 0, 0, 6);
            jianyingMode = UI.Combo(208, "智能识别（无文稿）", "文稿匹配（TXT / MD）");
            jianyingMode.AccessibleName = "处理模式";
            jianyingProfile = UI.Combo(176, "Final Cut Pro X", "Premiere Pro", "Custom1", "Custom2", "Custom3");
            jianyingProfile.AccessibleName = "快捷键方案";
            var readKeys = UI.Button("读取本机快捷键", (s, e) => ReadJianyingShortcuts(), 130);
            readKeys.Name = "JianyingReadShortcuts";
            var profile = UI.FlexRow(new Control[] {
                UI.Label("处理模式", 92), jianyingMode, UI.Label("快捷键方案", 80), jianyingProfile, readKeys
            }, 0, 55, 0, 45, 0);
            foreach (Control child in profile.Controls) child.Dock = DockStyle.Fill;
            jianyingSettings.Controls.Add(profile, 0, 0);
            jianyingInputs.AddRange(new Control[] { jianyingMode, jianyingProfile, readKeys });

            jianyingSource = UI.Text();
            jianyingManuscripts = UI.Text();
            jianyingOutput = UI.Text();
            AddJianyingFolder(1, "素材文件夹", jianyingSource, Preferences.JianyingSource, "选择素材", "JianyingSource");
            jianyingPickManuscripts = AddJianyingFolder(2, "文稿文件夹", jianyingManuscripts, Preferences.JianyingManuscripts, "选择文稿", "JianyingManuscripts");
            AddJianyingFolder(3, "字幕输出目录", jianyingOutput, Preferences.JianyingOutput, "选择输出目录", "JianyingOutput");

            jianyingBackgroundRecognition = new SoftCheckBox { Text = "识别时可切出（试验）", AutoSize = true };
            jianyingAutoStart = new SoftCheckBox { Text = "自动启动剪映", AutoSize = true, Checked = true };
            jianyingBackgroundHint = UI.Label("仅在提示可切出时切换窗口，剪映勿最小化，电脑勿锁屏。");
            jianyingBackgroundHint.Dock = DockStyle.Fill;
            var options = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
            options.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            options.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            options.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            options.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            foreach (var check in new[] { jianyingBackgroundRecognition, jianyingAutoStart }) {
                check.Margin = new Padding(0, 0, 14, 0);
                check.Anchor = AnchorStyles.Left;
                options.Controls.Add(check);
                jianyingInputs.Add(check);
            }
            options.Controls.Add(jianyingBackgroundHint, 2, 0);
            jianyingSettings.Controls.Add(options, 0, 4);
            return card;
        }

        SoftButton AddJianyingFolder(int row, string title, TextBox field, string path, string action, string name) {
            field.Name = name;
            field.AccessibleName = title;
            field.Text = path;
            var browse = UI.Button(action, async (s, e) => await PickJianyingFolder(field, "选择" + title), 130);
            browse.Name = name + "Browse";
            var fields = UI.FlexRow(new Control[] { UI.Label(title, 92), field, browse }, 0, 100, 0);
            // Restoring a collapsed manuscript row must restore its label and button height too.
            foreach (Control child in fields.Controls) child.Dock = DockStyle.Fill;
            jianyingSettings.Controls.Add(fields, 0, row);
            jianyingInputs.Add(field);
            jianyingInputs.Add(browse);
            return browse;
        }

        Control BuildJianyingActions() {
            jianyingScan = UI.Button("扫描与配对", async (s, e) => await ScanJianyingJobsAsync(), 132, true);
            jianyingScan.Name = "JianyingScan";
            jianyingScan.Icon = Icons.Search;
            jianyingStart = UI.Button("开始批处理", async (s, e) => await StartJianyingBatch(), 132);
            jianyingStart.Name = "JianyingStart";
            jianyingStart.Icon = Icons.Play;
            jianyingStop = UI.Button("停止", (s, e) => StopJianyingBatch(), 106);
            jianyingStop.Name = "JianyingStop";
            jianyingStop.Icon = Icons.Stop;
            jianyingCheckAll = UI.Button("勾选可处理", (s, e) => CheckJianyingJobs(true), 108);
            jianyingUncheck = UI.Button("取消勾选", (s, e) => CheckJianyingJobs(false), 94);
            jianyingCheckAll.Name = "JianyingCheckAll";
            jianyingUncheck.Name = "JianyingUncheck";
            jianyingUncheck.Ghost = true;
            jianyingSummary = UI.Label("", 240);
            jianyingSummary.Name = "JianyingSummary";
            jianyingSummary.AutoEllipsis = true;
            return UI.FlexRow(new Control[] {
                jianyingScan, jianyingCheckAll, jianyingUncheck, jianyingSummary, jianyingStart, jianyingStop
            }, 0, 0, 0, 100, 0, 0);
        }

        Control BuildJianyingJobs() {
            jianyingJobs = (RoundedGrid)UI.Grid();
            jianyingJobs.Name = "JianyingJobs";
            jianyingJobs.AccessibleName = "字幕任务列表";
            jianyingJobs.AccessibleDescription = "空格切换高亮行的勾选状态，回车查看完整路径和处理状态。";
            jianyingJobs.Margin = new Padding(0, 4, 0, 2);
            UI.CheckColumn(jianyingJobs);
            UI.Column(jianyingJobs, "media", "素材", 170);
            UI.Column(jianyingJobs, "manuscript", "对应文稿", 164);
            UI.Column(jianyingJobs, "output", "输出文件名", 162);
            UI.Column(jianyingJobs, "state", "状态", 242);
            jianyingJobs.CellMouseDown += (s, e) => {
                if (e.Button != MouseButtons.Left || e.RowIndex < 0 || e.ColumnIndex != 0) return;
                ToggleJianyingJobs(new[] { jianyingJobs.Rows[e.RowIndex] });
            };
            jianyingJobs.ColumnHeaderMouseClick += (s, e) => {
                if (e.Button == MouseButtons.Left && e.ColumnIndex == 0 && jianyingQueue != null)
                    CheckJianyingJobs(jianyingQueue.CheckedCount != jianyingQueue.AvailableCount);
            };
            jianyingJobs.CellDoubleClick += (s, e) => {
                if (e.RowIndex >= 0 && e.ColumnIndex > 0) ShowJianyingJob(jianyingJobs.Rows[e.RowIndex]);
            };
            jianyingJobs.KeyDown += (s, e) => {
                // Highlighted rows may survive a layout change without a current cell.
                if (e.KeyData == Keys.Space) {
                    e.SuppressKeyPress = true;
                    ToggleJianyingJobs(jianyingJobs.SelectedRows.Cast<DataGridViewRow>());
                } else if (e.KeyData == Keys.Enter && jianyingJobs.CurrentRow != null) {
                    e.SuppressKeyPress = true;
                    ShowJianyingJob(jianyingJobs.CurrentRow);
                }
            };
            return jianyingJobs;
        }

        Control BuildJianyingFeedback() {
            var panel = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            jianyingProgress = new SoftProgressBar { Dock = DockStyle.Top, Height = 20, Visible = false };
            jianyingMessage = new Label {
                Name = "JianyingMessage", Dock = DockStyle.Fill, Padding = new Padding(0, 4, 0, 0),
                Margin = Padding.Empty, AutoEllipsis = true, UseMnemonic = false, TextAlign = ContentAlignment.MiddleLeft
            };
            jianyingRetry = UI.Button("重试当前步骤", async (s, e) => await RetryJianyingBatch(), 138, true);
            jianyingRetry.Name = "JianyingRetry";
            jianyingRetry.Anchor = AnchorStyles.Right;
            jianyingRetry.Margin = Padding.Empty;
            ShowJianyingRetry(null);
            jianyingDetails = UI.Button("查看详情", (s, e) => UI.ShowInfo(this, CurrentPalette, "批量字幕", jianyingMessage.Text), 92);
            jianyingDetails.Name = "JianyingDetails";
            jianyingDetails.Anchor = AnchorStyles.Right;
            jianyingDetails.Visible = false;
            var feedback = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
            feedback.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            feedback.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            feedback.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            feedback.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            feedback.Controls.Add(jianyingMessage, 0, 0);
            feedback.Controls.Add(jianyingDetails, 1, 0);
            feedback.Controls.Add(jianyingRetry, 2, 0);
            panel.Controls.Add(feedback);
            panel.Controls.Add(jianyingProgress);
            jianyingMessage.TextChanged += (s, e) => FitJianyingFeedback();
            panel.SizeChanged += (s, e) => FitJianyingFeedback();
            return panel;
        }

        void FitJianyingFeedback() {
            if (!jianyingLayout.Visible || jianyingMessage.Parent == null || IsDisposed) return;
            int width = jianyingMessage.Parent.ClientSize.Width;
            if (jianyingRetry.Visible) width -= jianyingRetry.Width;
            if (width < 1) return;
            var text = TextRenderer.MeasureText(jianyingMessage.Text, jianyingMessage.Font,
                new Size(width, Int32.MaxValue), TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            int compact = (int)jianyingLayout.RowStyles[0].Height;
            int full = Math.Max(UI.Px(jianyingLayout, 82),
                jianyingMessage.Font.Height * 3 + jianyingMessage.Padding.Vertical + jianyingProgress.Height);
            int available = full - (jianyingProgress.Visible ? jianyingProgress.Height : 0);
            jianyingDetails.Visible = !jianyingRunning && (text.Height + jianyingMessage.Padding.Vertical > available || text.Width > width);
            int needed = jianyingProgress.Visible || text.Height + jianyingMessage.Padding.Vertical > compact ? full : compact;
            if (jianyingLayout.RowStyles[4].Height != needed) jianyingLayout.RowStyles[4].Height = needed;
        }

        void UpdateJianyingMode() {
            bool manuscript = jianyingMode.SelectedIndex == 1;
            jianyingManuscripts.Enabled = jianyingPickManuscripts.Enabled = manuscript && JianyingIdle;
            jianyingSettings.GetControlFromPosition(0, 2).Visible = manuscript;
            jianyingSettings.RowStyles[2].Height = manuscript ? jianyingSettings.RowStyles[1].Height : 0;
            var card = jianyingSettings.Parent;
            card.Visible = !jianyingCollapsed;
            jianyingLayout.RowStyles[1].Height = jianyingCollapsed ? 0 : jianyingSettings.RowStyles.Cast<RowStyle>().Sum(row => row.Height)
                + card.Padding.Vertical + card.Margin.Vertical;
            jianyingFold.Text = jianyingCollapsed ? "展开设置" : "收起设置";
            jianyingFold.Icon = jianyingCollapsed ? Icons.ChevronDown : Icons.ChevronUp;
            jianyingJobs.Columns["manuscript"].Visible = manuscript;
            jianyingModeHint.Text = manuscript ? "按文件名或集数匹配文稿，保留已有字幕。" : "导出 SRT，保留已有字幕。";
        }

        void SetJianyingInputsEnabled(bool enabled) {
            foreach (var control in jianyingInputs) control.Enabled = enabled;
            if (enabled) UpdateJianyingMode();
            RefreshJianyingActions();
        }

        void SaveJianyingFolders() {
            if (!jianyingFoldersDirty) return;
            var input = JianyingInput();
            Preferences.JianyingSource = input.Source;
            Preferences.JianyingManuscripts = input.Manuscripts;
            Preferences.JianyingOutput = input.Output;
            try { Preferences.Save(); jianyingFoldersDirty = false; }
            catch (Exception error) { SetStatus("剪映目录保存失败。" + error.Message); }
        }

        async Task PickJianyingFolder(TextBox field, string title) {
            if (!JianyingIdle) return;
            jianyingPicking = true;
            SetJianyingInputsEnabled(false);
            try {
                string path = await PathPicker.ChooseFolderAsync(this, title, field.Text, Preferences.LastDirectory);
                if (path != null && !IsDisposed && !exiting) {
                    field.Text = path;
                    Preferences.LastDirectory = path;
                    jianyingFoldersDirty = true;
                    SaveJianyingFolders();
                }
            } catch (Exception error) {
                if (!IsDisposed) jianyingMessage.Text = "无法打开目录。" + error.Message;
            } finally {
                jianyingPicking = false;
                if (!IsDisposed) SetJianyingInputsEnabled(true);
            }
        }

        void ShowJianyingJob(DataGridViewRow row) {
            var job = row.Tag as SubtitleJob;
            if (job == null || !JianyingIdle) return;
            string text = "素材　" + job.MediaPath + "\n" +
                (job.ManuscriptPath == null ? "" : "文稿　" + job.ManuscriptPath + "\n") +
                "字幕　" + job.OutputPath + "\n状态　" + row.Cells["state"].Value;
            UI.ShowInfo(this, CurrentPalette, "字幕任务详情", text);
        }

        internal void LoadJianyingWorkbench(object data) {
            FormClosing += (s, e) => { exiting = true; e.Cancel = false; StopJianyingBatch(); };
            jianyingSource.Text = Data.Text(data, "source");
            jianyingManuscripts.Text = Data.Text(data, "manuscripts");
            jianyingOutput.Text = Data.Text(data, "output");
            jianyingMode.SelectedIndex = Data.Text(data, "mode") == "manuscript" ? 1 : 0;
            jianyingBackgroundRecognition.Checked = Data.Bool(data, "backgroundRecognition");
            Navigate("剪映");
            string profile = Data.Text(data, "profile");
            if (jianyingProfile.Items.Contains(profile)) jianyingProfile.SelectedItem = profile;
            ScanJianyingJobs(Data.Items(Data.Get(data, "files")).Select(Convert.ToString));
            Text = "小鹿的妙妙工具箱 · 剪映自动化试验";
        }
    }
}
