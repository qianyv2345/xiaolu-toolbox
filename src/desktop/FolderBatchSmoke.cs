using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        async Task WaitFolderBatchPreview() {
            for (int attempt = 0; attempt < 400 && fileTools.PreviewPending; attempt++) await Task.Delay(25);
            Check(!fileTools.PreviewPending, "automatic preview settles and timer stops");
        }

        static void RejectFolderBatchInput(Action action, string message) {
            try { action(); }
            catch (ArgumentException) { return; }
            Check(false, message);
        }

        static void CheckFolderBatchRules(string root) {
            var names = FolderBatch.Names("1-3,6-8", false, "", "", 1);
            Check(String.Join(",", names) == "1,2,3,6,7,8", "disjoint ranges preserve gaps");
            Check(FolderBatch.Names("1.2.3.6.7.8", false, "", "", 1).SequenceEqual(names), "dot separated numbers");
            Check(FolderBatch.Names("１ － ３、６ — ８", false, "", "", 1).SequenceEqual(names), "full-width digits and spaced ranges");
            Check(String.Join(",", FolderBatch.Names("6-8,1-3,2", false, "", "", 1)) == "6,7,8,1,2,3", "input order and overlap deduplication");
            Check(String.Join(",", FolderBatch.Names("0，2；4至5\n7~8", false, "第", "集", 3)) ==
                "第000集,第002集,第004集,第005集,第007集,第008集", "prefix suffix zero padding and separators");
            Check(String.Join("|", FolderBatch.Names("素材\n成片\r版本1.2\r\nA\na", true, "忽略", "忽略", 3)) ==
                "素材|成片|版本1.2|A", "custom names preserve dots and deduplicate without case sensitivity");
            foreach (string bad in new[] { "8-6", "1-999999999", "-1", "1/a", "1-2000,2001" })
                RejectFolderBatchInput(() => FolderBatch.Names(bad, false, "", "", 1), "reject invalid numbers " + bad);
            foreach (string bad in new[] { "", "CON", "NUL.txt", "..", "a/b", "末尾.", "A:B", "LPT¹.txt", "CONIN$", "CON .mov", "视频\\素材" })
                RejectFolderBatchInput(() => FolderBatch.Names(bad, true, "", "", 1), "reject invalid name " + bad);
            RejectFolderBatchInput(() => FolderBatch.Names("1", false, "", " ", 1), "reject trailing space");
            RejectFolderBatchInput(() => FolderBatch.Names(new String('1', FolderBatch.InputLimit + 1), false, "", "", 1),
                "reject overlong pasted content");
            foreach (string bad in new[] { "", ".", "D:", @"D:relative", @"\Windows", @"\\?\C:\", @"\\.\C:\", Path.Combine(root, "missing") })
                RejectFolderBatchInput(() => FolderBatch.Plan(bad, names), "reject missing or ambiguous parent " + bad);
            RejectFolderBatchInput(() => FolderBatch.Plan(root, new[] { @"..\escape" }), "validate leaf names at plan boundary");
            Check(!Directory.Exists(Path.Combine(root, "missing")), "preview does not create a missing parent");

            Directory.CreateDirectory(Path.Combine(root, "1"));
            File.WriteAllText(Path.Combine(root, "1", "keep.txt"), "preserve directory");
            File.WriteAllText(Path.Combine(root, "6"), "preserve file");
            var plan = FolderBatch.Plan(root, names);
            Check(plan.Count(p => p.Ready) == 4 && plan[0].State == "已存在，跳过" && plan[3].State == "同名文件，跳过",
                "preview detects existing entries");
            Check(!Directory.Exists(Path.Combine(root, "3")), "preview has no creation side effects");
            var cancelled = new CancellationToken(true);
            Check(FolderBatch.CreateNext(plan.ToArray(), 0, cancelled).Count == 0 && !Directory.Exists(Path.Combine(root, "3")),
                "cancelled work does not write");
            Directory.CreateDirectory(Path.Combine(root, "2"));
            var results = plan.Where(p => p.Ready).Select(FolderBatch.Create).ToArray();
            Check(results.Count(s => s.Status == FolderBatchState.Created) == 3 && results.Count(s => s.State == "已存在，跳过") == 1,
                "concurrent existence is skipped accurately");
            Check(File.ReadAllText(Path.Combine(root, "6")) == "preserve file" &&
                File.ReadAllText(Path.Combine(root, "1", "keep.txt")) == "preserve directory", "existing content preserved");
            string missing = Path.Combine(root, "missing-parent");
            var failure = FolderBatch.Create(new FolderBatchItem("leaf", Path.Combine(missing, "leaf"), FolderBatchState.Pending));
            Check(failure.Status == FolderBatchState.Failed && !Directory.Exists(missing), "failure does not create parent directories");
        }

        async Task CheckFolderBatchCreation(string root) {
            var page = fileTools;
            var grid = page.Grid;
            page.Clear.PerformClick();
            Check(!page.Create.Enabled && !page.Clear.Enabled && page.SelectAll.Enabled && page.Stage.Text == "待勾选",
                "empty selection disables creation");
            await page.CreateAsync();
            Check(Directory.GetDirectories(root).Length == 0, "empty submission does not create anything");
            page.SelectAll.PerformClick();
            var row = grid.Rows[1];
            grid.CurrentCell = row.Cells[1];
            grid.Focus();
            InputMessage(grid.Handle, 0x0100, (IntPtr)Keys.Space, IntPtr.Zero);
            InputMessage(grid.Handle, 0x0101, (IntPtr)Keys.Space, IntPtr.Zero);
            Check(!Convert.ToBoolean(row.Cells[0].Value) && page.Create.Text.Contains("5"), "space toggles selection and updates count");
            grid.Rows[4].Selected = true;
            await page.PreviewAsync();
            Check(!Convert.ToBoolean(grid.Rows[1].Cells[0].Value) && page.Create.Text.Contains("5"), "manual refresh keeps excluded paths");
            Check(grid.CurrentCell.RowIndex == 1 && grid.CurrentCell.ColumnIndex == 1 && grid.Rows[1].Selected &&
                grid.Rows[4].Selected && grid.SelectedRows.Count == 2, "refresh keeps row highlight and keyboard position separately");
            await page.CreateAsync();
            Check(Directory.GetDirectories(root).Length == 5 && !Directory.Exists(Path.Combine(root, "2")), "UI creates only checked folders");
            Check(grid.Rows.Cast<DataGridViewRow>().Count(r => Convert.ToString(r.Cells[3].Value) == "已创建") == 5, "UI reports actual results");
            Check(!page.Create.Enabled && page.SelectAll.Enabled && page.Stage.Tone == BadgeTone.Success,
                "remaining unchecked rows are not submitted automatically");
            await page.PreviewAsync();
            page.SelectAll.PerformClick();
            Check(grid.Rows.Cast<DataGridViewRow>().Count(r => Convert.ToBoolean(r.Cells[0].Value)) == 1 &&
                page.Stage.Tone == BadgeTone.Warning, "existing folders cannot be selected");

            page.Input.Text = "101-175";
            await page.PreviewAsync();
            bool guarded = false;
            EventHandler stop = (s, e) => {
                if (!page.Message.Text.StartsWith("已处理") || guarded) return;
                guarded = batchRunning && page.Running && !page.Input.Enabled && !page.Create.Enabled && page.Stop.Enabled;
                Check(page.CreateAsync().IsCompleted, "duplicate submission is ignored");
                page.Stop.PerformClick();
            };
            page.Message.TextChanged += stop;
            try { await page.CreateAsync(); }
            finally { page.Message.TextChanged -= stop; }
            int partialCount = Directory.GetDirectories(root).Length - 5;
            Check(guarded && !batchRunning && !page.Running && partialCount > 0 && partialCount < 75, "stop interrupts a batch between entries");
            Check(page.Create.Enabled && page.Message.Text.Contains("已停止"), "unprocessed selection stays ready after stopping");
            await page.CreateAsync();
            Check(!page.Create.Enabled && Directory.GetDirectories(root).Length == 80, "resume creates exactly the remaining entries");
        }

        internal async Task RunFolderBatchSmoke(string folder) {
            string root = Path.Combine(folder, "test-data-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            var original = CurrentPalette;
            var originalSize = Size;
            string originalStatus = statusLabel.Text;
            var page = fileTools;
            var grid = page.Grid;
            try {
                CheckFolderBatchRules(root);
                string uiRoot = Path.Combine(root, "界面创建");
                Directory.CreateDirectory(uiRoot);
                Navigate("文件工具");
                Check(!page.Create.Enabled && !page.PreviewPending && !String.IsNullOrEmpty(grid.EmptyMessage), "empty initial state is explicit");
                CaptureWindow(this, Path.Combine(folder, "folder-batch-empty.png"));
                page.ParentPath.Text = uiRoot;
                page.Input.Text = "1-3,6-8";
                await WaitFolderBatchPreview();
                Check(grid.RowCount == 6 && page.Create.Enabled, "preview enables create");
                Check(Directory.GetDirectories(uiRoot).Length == 0, "automatic preview never creates folders");
                page.Input.Text = "10-12";
                var stale = page.PreviewAsync();
                Check(page.Input.Enabled && page.ParentPath.Enabled, "preview keeps inputs editable");
                page.Input.Text = "20-22";
                await stale;
                Check(grid.RowCount == 0 && !page.Create.Enabled, "stale result is discarded");
                await WaitFolderBatchPreview();
                Check(String.Join(",", grid.Rows.Cast<DataGridViewRow>().Select(r => Convert.ToString(r.Cells[1].Value))) ==
                    "20,21,22", "latest edit wins during active preview");
                page.Input.Text = "invalid";
                stale = page.PreviewAsync();
                page.Input.Text = "30";
                await stale;
                await WaitFolderBatchPreview();
                Check(grid.RowCount == 1 && Convert.ToString(grid.Rows[0].Cells[1].Value) == "30" && page.Create.Enabled,
                    "stale error does not replace latest preview");
                page.Input.Text = "40";
                page.Input.Text = "50";
                page.Input.Text = "1-3,6-8";
                Check(page.PreviewPending && !page.Create.Enabled, "edits debounce and disable old creation");
                await page.CreateAsync();
                Check(Directory.GetDirectories(uiRoot).Length == 0, "creation cannot race an unvalidated edit");
                await WaitFolderBatchPreview();
                Check(grid.RowCount == 6, "rapid edits coalesce to final names");
                await CheckFolderBatchCreation(uiRoot);

                page.Input.Text = "1-3,6-8";
                page.Prefix.Text = "第";
                Check(grid.RowCount == 0 && !page.Create.Enabled, "changed conditions invalidate preview");
                await WaitFolderBatchPreview();
                Check(Convert.ToString(grid.Rows[0].Cells[1].Value) == "第1", "prefix automatically refreshes");
                int numberedHeight = page.Input.Height;
                page.Mode.SelectedIndex = 1;
                Check(page.Input.Text == "" && !page.Create.Enabled, "switching modes never reinterprets the numeric draft as a name");
                page.Input.Text = "素材\r\nNUL.txt\r\n成片";
                await page.PreviewAsync();
                Check(!page.Create.Enabled && grid.EmptyMessage.Contains("第 2 行") && page.Stage.Tone == BadgeTone.Danger,
                    "custom errors identify the exact line");
                CaptureWindow(this, Path.Combine(folder, "folder-batch-validation.png"));
                page.Input.Text = "素材\r\n成片\r\n第一集";
                await WaitFolderBatchPreview();
                Check(grid.RowCount == 3 && !page.Prefix.Enabled && !page.Digits.Enabled && page.Input.Height > numberedHeight,
                    "custom mode expands the editor and disables numbering fields");
                foreach (var palette in Palette.All) {
                    CurrentPalette = palette;
                    ApplyTheme();
                    Navigate("文件工具");
                    CaptureWindow(this, Path.Combine(folder, "folder-batch-custom-" + palette.Name + ".png"));
                    Check(grid.BackgroundColor == palette.Surface, "grid follows theme");
                }
                page.Mode.SelectedIndex = 0;
                Check(page.Input.Text == "1-3,6-8", "number draft restored");
                page.Mode.SelectedIndex = 1;
                Check(page.Input.Text == "素材\r\n成片\r\n第一集", "name draft restored");
                page.Mode.SelectedIndex = 0;
                page.Suffix.Text = "集";
                page.Digits.Value = 3;
                await WaitFolderBatchPreview();
                Check(Convert.ToString(grid.Rows[0].Cells[1].Value) == "第001集", "suffix and digits automatically refresh");
                CurrentPalette = Palette.Find("浅樱粉");
                ApplyTheme();
                Size = MinimumSize;
                Application.DoEvents();
                CaptureWindow(this, Path.Combine(folder, "folder-batch-numbered-minimum.png"));
                SetStatus("目标目录包含较长的中文路径。\n请在创建前核对编号和目录。\n同名文件和目录会自动跳过。");
                Application.DoEvents();
                CaptureWindow(this, Path.Combine(folder, "folder-batch-status-minimum.png"));
                Check(grid.Height >= grid.ColumnHeadersHeight + grid.RowTemplate.Height * 3 &&
                    page.Create.Parent.ClientRectangle.Contains(page.Create.Bounds), "minimum window keeps preview and create visible");
                Check(page.Input.Height >= page.Input.Font.Height * 2 && page.Message.Height >= page.Message.Font.Height * 2,
                    "minimum window keeps editor and feedback readable");
                foreach (var control in Descendants(pages["文件工具"]).Where(c => c.Visible &&
                    (c is SoftButton || c is RoundedInputFrame || c is RoundedTextArea || c is StatusBadge))) {
                    var bounds = control.RectangleToScreen(control.ClientRectangle);
                    for (var parent = control.Parent; parent != null && parent != this; parent = parent.Parent) {
                        var visibleBounds = parent.RectangleToScreen(parent.ClientRectangle);
                        Check(visibleBounds.Contains(bounds), "control clipped by " + parent.GetType().Name +
                            " " + control.Name + " " + control.Text + " " + bounds + " vs " + visibleBounds);
                        if (parent == pages["文件工具"]) break;
                    }
                }
                foreach (var label in Descendants(pages["文件工具"]).OfType<Label>().Where(l => l.Visible &&
                    new[] { "目标目录", "批量新建文件夹", "命名方式", "创建预览", "前缀", "后缀", "编号位数" }.Contains(l.Text))) {
                    Check(label.Width >= label.PreferredWidth && label.Height >= label.PreferredHeight,
                        "label fits minimum window " + label.Text + " " + label.Size + " vs " + label.PreferredSize);
                }
                Check(page.ParentPath.Parent is RoundedInputFrame && page.Prefix.Parent is RoundedInputFrame, "rounded single-line inputs");
                page.Input.Text = "1-2000";
                await page.PreviewAsync();
                Check(grid.RowCount == FolderBatch.Limit && page.Create.Text.Contains("2000"), "maximum batch preview and count");
                grid.FirstDisplayedScrollingRowIndex = 150;
                await page.PreviewAsync();
                Check(grid.FirstDisplayedScrollingRowIndex == 150, "large preview recheck preserves scroll position");
                page.Clear.PerformClick();
                Check(!page.Create.Enabled && page.SelectAll.Enabled, "clear a large batch");
                page.SelectAll.PerformClick();
                Check(page.Create.Enabled && page.Create.Text.Contains("2000"), "select a large batch");
                Check(!Directory.Exists(Path.Combine(uiRoot, "第001集")), "a large preview and selection never write files");
                page.Input.Text = "1-3,6-8";
                page.ParentPath.Text = "";
                Check(!page.PreviewPending && grid.RowCount == 0 && !page.Create.Enabled, "empty target clears preview without scanning");
                page.ParentPath.Text = uiRoot;
                await WaitFolderBatchPreview();
                Check(grid.RowCount == 6, "target directory automatically refreshes");
                page.Input.Text = "";
                Check(!page.PreviewPending && !page.Create.Enabled, "empty names stop pending preview");
                File.WriteAllText(Path.Combine(folder, "result.txt"),
                    "PASS: path and name validation, isolated dry-run, conflicts and preserved data, preview debounce and cancellation, " +
                    "mode drafts, keyboard and checked paths, duplicate submission guard, stop and resume, five themes and minimum window. " +
                    "Test directories only; images are DrawToBitmap.");
            } finally {
                CurrentPalette = original;
                Size = originalSize;
                SetStatus(originalStatus);
                ApplyTheme();
            }
        }
    }
}
