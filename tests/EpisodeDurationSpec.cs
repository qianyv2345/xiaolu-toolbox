using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xiaolu.Desktop;

internal static class EpisodeDurationSpec {
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr window, uint flags);
    [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);
    [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
    [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr handle, int message, IntPtr wParam, IntPtr lParam);
    static bool captureOnScreen;
    static int checks;
    static void Check(bool value, string message) {
        if (!value) throw new Exception(message);
        checks++;
    }
    static IEnumerable<Control> Children(Control parent) {
        foreach (Control child in parent.Controls) {
            yield return child;
            foreach (var nested in Children(child)) yield return nested;
        }
    }
    static SoftButton Button(Form form, string caption) { return Children(form).OfType<SoftButton>().Single(b => b.Text == caption); }
    static void Wait(Func<bool> ready) {
        var watch = Stopwatch.StartNew();
        do { Application.DoEvents(); if (ready()) return; Thread.Sleep(12); } while (watch.ElapsedMilliseconds < 8000);
        throw new TimeoutException("界面操作未完成");
    }
    static void Capture(Form form, string path, ContextMenuStrip menu = null) {
        form.Refresh(); Application.DoEvents();
        using (var bitmap = new Bitmap(form.ClientSize.Width, form.ClientSize.Height)) {
            using (var g = Graphics.FromImage(bitmap)) {
                var sample = new[] { new Point(10,10), new Point(bitmap.Width - 10, 10),
                    new Point(10, bitmap.Height - 10), new Point(bitmap.Width - 10, bitmap.Height - 10),
                    new Point(bitmap.Width / 2, bitmap.Height / 2) };
                var points = sample.Select(form.PointToScreen).ToList();
                if (menu != null) points.Add(menu.PointToScreen(new Point(menu.Width / 2, menu.Height / 2)));
                bool visible = captureOnScreen && points.All(p => {
                    var window = GetAncestor(WindowFromPoint(p), 2);
                    return window == form.Handle || (menu != null && window == menu.Handle);
                });
                if (visible) g.CopyFromScreen(form.PointToScreen(Point.Empty), Point.Empty, bitmap.Size);
                else {
                    var dc = g.GetHdc();
                    try { Check(PrintWindow(form.Handle, dc, 3), "native window capture"); }
                    finally { g.ReleaseHdc(dc); }
                    if (menu != null) {
                        using (var popup = new Bitmap(menu.Width, menu.Height)) {
                            using (var popupGraphics = Graphics.FromImage(popup)) {
                                var popupDC = popupGraphics.GetHdc();
                                try { Check(PrintWindow(menu.Handle, popupDC, 3), "native menu capture"); }
                                finally { popupGraphics.ReleaseHdc(popupDC); }
                            }
                            var point = form.PointToClient(menu.Location);
                            var state = g.Save();
                            g.TranslateTransform(point.X, point.Y);
                            if (menu.Region != null) g.SetClip(menu.Region, System.Drawing.Drawing2D.CombineMode.Intersect);
                            g.DrawImageUnscaled(popup, Point.Empty);
                            g.Restore(state);
                        }
                    }
                }
                Console.WriteLine(Path.GetFileName(path) + (visible ? " physical screen" : " native window render"));
            }
            bitmap.Save(path);
        }
    }
    static void TimelineMenus(MainForm owner, string area, bool capture) {
        var timelines = Enumerable.Range(1, 8).Select(i => Data.Map("id", "demo-" + i, "index", i, "name", "第" + i.ToString("D2") + "集",
            "folder", "正片 / " + (i <= 4 ? "第一批" : "第二批"), "outputName", i.ToString("D2") + ".mp4", "tracks", 1)).ToArray();
        owner.ApplySnapshot(Data.Map("connected", true, "projectId", "demo", "projectName", "分集剪辑示例",
            "timelines", timelines, "sync", Data.Map("state", "stopped", "rows", new object[0])));
        owner.CurrentPalette = Palette.Find("浅樱粉"); owner.ApplyTheme();
        if (capture) {
            owner.TopMost = true; owner.Activate();
            owner.Navigate("首页"); Capture(owner, Path.Combine(area, "screen-home.png"));
        }
        owner.Navigate("达芬奇");
        var tools = Button(owner, "更多工具");
        var selection = new[] { "勾选当前列表", "取消当前列表", "反选当前列表", "勾选高亮行", "取消高亮行", "清空全部勾选" }
            .Select(n => Button(owner, n)).ToArray();
        var settings = Button(owner, "达芬奇设置");
        var primary = new[] { "时间线管理", "批量渲染", "批量导出", "素材上轨", "一键交付" }.Select(n => Button(owner, n)).ToArray();
        var initial = owner.Size;
        foreach (var size in new[] { initial, owner.MinimumSize }) {
            owner.Size = size; Application.DoEvents();
            Check(primary.Concat(selection).Concat(new[] { tools, settings }).All(b => b.Visible && b.Parent.ClientRectangle.Contains(b.Bounds)),
                "main timeline commands fit at " + size);
            Check(selection.All(b=>b.PointToScreen(new Point(0,b.Height)).Y<=owner.TimelineGrid.PointToScreen(Point.Empty).Y),
                "all six selection buttons are directly above the list");
            var selectionBar=selection[0].Parent;
            int selectionBottom=selectionBar.Controls.Cast<Control>().Where(c=>c.Visible).Max(c=>c.PointToScreen(new Point(0,c.Height)).Y);
            int gridGap=owner.TimelineGrid.PointToScreen(Point.Empty).Y-selectionBottom;
            Check(gridGap<=32, "selection toolbar fits its visible controls at "+size+"; gap "+gridGap);
            Check(primary.All(b => b.Parent == tools.Parent) && primary.Last().Primary, "primary commands share the timeline toolbar");
            foreach (var button in new[] { tools, settings }) {
                button.PerformClick(); Application.DoEvents();
                var menu = button.ContextMenuStrip;
                Check(menu.Visible && Screen.FromControl(button).WorkingArea.Contains(menu.Bounds), button.Text + " fits working area");
                Check(menu.Items.OfType<ToolStripMenuItem>().All(i => menu.ClientRectangle.Contains(i.Bounds)), button.Text + " shows complete menu items");
                button.PerformClick();
                Check(!menu.Visible, button.Text + " closes on repeated activation");
            }
        }
        var location = owner.Location;
        foreach (var screen in Screen.AllScreens) {
            owner.Location = new Point(screen.WorkingArea.Right - owner.Width, screen.WorkingArea.Bottom - owner.Height);
            Application.DoEvents();
            foreach (var button in new[] { tools, settings }) {
                button.PerformClick(); Application.DoEvents();
                Check(button.ContextMenuStrip.Visible && screen.WorkingArea.Contains(button.ContextMenuStrip.Bounds),
                    button.Text + " stays on " + screen.DeviceName);
                button.ContextMenuStrip.Close();
            }
        }
        owner.Location = location;
        owner.Size = initial;
        var entries = tools.ContextMenuStrip.Items.OfType<ToolStripMenuItem>().Select(i => i.Text).ToArray();
        Check(entries.SequenceEqual(new[] { "轨道管理", "音轨角色", "分集时长", "当前帧接片尾", "无余帧转场", "时间线质检", "查找媒体池素材", "任务记录" }), "all secondary timeline commands reachable");
        Check(settings.ContextMenuStrip.Items.OfType<ToolStripMenuItem>().Select(i => i.Text).SequenceEqual(new[] { "选择运行库", "音乐／音效目录" }), "both Resolve settings reachable");
        Action<string> select = text => selection.Single(b=>b.Text==text).PerformClick();
        select("勾选当前列表");
        owner.Search.Text = "第02集";
        select("取消当前列表");
        Check(owner.Timelines.Count(t => t.Checked) == 7 && !owner.Timelines[1].Checked, "filtered selection preserves hidden rows");
        select("反选当前列表");
        Check(owner.Timelines.All(t => t.Checked), "invert visible selection");
        select("清空全部勾选");
        Check(owner.Timelines.All(t => !t.Checked), "clear includes hidden rows");
        owner.Search.Clear();
        owner.TimelineGrid.ClearSelection(); owner.TimelineGrid.Rows[2].Selected = true;
        select("勾选高亮行");
        Check(owner.Timelines.Count(t => t.Checked) == 1 && owner.Timelines[2].Checked, "check highlighted row");
        select("取消高亮行");
        Check(owner.Timelines.All(t => !t.Checked), "uncheck highlighted row");
        int visibleBottom=selection[0].Parent.Controls.Cast<Control>().Where(c=>c.Visible).Max(c=>c.PointToScreen(new Point(0,c.Height)).Y);
        Check(owner.TimelineGrid.PointToScreen(Point.Empty).Y-visibleBottom<=32, "selection row shrinks after widening the window");
        if (capture) Capture(owner, Path.Combine(area, "screen-timelines.png"));
        tools.Focus();
        SendMessage(tools.Handle, 0x100, (IntPtr)Keys.Down, IntPtr.Zero);
        Wait(() => tools.ContextMenuStrip.Visible);
        Check(tools.ContextMenuStrip.Items[0].Selected, "Down opens the menu at its first command");
        if (capture) Capture(owner, Path.Combine(area, "screen-tools.png"), tools.ContextMenuStrip);
        var escape = Message.Create(tools.ContextMenuStrip.Handle, 0x100, (IntPtr)Keys.Escape, IntPtr.Zero);
        tools.ContextMenuStrip.PreProcessMessage(ref escape);
        Check(!tools.ContextMenuStrip.Visible, "Escape dismisses the menu");
        if (capture) {
            select("勾选当前列表");
            using (var overlay = owner.CreateVideoOverlayDialog()) {
                overlay.Show(owner); Capture(overlay, Path.Combine(area, "screen-overlay-media.png"));
                Button(overlay, "AI 标记").PerformClick();
                Capture(overlay, Path.Combine(area, "screen-overlay-ai.png"));
            }
            select("清空全部勾选");
            var files = new[] { 1, 2 }.Select(i => Data.Map("name", "第0" + i + "集", "preset", "成片渲染",
                "path", Path.Combine(area, "成片", "0" + i + ".mp4"))).ToArray();
            using (var review = owner.CreateRenderOverwriteDialog(owner, files, false)) {
                review.Show(owner);
                var grid = (DataGridView)review.Controls.Find("RenderOverwriteGrid", true)[0];
                grid.CurrentCell = grid.Rows[1].Cells[0];
                Check(Children(review).OfType<RoundedTextArea>().Single().Editor.Text == Data.Text(files[1], "path"),
                    "selected conflict path is available in full");
                Capture(review, Path.Combine(area, "screen-overwrite.png"));
            }
        }
        owner.TopMost = false;
    }
    static Dictionary<string, object> Copy(object source) { return Data.Obj(Data.Parse(Data.Serialize(source))); }
    static void Model(object fixture, string area) {
        var report = new EpisodeDurationReport(fixture);
        Check(report.Seconds(29999) == 1000 && report.Seconds(30000) == 1001, "fractional fps integer boundary");
        var row = report.Rows.Single(r => r.FileName == "EP_02.mp4");
        Check(report.Rows.Length == 3 && report.Rows[0].Numbered && !report.Rows[2].Numbered, "numeric ordering and name fallback");
        Check(row.Live.Count == 1 && row.LiveFrames == 30 && row.AiFrames == 30 && row.TotalFrames == 60, "per-track union and envelope");
        Check(report.Intervals(row.Live) == "0s00f–1s00f", "relative origin and nominal rate");
        Check(row.Gaps.Single().Start == 40 && row.Gaps[0].End == 50, "internal gap");
        Check(row.Overlaps.Single().Start == 20 && row.Overlaps[0].End == 30, "nested overlap");
        Check(row.Duplicate && row.CrossesSource && !report.Rows[2].NeedsReview, "source separation and cross-source bounds");
        report.SwapTracks();
        Check(row.Live.Count == 2 && report.Live == 2 && report.Ai == 1, "cached role swap");
        report.SwapTracks();
        string target = Path.Combine(area, "summary.xlsx");
        EpisodeDurationWorkbook.Save(report, target, false);
        byte[] before = File.ReadAllBytes(target);
        bool rejected = false;
        try { EpisodeDurationWorkbook.Save(report, target, false); } catch (IOException) { rejected = true; }
        Check(rejected && File.ReadAllBytes(target).SequenceEqual(before), "new export cannot replace competing file");
        using (var locked = File.Open(target, FileMode.Open, FileAccess.Read, FileShare.None)) {
            rejected = false;
            try { EpisodeDurationWorkbook.Save(report, target, true); } catch (IOException) { rejected = true; }
            Check(rejected, "locked file rejected");
        }
        Check(File.ReadAllBytes(target).SequenceEqual(before) && !Directory.GetFiles(area, "*.tmp").Any(), "failure leaves original intact");
        EpisodeDurationWorkbook.Save(report, target, true);
        var many = Copy(fixture);
        many["sources"] = new[] { Data.Map("name", "episode-17.mov", "clips",
            Enumerable.Range(0, 3500).Select(i => new object[] {1, i * 2, i * 2 + 1}).ToArray()) };
        EpisodeDurationWorkbook.Save(new EpisodeDurationReport(many), Path.Combine(area, "many.xlsx"), false);
    }
    static void Windows(object fixture, string area, bool capture) {
        Settings.Folder = Path.Combine(area, "settings");
        Settings.FilePath = Path.Combine(Settings.Folder, "设置.json");
        using (var owner = new MainForm(null, true)) {
            Exception failure = null;
            owner.Shown += (s,e) => owner.BeginInvoke(new Action(() => {
                try { CheckWindows(owner, fixture, area, capture); }
                catch (Exception ex) { failure = ex; }
                finally { owner.TestClose(); }
            }));
            Application.Run(owner);
            if (failure != null) throw new Exception("窗口检查失败", failure);
        }
    }
    static void CheckWindows(MainForm owner, object fixture, string area, bool capture) {
        var srts=new[]{"第23集_英文.srt","EP024.srt","25_英文.srt","23.srt"};
        Check(MainForm.MatchOverlaySubtitle("23",srts)=="23.srt","exact subtitle name wins");
        Check(MainForm.MatchOverlaySubtitle("第24集",srts)=="EP024.srt" && MainForm.MatchOverlaySubtitle("025",srts)=="25_英文.srt","episode number subtitle matches");
        bool ambiguous=false;
        try{MainForm.MatchOverlaySubtitle("023",srts);}catch(InvalidDataException){ambiguous=true;}
        Check(ambiguous,"duplicate episode subtitle requires review");
        TimelineMenus(owner, area, capture);
        // Exercise the two historical palettes alongside today's theme choices.
        var palettes = Palette.All.Concat(new[] {
            new Palette("石墨灰","#26282D","#31343B","#F0F1F5","#ADB3C0","#484D58","#5A8DEE","#4A5363"),
            new Palette("香草暖咖","#FAF7F4","#FFFFFF","#362C29","#8B7C76","#E7DDD6","#C07A46","#F2EAE4")
        });
        foreach (var palette in palettes) {
            owner.CurrentPalette = palette; owner.ApplyTheme();
            var tools = Button(owner, "更多工具");
            tools.PerformClick();
            Check(tools.ContextMenuStrip.BackColor == palette.Surface && tools.ContextMenuStrip.Items[0].ForeColor == palette.Text, palette.Name + " menu palette");
            tools.ContextMenuStrip.Close();
            Button(owner, "勾选当前列表").PerformClick();
            using (var overlay = owner.CreateVideoOverlayDialog()) {
                overlay.Show(owner);
                var marker = Button(overlay, "AI 标记");
                marker.PerformClick();
                Check(marker.Active && marker.Palette == palette && overlay.Controls.Find("OverlayMarkerPage", true)[0].Visible,
                    palette.Name + " integrated marker tab");
                overlay.BeginInvoke((Action)(()=>{
                    var subs=Application.OpenForms.Cast<Form>().Single(f=>f.Owner==overlay);
                    try{
                        subs.Size=subs.MinimumSize;
                        subs.PerformLayout();
                        Check(Button(subs,"选择字幕目录").Visible&&!Button(subs,"批量上到 ST1").Enabled,
                            palette.Name+" empty SRT selection");
                        if(palette.Name=="浅樱粉")Capture(subs,Path.Combine(area,"overlay-subtitles.png"));
                    }finally{subs.Close();}
                }));
                Button(overlay,"SRT 字幕").PerformClick();
            }
            Button(owner, "清空全部勾选").PerformClick();
            using (var overwrite = owner.CreateRenderOverwriteDialog(owner, new[] { Data.Map("name", "01", "preset", "成片",
                "path", Path.Combine(area, "01.mp4")) }, false)) {
                overwrite.Show(owner);
                var confirm = Button(overwrite, "确认覆盖并添加");
                Check(confirm.Danger && confirm.Palette == palette && overwrite.AcceptButton == Button(overwrite, "返回修改"),
                    palette.Name + " overwrite prompt");
            }
            bool fail = false, empty = false, newerEdit = false, invalid = false, oneTrack = false;
            int reads = 0;
            string saved = Path.Combine(area, "ui-" + palette.Name + ".xlsx");
            Func<object, Task<object>> read = async args => {
                reads++;
                await Task.Delay(10);
                if (fail) throw new IOException("当前时间线已切换，请点「刷新时间线」重新统计。");
                var data = Copy(fixture);
                data["live"] = Data.Number(args, "live"); data["ai"] = Data.Number(args, "ai");
                if (oneTrack) data["tracks"] = new[] { Data.Map("name", "很长的中文轨道名称", "enabled", true) };
                if (invalid) data["readError"] = "V2 存在无法确认起止帧的片段。";
                if (empty || invalid || oneTrack) data["sources"] = new object[0];
                else if (newerEdit) data["sources"] = new[] { Data.Map("name", "第9集.mov", "clips", new[] {new object[] {1, 10, 124}}) };
                return data;
            };
            using (var f = new EpisodeDurationForm(owner, palette, read, name => saved)) {
                f.Show(owner);
                var save = Button(f, "导出 Excel");
                var swap = Button(f, "对调轨道");
                var refresh = Button(f, "刷新时间线");
                var grid = Children(f).OfType<DataGridView>().Single(c => c.AccessibleName == "逐集时长");
                var combos = Children(f).OfType<ComboBox>().ToArray();
                Wait(() => save.Enabled);
                var details = Children(f).OfType<RoundedTextArea>().Single();
                Check(!details.Visible && !Button(f, "打开上次导出").Visible && !Button(f, "探测场景切点").Visible,
                    "track mode opens with only relevant actions");
                var selected = grid.CurrentRow; int listHeight = grid.Height;
                Button(f, "展开明细").PerformClick(); Application.DoEvents();
                Check(details.Visible && grid.Height < listHeight && details.Editor.Text.Contains("源素材") && grid.CurrentRow == selected,
                    "details expand below the same selection");
                Button(f, "收起明细").PerformClick(); Application.DoEvents();
                Check(!details.Visible && grid.Height == listHeight, "collapsing returns all detail space to the table");
                Check(grid.Rows.Count == 3 && grid.DefaultCellStyle.BackColor == palette.Surface && f.WindowPalette == palette,
                    palette.Name + " dialog and preview");
                Check(combos.All(c => c is SoftComboBox) && grid.CellBorderStyle == DataGridViewCellBorderStyle.None, "shared themed controls");
                foreach (var size in new[] { f.Size, f.MinimumSize }) {
                    f.Size = size; Application.DoEvents();
                    Check(Children(f).Where(c => c.Visible && (c is SoftButton || c is ComboBox)).All(c =>
                        f.RectangleToScreen(f.ClientRectangle).Contains(c.RectangleToScreen(c.ClientRectangle))),
                        "dialog controls reachable at " + size);
                }
                if (capture && (palette.Name == "浅樱粉" || palette.Name == "曜石黑" || palette.Name == "纯净白")) {
                    f.TopMost = true;
                    Capture(f, Path.Combine(area, "screen-" + palette.Name + ".png"));
                    f.TopMost = false;
                }
                var live = combos.Single(c => c.AccessibleName == "真人轨道");
                var ai = combos.Single(c => c.AccessibleName == "AI 轨道");
                swap.PerformClick();
                Check(live.SelectedIndex == 1 && ai.SelectedIndex == 0 && reads == 1, "role swap reuses snapshot");
                ai.SelectedIndex = 1;
                Check(live.SelectedIndex == 0 && ai.SelectedIndex == 1 && reads == 1, "selecting other role exchanges choices");
                empty = true; refresh.PerformClick(); Wait(() => refresh.Enabled);
                Check(!save.Enabled && grid.Rows.Count == 0 && swap.Enabled, "empty pair cannot export");
                oneTrack = true; refresh.PerformClick(); Wait(() => refresh.Enabled);
                Check(!save.Enabled && !swap.Enabled && !ai.Enabled && live.Items.Count == 1, "one-track timeline");
                oneTrack = empty = false; invalid = true; refresh.PerformClick(); Wait(() => refresh.Enabled);
                Check(live.Enabled && ai.Enabled && !save.Enabled, "unreadable track leaves pickers available");
                Check(details.Visible && details.Editor.Text.Contains("无法确认"), "read errors expand a copyable detail");
                Button(f, "收起明细").PerformClick(); Button(f, "展开明细").PerformClick();
                Check(details.Editor.Text.Contains("无法确认"), "error remains readable when reopened");
                invalid = false; refresh.PerformClick(); Wait(() => save.Enabled);
                fail = true; save.PerformClick(); Wait(() => refresh.Enabled);
                Check(!save.Enabled && !File.Exists(saved) && grid.Rows.Count == 0, "stale timeline blocked at export");
                fail = false; refresh.PerformClick(); Wait(() => save.Enabled);
                newerEdit = true; save.PerformClick(); Wait(() => Button(f, "打开上次导出").Enabled);
                Check(Button(f, "打开上次导出").Visible, "file link shown after a successful export");
                Check(File.Exists(saved) && grid.Rows.Count == 1 && (string)grid.Rows[0].Cells[0].Value == "9",
                    "save reflects latest edit on bound timeline");
                f.Close();
            }
        }
        SceneWindow(owner, area, capture);
    }
    static void AnswerCutDialog(Form parent, bool accept) {
        using (var timer = new System.Windows.Forms.Timer { Interval = 50 }) {
            timer.Tick += (s,e) => {
                var confirmation = Application.OpenForms.Cast<Form>().FirstOrDefault(f => f.Text == "探测场景切点");
                if (confirmation != null) { timer.Stop(); Button(confirmation, accept ? "创建副本并探测" : "取消").PerformClick(); }
            };
            timer.Start();
            Button(parent, "探测场景切点").PerformClick();
        }
    }
    static void SceneWindow(Form owner, string area, bool capture) {
        var fixture = Data.Parse(File.ReadAllText(Path.Combine(area, "scenes.json")));
        var completed = new EpisodeDurationReport(fixture);
        var row = completed.Rows.Single();
        Check(row.Episode == "2" && completed.ByColor && completed.CanExport && completed.Pending == 0, "single-track color report");
        Check(row.LiveFrames == 48 && row.AiFrames == 48 && row.TotalFrames == 96 && row.Live.Count == 1 &&
            completed.Scenes.Length == 3, "consecutive shots of one category retain their cuts");
        Check(completed.Scenes[1].Position == "01:00:01:00", "absolute Resolve timecode");
        string active = "original", path = Path.Combine(area,"scene-ui.xlsx");
        bool labeled = false, removeAtExport = false, choosing = false;
        int attempts = 0;
        Func<object,Task<object>> read = async args => {
            await Task.Delay(8);
            string expected = Data.Text(args,"timelineId");
            if (expected.Length > 0 && expected != active) throw new IOException("时间线已切换");
            var data = Copy(fixture);
            data["timelineId"] = active; data["timeline"] = active == "copy" ? "第02集_场景分类" : "第02集";
            data["mode"] = Data.Text(args,"mode");
            if (Data.Text(args,"mode") == "tracks") data["sources"] = new object[0];
            else if (!labeled || (choosing && removeAtExport)) {
                var first = Data.Items(Data.Get(Data.Items(data["sources"])[0], "clips"));
                Data.Items(first[0])[3] = ""; Data.Items(first[1])[3] = "Purple";
            }
            return data;
        };
        Func<object,Task<object>> detect = args => {
            Check(Data.Text(args,"timelineId") == "original" && Data.Number(args,"classTrack") == 1, "scene cut bound to source");
            active = "copy"; attempts++;
            return Task.FromResult(Data.Map("timelineId","copy","before",1,"after",3));
        };
        using (var f = new EpisodeDurationForm(owner, Palette.Find("浅樱粉"), read, name => { choosing = true; return path; }, detect)) {
            f.Show(owner);
            var pick = Children(f).OfType<ComboBox>().Single(c => c.AccessibleName == "统计方式");
            var shots = Children(f).OfType<DataGridView>().Single(c => c.AccessibleName == "镜头分类");
            var save = Button(f, "导出 Excel");
            var reload = Button(f, "读取人工分类");
            Wait(() => pick.SelectedIndex == 1 && reload.Enabled && shots.Rows.Count == 3);
            Check(!save.Enabled && (string)shots.Rows[0].Cells[2].Value == "待分类", "uncolored and other colors remain unclassified");
            AnswerCutDialog(f, false);
            Check(attempts == 0, "cancelling does not create or modify a timeline");
            AnswerCutDialog(f, true);
            Wait(() => reload.Enabled && attempts == 1);
            Check(!save.Enabled && shots.Rows.Count == 3, "manual classification required after cutting");
            f.Size = f.MinimumSize; Application.DoEvents();
            Check(Children(f).Where(c => c.Visible && (c is SoftButton || c is ComboBox)).All(c =>
                f.RectangleToScreen(f.ClientRectangle).Contains(c.RectangleToScreen(c.ClientRectangle))), "color controls fit minimum size");
            if (capture) {
                f.Size = new Size(1040, 720); f.TopMost = true;
                Capture(f, Path.Combine(area,"screen-scenes.png")); f.TopMost = false;
            }
            active = "other"; reload.PerformClick(); Wait(() => reload.Enabled);
            Check(shots.Rows.Count == 0 && !save.Enabled, "read classification remains bound to intended copy");
            active = "copy"; labeled = true; reload.PerformClick(); Wait(() => save.Enabled);
            Button(f,"逐集汇总").PerformClick();
            Check(!shots.Visible, "summary view for classified single track");
            removeAtExport = true; save.PerformClick(); Wait(() => reload.Enabled);
            Check(!save.Enabled && !File.Exists(path), "a removed label during export cannot produce a partial workbook");
            removeAtExport = false; reload.PerformClick(); Wait(() => save.Enabled);
            save.PerformClick(); Wait(() => Button(f,"打开上次导出").Enabled);
            Check(File.Exists(path) && attempts == 1, "one detection followed by classified export");
            f.Close();
        }
    }
    [STAThread] static int Main(string[] args) {
        try {
            captureOnScreen = args.Contains("--capture-on-screen");
            Console.OutputEncoding = new System.Text.UTF8Encoding(false);
            SetProcessDPIAware();
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            Control.CheckForIllegalCrossThreadCalls = true;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            object fixture = Data.Parse(File.ReadAllText(Path.Combine(args[0], "fixture.json")));
            Model(fixture, args[0]);
            Windows(fixture, args[0], captureOnScreen || args.Contains("--capture"));
            Console.WriteLine("PASS " + checks + " duration and desktop checks");
            return 0;
        } catch (Exception error) { Console.Error.WriteLine(error); return 1; }
    }
}
