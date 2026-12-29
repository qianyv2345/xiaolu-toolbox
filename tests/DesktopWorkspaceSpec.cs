using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal static class DesktopWorkspaceSpec {
        [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);

        static IEnumerable<Control> LocalFonts(Control control) {
            foreach (Control nested in control.Controls.Cast<Control>().SelectMany(LocalFonts)) yield return nested;
            if (TypeDescriptor.GetProperties(control)["Font"].ShouldSerializeValue(control)) yield return control;
        }

        [STAThread]
        static int Main(string[] args) {
            int code = 1;
            Console.OutputEncoding = new System.Text.UTF8Encoding(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            Control.CheckForIllegalCrossThreadCalls = true;
            // Never opt in to the capture backend from an inherited diagnostics environment.
            Environment.SetEnvironmentVariable("XIAOLU_RECORDING_DIAGNOSTICS", null);
            string mode = args[1];
            float factor = mode == "sim125" ? 1.25f : mode == "sim150" ? 1.5f : 1;
            if ((factor != 1 || mode == "virtual96") && SetThreadDpiAwarenessContext((IntPtr)(-1)) == IntPtr.Zero)
                throw new InvalidOperationException("Unable to virtualize the test thread at 96 DPI");
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Settings.Folder = Path.Combine(args[0], "settings");
            Directory.CreateDirectory(Settings.Folder);
            Settings.FilePath = Path.Combine(Settings.Folder, "设置.json");
            File.WriteAllText(Settings.FilePath, "{\"theme\":\"浅樱粉\",\"projects\":{}}");

            // Fractional layouts are stress simulations on a virtualized 96-DPI
            // thread. The shipping binary has no override for system scale.
            if (factor != 1)
                typeof(UI).GetField("systemScale", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, factor);
            try {
                using (var form = new MainForm(null, true)) {
                    if (factor != 1) {
                        foreach (Control control in LocalFonts(form).ToArray()) {
                            Font font = control.Font;
                            control.Font = new Font(font.FontFamily, font.Size * factor, font.Style);
                        }
                        form.PerformLayout();
                    }
                    form.Shown += async (s, e) => {
                        try {
                            await form.ExerciseWorkspace(args.Length > 2 ? args[2] : null, mode);
                            code = 0;
                        } catch (Exception error) { Console.Error.WriteLine(error); }
                        finally { form.TestClose(); }
                    };
                    Application.Run(form);
                }
            } catch (Exception error) { Console.Error.WriteLine(error); }
            return code;
        }
    }

    internal sealed partial class MainForm {
        [DllImport("user32.dll", EntryPoint = "PrintWindow")]
        static extern bool PrintWorkspaceWindow(IntPtr window, IntPtr dc, uint flags);
        [DllImport("user32.dll", EntryPoint = "SendMessageW")]
        static extern IntPtr WorkspaceMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
        int workspaceChecks;
        string workspaceScreens;

        void ExpectWorkspace(bool ok, string name) {
            if (!ok) throw new InvalidOperationException("Workspace check failed: " + name);
            workspaceChecks++;
        }

        static Bitmap WorkspaceBitmap(Control target) {
            target.Refresh();
            var bitmap = new Bitmap(target.Width, target.Height);
            try {
                using (var graphics = Graphics.FromImage(bitmap)) {
                    var dc = graphics.GetHdc();
                    try {
                        // Request a fresh WM_PRINT. DWM's full-content cache can return
                        // a resampled prior frame when the test desktop is DPI virtualized.
                        if (target is Form) {
                            if (!PrintWorkspaceWindow(target.Handle, dc, 0)) throw new Exception("PrintWindow failed");
                        } else {
                            // PrintWindow does not support every child HWND. Paint the client
                            // into the DC at its own resolution (WM_PRINTCLIENT, PRF_CLIENT).
                            WorkspaceMessage(target.Handle, 0x0318, dc, (IntPtr)4);
                        }
                    } finally { graphics.ReleaseHdc(dc); }
                }
                return bitmap;
            } catch { bitmap.Dispose(); throw; }
        }

        void SaveWorkspaceWindow(string name, Form form = null) {
            if (workspaceScreens == null) return;
            using (var bitmap = WorkspaceBitmap(form ?? this))
                bitmap.Save(Path.Combine(workspaceScreens, name + ".png"), ImageFormat.Png);
        }

        void CheckSidebarHints() {
            var items = modules.Select(m => navigation[m.Name]).ToArray();
            var gaps = items.Skip(1).Zip(items, (b, a) => b.Top - a.Bottom).ToArray();
            int expected = UI.Px(this, shortNavigation ? 5 : 8);
            ExpectWorkspace(gaps.All(g => g == expected),
                "even navigation spacing " + expected + " vs " + String.Join(",", gaps));
            for (int i = 0; i < items.Length; i++) {
                var item = items[i];
                var shortcut = "Ctrl+" + (i + 1);
                ExpectWorkspace(item.Text == modules[i].Name && item.AccessibleName == item.Text &&
                    item.AccessibleDescription.Contains(shortcut) && shortcutTip.GetToolTip(item).EndsWith(shortcut),
                    "shortcut in tooltip and accessibility text " + item.Text);
                if (!slimNavigation) {
                    // Shortcuts used to be drawn separately and were absent from item.Text.
                    using (var bitmap = WorkspaceBitmap(item)) {
                        bool clear = true;
                        for (int y = bitmap.Height / 4; clear && y < bitmap.Height * 3 / 4; y++) {
                            int background = bitmap.GetPixel(bitmap.Width * 93 / 100, y).ToArgb();
                            for (int x = bitmap.Width * 64 / 100; x < bitmap.Width * 93 / 100; x++)
                                if (bitmap.GetPixel(x, y).ToArgb() != background) { clear = false; break; }
                        }
                        ExpectWorkspace(clear, "no painted shortcut column on " + item.Text);
                    }
                }
            }
            var find = Controls.Find("FindTool", true).Single();
            ExpectWorkspace(find.Text == "查找工具" && shortcutTip.GetToolTip(find).EndsWith("Ctrl+K") &&
                find.AccessibleDescription.Contains("Ctrl+K"), "concise search button");
            ExpectWorkspace(shortcutTip.GetToolTip(resolveCard) == shortcutTip.GetToolTip(navigation["达芬奇"]) &&
                resolveCard.CardDescription == modules[1].Description, "home hint preserves card description");
        }

#if RECORDING
        void CheckRecordingInk(string state, bool enabled) {
            using (var bitmap = WorkspaceBitmap(captureStart)) {
                // Only count text and glyph interiors. The rounded corners, border and focus ring are outside.
                int glyph = 0, label = 0, dark = 0, muted = 0;
                for (int y = bitmap.Height / 4; y < bitmap.Height * 3 / 4; y++)
                for (int x = bitmap.Width / 9; x < bitmap.Width * 9 / 10; x++) {
                    Color pixel = bitmap.GetPixel(x, y);
                    if (pixel.R > 235 && pixel.G > 235 && pixel.B > 235) {
                        if (x < bitmap.Width / 3) glyph++; else label++;
                    }
                    if (pixel.R < 38 && pixel.G < 38 && pixel.B < 38) dark++;
                    if (Math.Abs(pixel.R - CurrentPalette.Muted.R) < 20 &&
                        Math.Abs(pixel.G - CurrentPalette.Muted.G) < 20 &&
                        Math.Abs(pixel.B - CurrentPalette.Muted.B) < 20) muted++;
                }
                string name = CurrentPalette.Name + "-" + state;
                if (workspaceScreens != null) {
                    string dir = Path.Combine(workspaceScreens, "buttons");
                    Directory.CreateDirectory(dir);
                    bitmap.Save(Path.Combine(dir, name + ".png"), ImageFormat.Png);
                }
                ExpectWorkspace(captureStart.Primary && captureStart.Enabled == enabled, name + " correct button state");
                if (enabled)
                    ExpectWorkspace(glyph >= 4 && label >= 8 && dark == 0, name + " light icon and text " + glyph + "/" + label + "/" + dark);
                else
                    ExpectWorkspace(!captureStart.CanSelect && muted >= 6,
                        name + " inactive button retains its muted appearance");
            }
        }

        async Task CheckAccentButtons() {
            Palette original = CurrentPalette;
            string destination = captureFolder.Text;
            var methods = BindingFlags.NonPublic | BindingFlags.Instance;
            // Drive the visual states alone. Never send a click or start the capture backend.
            var hover = typeof(SoftButton).GetMethod("UpdateHover", methods);
            var press = typeof(SoftButton).GetMethod("UpdatePress", methods);
            try {
                foreach (var palette in Palette.All) {
                    CurrentPalette = palette;
                    ApplyTheme();
                    captureFolder.Focus();
                    captureStart.ResetAnimation();
                    CheckRecordingInk("默认", true);
                    hover.Invoke(captureStart, new object[] { true });
                    await Task.Delay(190);
                    CheckRecordingInk("悬停", true);
                    press.Invoke(captureStart, new object[] { true });
                    CheckRecordingInk("按下", true);
                    captureStart.ResetAnimation();
                    WorkspaceMessage(Handle, 0x0127, (IntPtr)0x10002, IntPtr.Zero);
                    ExpectWorkspace(captureStart.Focus() && captureStart.Focused, palette.Name + " keyboard focus");
                    CheckRecordingInk("焦点", true);
                    captureFolder.Clear();
                    CheckRecordingInk("禁用", false);
                    captureFolder.Text = destination;
                }
            } finally {
                captureFolder.Text = destination;
                CurrentPalette = original;
                ApplyTheme();
            }
        }
#endif

        static object WorkspaceExample(string id, bool second = true, bool running = false) {
            var folders = new List<object> { Data.Map("id", id + "-main", "path", "Master") };
            if (second) folders.Add(Data.Map("id", id + "-extra", "path", "Master / 当日素材"));
            var timelines = Enumerable.Range(1, 18).Select(i => Data.Map(
                "id", "timeline-" + i, "name", "第 " + i.ToString("00") + " 集",
                "index", i, "folder", i < 10 ? "Master / 精剪" : "Master / 待复核",
                "tracks", i % 3 + 1, "outputName", "EP" + i.ToString("00"))).ToArray();
            object sync = running ? Data.Map("state", "running", "message", "自动监控中，等待变化",
                "targetId", id + "-extra", "source", Path.Combine(Settings.Folder, id), "interval", 8)
                : Data.Map("state", "stopped", "message", "未启动");
            return Data.Map("projectId", id, "projectName", "示例项目 · 鹿鸣山 " + id, "connected", true,
                "timelines", timelines, "folders", folders.ToArray(), "presets", new[] { "成片渲染" }, "sync", sync);
        }

        bool WorkspaceKey(Keys keys) {
            var message = Message.Create(Handle, 0x100, (IntPtr)(keys & Keys.KeyCode), IntPtr.Zero);
            return ProcessCmdKey(ref message, keys);
        }

        internal async Task ExerciseWorkspace(string folder, string mode) {
            workspaceScreens = folder;
            await Task.Delay(120);
            float scale = UI.ScaleFor(this);
            Console.WriteLine("START " + mode + " layout scale " + scale + " recording " + RecordingBuild);
            ExpectWorkspace(modules.Count == (RecordingBuild ? 7 : 6), "correct compiled modules");
            ExpectWorkspace(tools.Select(t => t.Title).Distinct().Count() == tools.Count, "unambiguous tool list");
            ExpectWorkspace(ToolDestination.Find(tools, "DaVinci 导出").First().Title == "批量导出" &&
                ToolDestination.Find(tools, " 剪映  SRT ").First().Section == "剪映" &&
                ToolDestination.Find(tools, "音乐").Any() && ToolDestination.Find(tools, "运行库").Any(),
                "keyword search across modules and word order");
            ExpectWorkspace(ToolDestination.Find(tools, "OBS").Any() == RecordingBuild, "missing features are not searchable");
            ExpectWorkspace(ToolDestination.Find(tools, "全集预览").First().Title == "全集台词预览" &&
                ToolDestination.Find(tools, "剧本预览").First().Title == "剧本预览" &&
                ToolDestination.Find(tools, "字幕核对").First().Title == "核对本集" &&
                ToolDestination.Find(tools, "剧本对照").First().Title == "剧本对照", "distinct script destinations");
            ExpectWorkspace(scriptOverlayBtn.ContextMenuStrip.Items.OfType<ToolStripMenuItem>()
                .Select(item => item.Text).SequenceEqual(new[] { "移到本屏并允许远控显示", "全集台词预览", "剧本预览", "核对本集" }),
                "recovery, preview and review are reachable directly from the toolbar");
            ExpectWorkspace(shell.RowStyles[2].Height == 0 && statusLabel.Text == "", "no empty footer or startup banner");
            CheckSidebarHints();
            SaveWorkspaceWindow("01-工作台");

            for (int i = 0; i < modules.Count; i++) {
                ExpectWorkspace(WorkspaceKey(Keys.Control | (Keys)((int)Keys.D1 + i)) && currentPage == modules[i].Name,
                    "direct shortcut " + (i + 1));
                ExpectWorkspace(pages.Count(pair => pair.Value.Visible) == 1 && navigation[currentPage].Active,
                    "one page and one selected button");
            }
            string before = currentPage;
            WorkspaceKey(Keys.Control | Keys.Alt | Keys.D2);
            ExpectWorkspace(currentPage == before, "other modifiers do not navigate");
            WorkspaceKey(Keys.Control | Keys.D1);
            resolveCard.Focus();
            WorkspaceMessage(resolveCard.Handle, 0x100, (IntPtr)Keys.Space, IntPtr.Zero);
            WorkspaceMessage(resolveCard.Handle, 0x101, (IntPtr)Keys.Space, IntPtr.Zero);
            ExpectWorkspace(currentPage == "达芬奇", "activate home card with Space");
            ApplySnapshot(WorkspaceExample("A"));
            SetChecked(0, true);
            SetChecked(2, true);
            Search.Text = "第 01";
            ExpectWorkspace(WorkspaceKey(Keys.Control | Keys.F) && Search.Focused &&
                Search.SelectionLength == Search.TextLength && hiddenNotice.Visible, "search focus and hidden check notice");
            SaveWorkspaceWindow("19-筛选后保留勾选");
            Search.Clear();
            var primary = Controls.Find("OpenDelivery", true).Single();
            ExpectWorkspace(primary.Visible && primary.Width >= UI.Px(this, 104) &&
                primary.Parent.ClientRectangle.Contains(primary.Bounds), "delivery is accessible at startup");
            SaveWorkspaceWindow("02-时间线");
            await ExerciseResolveToolbarRestore();
            await ExerciseToolSearch();
            await ExerciseSyncBinding();
            await ExerciseCommandLifetime();
            await ExerciseHistory();
            if (mode == "native") await ExerciseDisplayMove();
            await ExerciseDesktopLayout();
            await ExerciseJointOverlay();
            await ExerciseOverlayRefresh();
            Console.WriteLine("PASS " + mode + " " + workspaceChecks + " workspace checks");
        }

        async Task ExerciseResolveToolbarRestore() {
            var bar = (SplitToolbarPanel)scriptOverlayBtn.Parent.Parent;
            var table = (TableLayoutPanel)bar.Parent;
            SetStatus("正在启动星酱声幕…");
            await Task.Delay(60);
            int initial = bar.Height;
            int top = resolveContent.Top;
            bool onOneLine = bar.LeftBar.Top == bar.RightBar.Top;
            for (int pass = 0; pass < 2; pass++) {
                WindowState = FormWindowState.Minimized;
                if (pass == 0) await Task.Delay(80);
                WindowState = FormWindowState.Normal;
                await Task.Delay(100);
                ExpectWorkspace(bar.Height == initial && resolveContent.Top == top &&
                    Math.Abs(bar.Height - table.RowStyles[0].Height) <= 1 &&
                    (bar.LeftBar.Top == bar.RightBar.Top) == onOneLine,
                    "restore toolbar and content without a stale row " + pass);
            }
            SaveWorkspaceWindow("20-还原后时间线");
            SetStatus("");
        }

        static void WriteOverlayTemplate(string path) {
            using (var zip = ZipFile.Open(path, ZipArchiveMode.Create)) {
                Action<string, string> put = (file, xml) => {
                    using (var writer = new StreamWriter(zip.CreateEntry(file).Open())) writer.Write(xml);
                };
                put("project.xml", "<Project/>");
                put("MediaPool/Master/MpFolder.xml", "<Sm2MpFolder><MediaVec><Element><Sm2MpTimelineClip>" +
                    "<Name>A</Name><CurPlayheadPosition>0</CurPlayheadPosition><Sm2Timeline><Name>A</Name></Sm2Timeline>" +
                    "</Sm2MpTimelineClip></Element></MediaVec></Sm2MpFolder>");
                string track = "<Element><Sm2TiTrack><Items><Element><Sm2TiGenerator><FieldsBlob>1</FieldsBlob>" +
                    "<PrettyType>Rich</PrettyType><Flags>0</Flags><Start>10</Start><Duration>72</Duration>" +
                    "<EffectFiltersBA>11</EffectFiltersBA></Sm2TiGenerator></Element></Items></Sm2TiTrack></Element>";
                put("SeqContainer/1.xml", "<Sm2SequenceContainer><VideoTrackVec>" + track + track +
                    "</VideoTrackVec></Sm2SequenceContainer>");
            }
        }

        static byte[] OverlayMovieFixture() {
            return System.Text.Encoding.ASCII.GetBytes("\0\0\0\x0c"+"ftypisom"+"\0\0\0\x0c"+"moovmeta"+"\0\0\0\0mdatpayload");
        }

        async Task ExerciseJointOverlay() {
            string[] ids = { "42", "43", "44", "56", "57" };
            var input = Directory.CreateDirectory(Path.Combine(Settings.Folder, "超清视频")).FullName;
            foreach (var id in ids) File.WriteAllBytes(Path.Combine(input, id + ".mp4"), OverlayMovieFixture());
            var data = WorkspaceExample("joint");
            Data.Obj(data)["timelines"] = ids.Concat(new[] { "标记模板" }).Select((id, index) =>
                Data.Map("id", id, "name", id, "index", index + 1, "tracks", 1, "folder", "Master")).ToArray();
            ApplySnapshot(data);
            foreach (var t in Timelines) t.Checked = ids.Contains(t.Id);
            BuildTimelineRows();
            Navigate("达芬奇");
            SelectResolveView("时间线");
            var calls = new List<string>();
            string archive = null;
            bool pause = false;
            Func<string, string, object, Task<object>> submit = (action, project, args) => {
                calls.Add(action);
                args = Data.Parse(Data.Serialize(args));
                ExpectWorkspace(project == "joint", "joint overlay stays in its project");
                if (action == "fusion_overlay_sources") {
                    ExpectWorkspace(Data.Bool(args, "archiveOnly") == (calls.Count > 1), "only read title candidates on selection");
                    WriteOverlayTemplate(Data.Text(args, "archive"));
                    return Task.FromResult(Data.Map("exported", true, "width", 1920, "height", 1080, "fps", 25));
                }
                var marker = Data.Get(args, "marker");
                if (action == "video_overlay_preview") {
                    ExpectWorkspace(Data.Text(marker, "clipId").StartsWith("XL_AI_") &&
                        Data.Text(marker, "timelineId") == "标记模板" && Data.Items(Data.Get(args, "mappings")).Length == 5,
                        "selected combo and media in a single preview");
                    var rows = ids.Select(id => Data.Map("id", id, "track", 5, "kind", "video", "duration", 1441)).ToArray();
                    var marks = ids.Select(id => Data.Map("id", id, "track", 6, "width", 1920, "height", 1080,
                        "duration", 1441, "fps", 25, "missingFrames", 1441, "newTrack", true)).ToArray();
                    return Task.FromResult(Data.Map("token", "shared", "rows", rows, "folder", "Master / 超清视频_12345678",
                        "marker", Data.Map("rows", marks, "ready", ids.Length)));
                }
                if (action == "video_overlay_cancel") return Task.FromResult(Data.Map("completed", 1));
                if (action != "video_overlay_apply") throw new InvalidOperationException("unexpected action " + action);
                var prior = archive;
                archive = Data.Text(Data.Get(marker, "archives"), "1920x1080");
                ExpectWorkspace(File.Exists(archive) && Data.Text(args, "token") == "shared" &&
                    Data.Number(marker, "frames") == 1443 && new MarkerArchive(archive).Choices.Any(c => c.Tracks.Length == 2),
                    "the shared apply receives a live two-track marker archive " + Data.Serialize(args));
                var results = ids.SelectMany(id => new[] {
                    Data.Map("id", id, "kind", "video", "message", "已放入 V5，仅视频"),
                    Data.Map("id", id, "kind", "fusion", "message", "已铺满 V6，1441 帧")
                }).ToArray();
                if (pause && !Data.Bool(args, "confirmRateMismatch"))
                    return Task.FromResult(Data.Map("needsConfirmation", true, "completed", 1, "results", results.Take(2).ToArray(),
                        "rateMismatch", Data.Map("name", "43", "path", Path.Combine(input, "43.mp4"), "sourceFps", 30, "timelineFps", 25)));
                if (pause) ExpectWorkspace(prior == archive, "resume reuses the prepared marker file");
                return Task.FromResult(Data.Map("results", results, "message", "已完成 5 集素材上轨和 AI 标记。"));
            };
            using (var dialog = CreateVideoOverlayDialog(submit, 120)) {
                dialog.Show(this);
                Func<string, Control> find = name => dialog.Controls.Find(name, true).Single();
                Func<string, SoftButton> button = text => Descendants(dialog).OfType<SoftButton>().Single(b => b.Text == text);
                var preview = (SoftButton)find("OverlayPreview");
                var apply = (SoftButton)find("OverlayApply");
                var grid = (DataGridView)find("OverlayGrid");
                var status = find("OverlayStatus");
                var joint = (SoftCheckBox)find("OverlayWithMarker");
                find("OverlayDirectory").Text = input;
                button("匹配目录").PerformClick();
                for (int i = 0; i < 150 && !preview.Enabled; i++) await Task.Delay(20);
                joint.Checked = true;
                preview.PerformClick();
                ExpectWorkspace(!apply.Enabled && calls.Count == 0 && status.Text.Contains("请先"), "missing template blocks preview locally");
                var automatic = (SoftCheckBox)find("OverlayAutoRefresh");
                automatic.Checked = true;
                ExpectWorkspace(!automatic.Checked && calls.Count == 0 && status.Text.Contains("请先"),
                    "missing marker template also stops automatic mode before any preview");
                button("AI 标记").PerformClick();
                var source = (ComboBox)find("OverlayTemplateSource");
                source.SelectedItem = Timelines.Single(t => t.Id == "标记模板");
                var titles = (ComboBox)find("OverlayTemplateTitle");
                for (int i = 0; i < 150 && !titles.Enabled; i++) await Task.Delay(20);
                titles.SelectedIndex = 0;
                button("视频／图片").PerformClick();
                preview.PerformClick();
                ExpectWorkspace(apply.Enabled && grid.Rows.Count == 5 &&
                    Convert.ToString(grid.Rows[0].Cells[3].Value) == "视频 V5\nAI 标记 V6（新建）", "joint track numbers " + status.Text);
                SaveWorkspaceWindow("21-联动预览", dialog);
                apply.PerformClick();
                for (int i = 0; i < 250 && !preview.Enabled; i++) await Task.Delay(20);
                ExpectWorkspace(calls.SequenceEqual(new[] { "fusion_overlay_sources", "video_overlay_preview",
                    "fusion_overlay_sources", "video_overlay_apply" }) && !apply.Enabled && archive != null && !File.Exists(archive),
                    "no separate marker sweep, token consumed and archive cleaned up " + String.Join(",", calls) + " " + status.Text);
                ExpectWorkspace(grid.Rows.Cast<DataGridViewRow>().All(r => r.Cells[4].ToolTipText.Contains("\nAI 标记：已铺满")) &&
                    Timelines.Where(t => t.Checked).All(t => t.Result.Contains("V5") && t.Result.Contains("V6")) &&
                    !Backend.IsRunning, "combined results shown on both grids, no editor process " + status.Text);
                SaveWorkspaceWindow("22-联动结果", dialog);
                dialog.Size = dialog.MinimumSize;
                await Task.Delay(50);
                SaveWorkspaceWindow("23-联动最小窗口", dialog);
                pause = true;
                foreach (bool accept in new[] { true, false }) {
                    int start = calls.Count;
                    preview.PerformClick();
                    using (var choose = new Timer { Interval = 25 }) {
                        choose.Tick += (sender, args) => {
                            var rate = Application.OpenForms.Cast<Form>().FirstOrDefault(f => f.Text == "素材上轨 · 帧率确认");
                            if (rate == null) return;
                            choose.Stop();
                            Descendants(rate).OfType<SoftButton>().Single(b => b.Text ==
                                (accept ? "确认并继续上轨" : "取消剩余上轨")).PerformClick();
                        };
                        choose.Start();
                        apply.PerformClick();
                        for (int i = 0; i < 250 && !preview.Enabled; i++) await Task.Delay(20);
                        ExpectWorkspace(!choose.Enabled && preview.Enabled && !apply.Enabled && !File.Exists(archive) &&
                            calls.Skip(start).SequenceEqual(new[] { "video_overlay_preview", "fusion_overlay_sources",
                                "video_overlay_apply", accept ? "video_overlay_apply" : "video_overlay_cancel" }),
                            "confirmation keeps its assets and does not repeat preview " + status.Text);
                        ExpectWorkspace(grid.Rows[0].Cells[4].ToolTipText.Contains("已铺满") &&
                            (accept ? grid.Rows[1].Cells[4].ToolTipText.Contains("已铺满") : grid.Rows[1].Cells[4].ToolTipText == "未处理"),
                            "confirm or cancel presents partial results " + status.Text);
                    }
                }
                int beforeAuto = calls.Count;
                automatic.Checked = true;
                await AwaitOverlay(() => !automatic.Checked && preview.Enabled, "joint automatic overlay completes");
                ExpectWorkspace(calls.Skip(beforeAuto).SequenceEqual(new[] { "video_overlay_preview", "fusion_overlay_sources",
                    "video_overlay_apply", "video_overlay_apply" }) && !apply.Enabled && !File.Exists(archive) &&
                    grid.Rows.Cast<DataGridViewRow>().All(r => r.Cells[4].ToolTipText.Contains("已铺满")),
                    "automatic joint overlay resumes a rate mismatch with the same assets, then releases them " + status.Text);
                preview.PerformClick();
                joint.Checked = false;
                ExpectWorkspace(!apply.Enabled && String.IsNullOrEmpty(grid.Rows[0].Cells[3].ToolTipText), "options invalidate joint plan");
                dialog.Close();
            }
        }

        async Task AwaitOverlay(Func<bool> done, string reason) {
            for (int i = 0; i < 250 && !done(); i++) await Task.Delay(20);
            ExpectWorkspace(done(), reason);
        }

        async Task ExerciseOverlayRefresh() {
            string[] ids = { "21", "22", "23", "24" };
            string root = Directory.CreateDirectory(Path.Combine(Settings.Folder, "下载中")).FullName;
            Func<string,string> path = id => Path.Combine(root, id + ".mp4");
            var movie = OverlayMovieFixture();
            foreach (var id in ids.Take(2)) File.WriteAllBytes(path(id), movie);
            File.WriteAllBytes(path("23.part"), movie);
            File.WriteAllText(path("24"), "");
            var truncated=(byte[])movie.Clone();
            truncated[27]=127;
            ExpectWorkspace(OverlayDownloadBatch.HasMovieData(new MemoryStream(movie))&&
                !OverlayDownloadBatch.HasMovieData(new MemoryStream(truncated))&&
                !OverlayDownloadBatch.HasMovieData(new MemoryStream(movie,0,24)),"missing or truncated media rejected without reading the payload");
            var data = WorkspaceExample("downloads");
            Data.Obj(data)["timelines"] = ids.Select((id,i) => Data.Map("id",id,"name",id,"index",i+1,"tracks",1,"folder","Master")).ToArray();
            ApplySnapshot(data);
            foreach (var t in Timelines) t.Checked = true;
            BuildTimelineRows();
            var calls = new List<string>();
            string test = "ok";
            TaskCompletionSource<bool> gate = null;
            Func<string,string,object,Task<object>> submit = async (action,project,args) => {
                ExpectWorkspace(project=="downloads","auto overlay bound to the selected project");
                calls.Add(action);
                if (action=="video_overlay_preview") {
                    var maps = Data.Items(Data.Get(args,"mappings"));
                    ExpectWorkspace(maps.Length==4 && maps.All(m=>Data.Text(m,"path")==path(Data.Text(m,"id"))),
                        "one intended path per timeline");
                    if (gate!=null) await gate.Task;
                    if (test=="blocked") throw new InvalidOperationException("模拟锁定轨道");
                    if (test=="changed") File.AppendAllText(path("24"),"changed during preview");
                    var rows=ids.Select(id=>Data.Map("id",id,"track",3,"kind","video","duration",123)).ToArray();
                    return Data.Map("token","ready","rows",test=="short"?rows.Take(3).ToArray():rows,"folder","Master / 视频");
                }
                ExpectWorkspace(Data.Text(args,"token")=="ready","the current plan is consumed");
                if(action=="video_overlay_cancel")return Data.Map("completed",0);
                ExpectWorkspace(action=="video_overlay_apply","unexpected command "+action);
                if (test=="error") throw new InvalidOperationException("模拟写入中断");
                if (test=="rate"&&!Data.Bool(args,"confirmRateMismatch"))
                    return Data.Map("needsConfirmation",true,"results",new object[0],"rateMismatch",
                        Data.Map("name","21","path",path("21"),"sourceFps",24,"timelineFps",25));
                return Data.Map("message","已完成 4 集视频上轨","results",
                    ids.Select(id=>Data.Map("id",id,"kind","video","message","已放入 V3")).ToArray());
            };
            using (var dialog=CreateVideoOverlayDialog(submit,130)) {
                dialog.Show(this);
                Func<string,Control> find=name=>dialog.Controls.Find(name,true).Single();
                var refresh=(SoftButton)find("OverlayRefresh");
                var auto=(SoftCheckBox)find("OverlayAutoRefresh");
                var preview=(SoftButton)find("OverlayPreview");
                var apply=(SoftButton)find("OverlayApply");
                var status=find("OverlayStatus");
                var grid=(DataGridView)find("OverlayGrid");
                var image=(SoftCheckBox)find("OverlayImage");
                var video=(SoftCheckBox)find("OverlayVideo");
                var directory=find("OverlayDirectory");
                ExpectWorkspace(!auto.Checked&&!auto.Enabled&&!refresh.Enabled,"no automatic work without a folder");
                directory.Text=root;
                refresh.PerformClick();
                await AwaitOverlay(()=>refresh.Enabled,"manual refresh returns");
                ExpectWorkspace(!preview.Enabled&&status.Text.Contains("2 / 4")&&grid.Rows[2].Cells[4].ToolTipText.Contains("未匹配")&&
                    grid.Rows[3].Cells[4].ToolTipText.Contains("为空"),"partial names and empty files are not ready");
                File.Move(path("23.part"),path("23"));
                File.WriteAllBytes(path("24"),movie);
                File.WriteAllText(path("24")+".aria2","sidecar");
                refresh.PerformClick();
                await AwaitOverlay(()=>refresh.Enabled&&status.Text.Contains("3 / 4"),"refresh sees new video but not a preallocated active download");
                ExpectWorkspace(calls.Count==0,"manual refresh never calls Resolve");
                auto.Checked=true;
                await AwaitOverlay(()=>refresh.Enabled&&status.Text.Contains("自动刷新中"),"start automatically refreshing");
                ExpectWorkspace(!apply.Enabled&&!preview.Enabled&&!directory.Enabled&&auto.Enabled,"cancel remains accessible while waiting");
                SaveWorkspaceWindow("24-等待视频",dialog);
                dialog.Size=dialog.MinimumSize;
                await Task.Delay(50);
                ExpectWorkspace(auto.Parent.ClientRectangle.Contains(auto.Bounds)&&refresh.Parent.ClientRectangle.Contains(refresh.Bounds)&&
                    !auto.Bounds.IntersectsWith(refresh.Bounds)&&auto.Width>=auto.GetPreferredSize(Size.Empty).Width,
                    "automatic refresh fully fits the minimum window");
                SaveWorkspaceWindow("25-等待视频最小窗口",dialog);
                using(var writer=new FileStream(path("24"),FileMode.Append,FileAccess.Write,FileShare.ReadWrite)) {
                    File.Delete(path("24")+".aria2");
                    await AwaitOverlay(()=>grid.Rows[3].Cells[4].ToolTipText.Contains("写入"),"wait for writer to release file");
                    await Task.Delay(310);
                    ExpectWorkspace(calls.Count==0,"no preview while write handle is open");
                }
                File.WriteAllBytes(path("24"),truncated);
                await AwaitOverlay(()=>grid.Rows[3].Cells[4].ToolTipText.Contains("结构不完整"),"stalled incomplete MP4 is not ready");
                File.WriteAllBytes(path("24"),movie);
                await AwaitOverlay(()=>status.Text.Contains("确认下载完成")&&refresh.Enabled,"first stable sample");
                File.AppendAllText(path("24"),"one more chunk");
                refresh.PerformClick();
                await AwaitOverlay(()=>refresh.Enabled,"manual refresh while armed");
                ExpectWorkspace(calls.Count==0,"growing file resets stability, manual clicks cannot bypass it");
                await AwaitOverlay(()=>!auto.Checked&&status.Text.Contains("已完成 4 集"),"auto apply after all downloads settle");
                await Task.Delay(350);
                ExpectWorkspace(calls.SequenceEqual(new[]{"video_overlay_preview","video_overlay_apply"})&&!apply.Enabled&&
                    grid.Rows.Cast<DataGridViewRow>().All(r=>r.Cells[4].ToolTipText.Contains("已放入")),"single preview, single write, results retained");
                SaveWorkspaceWindow("26-自动上轨完成",dialog);
                calls.Clear();
                image.Checked=true;
                await AwaitOverlay(()=>refresh.Enabled,"image requested");
                auto.Checked=true;
                await Task.Delay(340);
                auto.Checked=false;
                await AwaitOverlay(()=>image.Enabled,"cancel while missing pictures");
                ExpectWorkspace(calls.Count==0,"missing required pictures block auto apply");
                video.Checked=false;
                ExpectWorkspace(!auto.Enabled,"auto mode is scoped to video batches");
                image.Checked=false;video.Checked=true;
                await AwaitOverlay(()=>preview.Enabled,"restore complete video batch");
                auto.Checked=true;
                await AwaitOverlay(()=>refresh.Enabled&&status.Text.Contains("确认下载完成"),"arm cancellation test");
                auto.Checked=false;
                await Task.Delay(310);
                ExpectWorkspace(calls.Count==0,"cancelled wait never executes");
                gate=new TaskCompletionSource<bool>();
                auto.Checked=true;
                await AwaitOverlay(()=>calls.Count==1,"read-only preview in progress");
                ExpectWorkspace(auto.Enabled,"automatic preview can still be cancelled");
                auto.Checked=false;
                gate.SetResult(true);gate=null;
                await AwaitOverlay(()=>refresh.Enabled,"preview cancellation finished");
                ExpectWorkspace(calls.SequenceEqual(new[]{"video_overlay_preview","video_overlay_cancel"})&&!apply.Enabled,"no late apply after cancellation");
                foreach(var scenario in new[]{"blocked","short","changed","error","rate"}) {
                    test=scenario;calls.Clear();
                    auto.Checked=true;
                    await AwaitOverlay(()=>!auto.Checked&&refresh.Enabled,"one-shot completion for "+scenario);
                    await Task.Delay(180);
                    int writes=scenario=="error"?1:scenario=="rate"?2:0;
                    ExpectWorkspace(calls.Count(a=>a=="video_overlay_preview")==1&&calls.Count(a=>a=="video_overlay_apply")==writes&&
                        !apply.Enabled&&(scenario!="changed"||calls.Last()=="video_overlay_cancel"),"no repeat or stale write "+scenario+" "+status.Text);
                }
                calls.Clear();
                auto.Checked=true;
                dialog.Close();
                await Task.Delay(320);
                ExpectWorkspace(calls.Count==0&&!Backend.IsRunning,"closing stops the timer and discards in-flight scans");
            }
        }

        async Task ExerciseToolSearch() {
            using (var finder = new ToolFinder(this, tools)) {
                finder.Show(this);
                await Task.Delay(40);
                var query = (TextBox)finder.Controls.Find("ToolQuery", true).Single();
                var matches = (DataGridView)finder.Controls.Find("ToolResults", true).Single();
                var open = (SoftButton)finder.Controls.Find("OpenTool", true).Single();
                query.Text = "不存在的功能xyz";
                ExpectWorkspace(matches.RowCount == 0 && !open.Enabled && finder.Destination == null, "no hidden default action");
                query.Text = "批量";
                ExpectWorkspace(matches.RowCount >= 3 && matches.CurrentRow.Index == 0 && open.Enabled, "live results");
                WorkspaceMessage(query.Handle, 0x100, (IntPtr)Keys.Down, IntPtr.Zero);
                ExpectWorkspace(matches.CurrentRow.Index == 1, "arrow key from search box");
                SaveWorkspaceWindow("03-查找工具", finder);
                finder.CancelButton.PerformClick();
                ExpectWorkspace(finder.Destination == null && currentResolveView == "时间线", "cancel leaves page and operation unchanged");
                finder.Close();
            }
            Exception modalFailure = null;
            BeginInvoke(new Action(() => {
                var finder = Application.OpenForms.OfType<ToolFinder>().SingleOrDefault();
                if (finder == null) return;
                try {
                    var query = (TextBox)finder.Controls.Find("ToolQuery", true).Single();
                    query.Text = "文件夹同步";
                    var key = Message.Create(query.Handle, 0x100, (IntPtr)Keys.Enter, IntPtr.Zero);
                    query.PreProcessMessage(ref key);
                } catch (Exception error) { modalFailure = error; }
                finally { if (finder.Visible) finder.Close(); }
            }));
            WorkspaceKey(Keys.Control | Keys.K);
            if (modalFailure != null) throw modalFailure;
            ExpectWorkspace(currentResolveView == "文件夹同步" && !busy && !Backend.IsRunning, "Ctrl+K and Enter only navigate");
            WorkspaceKey(Keys.Control | Keys.F);
            ExpectWorkspace(!Search.Focused, "timeline shortcut scoped to timeline page");
        }

        async Task ExerciseSyncBinding() {
            var initial = WorkspaceExample("A");
            var selected = syncTarget.Items[1];
            var xj = xjTargetBinCombo.Items[1];
            syncTarget.SelectedIndex = 1;
            string source = Directory.CreateDirectory(Path.Combine(Settings.Folder, "source")).FullName;
            SetSyncSources(new[] { source });
            ApplySnapshot(initial);
            ExpectWorkspace(Object.ReferenceEquals(syncTarget.SelectedItem, selected) &&
                Object.ReferenceEquals(xj, xjTargetBinCombo.Items[1]), "stable selections without combo rebinding");
            ApplySnapshot(WorkspaceExample("A", false));
            ExpectWorkspace(syncTarget.SelectedIndex < 0 && !syncStart.Enabled && syncMessage.Text.Contains("不可用"),
                "no silent fallback to root when the chosen folder disappears");
            ApplySnapshot(initial);
            ExpectWorkspace(syncTarget.SelectedIndex == 1 && syncStart.Enabled, "original target can return");

            syncTarget.DroppedDown = true;
            ApplySnapshot(WorkspaceExample("A", false));
            ExpectWorkspace(syncTarget.DroppedDown && syncTarget.Items.Count == 2 && !syncStart.Enabled,
                "folder refresh deferred during open drop-down");
            syncTarget.DroppedDown = false;
            await Task.Delay(30);
            ExpectWorkspace(syncTarget.Items.Count == 1 && syncTarget.SelectedIndex < 0, "apply latest list on close");
            ApplySnapshot(initial);
            var request = CurrentSyncRequest();
            var args = await Task.Run(() => request.ValidateAndBuild());
            ExpectWorkspace(Data.Text(args, "targetId") == "A-extra" && Data.Text(args, "source") == source,
                "frozen request contains captured target and normalized source");

            Preferences.Projects["A"] = Data.Map("other", "keep");
            request.Save(Preferences);
            ExpectWorkspace(Data.Text(Settings.Load().Project("A"), "other") == "keep", "preserves unrelated project settings");
            syncInterval.Value = 99;
            using (new FileStream(Settings.FilePath, FileMode.Open, FileAccess.Read, FileShare.None)) {
                bool refused = false;
                try { CurrentSyncRequest().Save(Preferences); } catch (IOException) { refused = true; }
                ExpectWorkspace(refused && Data.Number(Preferences.Project("A"), "syncInterval") == 5, "rollback on locked settings");
            }
            var checking = StartSync(false);
            ExpectWorkspace(checkingSources != null && !syncStart.Enabled && syncStop.Enabled, "disk check is non-blocking");
            await StopSync();
            await checking;
            ExpectWorkspace(checkingSources == null && !Backend.IsRunning && syncStart.Enabled, "cancel drops a late disk check");
            SetSyncSources(new[] { Path.Combine(source, "missing") });
            await StartSync(true);
            ExpectWorkspace(statusLabel.Text.Contains("不存在") && !Backend.IsRunning && syncStart.Enabled,
                "missing source never submitted");
            SetSyncSources(new[] { source });
            syncSourceTargets[SyncSources.Key(source)] = "missing-target";
            await StartSync(true);
            ExpectWorkspace(statusLabel.Text.Contains("不可用") && !Backend.IsRunning, "independent target validated");

            syncSourceTargets.Clear();
            ApplySnapshot(WorkspaceExample("A", true, true));
            var result = await RunCommand("sync_stop", Data.Map(), false,
                () => Task.FromResult(WorkspaceExample("B", true, true)));
            ExpectWorkspace(result == null && syncTargetId == "A-extra" && syncSources[0] == Path.Combine(Settings.Folder, "A")
                && refreshQueued, "foreign sync acknowledgement never overwrites the current session");
            busy = true;
            ApplySnapshot(initial);
            busy = false;
            ExpectWorkspace(syncRefresh.Enabled && syncBrowse.Enabled && syncTarget.Enabled, "release direct busy state");
            var task = StartSync(true);
            ApplySnapshot(WorkspaceExample("B"));
            await task;
            ExpectWorkspace(!Backend.IsRunning && syncSources.Count == 0 && Timelines.All(t => !t.Checked),
                "project switch during disk check invalidates the request");
            Preferences.Projects["damaged"] = Data.Map("syncTarget", "damaged-extra", "syncSource", source,
                "syncMappings", new[] { Data.Map("source", "bad\0path", "targetId", "damaged-extra") });
            ApplySnapshot(WorkspaceExample("damaged"));
            ExpectWorkspace(syncSources.Count == 0 && !syncStart.Enabled && syncMessage.Text.Contains("不可用"),
                "invalid saved paths cannot inherit previous inputs");
            var ambiguous = WorkspaceExample("duplicates");
            Data.Obj(ambiguous)["folders"] = new[] { Data.Map("id", "", "path", "No id"),
                Data.Map("id", "same", "path", "One"), Data.Map("id", "same", "path", "Two") };
            ApplySnapshot(ambiguous);
            ExpectWorkspace(syncTarget.Items.Count == 0 && !syncStart.Enabled, "unaddressable bins unavailable");
            var broken = WorkspaceExample("bad");
            Data.Obj(broken)["timelines"] = new[] { Data.Map("id", "t"), Data.Map("id", "t") };
            bool rejected = false;
            try { ApplySnapshot(broken); } catch (InvalidOperationException) { rejected = true; }
            ExpectWorkspace(rejected && CurrentId == "duplicates" && Timelines.Count == 18,
                "malformed snapshot rejected before replacing live data");
            ApplySnapshot(initial);
            SetStatus("");
            SetSyncSources(new[] { @"D:\示例素材\今日录制", @"D:\示例素材\对白录音" });
            UpdateSyncControls();
            SaveWorkspaceWindow("04-文件夹同步");
        }

        async Task ExerciseCommandLifetime() {
            SelectResolveView("时间线");
            var response = new TaskCompletionSource<object>();
            var pending = RunCommand("test-only", Data.Map(), false, () => response.Task);
            ExpectWorkspace(busy && progress.Visible && progress.Style == ProgressBarStyle.Marquee && !dismissStatus.Visible,
                "unknown total does not imply a zero percent result");
            ReportProgress(Data.Map("index", 1, "total", 4, "message", "检查中"));
            ExpectWorkspace(progress.Value == 25 && progress.Style == ProgressBarStyle.Continuous, "determinate progress");
            int submissions = 0;
            await RunCommand("test-only", Data.Map(), false, () => { submissions++; return response.Task; });
            response.SetResult(Data.Map("message", "完成"));
            await pending;
            ExpectWorkspace(submissions == 0 && !busy && !progress.Visible && dismissStatus.Visible, "single flight and cleanup");
            var post = (Action<object>)typeof(ResolveBackend).GetField("Progress",
                BindingFlags.NonPublic | BindingFlags.Instance).GetValue(Backend);
            await RunCommand("rename", Data.Map("ids", new[] { "timeline-1" }), false, () => {
                post(Data.Map("timelineId", "timeline-1", "index", 1, "total", 1, "message", "旧进度"));
                return Task.FromResult(Data.Map("message", "处理完成", "results", new[] {
                    Data.Map("id", "timeline-1", "message", "成功") }));
            });
            await Task.Delay(30);
            ExpectWorkspace(statusLabel.Text == "处理完成" && Timelines[0].Result == "成功" && !progress.Visible,
                "queued progress cannot overwrite completion");
            await RunCommand("copy", Data.Map("ids", new[] { "timeline-1" }), false, () => {
                ApplySnapshot(WorkspaceExample("B"));
                return Task.FromResult(Data.Map("message", "跳转时完成"));
            });
            ExpectWorkspace(!busy && Timelines[0].Result == "" && taskHistory.Read("B").Length == 0 &&
                Data.Text(taskHistory.Read("A")[0], "state") == "结果待核对", "result kept in original project");
            ApplySnapshot(WorkspaceExample("A"));
        }

        async Task ExerciseHistory() {
            var qc = await RunCommand("timeline_qc", Data.Map("ids", new[] { "timeline-1" }), false,
                () => Task.FromResult(Data.Map("message", "检查完成", "timelines", new[] { Data.Map("id", "timeline-1") })));
            ExpectWorkspace(qc != null, "quality check recorded");
            using (var history = CreateTaskHistoryDialog()) {
                var grid = (DataGridView)history.Controls.Find("TaskHistoryRows", true).Single();
                var review = (SoftButton)history.Controls.Find("TaskHistoryReview", true).Single();
                var refresh = (SoftButton)history.Controls.Find("TaskHistoryRefresh", true).Single();
                history.Show(this);
                for (int n = 0; n < 80 && grid.RowCount == 0; n++) await Task.Delay(10);
                ExpectWorkspace(grid.RowCount == 3 && review.Enabled, "review visible for QC with captured ids");
                grid.CurrentCell = grid[0, 1];
                ExpectWorkspace(!review.Enabled, "review unavailable for ordinary operations");
                grid.CurrentCell = grid[0, 2];
                refresh.PerformClick();
                for (int n = 0; n < 80 && !refresh.Enabled; n++) await Task.Delay(10);
                ExpectWorkspace(grid.CurrentRow != null && grid.CurrentRow.Index == 2 && !review.Enabled, "retain history selection");
                grid.CurrentCell = grid[0, 0];
                ExpectWorkspace(review.Enabled, "review updates immediately");
                refresh.PerformClick();
                ApplySnapshot(WorkspaceExample("B"));
                await Task.Delay(30);
                ExpectWorkspace(grid.RowCount == 0 && !review.Enabled && !refresh.Enabled, "no stale results after a switch");
                history.Close();
            }

            string path = Path.Combine(Settings.Folder, "locked-history.json");
            File.WriteAllText(path, Data.Serialize(Data.Map("schema", 1, "tasks", Enumerable.Range(1, 100)
                .Select(i => Data.Map("id", "row-" + i, "projectId", "A", "state", "已返回")).ToArray())));
            var historyFile = new TaskHistory(path);
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                ExpectWorkspace(historyFile.Begin("copy", "A", "A", Data.Map()) == null, "locked history rejected");
                ExpectWorkspace(Data.Text(historyFile.Read("A").Last(), "id") == "row-100", "no eviction on failed append");
            }
            var id = historyFile.Begin("copy", "A", "A", Data.Map());
            historyFile.Finish(id, Data.Map("message", "完成"), null);
            var saved = new TaskHistory(path).Read("A");
            ExpectWorkspace(saved.Length == 100 && Data.Text(saved.Last(), "id") == "row-99"
                && saved.All(r => Data.Text(r, "state") == "已返回"), "no phantom running task after recovery");
            ApplySnapshot(WorkspaceExample("A"));
        }

        async Task ExerciseDisplayMove() {
            var original = Bounds;
            var first = Screen.FromControl(this);
            var second = Screen.AllScreens.FirstOrDefault(screen => screen.DeviceName != first.DeviceName);
            if (second == null) {
                Console.WriteLine("SKIP second display is unavailable");
                return;
            }
            SetStatus("");
            Navigate("达芬奇");
            SelectResolveView("时间线");
            var area = second.WorkingArea;
            Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + (area.Height - Height) / 2);
            await Task.Delay(120);
            Console.WriteLine("MOVE " + first.WorkingArea + " -> " + area + " window " + Bounds);
            ExpectWorkspace(Screen.FromControl(this).DeviceName == second.DeviceName && area.Contains(Bounds),
                "window fits the second display");
            if (ClientSize.Width < UI.Px(this, 1060))
                ExpectWorkspace(slimNavigation, "compact navigation on narrow display");
            if (ClientSize.Width >= UI.Px(this, 804))
                ExpectWorkspace(!workspace.Controls.OfType<ViewportThumb>().Any(c => c.Visible && c.Width > c.Height),
                    "no horizontal workspace scrolling on portrait display");
            var delivery = Controls.Find("OpenDelivery", true).Single();
            var overlay = Controls.Find("OpenVideoOverlay", true).Single();
            ExpectWorkspace(delivery.Visible && delivery.Width >= UI.Px(this, 104) &&
                delivery.Parent.ClientRectangle.Contains(delivery.Bounds) && delivery.Top == overlay.Top,
                "timeline primary command fits on the same line");
            CheckSidebarHints();
            SaveWorkspaceWindow("13-副屏时间线");
            using (var dialog = CreateManagementDialogForDisplay()) {
                dialog.Show(this);
                await Task.Delay(60);
                ExpectWorkspace(area.Contains(dialog.Bounds) && dialog.Visible, "dialog fits the second work area");
                SaveWorkspaceWindow("14-副屏弹窗", dialog);
                dialog.Close();
            }
#if RECORDING
            Navigate("录屏");
            captureFolder.Text = @"D:\示例素材\录屏";
            await Task.Delay(60);
            ExpectWorkspace(captureMode.Width >= UI.Px(this, 105) && captureBitrate.Width >= UI.Px(this, 105),
                "recording controls remain readable on the second display");
            SaveWorkspaceWindow("15-副屏录屏");
#endif
            Location = original.Location;
            await Task.Delay(120);
            ExpectWorkspace(first.WorkingArea.Contains(Bounds) && Size == original.Size,
                "original size restored after returning to primary display");
#if RECORDING
            if (ClientSize.Width >= UI.Px(this, 1100))
                ExpectWorkspace(capturePreview.PointToScreen(Point.Empty).X > captureBitrate.PointToScreen(Point.Empty).X,
                    "side-by-side recording restored after a display change");
#endif
        }

        Form CreateManagementDialogForDisplay() {
            SetChecked(0, true);
            return CreateManagementDialog();
        }

        async Task ExerciseDesktopLayout() {
            SetStatus("");
            Navigate("首页");
            int otherTheme = 16;
            foreach (var palette in Palette.All) {
                CurrentPalette = palette;
                ApplyTheme();
                ExpectWorkspace(BackColor == palette.Background && resolveCard.Palette == palette &&
                    navigation.Values.All(b => b.Palette == palette) && TimelineGrid.BackgroundColor == palette.Surface,
                    palette.Name + " applied to pages, rail, cards and grid");
                if (palette.Name == "曜石黑") SaveWorkspaceWindow("11-暗色工作台");
                else if (palette.Name != "浅樱粉") SaveWorkspaceWindow(otherTheme++ + "-" + palette.Name);
            }
            CurrentPalette = Palette.Find("浅樱粉");
            ApplyTheme();
            Size = MinimumSize;
            await Task.Delay(40);
            SetStatus("检查已完成。\r\n第二行显示处理数量。\r\n第三行显示复核提示。");
            ExpectWorkspace(shell.RowStyles[2].Height == UI.Px(this, 82) &&
                statusLabel.Height >= statusLabel.Font.Height * 3 && statusDetails.Visible, "three-line status");
            foreach (var module in modules) {
                Navigate(module.Name);
                await Task.Delay(12);
                ExpectWorkspace(pages[module.Name].Size == content.ClientSize, module.Name + " fits workspace");
                ExpectWorkspace(navigation[module.Name].Bottom <= navigationRail.ClientSize.Height, module.Name + " in navigation");
                var clipped = Descendants(pages[module.Name]).Where(c => c.Visible && c is SoftButton &&
                    (c.Height < c.Font.Height || c.Width < UI.Px(this, 24))).ToList();
                ExpectWorkspace(clipped.Count == 0, module.Name + " collapsed buttons " +
                    String.Join(",", clipped.Select(b => b.Text + " " + b.Size)));
                var labels = Descendants(pages[module.Name]).OfType<Label>().Where(c => c.Visible && c.Text.Length > 0 &&
                    (c.Height < c.Font.Height || c.Width < UI.Px(this, 10) || !c.Parent.ClientRectangle.Contains(c.Bounds))).ToList();
                ExpectWorkspace(labels.Count == 0, module.Name + " clipped labels " +
                    String.Join(",", labels.Select(c => c.Text + " " + c.Bounds + " in " + c.Parent.ClientSize)));
            }
            var note = Controls.Find("SettingsNote", true).Single();
            ExpectWorkspace(note.Bottom <= note.Parent.Height && note.Height - note.Padding.Vertical >= note.Font.Height * 2,
                "settings instructions fit");
            dismissStatus.PerformClick();
            ExpectWorkspace(shell.RowStyles[2].Height == 0 && statusLabel.Text == "", "reclaim footer space");
            SaveWorkspaceWindow("09-设置");
            Navigate("文件工具");
            SaveWorkspaceWindow("07-文件工具");
            Navigate("剪映");
            SaveWorkspaceWindow("06-剪映");
            Navigate("窗口管理");
            SaveWorkspaceWindow("08-窗口管理");
            Navigate("达芬奇");
            SelectResolveView("星酱联动");
            SaveWorkspaceWindow("10-星酱联动");
            for (int round = 0; round < 3; round++) {
                Navigate("设置");
                Navigate("首页");
                Navigate("达芬奇");
                SelectResolveView("时间线");
            }
            ExpectWorkspace(pages.Count(pair => pair.Value.Visible) == 1 &&
                resolvePages.Count(pair => pair.Value.Visible) == 1 && !content.Animating, "rapid navigation settles");

#if RECORDING
            Navigate("录屏");
            captureFolder.Text = @"D:\示例素材\录屏";
            SaveWorkspaceWindow("05-录屏");
            await CheckAccentButtons();
            ExpectWorkspace(!capturePreviewTimer.Enabled && capture == null, "test mode never starts screen capture");
            captureAudioMode.SelectedIndex = 1;
            ExpectWorkspace(recordingAppRow.Visible && !recordingSystemRow.Visible && !captureStart.Enabled,
                "application audio requires explicit source");
            captureAudioMode.SelectedIndex = 0;
            ExpectWorkspace(recordingSystemRow.Visible && !recordingAppRow.Visible, "system and application audio are exclusive");
            captureMode.SelectedIndex = 2;
            ExpectWorkspace(!captureStart.Enabled && captureRegion.Enabled, "require an area before recording");
            captureMode.SelectedIndex = 0;
            captureFolder.Clear();
            ExpectWorkspace(!captureStart.Enabled, "no start without destination");
            captureFolder.Text = @"D:\示例素材\录屏";
            ExpectWorkspace(captureStart.Enabled && captureTarget.SelectedIndex >= 0, "valid screen and output are ready");
            File.WriteAllText(CapturePreferencesPath, Data.Serialize(Data.Map(
                "systemEnabled", true, "outputDevice", "speaker", "micEnabled", true, "inputDevice", "desk-mic")));
            LoadCapturePreferences();
            capturePreviewToggle.Checked = false;
            var pending = Data.Parse(File.ReadAllText(CapturePreferencesPath));
            ExpectWorkspace(!captureStart.Enabled && Data.Text(pending, "outputDevice") == "speaker" &&
                Data.Text(pending, "inputDevice") == "desk-mic", "early saves keep pending device ids");
            await StartCapture();
            ExpectWorkspace(capture == null && captureStatus.Text.Contains("播放设备"), "hotkey cannot use a missing speaker");
            var speakers = new[] { Data.Map("name", "音箱", "id", "speaker") };
            var mics = new[] { Data.Map("name", "麦克风", "id", "desk-mic") };
            ApplyCaptureDevices(speakers, new object[0]);
            ExpectWorkspace(!captureStart.Enabled && captureSystem.SelectedIndex == 2 &&
                captureStatus.Text.Contains("麦克风"), "reconnect only matching devices");
            captureSystem.SelectedIndex = 0;
            ApplyCaptureDevices(speakers, mics);
            ExpectWorkspace(captureStart.Enabled && captureSystem.SelectedIndex == 0 &&
                captureMic.SelectedIndex == 2, "manual choice survives refresh as the microphone reconnects");
            ApplyCaptureDevices(speakers, new object[0]);
            ExpectWorkspace(!captureStart.Enabled && CaptureDeviceId(captureMic, captureMics) == "desk-mic",
                "removed microphone is never silently replaced");
            captureSystem.SelectedIndex = 1;
            captureMic.SelectedIndex = 0;
            capturePreviewToggle.Checked = true;
            ExpectWorkspace(captureStart.Enabled, "explicit override clears missing device warning");
            foreach (var item in new Control[] { captureRefresh, captureRegion, captureWake, captureRefreshAudio, captureStart, captureStop })
                ExpectWorkspace(item.Height >= UI.Px(this, 34), item.Text + " retains height");
            SetStatus("示例任务已完成。\n可继续使用录屏。\n本页只演示布局。");
            MinimumSize = new Size(UI.Px(this, 960), UI.Px(this, 516));
            Size = MinimumSize;
            await Task.Delay(50);
            var settingsViewport = Controls.Find("RecordingSettings", true).Single();
            var track = settingsViewport.Controls.OfType<ViewportThumb>().Single(c => c.Visible && c.Height > c.Width);
            int y = captureMic.PointToScreen(Point.Empty).Y;
            WorkspaceMessage(track.Handle, 0x201, (IntPtr)1, (IntPtr)(((track.Height - 2) << 16) | 2));
            WorkspaceMessage(track.Handle, 0x202, IntPtr.Zero, (IntPtr)(((track.Height - 2) << 16) | 2));
            ExpectWorkspace(captureMic.PointToScreen(Point.Empty).Y < y, "clicking inside thin scroll gutter pages the settings");
            captureFolder.Focus();
            await Task.Delay(20);
            ExpectWorkspace(settingsViewport.RectangleToScreen(settingsViewport.ClientRectangle)
                .Contains(captureFolder.PointToScreen(Point.Empty)), "keyboard focus recovers scrolled input");
            ExpectWorkspace(!workspace.Controls.OfType<ViewportThumb>().Any(c => c.Visible), "no nested outer scrollbar");
            var stop = PointToClient(captureStop.PointToScreen(new Point(captureStop.Width - 1, captureStop.Height - 1)));
            ExpectWorkspace(slimNavigation && stop.X < ClientSize.Width && stop.Y < shell.GetRowHeights()[0] +
                shell.GetRowHeights()[1], "stop remains reachable on a short screen");
            CheckSidebarHints();
            SaveWorkspaceWindow("12-小屏录屏");
            Navigate("设置");
            ExpectWorkspace(workspace.Controls.OfType<ViewportThumb>().Any(c => c.Visible), "short window content scrolls");
            var autoDetect = Descendants(pages["设置"]).OfType<SoftButton>().Single(b => b.Text == "自动检测");
            autoDetect.Focus();
            await Task.Delay(20);
            ExpectWorkspace(content.Top < 0, "tab navigation reveals the settings below the fold");
            Navigate("首页");
            ExpectWorkspace(content.Top == 0, "changing pages resets scroll");
#endif
            ExpectWorkspace(!Backend.IsRunning && !busy, "remains offline");
            WindowState = FormWindowState.Minimized;
            await Task.Delay(40);
            ExpectWorkspace(WindowState == FormWindowState.Minimized && Visible && ShowInTaskbar,
                "minimized window stays on taskbar");
            Restore();
            await Task.Delay(40);
            ExpectWorkspace(WindowState == FormWindowState.Normal && Visible, "restore from taskbar");
            var original = Size;
            string lastPage = currentPage;
            Close();
            await Task.Delay(40);
            ExpectWorkspace(!Visible && !IsDisposed && timer.Enabled, "close keeps background services alive");
            Restore();
            await Task.Delay(40);
            ExpectWorkspace(Visible && Size == original && currentPage == lastPage, "tray restore keeps size and page");
        }
    }
}
