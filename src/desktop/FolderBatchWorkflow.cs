using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class FolderBatchPage {
        readonly System.Windows.Forms.Timer previewTimer = new System.Windows.Forms.Timer { Interval = 300 };
        readonly FolderBatchSelection selection = new FolderBatchSelection();
        readonly string[] drafts = { "1-3,6-8", "" };
        CancellationTokenSource preview, creation;
        int revision, displayedRevision = -1, activeMode = -1;
        bool changingMode, opening, browsing, disposed;

        internal bool PreviewPending { get { return preview != null || previewTimer.Enabled; } }
        internal bool Running { get { return creation != null; } }
        bool HasInput { get { return !String.IsNullOrWhiteSpace(ParentPath.Text) && !String.IsNullOrWhiteSpace(Input.Text); } }
        bool HasPlan { get { return displayedRevision == revision && !PreviewPending && !Running; } }

        // A manual recheck preserves keyboard focus and highlighted rows separately
        // from checked paths. Edits already cleared the old grid before this point.
        sealed class PreviewPosition {
            internal readonly string First, Current;
            internal readonly int Column;
            internal readonly HashSet<string> Highlighted = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            internal PreviewPosition(DataGridView grid) {
                int first = grid.FirstDisplayedScrollingRowIndex;
                if (first >= 0) First = ((FolderBatchItem)grid.Rows[first].Tag).Path;
                if (grid.CurrentRow != null) {
                    Current = ((FolderBatchItem)grid.CurrentRow.Tag).Path;
                    Column = grid.CurrentCell.ColumnIndex;
                }
                foreach (DataGridViewRow row in grid.SelectedRows)
                    Highlighted.Add(((FolderBatchItem)row.Tag).Path);
            }

            internal void Restore(DataGridView grid) {
                int first = 0;
                foreach (DataGridViewRow row in grid.Rows) {
                    string path = ((FolderBatchItem)row.Tag).Path;
                    if (String.Equals(path, First, StringComparison.OrdinalIgnoreCase)) first = row.Index;
                    if (String.Equals(path, Current, StringComparison.OrdinalIgnoreCase)) grid.CurrentCell = row.Cells[Column];
                }
                grid.ClearSelection();
                foreach (DataGridViewRow row in grid.Rows)
                    if (Highlighted.Contains(((FolderBatchItem)row.Tag).Path)) row.Selected = true;
                if (grid.RowCount > 0) grid.FirstDisplayedScrollingRowIndex = first;
            }
        }

        void DisposePreview() {
            disposed = true;
            previewTimer.Dispose();
            if (preview != null) preview.Cancel();
            if (creation != null) creation.Cancel();
        }

        void UpdateMode() {
            if (Mode.SelectedIndex < 0 || Mode.SelectedIndex == activeMode) return;
            changingMode = true;
            try {
                if (activeMode >= 0) drafts[activeMode] = Input.Text;
                activeMode = Mode.SelectedIndex;
                Input.Text = drafts[activeMode];
                bool numbered = activeMode == 0;
                Input.AccessibleName = numbered ? "编号列表" : "文件夹名称列表";
                inputLabel.Text = numbered ? "编号列表    例如 1-3,6-8 或 1.2.3" : "名称列表    每行一个名称";
                numbering.Visible = numbered;
            } finally { changingMode = false; }
            SchedulePreview(true);
        }

        void UpdateActions() {
            bool canSelect = HasPlan && selection.Available > 0;
            SelectAll.Enabled = canSelect && selection.Count < selection.Available;
            Clear.Enabled = canSelect && selection.Count > 0;
            Refresh.Visible = !Running;
            Refresh.Enabled = !Running && !PreviewPending && HasInput;
            Stop.Visible = Running;
            Stop.Enabled = Running && !creation.IsCancellationRequested;
            Create.Enabled = canSelect && selection.Count > 0;
            Create.Text = Running ? "正在创建…" : selection.Count == 0 ? "创建文件夹" : "创建 " + selection.Count + " 个文件夹";
            browse.Enabled = !Running && !browsing;
            open.Enabled = !opening && !String.IsNullOrWhiteSpace(ParentPath.Text);
            ParentPath.Enabled = Mode.Enabled = Input.Enabled = !Running;
            Prefix.Enabled = Suffix.Enabled = Digits.Enabled = !Running && activeMode == 0;
        }

        void SetStage(string text, BadgeTone tone = BadgeTone.Neutral) {
            if (Stage.Text != text) Stage.Text = text;
            if (Stage.Tone != tone) Stage.Tone = tone;
        }

        void ShowEmpty(string stage, string text, string message, BadgeTone tone = BadgeTone.Neutral) {
            SetStage(stage, tone);
            Grid.EmptyMessage = text;
            Message.Text = message;
            UpdateActions();
        }

        void SchedulePreview(bool forgetPaths) {
            if (disposed || changingMode) return;
            revision++;
            previewTimer.Stop();
            if (preview != null) preview.Cancel();
            if (Running) {
                StopAfterCurrent();
                return;
            }
            displayedRevision = -1;
            selection.Reset(forgetPaths);
            if (Grid.RowCount != 0) Grid.Rows.Clear();
            hint.Text = activeMode == 0 ? "可用逗号、空格或换行分隔，自动去重。" : "忽略空行和重复名称，每批最多 2,000 个。";
            example.Text = "示例  " + Prefix.Text + 1.ToString("D" + (int)Digits.Value, CultureInfo.InvariantCulture) + Suffix.Text;
            if (String.IsNullOrWhiteSpace(ParentPath.Text)) {
                ShowEmpty("待选目录", "选择目标目录后，自动检查同名文件和文件夹。", "每批最多创建 2,000 个文件夹。");
            } else if (String.IsNullOrWhiteSpace(Input.Text)) {
                ShowEmpty("待填名称", activeMode == 0 ? "输入编号范围后自动预览。" : "每行输入一个文件夹名称后自动预览。", "填写名称后再勾选要创建的文件夹。");
            } else {
                if (preview == null) previewTimer.Start();
                ShowEmpty("更新中", preview == null ? "正在更新预览…" : "等待上一次目录检查结束…", "同名文件和文件夹会自动跳过。");
            }
        }

        internal async Task PreviewAsync() {
            if (disposed || Running || preview != null || !HasInput) return;
            previewTimer.Stop();
            int requestedRevision = revision;
            string parent = ParentPath.Text, input = Input.Text, prefix = Prefix.Text, suffix = Suffix.Text;
            bool custom = activeMode == 1;
            int digits = (int)Digits.Value;
            var position = Grid.RowCount == 0 ? null : new PreviewPosition(Grid);
            displayedRevision = -1;
            selection.Reset(false);
            preview = new CancellationTokenSource();
            var token = preview.Token;
            Grid.Rows.Clear();
            ShowEmpty("检查中", "正在检查名称和目标目录…", "同名文件和文件夹会自动跳过。");
            bool checkingNames = true;
            try {
                var check = Task.Run(() => {
                    var names = FolderBatch.Names(input, custom, prefix, suffix, digits, token);
                    checkingNames = false;
                    return FolderBatch.Plan(parent, names, token);
                }, token);
                await Task.WhenAny(check, Task.Delay(1800, token));
                if (!check.IsCompleted && !disposed && requestedRevision == revision)
                    ShowEmpty("等待响应", "目录检查时间较长，请确认网络和目录访问权限。", "仍在检查，可以修改目标目录或名称。", BadgeTone.Warning);
                var plan = await check;
                if (disposed || requestedRevision != revision) return;
                ShowPlan(plan, position);
                displayedRevision = requestedRevision;
            } catch (OperationCanceledException) {
                // The replacement request is scheduled below after this disk check exits.
            } catch (Exception error) {
                if (disposed || requestedRevision != revision) return;
                string reason = error is ArgumentException ? error.Message : "无法检查目标目录，请确认目录可访问后刷新预览。";
                if (checkingNames) hint.Text = reason;
                ShowEmpty(checkingNames ? "名称有误" : "预览失败", reason,
                    checkingNames ? "请修改左侧命名规则。" : "请检查目标目录和名称。", BadgeTone.Danger);
            } finally {
                preview.Cancel();
                preview.Dispose();
                preview = null;
                if (!disposed) {
                    // A slow network lookup must not overlap another lookup or restore an old plan.
                    if (requestedRevision != revision && HasInput && !Running) {
                        previewTimer.Stop();
                        previewTimer.Start();
                    }
                    UpdateActions();
                }
            }
        }

        void ShowPlan(List<FolderBatchItem> plan, PreviewPosition position) {
            selection.Load(plan);
            var rows = new DataGridViewRow[plan.Count];
            for (int index = 0; index < plan.Count; index++) {
                var item = plan[index];
                var row = new DataGridViewRow { Tag = item, Height = Grid.RowTemplate.Height };
                row.CreateCells(Grid, selection.Includes(item), item.Name, item.Path, item.State);
                rows[index] = row;
            }
            Grid.EmptyMessage = "";
            if (rows.Length != 0) Grid.Rows.AddRange(rows);
            if (position != null) position.Restore(Grid);
            if (plan.Count > 0) example.Text = "例 " + plan[0].Name;
            ShowSelection();
        }

        void ShowSelection() {
            if (selection.Conflicts > 0) SetStage("有重名", BadgeTone.Warning);
            else if (selection.Count == 0) SetStage("待勾选");
            else SetStage("可创建", BadgeTone.Success);
            Message.Text = "已选 " + selection.Count + " / " + selection.Available + " 个" +
                (selection.Conflicts == 0 ? "" : "，重名跳过 " + selection.Conflicts + " 个") +
                Environment.NewLine + (selection.Available > 0 && selection.Count == 0
                    ? "请勾选要创建的文件夹。" : "双击或按回车查看路径和结果。");
            UpdateActions();
        }

        internal void ToggleRows(DataGridViewRow[] rows) {
            if (!HasPlan || !rows.Any(r => ((FolderBatchItem)r.Tag).Ready)) return;
            bool check = rows.Any(row => {
                var item = (FolderBatchItem)row.Tag;
                return item.Ready && !selection.Includes(item);
            });
            foreach (var row in rows) SetRow(row, check);
            ShowSelection();
        }

        void SelectReady(bool check) {
            if (!HasPlan || selection.Available == 0) return;
            foreach (DataGridViewRow row in Grid.Rows) SetRow(row, check);
            ShowSelection();
        }

        void SetRow(DataGridViewRow row, bool check) {
            var item = (FolderBatchItem)row.Tag;
            if (!item.Ready || selection.Includes(item) == check) return;
            selection.Set(item, check);
            row.Cells[0].Value = check;
        }

        void StopAfterCurrent() {
            if (!Running || creation.IsCancellationRequested) return;
            creation.Cancel();
            Stop.Enabled = false;
            SetStage("停止中", BadgeTone.Warning);
            Message.Text = "正在停止，等待当前文件夹处理完成…";
        }

        internal async Task CreateAsync() {
            if (disposed || !HasPlan || selection.Count == 0) return;
            var rows = Grid.Rows.Cast<DataGridViewRow>().Where(r => selection.Includes((FolderBatchItem)r.Tag)).ToArray();
            if (rows.Length == 0) return;
            var items = rows.Select(r => (FolderBatchItem)r.Tag).ToArray();
            creation = new CancellationTokenSource();
            var token = creation.Token;
            runningChanged(true);
            SetStage("创建中");
            UpdateActions();
            Message.Text = "正在创建 0 / " + rows.Length + " 个文件夹…";
            int processed = 0, created = 0, failed = 0, skipped = 0;
            try {
                while (processed < rows.Length && !token.IsCancellationRequested) {
                    var results = await Task.Run(() => FolderBatch.CreateNext(items, processed, token));
                    if (disposed) return;
                    foreach (var result in results) {
                        var row = rows[processed++];
                        selection.Complete((FolderBatchItem)row.Tag, result);
                        row.Tag = result;
                        row.Cells[0].Value = false;
                        row.Cells[3].Value = result.State;
                        if (result.Status == FolderBatchState.Created) created++;
                        else if (result.Status == FolderBatchState.Failed) failed++;
                        else skipped++;
                    }
                    Message.Text = "已处理 " + processed + " / " + rows.Length + " 个文件夹";
                }
                string state = processed < rows.Length ? "已停止" : failed == 0 ? "处理完成" : created > 0 ? "部分完成" : "创建失败";
                SetStage(state, failed > 0 && created == 0 ? BadgeTone.Danger :
                    processed < rows.Length || skipped > 0 || failed > 0 ? BadgeTone.Warning : BadgeTone.Success);
                Message.Text = state + "，创建 " + created + " 个" + (skipped == 0 ? "" : "，跳过 " + skipped + " 个") +
                    (failed == 0 ? "" : "，失败 " + failed + " 个") +
                    Environment.NewLine + (failed > 0 ? "双击查看失败原因，修正后刷新预览。" :
                    processed < rows.Length ? "保留已建目录，可继续创建剩余勾选项。" : "可打开目标目录查看结果。");
                if (!Grid.Visible) owner.SetStatus("文件工具 · " + Message.Text);
            } catch (Exception error) {
                if (!disposed) {
                    SetStage("创建中断", BadgeTone.Danger);
                    Message.Text = "创建中断，请刷新预览后重试。";
                    owner.SetStatus("创建文件夹失败：" + error.Message);
                    displayedRevision = -1;
                }
            } finally {
                creation.Dispose();
                creation = null;
                runningChanged(false);
                if (!disposed) {
                    if (displayedRevision >= 0 && displayedRevision != revision) SchedulePreview(true);
                    else UpdateActions();
                }
            }
        }

        async Task BrowseAsync() {
            if (browsing || Running || disposed) return;
            browsing = true;
            UpdateActions();
            try {
                string path = await PathPicker.ChooseFolderAsync(owner, "选择新文件夹的存放目录", ParentPath.Text);
                if (disposed || path == null) return;
                if (path == ParentPath.Text) await PreviewAsync();
                else ParentPath.Text = path;
            } catch (Exception error) {
                if (!disposed) owner.SetStatus("无法选择目录：" + error.Message);
            } finally {
                browsing = false;
                if (!disposed) UpdateActions();
            }
        }

        async Task OpenAsync() {
            if (opening || disposed) return;
            opening = true;
            UpdateActions();
            string requested = ParentPath.Text;
            try {
                string path = await Task.Run(() => FolderBatch.ExistingParent(requested));
                if (disposed || !Grid.Visible || requested != ParentPath.Text) return;
                // Opening a target must not recreate a parent that disappeared after preview.
                using (Process.Start(new ProcessStartInfo { FileName = path, UseShellExecute = true, Verb = "open" })) { }
            } catch (Exception error) {
                if (!disposed && requested == ParentPath.Text) owner.SetStatus("无法打开目标目录：" + error.Message);
            } finally {
                opening = false;
                if (!disposed) UpdateActions();
            }
        }
    }
}
