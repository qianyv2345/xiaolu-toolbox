using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xiaolu.Jianying;

namespace Xiaolu.Desktop {
    internal static class JianyingPageSpec {
        [STAThread] static int Main(string[] args) {
            Console.OutputEncoding = new System.Text.UTF8Encoding(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            Control.CheckForIllegalCrossThreadCalls = true;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Settings.Folder = Path.Combine(args[0], "settings");
            Settings.FilePath = Path.Combine(Settings.Folder, "设置.json");
            int code = 1;
            try {
                using (var owner = new MainForm(null, true)) {
                    owner.Shown += async (s, e) => {
                        try {
                            await owner.CheckJianyingPage(args[0]);
                            code = 0;
                        } catch (Exception error) {
                            Console.Error.WriteLine(error);
                        } finally { owner.TestClose(); }
                    };
                    Application.Run(owner);
                }
            } catch (Exception error) { Console.Error.WriteLine(error); return 1; }
            return code;
        }
    }

    internal sealed partial class MainForm {
        [DllImport("user32.dll", EntryPoint = "SendMessageW")]
        static extern IntPtr SendJianyingKey(IntPtr hwnd, int msg, IntPtr key, IntPtr data);

        void PressJianyingSpace() {
            SendJianyingKey(jianyingJobs.Handle, 0x0100, (IntPtr)Keys.Space, IntPtr.Zero);
            SendJianyingKey(jianyingJobs.Handle, 0x0101, (IntPtr)Keys.Space, IntPtr.Zero);
        }

