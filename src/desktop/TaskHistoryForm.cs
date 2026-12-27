using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        void OpenTaskHistory() {
            if (CurrentId == "") { SetStatus("请先打开要查看任务记录的项目。"); return; }
            using (var form = CreateTaskHistoryDialog()) form.ShowDialog(this);
        }

        internal Form CreateTaskHistoryDialog() {
            string project = CurrentId;
            var form = UI.Dialog(this, "项目任务记录", 980, 660);
            form.MinimumSize = new Size(760, 530);
            var layout = UI.Stack(form, 48, 0, 112, 48);
            var status = UI.Label(CurrentName, 450);
            status.Name = "TaskHistoryStatus";
            status.AutoEllipsis = true;
            var read = UI.Button("刷新记录", null, 124);
            read.Name = "TaskHistoryRefresh";
            read.Icon = Icons.Refresh;
            layout.Controls.Add(UI.FlexRow(new Control[] { status, read }, 100, 0), 0, 0);
            var grid = (RoundedGrid)UI.Grid();
            grid.Name = "TaskHistoryRows";
            grid.MultiSelect = false;
            UI.Column(grid, "time", "开始时间", 164);
            UI.Column(grid, "title", "任务", 114);
            UI.Column(grid, "state", "状态", 110);
            UI.Column(grid, "summary", "结果", 275);
            layout.Controls.Add(grid, 0, 1);

            var detail = new RoundedTextArea { Dock = DockStyle.Fill };
            detail.Editor.ReadOnly = true;
            layout.Controls.Add(detail, 0, 2);
            var rerun = UI.Button("按原范围复查", null, 145);
            rerun.Name = "TaskHistoryReview";
            var close = UI.Button("关闭", (s, e) => form.Close(), 90);
            layout.Controls.Add(UI.Row(rerun, close), 0, 3);
            form.CancelButton = close;
            bool loading = false;
            Func<object, bool> reviewable = row => project == CurrentId
                && Data.Text(row, "action") == "timeline_qc" && Data.Items(Data.Get(row, "ids")).Length > 0;
            Action selection = () => {
                if (loading || form.IsDisposed) return;
                var row = grid.CurrentRow == null ? null : grid.CurrentRow.Tag;
                rerun.Enabled = reviewable(row);
                string rows = Data.Text(row, "detail");
                detail.Editor.Text = Data.Text(row, "message") + (rows == "" ? "" : Environment.NewLine + rows) +
                    (Data.Number(row, "resultCount") > 30 ? Environment.NewLine + "此处保留前 30 条明细。" : "");
            };
            Func<Task> reload = async () => {
                if (loading || form.IsDisposed) return;
                loading = true;
                read.Enabled = rerun.Enabled = false;
                status.Text = "正在读取项目任务记录…";
                grid.EmptyMessage = status.Text;
                try {
                    CheckContext(project);
                    var entries = await Task.Run(() => taskHistory.Read(project));
                    if (form.IsDisposed || form.Disposing || project != CurrentId) return;
                    // Read the latest selection after the await. A slow disk
                    // must not undo a selection made during refresh.
                    string selected = grid.CurrentRow == null ? "" : Data.Text(grid.CurrentRow.Tag, "id");
                    int first = grid.FirstDisplayedScrollingRowIndex, rowIndex = -1;
                    grid.SuspendLayout();
                    try {
                        grid.Rows.Clear();
                        foreach (var row in entries) {
                            DateTime stamp;
                            string started = Data.Text(row, "started");
                            if (DateTime.TryParse(started, out stamp)) started = stamp.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
                            int index = grid.Rows.Add(started, Data.Text(row, "title"), Data.Text(row, "state"), Data.Text(row, "message"));
                            grid.Rows[index].Tag = row;
                            if (Data.Text(row, "id") == selected) rowIndex = index;
                        }
                        if (entries.Length > 0) {
                            if (first > 0) grid.FirstDisplayedScrollingRowIndex = Math.Min(first, entries.Length - 1);
                            grid.CurrentCell = grid[0, Math.Max(0, rowIndex)];
                        }
                    } finally { grid.ResumeLayout(); }
                    grid.EmptyMessage = "这个项目还没有任务记录。提交批量任务后，可在这里查看进度和结果。";
                    status.Text = CurrentName + "  ·  " + entries.Length + " 条记录，所有项目共保留最近 100 条";
                    loading = false;
                    selection();
                } catch (Exception error) {
                    if (form.IsDisposed || project != CurrentId) return;
                    status.Text = "无法刷新任务记录";
                    grid.EmptyMessage = "读取失败，请查看下方详情。";
                    detail.Editor.Text = error.Message;
                } finally {
                    loading = false;
                    if (!form.IsDisposed) read.Enabled = project == CurrentId;
                }
            };
            grid.CurrentCellChanged += (s, e) => selection();
            rerun.Click += (s, e) => {
                try {
                    CheckContext(project);
                    if (grid.CurrentRow == null || loading || !reviewable(grid.CurrentRow.Tag)) return;
                    using (var qc = CreateTimelineQualityDialog(null, grid.CurrentRow.Tag)) qc.ShowDialog(form);
                } catch (Exception error) { status.Text = error.Message; }
            };
            Action projectChanged = () => {
                if (form.IsDisposed) return;
                rerun.Enabled = false;
                grid.Rows.Clear();
                status.Text = "当前项目已切换";
                detail.Editor.Clear();
                grid.EmptyMessage = "请关闭此窗口，在目标项目中重新打开任务记录。";
                read.Enabled = project == CurrentId && !loading;
            };
            form.Shown += async (s, e) => {
                CatalogProjectChanged += projectChanged;
                await reload();
            };
            form.Disposed += (s, e) => CatalogProjectChanged -= projectChanged;
            read.Click += async (s, e) => await reload();
            selection();
            StyleDialog(form);
            return form;
        }
    }
}
