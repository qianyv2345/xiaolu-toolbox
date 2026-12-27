using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class ScriptOverlayForm {
        internal SoftComboBox AuditSelectorForSpec { get { return epCombo; } }
        internal RoundedTrayMenu AuditChoicesForSpec { get { return auditChoices; } }
    }

    // The only commands accepted by this fixture are a read and a simulated seek.
    // Never connect an editor, write the system clipboard or register a hotkey.
    internal sealed class SubtitleAuditWindowSpec : Form {
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr hwnd, IntPtr dc, uint flags);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RoundedComboPopup.Rect rect);
        [DllImport("user32.dll")] static extern int GetWindowRgn(IntPtr hwnd, IntPtr region);
        [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int left, int top, int right, int bottom);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("user32.dll")] static extern IntPtr SendMessageW(IntPtr hwnd, int message, IntPtr w, IntPtr l);
        static readonly string[] Script = { "Hello world.", "Yes.", "Yes.", "I like tea.", "Please stay here.", "Go now.", "Stop." };
        static readonly string[] Captions = { "Hello", "world!", "Yes.", "Yes.", "I lake tea.", "Go now.\u2028Stop.", "Extra." };
        readonly string output;
        int checks, reads, seeks, lastFrame, requestedTrack, copies, exit = 1;
        TaskCompletionSource<object> read, seek;
        string copied;
        bool current, failCopy;
        SubtitleAuditView view;
        RoundedGrid grid;

        SubtitleAuditWindowSpec(float factor, string output) {
            this.output = output;
            Font = new Font("Microsoft YaHei UI", 10 * factor);
            Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterScreen;
            Shown += async (s, e) => {
                try {
                    await ReviewFlow();
                    await RefreshAndErrors();
                    await StaleContext();
                    await Integration();
                    Console.WriteLine("SubtitleAuditWindowSpec PASS {0} checks at {1} DPI", checks, UI.ScaleFor(this) * 96);
                    exit = 0;
                } catch (Exception error) { Console.Error.WriteLine(error); }
                finally { Close(); }
            };
        }

        void Expect(bool ok, string label) {
            if (!ok) throw new InvalidOperationException(label);
            checks++;
        }

        static async Task Until(Func<bool> ok, string state) {
            for (int i = 0; i < 250; i++) {
                if (ok()) return;
                await Task.Delay(20);
            }
            throw new TimeoutException(state);
        }

        T Get<T>(string key) where T : Control {
            return (T)view.Controls.Find("Audit" + key, true).Single();
        }
        SoftButton Button(string name) { return Get<SoftButton>(name); }
        string Value(string name) { return Get<Control>(name).Text; }

        Task<object> Call(string action, string project, object args) {
            Expect(project == "mock" && Data.Text(args, "timelineId") == "timeline", "command keeps its original project and timeline");
            if (action == "subtitle_snapshot") {
                reads++;
                requestedTrack = Data.Number(args, "track", -1);
                read = new TaskCompletionSource<object>();
                return read.Task;
            }
            Expect(action == "subtitle_seek", "unexpected request " + action);
            seeks++;
            lastFrame = Data.Number(args, "frame");
            seek = new TaskCompletionSource<object>();
            return seek.Task;
        }

        static object Snapshot(string[] captions) {
            return Data.Map("projectId", "mock", "timelineId", "timeline", "track", 2,
                "cues", captions.Select((text, i) => Data.Map("id", "clip" + i, "text", text, "first", 50 * i,
                "last", 50 * i + 35, "tc", "01:00:" + (i * 2).ToString("00") + ":00",
                "endTc", "01:00:" + (i * 2 + 1).ToString("00") + ":10")).ToArray());
        }

        async Task Open(string[] script, int track = 0) {
            current = true;
            var lines = script.Select((s, i) => new ScriptLine { Ep = "第 12 集", En = s, LineIndex = i }).ToArray();
            var context = new SubtitleAuditContext(lines, "mock", "timeline", track, () => current, Call);
            view = new SubtitleAuditView(this, Palette.Find("浅樱粉"), context, text => {
                if (failCopy) throw new InvalidOperationException("剪贴板忙");
                copied = text;
                copies++;
            });
            int before = reads;
            grid = Get<RoundedGrid>("Results");
            view.Show(this);
            await Until(() => reads == before + 1, "first read");
            Expect(requestedTrack == track, "track request matches current choice");
            Expect(!Button("Seek").Enabled && !Button("Reload").Enabled && !Button("Copy").Enabled, "loading locks actions");
            Button("Reload").PerformClick();
            Expect(reads == before + 1, "one read while loading");
            Expect(grid.EmptyMessage.Contains("读取") && grid.Rows.Count == 0, "loading feedback");
        }

        async Task Complete(string[] captions) {
            read.SetResult(Snapshot(captions));
            await Until(() => Button("Reload").Enabled, "reading results");
        }

        async Task Save(string name) {
            if (output == null) return;
            await Task.Delay(60);
            view.Refresh();
            using (var image = new Bitmap(view.Width, view.Height))
            using (var g = Graphics.FromImage(image)) {
                var dc = g.GetHdc();
                try { Expect(PrintWindow(view.Handle, dc, 2), "capture " + name); }
                finally { g.ReleaseHdc(dc); }
                image.Save(Path.Combine(output, name + ".png"), ImageFormat.Png);
            }
        }

        void CheckBounds() {
            foreach (var key in new[] { "Reload", "Previous", "Next", "Filter", "Seek", "Copy", "Position", "Badge",
                "Summary", "Original", "Actual", "Notes", "State", "ScriptTitle", "CaptionTitle" }) {
                Control item = Get<Control>(key);
                Expect(item.Visible && view.RectangleToScreen(view.ClientRectangle).Contains(item.RectangleToScreen(item.ClientRectangle)),
                    key + " fits " + view.Size);
                if (item is SoftButton || item is Label) {
                    int text = TextRenderer.MeasureText(item.Text, item.Font, Size.Empty, TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine).Width;
                    Expect(text <= item.Width, key + " text fits " + item.Width + " needs " + text);
                }
            }
            var area = Screen.FromControl(view).WorkingArea;
            if (area.Width >= UI.Px(view, 800) && area.Height >= UI.Px(view, 500))
                Expect(view.Controls.OfType<TableLayoutPanel>().Any(), "no unnecessary full-window scrollbars");
            Expect(grid.Height >= grid.ColumnHeadersHeight + grid.RowTemplate.Height * 3 - UI.Px(view, 1),
                "three usable rows " + grid.Height + " at " + view.Size);
            var visible = grid.GetCellDisplayRectangle(0, grid.CurrentRow.Index, true);
            Expect(visible.Top >= grid.ColumnHeadersHeight && visible.Height >= grid.RowTemplate.Height - UI.Px(view, 1),
                "current row stays visible when resizing " + visible + " in " + grid.Size);
            Expect(grid.Columns["actual"].Width >= UI.Px(view, 165), "caption column remains legible");
            foreach (var key in new[] { "Original", "Actual", "Notes" }) {
                var editor = Get<TextBox>(key);
                Expect(editor.ReadOnly && editor.Height > editor.Font.Height * 3, "read-only details " + key);
            }
        }

        void ClickTime(int index) {
            var rect = grid.GetCellDisplayRectangle(0, index, true);
            Expect(rect.Width > 0 && rect.Height > 0, "visible timecode");
            var arg = (IntPtr)(((rect.Top + rect.Height / 2) << 16) | (rect.Left + rect.Width / 2));
            SendMessageW(grid.Handle, 0x201, (IntPtr)1, arg);
            SendMessageW(grid.Handle, 0x202, IntPtr.Zero, arg);
        }

        async Task ReviewFlow() {
            await Open(Script);
            await Save("01-读取字幕");
            await Complete(Captions);
            Expect(Value("Summary").Contains("ST2") && Value("Summary").Contains("7 条字幕") &&
                Value("Badge").Contains("3 条待复核"), "resolved track and review count");
            Expect(grid.Rows.Count == 8 && (string)grid[2, 0].Value == "第 1 句 · 1/2", "split position");
            Expect(grid["type", 4].InheritedStyle.Font.Bold && !grid["type", 0].InheritedStyle.Font.Bold &&
                !grid["actual", 4].InheritedStyle.Font.Bold, "only review results have extra weight");
            Expect(Value("Original") == Script[0] && Value("Actual").StartsWith("Hello"), "selected script and actual");
            Expect(!Button("Previous").Enabled && Button("Next").Enabled, "initial navigation");
            ClickTime(1);
            Expect(seeks == 1 && lastFrame == 50, "clicked second segment's exact frame");
            Button("Seek").PerformClick();
            Button("Reload").PerformClick();
            ClickTime(1);
            Expect(seeks == 1 && reads == 1, "pending seek blocks repeated seeks and reloads");
            seek.SetResult(null);
            await Until(() => Button("Seek").Enabled, "seek completed");
            Expect(Value("State").Contains("01:00:02:00"), "seek confirmation");
            Button("Next").PerformClick();
            Expect(grid.CurrentRow.Index == 4 && Value("Notes").Contains("like → lake"), "next issue displays precise mismatch");
            Expect(!Button("Copy").Enabled && !Button("Previous").Enabled && seeks == 1, "navigation is read only");
            CheckBounds();
            await Save("02-错词");
            Button("Next").PerformClick();
            Expect(grid.CurrentRow.Index == 5 && Value("Actual").Contains("无对应字幕") &&
                !Value("Actual").Contains("Go now") && (string)grid["counts", 5].Value == "—", "missing line excludes adjacent caption");
            Expect(Value("Original") == Script[4] && Button("Seek").Text.Contains("邻近"), "missing original and explicit adjacent seek");
            var filter = Get<SoftCheckBox>("Filter");
            filter.Checked = true;
            Expect(grid.Rows.Count == 3 && grid.CurrentRow.Index == 1 && Value("Original") == Script[4], "filter preserves missing row");
            Button("Copy").PerformClick();
            Expect(copies == 1 && copied == Script[4], "copy only missing text");
            failCopy = true;
            Button("Copy").PerformClick();
            failCopy = false;
            Expect(Value("State").Contains("剪贴板忙") && Button("ErrorDetails").Visible, "clipboard error details");
            Button("Seek").PerformClick();
            Expect(lastFrame == 250 && seeks == 2, "adjacent seek frame");
            seek.SetResult(null);
            await Until(() => Value("State").Contains("邻近"), "adjacent seek feedback");
            filter.Checked = false;
            Expect(grid.CurrentRow.Index == 5, "unfilter keeps the same independent missing row");
            Button("Next").PerformClick();
            Expect(!Button("Next").Enabled && Value("Original").Contains("无对应剧本") && Value("Notes").Contains("多余字幕"), "last extra cue");
            Button("Previous").PerformClick();
            Expect(grid.CurrentRow.Index == 5, "previous issue skips matching cue");
            grid.CurrentCell = grid["actual", 6];
            Expect(Value("Original") == Script[5] + Environment.NewLine + Script[6] &&
                Value("Actual").Contains("每行 7 / 5") && Value("Notes").Contains("合并匹配"), "merged cue and true line counts");
            await Save("03-合并与换行");
            Button("Previous").PerformClick();
            var normal = view.Size;
            foreach (var p in Palette.All) {
                p.Apply(view);
                view.ApplyWindowTheme(p);
                Expect(grid.Tag == p && Get<TextBox>("Actual").BackColor == p.Surface, "open window palette " + p.Name);
                view.Size = normal;
                CheckBounds();
                await Save("04-完整-" + p.Name);
                view.Size = view.MinimumSize;
                await Task.Delay(20);
                CheckBounds();
                Expect(!grid.Columns["lengths"].Visible, "compact counts move to details");
                await Save("05-紧凑-" + p.Name);
            }
            filter.Checked = true;
            await Save("06-仅看待复核");
        }

        async Task RefreshAndErrors() {
            Button("Seek").PerformClick();
            seek.SetException(new InvalidOperationException("时间线已切换"));
            await Until(() => Value("State").Contains("定位失败"), "seek error");
            Expect(Button("Seek").Enabled && Button("Reload").Enabled, "seek recovers");
            Button("Reload").PerformClick();
            Expect(grid.Rows.Count == 0 && Value("Original") == "" && Value("Actual") == "", "clear stale details during reload");
            await Complete(new string[0]);
            Expect(grid.EmptyMessage.Contains("未找到") && !Button("Seek").Enabled && !Get<SoftCheckBox>("Filter").Checked, "empty track");
            Expect(!Get<TextBox>("Original").Visible && !Button("Seek").Visible && Button("Reload").Primary,
                "empty view presents only the next valid action");
            await Save("07-无字幕");
            Button("Reload").PerformClick();
            read.SetException(new InvalidOperationException("没有连接到达芬奇。" + new string('长', 180) + "\r\n请检查后重试。"));
            await Until(() => Button("Reload").Enabled, "read failed");
            Expect(Button("ErrorDetails").Visible && Value("State").Contains("没有连接"), "long error accessible");
            await Save("08-读取异常");
            string fullError = ReadDialog("核对详情", Button("ErrorDetails").PerformClick);
            Expect(fullError != null && fullError.Contains("请检查后重试。"), "long error opens with the final line intact");
            Button("Reload").PerformClick();
            var other = Snapshot(Captions);
            Data.Obj(other)["timelineId"] = "changed";
            read.SetResult(other);
            await Until(() => Button("Reload").Enabled, "foreign reply");
            Expect(grid.Rows.Count == 0 && Value("State").Contains("时间线已切换"), "discard mismatched response");
            Button("Reload").PerformClick();
            await Complete(Script);
            Expect(Value("Badge").Contains("无需复核") && !Get<SoftCheckBox>("Filter").Enabled &&
                !Button("Previous").Enabled && !Button("Next").Enabled && !Button("ErrorDetails").Visible, "clean retry");
            grid.CurrentCell = grid["actual", 4];
            Button("Reload").PerformClick();
            await Complete(Script);
            Expect(grid.CurrentRow.Index == 4, "successful reload keeps the same cue and script position");
            view.Close();
            await Open(new[] { "I really like tea." }, 2);
            await Complete(new[] { "I like tea!" });
            Button("Copy").PerformClick();
            Expect(copied == "really", "copy only omitted word");
            await Save("09-缺词");
            grid.Focus();
            int before = seeks;
            var enter = Message.Create(grid.Handle, 0x100, (IntPtr)Keys.Enter, IntPtr.Zero);
            if (!grid.PreProcessMessage(ref enter)) SendMessageW(grid.Handle, enter.Msg, enter.WParam, enter.LParam);
            Expect(seeks == before + 1 && lastFrame == 0, "Enter seeks the current row once");
            seek.SetResult(null);
            await Until(() => Button("Reload").Enabled, "keyboard seek");
            view.Close();
            string longText = String.Join(" ", Enumerable.Repeat("This sentence needs a second look.", 18));
            await Open(new[] { "Please call me tonight.", longText });
            await Complete(new[] { "Please", "call him tonight!", longText.Replace("second", "closer") });
            view.Size = view.MinimumSize;
            await Task.Delay(35);
            CheckBounds();
            Expect(Value("Notes").Contains("本句待复核") && Value("Notes").Contains("me → him") &&
                Value("Notes").Contains("call him tonight!") && !Value("Actual").Contains("call him tonight!"),
                "split issue shows related segment while actual remains current");
            Expect((string)grid["position", 1].Value == "第 1 句 · 2/2", "split issue keeps both segment positions");
            await Save("10-分段待复核");
            grid.CurrentCell = grid["actual", 2];
            var longOriginal = Get<ScrollingTextBox>("Original");
            Expect(longOriginal.ScrollLimit > 0 && longOriginal.Text == longText, "long script scrolls without truncation");
            longOriginal.ScrollToLine(longOriginal.ScrollLimit);
            Expect(longOriginal.FirstLine > 0, "long script scrolls to end");
            await Save("11-长句核对");
            view.Close();
            await Open(new[] { "I really like tea." }, 2);
            await Complete(new[] { "I like tea!" });
        }

        async Task StaleContext() {
            int before = copies;
            current = false;
            Button("Copy").PerformClick();
            Expect(view.IsDisposed && copies == before, "immediate stale copy guard");
            await Open(Script);
            await Complete(Captions);
            before = seeks;
            current = false;
            Button("Seek").PerformClick();
            Expect(view.IsDisposed && seeks == before, "immediate stale seek guard");
            await Open(Script);
            current = false;
            read.SetResult(Snapshot(Captions));
            await Until(() => view.IsDisposed, "ignore late read");
            await Open(Script);
            await Complete(Captions);
            Button("Seek").PerformClick();
            current = false;
            await Until(() => view.IsDisposed, "timer closes stale view");
            seek.SetException(new InvalidOperationException("delayed response"));
            await Task.Delay(50);
            Expect(view.IsDisposed, "late seek never reopens the window");
        }

        string ReadDialog(string title, Action show) {
            string text = null;
            BeginInvoke(new Action(() => {
                var dialog = Application.OpenForms.OfType<ThemedForm>().Single(f => f.Text == title);
                var body = dialog.Controls.OfType<TableLayoutPanel>().Single().Controls.OfType<RoundedTextArea>().Single();
                text = body.Editor.Text;
                dialog.Close();
            }));
            show();
            return text;
        }

        static IntPtr Popup(SoftComboBox box) {
            var info = new RoundedComboPopup.ComboInfo();
            info.size = Marshal.SizeOf(info);
            if (!RoundedComboPopup.GetComboBoxInfo(box.Handle, ref info)) throw new Exception("missing episode popup");
            return info.list;
        }

        // The native list and focus-mode menu each have a separate HWND.
        // Composite only the pixels inside the window region, at its real position.
        async Task SavePicker(Form host, IntPtr popup, string name) {
            if (output == null) return;
            await Task.Delay(60);
            RoundedComboPopup.Rect box;
            Expect(GetWindowRect(popup, out box), "popup bounds");
            var bounds = Rectangle.FromLTRB(box.left, box.top, box.right, box.bottom);
            Expect(Screen.FromRectangle(bounds).WorkingArea.Contains(bounds), "popup inside working area");
            var area = Rectangle.Union(host.Bounds, bounds);
            using (var screen = new Bitmap(area.Width, area.Height))
            using (var g = Graphics.FromImage(screen)) {
                g.Clear(host.BackColor);
                foreach (IntPtr handle in new[] { host.Handle, popup }) {
                    Rectangle rect = handle == popup ? bounds : host.Bounds;
                    rect.Offset(-area.Left, -area.Top);
                    using (var image = new Bitmap(rect.Width, rect.Height))
                    using (var render = Graphics.FromImage(image)) {
                        var dc = render.GetHdc();
                        try { Expect(PrintWindow(handle, dc, 0), "picker capture " + name); }
                        finally { render.ReleaseHdc(dc); }
                        var region = CreateRectRgn(0, 0, 0, 0);
                        try {
                            if (GetWindowRgn(handle, region) > 1) using (var clip = Region.FromHrgn(region)) {
                                clip.Translate(rect.X, rect.Y);
                                g.Clip = clip;
                            }
                            g.DrawImageUnscaled(image, rect.Location);
                            g.ResetClip();
                        } finally { DeleteObject(region); }
                    }
                }
                screen.Save(Path.Combine(output, name + ".png"), ImageFormat.Png);
            }
        }

        async Task CheckPicker(ScriptOverlayForm hud, ScriptDocument document, EpisodeScriptPreviewForm preview) {
            hud.LoadParsedDocument(document, "全部集数", false);
            hud.Activate();
            var selector = hud.AuditSelectorForSpec;
            hud.ReviewSelectedEpisode();
            await Until(() => selector.DroppedDown, "HUD opens the episode list");
            Expect(selector.PopupRounded && selector.PopupBorderless && hud.OwnedForms.Length == 0, "no cross-episode audit");
            await SavePicker(hud, Popup(selector), "12-悬浮窗核对选集");
            SendMessageW(selector.Handle, 0x100, (IntPtr)Keys.Escape, IntPtr.Zero);
            await Task.Delay(40);
            Expect(!selector.DroppedDown && hud.OwnedForms.Length == 0, "Escape cancels episode choice");
            selector.DroppedDown = true;
            SendMessageW(selector.Handle, 0x100, (IntPtr)Keys.Down, IntPtr.Zero);
            SendMessageW(selector.Handle, 0x100, (IntPtr)Keys.Enter, IntPtr.Zero);
            await Task.Delay(40);
            Expect(hud.OwnedForms.Length == 0, "subsequent ordinary episode change never triggers an audit");
            selector.SelectedIndex = 0;
            hud.ReviewSelectedEpisode();
            await Until(() => selector.DroppedDown, "reopen for keyboard choice");
            SendMessageW(selector.Handle, 0x100, (IntPtr)Keys.Down, IntPtr.Zero);
            SendMessageW(selector.Handle, 0x100, (IntPtr)Keys.Enter, IntPtr.Zero);
            await Until(() => hud.OwnedForms.OfType<SubtitleAuditView>().Any(), "keyboard choice opens a single audit");
            view = hud.OwnedForms.OfType<SubtitleAuditView>().Single();
            Expect(view.Text.Contains("第1集") && selector.SelectedIndex == 1, "keyboard chooses exactly one episode");
            view.Close();

            preview.Activate();
            preview.SyncEpisode("全部集数");
            preview.AuditEpisode(preview.SelectedEpisode);
            var choice = preview.EpisodeSelector;
            await Until(() => choice.DroppedDown, "preview opens its own episode list");
            var list = Popup(choice);
            await SavePicker(preview, list, "13-全集预览核对选集");
            int rowHeight = (int)SendMessageW(list, 0x01a1, IntPtr.Zero, IntPtr.Zero);
            var point = (IntPtr)(((rowHeight * 2 + rowHeight / 2) << 16) | UI.Px(choice, 30));
            SendMessageW(list, 0x200, IntPtr.Zero, point);
            SendMessageW(list, 0x201, (IntPtr)1, point);
            SendMessageW(list, 0x202, IntPtr.Zero, point);
            await Until(() => preview.OwnedForms.OfType<SubtitleAuditView>().Any(), "preview mouse choice opens an audit");
            view = preview.OwnedForms.OfType<SubtitleAuditView>().Single();
            Expect(view.Text.Contains("第2集") && preview.SelectedEpisode == "第2集" && selector.SelectedIndex == 1,
                "preview choice is independent of the HUD episode");
            view.Close();
            hud.Activate();
            selector.SelectedIndex = 0;
            hud.ReviewSelectedEpisode();
            await Until(() => selector.DroppedDown, "document switch during choice");
            hud.LoadParsedDocument(document, "全部集数", false);
            await Task.Delay(40);
            Expect(!selector.DroppedDown && hud.OwnedForms.Length == 0, "document refresh cancels the picker");
            hud.SetFocusMode(true);
            hud.ReviewSelectedEpisode();
            await Until(() => hud.AuditChoicesForSpec != null && hud.AuditChoicesForSpec.Visible, "focus mode menu");
            var menu = hud.AuditChoicesForSpec;
            Expect(menu.Items.Count == 2 && !selector.Visible, "focus mode lists only real episodes");
            await SavePicker(hud, menu.Handle, "14-专注模式核对选集");
            menu.Items[1].PerformClick();
            await Until(() => hud.OwnedForms.OfType<SubtitleAuditView>().Any(), "focus menu choice");
            view = hud.OwnedForms.OfType<SubtitleAuditView>().Single();
            Expect(view.Text.Contains("第2集") && hud.FocusMode, "focus mode survives episode choice");
            view.Close();
            hud.SetFocusMode(false);
        }

        async Task Integration() {
            // Manual-connect state rejects commands before opening any backend.
            // Exercise the actual HUD and independent preview entry points.
            var prefs = new Settings { ScriptPreviewTopMost = false };
            var document = new ScriptDocument();
            document.Episodes.AddRange(new[] { "第1集", "第2集" });
            document.Lines.Add(new ScriptLine { Ep = "第1集", En = "One." });
            document.Lines.Add(new ScriptLine { Ep = "第2集", En = "Two.", LineIndex = 1 });
            string project = "local-test", timeline = "first";
            using (var backend = new ResolveBackend(prefs) { ManualConnectPending = true })
            using (var hud = new ScriptOverlayForm(prefs, Palette.All[0], Icon, excludeCapture: false,
                restoreLastScript: false, offlineLayout: true)) {
                hud.AttachSubtitles(backend, () => project, () => timeline);
                hud.LoadParsedDocument(document, "第1集", false);
                hud.ShowOverlay();
                var open = hud.Controls.Cast<Control>().SelectMany(c => c.Controls.OfType<SoftButton>())
                    .Single(c => c.Text == "核对本集");
                open.PerformClick();
                view = hud.OwnedForms.OfType<SubtitleAuditView>().Single();
                await Until(() => Value("State").Contains("手动连接"), "manual connection feedback");
                Expect(!backend.IsRunning && !view.TopMost && view.Text.Contains("第1集"), "offline HUD owns this audit");
                open.PerformClick();
                Expect(hud.OwnedForms.OfType<SubtitleAuditView>().Single() == view, "reuse current window");
                timeline = "second";
                open.PerformClick();
                Expect(view.IsDisposed, "same-episode re-open rejects obsolete timeline synchronously");
                view = hud.OwnedForms.OfType<SubtitleAuditView>().Single();
                project = "other";
                open.PerformClick();
                Expect(view.IsDisposed, "same-episode re-open rejects obsolete project synchronously");
                view = hud.OwnedForms.OfType<SubtitleAuditView>().Single();
                prefs.SubtitleMode = 1;
                prefs.SubtitleTrack = 3;
                await Until(() => view.IsDisposed, "track change closes previous audit");
                var preview = hud.PreviewWindow;
                preview.ShowPreview();
                preview.SyncEpisode("全部集数");
                preview.AuditEpisode("第2集");
                view = preview.OwnedForms.OfType<SubtitleAuditView>().Single();
                Expect(view.Text.Contains("第2集") && view.EnsureCurrent(), "entry can audit one episode from all episodes");
                hud.Style(Palette.All[3]);
                Expect(view.WindowPalette == Palette.All[3] && Get<RoundedGrid>("Results").Tag == Palette.All[3],
                    "HUD theme reaches the open preview audit");
                preview.SyncEpisode("第1集");
                await Until(() => view.IsDisposed, "independent preview selection invalidates the audit");
                open.PerformClick();
                view = hud.OwnedForms.OfType<SubtitleAuditView>().Single();
                preview.SyncEpisode("第2集");
                Expect(view.EnsureCurrent(), "preview selection leaves HUD-initiated audit in place");
                hud.LoadParsedDocument(new ScriptDocument(), null, false);
                await Until(() => view.IsDisposed, "new document invalidates audit");
                Expect(ReadDialog("字幕文字核对", hud.ReviewSelectedEpisode).Contains("导入剧本"), "missing script guidance");
                hud.LoadParsedDocument(document, "全部集数", false);
                timeline = "";
                Expect(ReadDialog("字幕文字核对", hud.ReviewSelectedEpisode).Contains("打开要核对的时间线"), "missing timeline guidance");
                project = "";
                Expect(ReadDialog("字幕文字核对", hud.ReviewSelectedEpisode).Contains("连接达芬奇"), "missing connection guidance");
                project = "local-test";
                timeline = "test";
                await CheckPicker(hud, document, preview);
                Expect(!backend.IsRunning, "backend stayed offline");
            }
        }

        [STAThread]
        static int Main(string[] args) {
            Console.OutputEncoding = new System.Text.UTF8Encoding(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            Control.CheckForIllegalCrossThreadCalls = true;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Settings.Folder = Path.Combine(Path.GetDirectoryName(Application.ExecutablePath), "settings");
            Directory.CreateDirectory(Settings.Folder);
            Settings.FilePath = Path.Combine(Settings.Folder, "settings.json");
            string mode = args.Length == 0 ? "native" : args[0];
            float gdi;
            using (var dc = Graphics.FromHwnd(IntPtr.Zero)) gdi = dc.DpiX / 96f;
            float target = mode == "sim125" ? 1.25f : mode == "sim150" ? 1.5f : mode == "sim200" ? 2f : gdi;
            float factor = target / gdi;
            if (factor != 1f) typeof(UI).GetField("systemScale", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, target);
            using (var owner = new SubtitleAuditWindowSpec(factor, args.Length > 1 ? args[1] : null)) {
                Console.WriteLine("Selected {0}, actual {1}, GDI {2}, device {3}", target, UI.ScaleFor(owner), target / factor, owner.DeviceDpi);
                if (Math.Abs(UI.ScaleFor(owner) - target) > .01f) return 2;
                Application.Run(owner);
                return owner.exit;
            }
        }
    }
}
