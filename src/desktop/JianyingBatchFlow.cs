using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xiaolu.Jianying;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        bool jianyingRunning;
        JianyingWorkspace jianyingWorkspace;
        CancellationTokenSource jianyingCancellation;
        TaskCompletionSource<bool> jianyingResume;
        System.Windows.Forms.Timer jianyingProgressTimer;
        DateTime jianyingStarted, jianyingStepStarted;
        string jianyingStep, jianyingCurrentFile;
        int jianyingCompleted, jianyingTotal, jianyingCurrentIndex;

        static string JianyingInteractionHint(bool canLeaveForeground) {
            return canLeaveForeground
                ? "现在可切出，剪映不能最小化，电脑不能锁屏。生成后请回到剪映继续。"
                : "当前需保持剪映前台，鼠标键盘由程序使用。按 Esc 或点击停止可中止。";
        }

        void ReportJianying(string step) {
            jianyingStep = step;
            jianyingStepStarted = DateTime.Now;
            RefreshJianyingProgress();
        }

        void SyncJianyingProgressTimer() {
            if (IsDisposed || Disposing) return;
            bool active = jianyingRunning && jianyingLayout.Visible && WindowState != FormWindowState.Minimized;
            if (active == jianyingProgressTimer.Enabled) return;
            jianyingProgressTimer.Enabled = active;
            if (active) RefreshJianyingProgress();
        }

        // A long path or an OCR diagnostic must not push the foreground instruction off screen.
        string FitJianyingLine(string value) {
            value = value.Replace('\r', ' ').Replace('\n', ' ');
            int width = jianyingMessage.ClientSize.Width - UI.Px(jianyingMessage, 6);
            var flags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
            if (width <= 0 || TextRenderer.MeasureText(value, jianyingMessage.Font, Size.Empty, flags).Width <= width)
                return value;
            int[] offsets = StringInfo.ParseCombiningCharacters(value);
            int low = 0, high = offsets.Length;
            while (low + 1 < high) {
                int mid = (low + high) / 2;
                string part = value.Substring(0, offsets[mid]) + "…";
                if (TextRenderer.MeasureText(part, jianyingMessage.Font, Size.Empty, flags).Width <= width) low = mid;
                else high = mid;
            }
            return value.Substring(0, offsets[low]) + "…";
        }

        void RefreshJianyingProgress() {
            if (IsDisposed || !jianyingRunning) return;
            jianyingProgress.Value = jianyingTotal == 0 ? 0 : jianyingCompleted * 100 / jianyingTotal;
            var now = DateTime.Now;
            string hint = jianyingResume != null ? "请检查剪映窗口，点击「重试当前步骤」继续本集。"
                : JianyingInteractionHint(jianyingWorkspace != null && jianyingWorkspace.RecognitionCanLeaveForeground);
            if (jianyingCancellation != null && jianyingCancellation.IsCancellationRequested)
                hint = "正在停止，请等待当前步骤结束。已保存的字幕将保留。";
            string current = String.IsNullOrEmpty(jianyingCurrentFile) ? "准备中" : "当前第 " + jianyingCurrentIndex + " 个：" + jianyingCurrentFile;
            string summary = "已保存 " + jianyingCompleted + " / " + jianyingTotal + " 个 · 总用时 " + (int)(now - jianyingStarted).TotalSeconds + " 秒 · " + current;
            string step = "本步骤 " + (int)(now - jianyingStepStarted).TotalSeconds + " 秒 · " + jianyingStep;
            jianyingMessage.Text = FitJianyingLine(summary) + "\n" + FitJianyingLine(step) + "\n" + hint;
            jianyingMessage.AccessibleDescription = summary + "\n" + step + "\n" + hint;
        }

        void ShowJianyingRetry(string text) {
            if (text != null) jianyingRetry.Text = text;
            jianyingRetry.Enabled = jianyingRetry.Visible = text != null;
        }

        // A paused OCR observation resumes the same step in the same owned draft.
        // A failed batch starts a new run with only its unpublished jobs.
        async Task AwaitJianyingReview(CancellationToken token) {
            token.ThrowIfCancellationRequested();
            var gate = new TaskCompletionSource<bool>();
            jianyingResume = gate;
            ShowJianyingRetry("重试当前步骤");
            RefreshJianyingProgress();
            try {
                using (token.Register(() => gate.TrySetCanceled())) {
                    while (!gate.Task.IsCompleted) {
                        await Task.WhenAny(gate.Task, Task.Delay(100, token));
                        token.ThrowIfCancellationRequested();
                        NativeDesktop.CheckEscape();
                    }
                    await gate.Task;
                }
            } finally {
                jianyingResume = null;
                if (!IsDisposed) ShowJianyingRetry(null);
            }
        }

        async Task RetryJianyingBatch() {
            if (jianyingResume != null) {
                if (jianyingCancellation == null || jianyingCancellation.IsCancellationRequested) return;
                jianyingRetry.Enabled = false;
                jianyingResume.TrySetResult(true);
                return;
            }
            if (jianyingQueue != null && jianyingQueue.RetryBatch != null) await StartJianyingBatch();
        }

        bool ConfirmJianyingKeys() {
            if (confirmedJianyingShortcuts != null && confirmedJianyingShortcuts.Name == jianyingProfile.Text) {
                try { confirmedJianyingShortcuts.CheckUnchanged(); return true; }
                catch (Exception) { confirmedJianyingShortcuts = null; }
            }
            return ReadJianyingShortcuts();
        }

        async Task StartJianyingBatch() {
            if (!JianyingIdle || jianyingQueue == null || !jianyingQueue.CanStart) return;
            if (busy) { jianyingMessage.Text = "工具箱正在处理其他任务，完成后可继续本批字幕。"; return; }
            var queue = jianyingQueue;
            if (!ConfirmJianyingKeys() || !JianyingIdle || queue != jianyingQueue) return;
            if (busy) { jianyingMessage.Text = "请等待当前任务结束后再开始批处理。"; return; }
            var selected = queue.RetryBatch ?? queue.CheckedJobs();
            var pending = selected.Where(queue.IsChecked).ToList();
            if (pending.Count == 0) { jianyingMessage.Text = "请勾选尚未保存字幕的素材。"; return; }

            var mode = JianyingInput().Mode;
            var positions = new Dictionary<SubtitleJob, int>();
            for (int i = 0; i < selected.Count; i++) positions.Add(selected[i], i + 1);
            string folder = Path.Combine(ResolveBackend.Logs, "jianying-" + DateTime.Now.ToString("yyyyMMdd-HHmmss-fff"));
            jianyingRunning = true;
            jianyingCancellation = new CancellationTokenSource();
            var token = jianyingCancellation.Token;
            SetJianyingInputsEnabled(false);
            ShowJianyingRetry(null);
            jianyingTotal = selected.Count;
            jianyingCompleted = selected.Count(job => job.Published);
            jianyingCurrentIndex = 0;
            jianyingCurrentFile = "";
            jianyingStarted = DateTime.Now;
            jianyingProgress.Visible = true;
            ReportJianying("即将切换剪映，新建专用草稿");
            SyncJianyingProgressTimer();
            try {
                await Task.Delay(800, token);
                confirmedJianyingShortcuts.CheckUnchanged();
                jianyingWorkspace = new JianyingWorkspace(LocalOcr.FindRuntime(), folder, jianyingProfile.Text,
                    ReportJianying, jianyingBackgroundRecognition.Checked);
                jianyingWorkspace.ResumeObservation = AwaitJianyingReview;
                await jianyingWorkspace.Prepare(token, jianyingAutoStart.Checked);
                await new SubtitleBatch(jianyingWorkspace).Run(pending, mode, job => {
                    if (IsDisposed) return;
                    var row = jianyingRows[job];
                    row.Cells["state"].Value = job.State;
                    if (job.Published && queue.IsChecked(job)) {
                        queue.MarkSaved(job);
                        row.Cells[0].Value = false;
                        jianyingCompleted++;
                        RefreshJianyingActions();
                    }
                    jianyingCurrentIndex = positions[job];
                    jianyingCurrentFile = Path.GetFileName(job.MediaPath);
                    ReportJianying(job.State);
                }, token);
                if (!IsDisposed) jianyingMessage.Text = "已保存 " + selected.Count + " 个 SRT 字幕，可打开输出目录查看。";
            } catch (Exception error) {
                try {
                    Directory.CreateDirectory(folder);
                    File.WriteAllText(Path.Combine(folder, "error.txt"), error.ToString(), Encoding.UTF8);
                } catch (IOException) { } catch (UnauthorizedAccessException) { }
                if (!IsDisposed) {
                    bool stopped = token.IsCancellationRequested || error is OperationCanceledException;
                    string file = String.IsNullOrEmpty(jianyingCurrentFile) ? "尚未开始" : jianyingCurrentFile;
                    jianyingMessage.Text = (stopped ? "已停止。" : "已暂停。" + error.Message)
                        + "\n已保存 " + jianyingCompleted + " / " + jianyingTotal + " 个 · " + file
                        + (pending.Any(job => !job.Published) ? "\n检查剪映窗口后可重试未完成项，已保存的字幕将跳过。" : "\n已保存的字幕保留，请检查剪映草稿。");
                }
            } finally {
                jianyingProgressTimer.Stop();
                try {
                    if (jianyingWorkspace != null) jianyingWorkspace.Dispose();
                } catch (System.ComponentModel.Win32Exception error) {
                    if (!IsDisposed) SetStatus("关闭剪映识别进程失败。" + error.Message);
                }
                jianyingWorkspace = null;
                jianyingCancellation.Dispose();
                jianyingCancellation = null;
                jianyingRunning = false;
                if (!IsDisposed) {
                    jianyingMessage.AccessibleDescription = null;
                    queue.FinishBatch(selected);
                    SetJianyingInputsEnabled(true);
                    FitJianyingFeedback();
                }
            }
        }

        void StopJianyingBatch() {
            if (jianyingScanInFlight != null && !IsDisposed) {
                // A network directory read may still return later. Its result loses ownership here.
                ClearJianyingPreview();
                jianyingMessage.Text = "已取消本次扫描，未生成字幕。";
                return;
            }
            if (jianyingCancellation == null || jianyingCancellation.IsCancellationRequested) return;
            jianyingCancellation.Cancel();
            if (IsDisposed || !jianyingRunning) return;
            ShowJianyingRetry(null);
            RefreshJianyingActions();
            RefreshJianyingProgress();
        }
    }
}
