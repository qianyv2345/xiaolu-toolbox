using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xiaolu.Desktop;

internal static class TimelineWorkspaceSpec {
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr key, IntPtr data);

    static int count;

    static void Check(bool ok, string description) {
        if (!ok) throw new InvalidOperationException(description);
        count++;
    }

    static IEnumerable<Control> Descendants(Control owner) {
        foreach (Control child in owner.Controls) {
            yield return child;
            foreach (Control nested in Descendants(child)) yield return nested;
        }
    }

    static SoftButton Button(MainForm owner, string name) {
        return Descendants(owner).OfType<SoftButton>().Single(b => b.Text == name);
    }

    static object Project(string id, int rows, string extension = ".mp4") {
        var timelines = Enumerable.Range(1, rows).Select(i => Data.Map(
            "id", "t" + i, "index", rows - i + 1, "name", "集" + i,
            "folder", i % 2 == 1 ? "第一批" : "第二批", "outputName", i + extension, "tracks", 2
        )).ToArray();
        return Data.Map("connected", true, "projectId", id, "projectName", id, "timelines", timelines,
            "sync", Data.Map("state", "stopped", "rows", new object[0]));
    }

    static void Key(Control control, Keys key) {
        SendMessage(control.Handle, 0x0100, (IntPtr)key, IntPtr.Zero);
        SendMessage(control.Handle, 0x0101, (IntPtr)key, IntPtr.Zero);
        Application.DoEvents();
    }

    static bool Shortcut(MainForm owner, Keys keys) {
        var method = typeof(MainForm).GetMethod("ProcessCmdKey", BindingFlags.Instance | BindingFlags.NonPublic);
        return (bool)method.Invoke(owner, new object[] { Message.Create(owner.Handle, 0x0100, IntPtr.Zero, IntPtr.Zero), keys });
    }

    static void ClickCell(DataGridView grid, int column, int row) {
        var rect = grid.GetCellDisplayRectangle(column, row, true);
        Check(!rect.IsEmpty, "target cell must be visible");
        IntPtr point = (IntPtr)((rect.X + rect.Width / 2) | ((rect.Y + rect.Height / 2) << 16));
        SendMessage(grid.Handle, 0x0201, (IntPtr)1, point);
        SendMessage(grid.Handle, 0x0202, IntPtr.Zero, point);
        Application.DoEvents();
    }

    static void ExerciseCopy(MainForm owner) {
        int duplicates;
        Check(TimelineCopyEpisodes.Parse("第 ２１ 集 到 第２２集、4 ～ 5，EP07-ep08；3。5/9+10|12\r\n14\t16", out duplicates)
            .SequenceEqual(new[] {21,22,4,5,7,8,3,9,10,12,14,16}) && duplicates == 1, "mixed separators, labels, full-width digits and first-seen order");
        Check(TimelineCopyEpisodes.Parse("1-999,001，998－999", out duplicates).Length == 999 && duplicates == 3,
            "the batch limit counts unique episodes");
        Check(TimelineCopyEpisodes.Parse("0 1000000000", out duplicates).SequenceEqual(new[] {0,1000000000}), "same endpoints as manual start");
        foreach (string invalid in new[] {"", "，。", "1-2 abc 4", "1--2", "1-2-4", "-2", "5-2", "1-", "1-999 1000",
                "2-1000000000", "1000000001", "9999999999999999", "1 2&3", "第1集 第"}) {
            bool rejected = false;
            try { TimelineCopyEpisodes.Parse(invalid, out duplicates); }
            catch (FormatException) { rejected = true; }
            Check(rejected, "must reject invalid or oversized list: " + invalid);
        }
        var sent = new List<object>();
        var pending = new TaskCompletionSource<object>();
        var target = new MediaFolder { Id="f2", Path="Master / 副本" };
        owner.Folders.Add(target);
        using (var dialog = owner.CreateManagementDialog((action, args) => {
            sent.Add(Data.Parse(Data.Serialize(Data.Map("action",action,"args",args))));
            return pending.Task;
        })) {
            dialog.Show(owner);
            Application.DoEvents();
            Func<string,Control> field = key => dialog.Controls.Find(key,true).Single();
            var operation = (ComboBox)field("ManagementOperation");
            var box = (TextBox)field("CopyEpisodes");
            var clear = (SoftButton)field("ClearCopyEpisodes");
            var start = (NumericUpDown)field("RenameStart");
            var countBox = (NumericUpDown)field("CopyCount");
            var digits = (NumericUpDown)field("RenameDigits");
            var grid = (RoundedGrid)field("RenamePreview");
            var apply = (SoftButton)field("ManagementApply");
            var status = (Label)field("ManagementMessage");
            Func<string[]> names = () => grid.Rows.Cast<DataGridViewRow>().Select(r => Convert.ToString(r.Cells[3].Value)).ToArray();
            Check(operation.Text=="批量复制" && box.Visible && apply.Text=="复制并命名" && grid.RowCount==10, "default copy with editable episodes");
            Check(box.Parent is RoundedInputFrame && box.Parent.Width>=UI.Px(dialog,140) && !clear.Enabled, "empty episode input uses the standard frame");
            dialog.Size=dialog.MinimumSize;
            Application.DoEvents();
            Check(box.Parent.Width>=UI.Px(dialog,140) && box.Parent.Parent.ClientRectangle.Contains(clear.Bounds), "episode row fits the minimum window");
            start.Value=61;countBox.Value=3;
            box.Text="1-10 20-30";
            Check(names().SequenceEqual(Enumerable.Range(1,10).Concat(Enumerable.Range(20,11)).Select(i=>i.ToString())), "space-separated inclusive ranges");
            Check(countBox.Value==21 && !countBox.Enabled && !start.Enabled && digits.Enabled && clear.Enabled, "computed copy count and manual padding");
            box.Text="1-2.4-5";
            Check(names().SequenceEqual(new[] {"1","2","4","5"}), "period-separated ranges");
            box.Text="1-2.4-5, 2-4";
            Check(names().SequenceEqual(new[] {"1","2","4","5","3"}) && status.Text.Contains("2 个重复"), "overlaps skipped in first-seen order");
            box.Text="1-2.4-";
            apply.PerformClick();
            Check(!apply.Enabled && grid.RowCount==0 && countBox.Value==0 && grid.EmptyMessage.Contains("4-") && sent.Count==0,
                "partial list invalidates the old preview and cannot be submitted");
            operation.SelectedIndex=0;
            Check(!box.Visible && grid.RowCount==1 && names()[0]=="61" && start.Enabled && apply.Text=="应用改名", "invalid copy input cannot affect rename");
            operation.SelectedIndex=1;
            Check(box.Visible && !apply.Enabled && box.Text=="1-2.4-", "switching back rechecks the copy input");
            clear.PerformClick();
            Check(start.Enabled && countBox.Enabled && countBox.Value==3 && start.Value==61 && names().SequenceEqual(new[]{"61","62","63"}),
                "clear restores manual start and count");
            box.Text="20-21、1-2.4-5,21";
            field("RenamePrefix").Text="第";
            field("RenameSuffix").Text="集";
            digits.Value=3;
            ((ComboBox)field("CopyTarget")).SelectedItem=target;
            Check(names().SequenceEqual(new[] {"第020集","第021集","第001集","第002集","第004集","第005集"})
                && (string)grid.Rows[0].Cells[1].Value==target.Path, "preview preserves order, prefix, suffix, padding and selected destination");
            apply.PerformClick();apply.PerformClick();
            Check(sent.Count==1 && !apply.Enabled && !box.Enabled && !operation.Enabled && !clear.Enabled, "only one submission while pending");
            var payload=Data.Get(sent[0],"args");
            var options=Data.Get(payload,"options");
            Check(Data.Text(sent[0],"action")=="copy" && Data.Text(payload,"targetId")=="f2" && Data.Items(Data.Get(payload,"ids")).Single().Equals("t1"),
                "one request to the selected source and destination");
            Check(Data.Number(options,"count")==6 && Data.Number(options,"digits")==3 && Data.Text(options,"prefix")=="第" && Data.Text(options,"suffix")=="集"
                && Data.Get(options,"start")==null && Data.Items(Data.Get(options,"numbers")).Cast<int>().SequenceEqual(new[] {20,21,1,2,4,5}),
                "the serialized request uses the exact previewed numbers without a sequential fallback");
            pending.SetResult(Data.Map("failed",1,"message","模拟重名"));
            Application.DoEvents();
            Check(status.Text=="模拟重名" && apply.Enabled && box.Enabled && !countBox.Enabled, "failure restores editing without enabling manual count");
            clear.PerformClick();
            pending = new TaskCompletionSource<object>();
            pending.SetResult(Data.Map("failed",0));
            apply.PerformClick();
            Application.DoEvents();
            options=Data.Get(Data.Get(sent[1],"args"),"options");
            Check(Data.Get(options,"numbers")==null && Data.Number(options,"count")==3 && Data.Number(options,"start")==61 && !dialog.Visible,
                "legacy sequential request and successful dialog dismissal");
        }
        owner.Folders.Remove(target);
    }

    static void Exercise(MainForm owner) {
        owner.Navigate("达芬奇");
        owner.SelectResolveView("时间线");
        Application.DoEvents();
        var grid = (RoundedGrid)owner.TimelineGrid;
        var notice = owner.Controls.Find("TimelineHiddenCount", true).Single();
        var review = (SoftCheckBox)owner.Controls.Find("TimelineCheckedOnly", true).Single();
        Check(grid.EmptyMessage.Contains("连接达芬奇"), "initial connection guidance");
        owner.ApplySnapshot(Project("A", 0));
        Check(grid.EmptyMessage.Contains("没有时间线"), "empty project guidance");
        owner.ApplySnapshot(Project("A", 125));
        Check(((Timeline)grid.Rows[1].Tag).Name == "集2", "natural name ordering");
        Check(grid.SelectedRows.Count == 0, "no implicit first-row highlight");
        owner.Search.Text = "集9";
        Check(Shortcut(owner, Keys.Control | Keys.F) && owner.Search.Focused && owner.Search.SelectedText == "集9",
            "Ctrl+F focuses the active timeline search and selects its query");
        Key(owner.Search, Keys.Enter);
        Check(grid.Focused && grid.SelectedRows.Count == 1, "Enter focuses only the first match");
        Key(grid, Keys.Space);
        Check(owner.Chosen().Single().Id == "t9", "Space checks the current match");
        owner.Search.Text = "集1";
        Check(grid.SelectedRows.Count == 0, "a hidden highlight cannot select the next row");
        Check(notice.Visible && notice.Text.Contains("1 条"), "hidden checks are explicitly counted");
        Check(!Button(owner, "勾选高亮行").Enabled, "highlight-only action needs a highlight");
        owner.UpdateTimelineProgress("t9", "隐藏行处理完成");
        owner.UpdateTimelineProgress("unknown", "忽略过期消息");
        Check(owner.Timelines[8].Result == "隐藏行处理完成" && (string)grid.Rows[0].Cells[6].Value == "",
            "hidden results do not overwrite visible rows");
        owner.Search.Focus();
        Key(owner.Search, Keys.Escape);
        Check(owner.Search.Text == "" && !notice.Visible, "Escape clears text and reconciles hidden checks");
        Check((string)grid.Rows[8].Cells[6].Value == "隐藏行处理完成", "hidden results appear when the filter clears");

        var first = grid.Rows[0];
        grid.ClearSelection();
        grid.Rows[1].Selected = true;
        grid.Rows[2].Selected = true;
        Button(owner, "勾选高亮行").PerformClick();
        Check(owner.Chosen().Count == 3 && grid.SelectedRows.Count == 2, "highlighted group does not change row selection");
        Check(first == grid.Rows[0], "no row replacement when checking a highlighted group");
        owner.FolderFilter.SelectedItem = "第一批";
        Check(owner.Chosen().Count == 3 && notice.Visible, "folder filtering retains cross-filter checks");
        Button(owner, "取消勾选隐藏项").PerformClick();
        Check(!notice.Visible && owner.Chosen().Select(t => t.Id).SequenceEqual(new[] { "t3", "t9" }),
            "discard only the hidden checks");
        owner.Search.Text = "不存在";
        Check(grid.RowCount == 0 && grid.EmptyMessage.Contains("筛选") && notice.Visible,
            "empty filtered list explains that checked items still exist");

        var normal = owner.Size;
        foreach (var size in new[] { owner.MinimumSize, normal }) {
            owner.Size = size;
            Application.DoEvents();
            Check(notice.Parent.ClientRectangle.Contains(notice.Bounds), "hidden warning fits at " + size);
            Check(grid.Height >= grid.ColumnHeadersHeight + grid.RowTemplate.Height * 2, "results remain visible at " + size);
            foreach (var text in new[] { "一键交付", "查看全部勾选", "取消勾选隐藏项", "清空全部勾选", "清除筛选" }) {
                var button = Button(owner, text);
                Check(button.Visible && button.Parent.ClientRectangle.Contains(button.Bounds), text + " fits at " + size);
            }
        }
        Button(owner, "查看全部勾选").PerformClick();
        Check(review.Checked && owner.Search.Text == "" && owner.FolderFilter.SelectedIndex == 0,
            "review reveals all checks across folders");
        Check(grid.RowCount == 2 && !notice.Visible, "review shows only checked rows");
        ClickCell(grid, 0, 0);
        Check(grid.RowCount == 1 && owner.Chosen().Single().Id == "t9", "one mouse release removes exactly one checked row");
        Button(owner, "清空全部勾选").PerformClick();
        Check(grid.RowCount == 0 && grid.EmptyMessage.Contains("暂无勾选"), "empty review has a clear recovery path");
        Button(owner, "清除筛选").PerformClick();
        Check(!review.Checked && grid.RowCount == 125, "clear filters returns to complete project");
        ClickCell(grid, 0, 0);
        Check(owner.Chosen().Single().Id == "t1", "normal mouse check");
        ExerciseCopy(owner);
        grid.CurrentCell = grid.Rows[22].Cells[2];
        grid.ClearSelection();
        grid.Rows[22].Selected = true;
        grid.FirstDisplayedScrollingRowIndex = 17;
        var middle = grid.Rows[22];
        owner.ApplySnapshot(Project("A", 125, ".mov"));
        Check(grid.Rows[22] == middle && middle.Tag == owner.Timelines[22] && (string)middle.Cells[5].Value == "23.mov",
            "same-order updates reuse rows but rebind current model objects");
        Check(grid.FirstDisplayedScrollingRowIndex == 17 && grid.SelectedRows.Count == 1 && grid.Rows[22].Selected,
            "same-order snapshot preserves scroll and highlights");
        owner.UpdateTimelineProgress("t23", "完成");
        Check(owner.Timelines[22].Result == "完成" && (string)middle.Cells[6].Value == "完成",
            "progress after same-order refresh updates only the current model and visible row");
        Button(owner, "勾选高亮行").PerformClick();
        Check(owner.Timelines[22].Checked, "checks after a refresh target the latest snapshot");
        ClickCell(grid, 1, -1);
        Check(((Timeline)grid.Rows[0].Tag).Id == "t125", "index sort");
        Check(grid.SelectedRows.Count == 1 && ((Timeline)grid.SelectedRows[0].Tag).Id == "t23",
            "sorting restores exactly the previous highlight by ID");
        Check(((Timeline)grid.CurrentRow.Tag).Id == "t23", "sorting keeps keyboard cursor on the same item");

        int replaced = 0;
        grid.RowsAdded += (s, e) => replaced += e.RowCount;
        Button(owner, "勾选当前列表").PerformClick();
        Check(owner.Chosen().Count == 125 && replaced == 0, "check-all changes cells without reconstructing the list");
        Button(owner, "反选当前列表").PerformClick();
        Check(owner.Timelines.All(t => !t.Checked) && replaced == 0, "invert-all keeps row instances");
        ClickCell(grid, 0, -1);
        Check(owner.Chosen().Count == 125 && replaced == 0, "column header toggles visible checks in place");
        review.Checked = true;
        owner.Search.Text = "集2";
        owner.ApplySnapshot(Project("B", 125));
        Check(!review.Checked && !notice.Visible && owner.Search.Text == "" && grid.RowCount == 125,
            "changing projects drops all filters including checked-only mode");
        Check(grid.SelectedRows.Count == 0 && owner.Timelines.All(t => !t.Checked),
            "matching IDs from another project do not inherit highlights or checks");
        Check(owner.Timelines.All(t => t.Result == ""), "results are scoped to the project");
        owner.Navigate("首页");
        owner.ApplySnapshot(Project("C", 60));
        owner.Navigate("达芬奇");
        Check(grid.SelectedRows.Count == 0, "applying a background snapshot does not select the first row on return");
        owner.SelectResolveView("文件夹同步");
        Check(!Shortcut(owner, Keys.Control | Keys.F) && !owner.Search.Focused, "Ctrl+F stays local to timeline tools");
    }

    [STAThread] static int Main(string[] args) {
        try {
            Console.OutputEncoding = new System.Text.UTF8Encoding(false);
            SetProcessDPIAware();
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            Control.CheckForIllegalCrossThreadCalls = true;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Settings.Folder = Path.Combine(args[0], "settings");
            Settings.FilePath = Path.Combine(Settings.Folder, "设置.json");
            using (var owner = new MainForm(null, true)) {
                owner.Shown += (s, e) => owner.BeginInvoke((Action)(() => {
                    try { Exercise(owner); } finally { owner.TestClose(); }
                }));
                Application.Run(owner);
            }
            Console.WriteLine("PASS " + count + " timeline workspace checks");
            return 0;
        } catch (Exception e) {
            Console.Error.WriteLine(e);
            return 1;
        }
    }
}