        internal async Task CheckJianyingPage(string root) {
            int checks = 0;
            Action<bool, string> expect = (ok, description) => {
                if (!ok) throw new InvalidOperationException(description);
                checks++;
            };
            Navigate("剪映");
            SetStatus("第一行状态\n第二行状态\n第三行状态");
            var original = Size;
            Size = MinimumSize;
            await Task.Yield();
            expect(!jianyingScan.Enabled && !jianyingStart.Enabled && !jianyingStop.Enabled, "empty input cannot run");
            expect(!jianyingManuscripts.Visible && !jianyingJobs.Columns[2].Visible, "speech mode omits manuscript controls");
            string media = Directory.CreateDirectory(Path.Combine(root, "素材 & 测试")).FullName;
            string texts = Directory.CreateDirectory(Path.Combine(root, "文稿")).FullName;
            string output = Path.Combine(root, "字幕");
            jianyingSource.Text = " \"" + media + "\" ";
            jianyingOutput.Text = output;
            jianyingMode.SelectedIndex = 1;
            expect(!jianyingScan.Enabled && jianyingMessage.Text.Contains("文稿"), "missing manuscript feedback");
            jianyingManuscripts.Text = texts;
            expect(jianyingScan.Enabled && jianyingPickManuscripts.Height == jianyingScan.Height, "row expands to button height");
            await ScanJianyingJobsAsync();
            expect(jianyingJobs.RowCount == 0 && jianyingJobs.EmptyMessage.Contains("未找到"), "empty directory is distinct from failure");
            expect(Settings.Load().JianyingSource == media, "quoted path saved without shell quotes");
            for (int i = 1; i <= 18; i++) {
                File.WriteAllText(Path.Combine(media, i + ".mp4"), "fixture");
                if (i % 2 == 1) File.WriteAllText(Path.Combine(texts, "第" + i + "集.md"), "测试文稿");
            }

            // Resolve a previous network read *after* a newer scan has populated the grid.
            var delayed = new TaskCompletionSource<JianyingQueue>();
            var previous = ScanJianyingJobsAsync(input => delayed.Task);
            expect(jianyingStop.Enabled && !jianyingScan.Enabled && !jianyingSource.Enabled, "scan action lock");
            bool duplicate = false;
            await ScanJianyingJobsAsync(input => { duplicate = true; return delayed.Task; });
            expect(!duplicate && !previous.IsCompleted, "no duplicate scan");
            jianyingStop.PerformClick();
            expect(jianyingSource.Enabled && !jianyingStop.Enabled && jianyingMessage.Text.Contains("取消"), "cancel releases controls");
            await ScanJianyingJobsAsync();
            var current = jianyingQueue;
            delayed.SetResult(new JianyingQueue(new List<SubtitleJob>(), true));
            await previous;
            expect(jianyingQueue == current && jianyingJobs.RowCount == 18, "discard canceled result");
            expect(current.CheckedCount == 9 && current.ProblemCount == 9, "problems start unchecked");
            expect(!jianyingStart.Enabled && jianyingMessage.Text.Contains("运行库"), "missing runtime explains disabled start");
            expect(!Directory.Exists(output), "scanning does not create outputs");

            int before = jianyingJobs.Height;
            jianyingFold.PerformClick();
            expect(jianyingJobs.Height > before && jianyingJobs.RowCount == 18, "collapse gives list more height");
            jianyingFold.PerformClick();
            expect(jianyingJobs.Height == before && jianyingPickManuscripts.Height == jianyingScan.Height, "restore input and preview");
            jianyingJobs.Focus();
            jianyingJobs.ClearSelection();
            jianyingJobs.Rows[0].Selected = true;
            jianyingJobs.Rows[1].Selected = true;
            PressJianyingSpace();
            expect(current.CheckedCount == 8 && !current.IsChecked(current.Jobs[0]) && !current.IsChecked(current.Jobs[1]),
                "space toggles highlighted ready rows only");
            jianyingJobs.CurrentCell = null;
            jianyingJobs.Rows[0].Selected = true;
            jianyingJobs.Rows[1].Selected = true;
            expect(jianyingJobs.CurrentRow == null && jianyingJobs.SelectedRows.Count == 2, "selection without a cursor");
            PressJianyingSpace();
            expect(current.CheckedCount == 9 && current.IsChecked(current.Jobs[0]) && !current.IsChecked(current.Jobs[1]),
                "space uses selected rows without a current cell");
            PressJianyingSpace();
            expect(current.CheckedCount == 8 && !current.IsChecked(current.Jobs[0]), "space can toggle the same subset back");
            jianyingJobs.CurrentCell = jianyingJobs.Rows[9].Cells[1];
            jianyingJobs.FirstDisplayedScrollingRowIndex = 8;
            File.WriteAllText(Path.Combine(media, "0.mp4"), "fixture");
            File.WriteAllText(Path.Combine(texts, "第0集.md"), "测试文稿");
            await ScanJianyingJobsAsync();
            expect(jianyingQueue.CheckedCount == 8 && !jianyingQueue.IsChecked(jianyingQueue.Jobs.First()),
                "manual subset preserved without selecting new arrivals");
            expect(jianyingJobs.CurrentCell.RowIndex == 10 && jianyingJobs.CurrentCell.ColumnIndex == 1
                && jianyingJobs.SelectedRows.Count == 1 && jianyingJobs.Rows[10].Selected, "refresh keeps highlighted path");
            expect(jianyingJobs.FirstDisplayedScrollingRowIndex == 9, "refresh keeps top path after earlier insert");
            jianyingUncheck.PerformClick();
            expect(jianyingQueue.CheckedCount == 0 && !jianyingUncheck.Enabled && !jianyingStart.Enabled, "empty selection prevents submit");
            jianyingCheckAll.PerformClick();
            expect(jianyingQueue.CheckedCount == 10 && !jianyingCheckAll.Enabled, "check all excludes blocked rows");

            // Simulate a published SRT and a failed following item without launching an editor.
            await ScanJianyingJobsAsync(input => Task.FromResult(new JianyingQueue(JianyingFixture(media), true)));
            expect(jianyingStart.Enabled && jianyingStart.Primary && !jianyingScan.Primary, "start becomes primary after a valid preview");
            var batch = jianyingQueue.CheckedJobs();
            batch[0].Published = true;
            jianyingRows[batch[0]].Cells[0].Value = false;
            jianyingQueue.FinishBatch(batch);
            RefreshJianyingActions();
            expect(jianyingQueue.CheckedCount == 1 && jianyingRetry.Enabled && !jianyingStart.Enabled, "retry excludes published jobs");
            expect(!jianyingQueue.SetChecked(batch[0], true) && !jianyingQueue.SetChecked(new SubtitleJob(), true),
                "published or foreign jobs cannot be checked");
            jianyingUncheck.PerformClick();
            expect(!jianyingRetry.Visible && !jianyingStart.Enabled && jianyingQueue.RetryBatch == null, "edited selection cancels old retry");
            jianyingCheckAll.PerformClick();
            expect(jianyingStart.Enabled && jianyingQueue.CheckedJobs().Single() == batch[1], "new batch cannot repeat published work");
            jianyingMessage.Text = new string('错', 600);
            expect(jianyingDetails.Visible, "long error has a complete details action");

            jianyingRunning = true;
            jianyingCancellation = new CancellationTokenSource();
            SetJianyingInputsEnabled(false);
            jianyingTotal = 2;
            jianyingCompleted = 1;
            jianyingCurrentIndex = 2;
            jianyingCurrentFile = new string('集', 150) + ".mp4";
            jianyingStarted = DateTime.Now;
            jianyingProgress.Visible = true;
            SyncJianyingProgressTimer();
            Navigate("设置");
            expect(!jianyingProgressTimer.Enabled && jianyingRunning, "leaving page suspends display updates, not the batch");
            Navigate("剪映");
            expect(jianyingProgressTimer.Enabled, "returning to page resumes display updates");
            var review = AwaitJianyingReview(jianyingCancellation.Token);
            expect(!review.IsCompleted && jianyingRetry.Enabled && jianyingStop.Enabled, "review offers retry and stop");
            jianyingRetry.PerformClick();
            await review;
            expect(!jianyingRetry.Visible && jianyingResume == null, "review resumes the pending step once");
            review = AwaitJianyingReview(jianyingCancellation.Token);
            ReportJianying(new string('词', 144) + "\n失败详情");
            expect(jianyingMessage.Text.Split('\n').Length == 3 && jianyingMessage.Text.Contains("重试当前步骤")
                && jianyingMessage.AccessibleDescription.Contains(jianyingCurrentFile), "long name preserves review instruction");
            foreach (var size in new[] { MinimumSize, original }) {
                Size = size;
                foreach (var palette in Palette.All) {
                    CurrentPalette = palette;
                    ApplyTheme();
                    RefreshJianyingProgress();
                    expect(jianyingJobs.Height >= jianyingJobs.ColumnHeadersHeight + jianyingJobs.RowTemplate.Height, "grid has a full row");
                    expect(jianyingMessage.Height - jianyingMessage.Padding.Vertical >= jianyingMessage.Font.Height * 3, "three status lines");
                    var controls = Descendants(pages["剪映"]).Where(c => c.Visible && (c is SoftButton || c is SoftCheckBox || c is RoundedInputFrame || c is Label));
                    expect(controls.All(c => c.Height >= c.Font.Height && c.Parent.ClientRectangle.Contains(c.Bounds)), "visible controls fit " + palette.Name);
                }
            }
            jianyingStop.PerformClick();
            try { await review; } catch (OperationCanceledException) { }
            expect(jianyingCancellation.IsCancellationRequested && !jianyingStop.Enabled && !jianyingRetry.Visible
                && review.IsCanceled && jianyingMessage.Text.Contains("正在停止"), "stop pending cannot retry");
            StopJianyingBatch();
            jianyingCancellation.Dispose();
            jianyingCancellation = null;
            jianyingRunning = false;
            SyncJianyingProgressTimer();
            SetJianyingInputsEnabled(true);
            jianyingSource.Text = Path.Combine(root, "missing");
            expect(jianyingQueue == null && jianyingJobs.RowCount == 0 && !jianyingProgress.Visible, "path change drops stale jobs");
            await ScanJianyingJobsAsync();
            expect(jianyingJobs.EmptyMessage.Contains("失败") && jianyingMessage.Text.Contains("素材"), "failed scan leaves no stale actions");
            expect(jianyingWorkspace == null && !Directory.Exists(output), "no draft or export side effects");
            Console.WriteLine("PASS " + checks + " Jianying page checks, " + UI.ScaleFor(this) * 96 + " DPI");
        }

        static List<SubtitleJob> JianyingFixture(string media) {
            return new[] { "01", "02" }.Select(name => new SubtitleJob {
                MediaPath = Path.Combine(media, name + ".mp4"), OutputPath = Path.Combine(media, name + ".srt")
            }).ToList();
        }
    }
}
