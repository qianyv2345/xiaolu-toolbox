using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xiaolu.Jianying;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        void RefreshJianyingActions() {
            bool scanning = jianyingScanInFlight != null;
            bool stopping = jianyingCancellation != null && jianyingCancellation.IsCancellationRequested;
            bool canRetry = jianyingQueue != null && jianyingQueue.RetryBatch != null;
            bool canStart = jianyingQueue != null && jianyingQueue.CanStart && !canRetry;
            var input = JianyingInput();
            jianyingOpen.Enabled = JianyingIdle && input.Output.Length != 0;
            jianyingScan.Enabled = JianyingIdle && input.MissingInput.Length == 0;
            jianyingScan.Text = scanning ? "正在扫描" : "扫描与配对";
            jianyingStart.Enabled = JianyingIdle && canStart;
            jianyingStop.Enabled = scanning || (jianyingRunning && !stopping);
            jianyingStop.Text = scanning ? "取消扫描" : stopping ? "停止中" : "停止";
            jianyingStop.Danger = jianyingStop.Enabled;
            jianyingCheckAll.Enabled = JianyingIdle && jianyingQueue != null && jianyingQueue.CheckedCount < jianyingQueue.AvailableCount;
            jianyingUncheck.Enabled = JianyingIdle && jianyingQueue != null && jianyingQueue.CheckedCount > 0;
            jianyingScan.Primary = !canStart && !canRetry && !jianyingRunning;
            jianyingStart.Primary = canStart && !jianyingRunning;
            jianyingStart.Invalidate();
            jianyingScan.Invalidate();
            if (!jianyingRunning) ShowJianyingRetry(JianyingIdle && canRetry ? "重试未完成项" : null);
            if (jianyingQueue == null) {
                jianyingSummary.Text = "";
                return;
            }
            jianyingSummary.Text = "已勾选 " + jianyingQueue.CheckedCount + " / " + jianyingQueue.Jobs.Count
                + (jianyingQueue.ProblemCount > 0 ? "　需检查 " + jianyingQueue.ProblemCount : "");
        }

        void ClearJianyingPreview() {
            if (jianyingRunning || IsDisposed) return;
            bool scanning = jianyingScanInFlight != null;
            jianyingScanInFlight = null;
            jianyingQueue = null;
            jianyingRows.Clear();
            if (jianyingJobs.Rows.Count > 0) jianyingJobs.Rows.Clear();
            jianyingProgress.Visible = false;
            jianyingProgress.Style = ProgressBarStyle.Continuous;
            jianyingJobs.EmptyMessage = "扫描后可核对素材、字幕文件名和处理状态。";
            var input = JianyingInput();
            jianyingMessage.Text = input.MissingInput.Length == 0 ? "点击「扫描与配对」检查当前目录。" : input.MissingInput;
            if (scanning) SetJianyingInputsEnabled(true);
            else RefreshJianyingActions();
        }

        // Existing synchronous smoke and workbench entry points need an immediately available grid.
        void ScanJianyingJobs(IEnumerable<string> files = null) {
            ScanJianyingJobsAsync(input => Task.FromResult(input.Read()), files).GetAwaiter().GetResult();
        }

        async Task ScanJianyingJobsAsync(Func<JianyingScan, Task<JianyingQueue>> read = null, IEnumerable<string> files = null) {
            if (!JianyingIdle) return;
            var input = JianyingInput();
            if (input.MissingInput.Length != 0) { jianyingMessage.Text = input.MissingInput; return; }
            SaveJianyingFolders();
            var previous = jianyingQueue;
            var position = previous == null ? null : new JianyingGridPosition(jianyingJobs);
            ClearJianyingPreview();
            jianyingScanInFlight = input;
            SetJianyingInputsEnabled(false);
            jianyingJobs.EmptyMessage = "正在读取素材并检查输出文件名…";
            jianyingMessage.Text = "正在扫描目录，尚未启动剪映。";
            jianyingProgress.Style = ProgressBarStyle.Marquee;
            jianyingProgress.Visible = true;
            try {
                var queue = await (read == null ? Task.Run(() => input.Read()) : read(input));
                if (IsDisposed || exiting || jianyingScanInFlight != input) return;
                if (previous != null) queue.RestoreSelection(previous);
                if (files != null) queue.SelectFiles(files);
                jianyingQueue = queue;
                FillJianyingRows(queue);
                if (position != null) position.Restore(jianyingJobs);
                jianyingJobs.EmptyMessage = "未找到支持的素材。请检查目录中的视频或音频文件。";
                ShowJianyingSelectionHint();
            } catch (Exception error) {
                if (IsDisposed || jianyingScanInFlight != input) return;
                jianyingQueue = null;
                jianyingRows.Clear();
                jianyingJobs.Rows.Clear();
                jianyingJobs.EmptyMessage = "扫描失败，请检查目录和访问权限后重试。";
                jianyingMessage.Text = error.Message;
            } finally {
                if (!IsDisposed && jianyingScanInFlight == input) {
                    jianyingScanInFlight = null;
                    jianyingProgress.Visible = false;
                    jianyingProgress.Style = ProgressBarStyle.Continuous;
                    SetJianyingInputsEnabled(true);
                    FitJianyingFeedback();
                }
            }
        }

        void FillJianyingRows(JianyingQueue queue) {
            if (queue.Jobs.Count == 0) return;
            var rows = new DataGridViewRow[queue.Jobs.Count];
            for (int i = 0; i < rows.Length; i++) {
                var job = queue.Jobs[i];
                var row = new DataGridViewRow { Height = jianyingJobs.RowTemplate.Height, Tag = job };
                row.CreateCells(jianyingJobs, queue.IsChecked(job), Path.GetFileName(job.MediaPath),
                    job.ManuscriptPath == null ? "—" : Path.GetFileName(job.ManuscriptPath),
                    Path.GetFileName(job.OutputPath), job.Ready ? "可处理" : job.Problem);
                row.Cells[1].ToolTipText = job.MediaPath;
                row.Cells[2].ToolTipText = job.ManuscriptPath ?? "";
                row.Cells[3].ToolTipText = job.OutputPath;
                jianyingRows.Add(job, row);
                rows[i] = row;
            }
            jianyingJobs.Rows.AddRange(rows);
        }

        // The same directory can gain or lose files between scans. Row numbers are not stable.
        sealed class JianyingGridPosition {
            readonly HashSet<string> highlights;
            readonly string top, cursor;
            readonly int column;

            internal JianyingGridPosition(DataGridView grid) {
                int first = grid.FirstDisplayedScrollingRowIndex;
                if (first >= 0) top = Media(grid.Rows[first]);
                if (grid.CurrentRow != null) {
                    cursor = Media(grid.CurrentRow);
                    column = grid.CurrentCell.ColumnIndex;
                }
                highlights = new HashSet<string>(grid.SelectedRows.Cast<DataGridViewRow>().Select(Media), StringComparer.OrdinalIgnoreCase);
            }

            static string Media(DataGridViewRow row) { return ((SubtitleJob)row.Tag).MediaPath; }

            internal void Restore(DataGridView grid) {
                if (grid.RowCount == 0) return;
                int first = -1;
                foreach (DataGridViewRow row in grid.Rows) {
                    string path = Media(row);
                    if (String.Equals(top, path, StringComparison.OrdinalIgnoreCase)) first = row.Index;
                    if (String.Equals(cursor, path, StringComparison.OrdinalIgnoreCase)) grid.CurrentCell = row.Cells[column];
                }
                grid.ClearSelection();
                foreach (DataGridViewRow row in grid.Rows) if (highlights.Contains(Media(row))) row.Selected = true;
                if (first >= 0) grid.FirstDisplayedScrollingRowIndex = first;
            }
        }

        void ShowJianyingSelectionHint() {
            string message;
            if (jianyingQueue.Jobs.Count == 0) message = "只扫描所选文件夹内的素材，不包含子文件夹。";
            else if (jianyingQueue.AvailableCount == 0) message = "没有可处理的素材。双击列表查看每个文件的状态。";
            else if (jianyingQueue.CheckedCount == 0) message = "请勾选要处理的素材。选中行后可按空格切换勾选。";
            else message = "仅处理勾选项。开始后请保持剪映在前台，按 Esc 可停止。";
            if (!jianyingQueue.HasRuntime) message += "\n缺少识别运行库，请使用包含 jianying-runtime 的完整包。";
            jianyingMessage.Text = message;
        }

        void ToggleJianyingJobs(IEnumerable<DataGridViewRow> rows) {
            if (!JianyingIdle || jianyingQueue == null) return;
            var jobs = rows.Select(row => (SubtitleJob)row.Tag).Where(job => job.Ready && !job.Published).ToList();
            CheckJianyingJobs(!jobs.All(jianyingQueue.IsChecked), jobs);
        }

        void CheckJianyingJobs(bool value, IEnumerable<SubtitleJob> jobs = null) {
            if (!JianyingIdle || jianyingQueue == null) return;
            bool changed = false;
            foreach (var job in jobs ?? jianyingQueue.Jobs) {
                if (!jianyingQueue.SetChecked(job, value)) continue;
                jianyingRows[job].Cells[0].Value = value;
                changed = true;
            }
            if (!changed) return;
            jianyingProgress.Visible = false;
            ShowJianyingSelectionHint();
            RefreshJianyingActions();
        }
    }
}
