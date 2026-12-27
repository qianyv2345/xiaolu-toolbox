using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class ScriptOverlayForm {
        internal int ToolbarBreakpoint { get { return OneRowWidth; } }

        internal void SimulateSizing(bool begin) {
            var message = Message.Create(Handle, begin ? WmEnterSizeMove : WmExitSizeMove, IntPtr.Zero, IntPtr.Zero);
            WndProc(ref message);
        }

        internal void CheckUnavailable(bool noTimeline = false) {
            ShowTrackUnavailable(noTimeline);
            if (!currentStatus.Native || currentStatus.State != ScriptWatchState.Idle ||
                !currentStatus.Message.Contains(noTimeline ? "时间线" : "连接") ||
                !sourceHint.Contains(noTimeline ? "无时间线" : "未连接") ||
                currentStatus.Message.Contains("正在") || bodyPanel.AccessibleName != currentStatus.Message ||
                usingOcr || sourceTimer.Enabled || hotkeyAvailable)
                throw new InvalidOperationException("Unexpected offline state " + currentStatus.Message + " / " + sourceHint);
        }
    }

    internal static class ScriptOverlayLayoutSpec {
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr window, int msg, IntPtr wParam, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr window, IntPtr dc, int flags);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out RoundedComboPopup.Rect rect);
        const TextFormatFlags LabelFlags = TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix;
        static string shots, stage;
        static int captures;

        static void Require(bool ok, string reason) {
            if (!ok) throw new InvalidOperationException(stage + " / " + reason);
        }

        static IEnumerable<Control> VisibleChildren(Control parent) {
            foreach (Control item in parent.Controls) if (item.Visible) {
                yield return item;
                foreach (Control child in VisibleChildren(item)) yield return child;
            }
        }

        static void Capture(IntPtr window, string name) {
            RoundedComboPopup.Rect r;
            Require(GetWindowRect(window, out r), "cannot query " + name);
            var bounds = Rectangle.FromLTRB(r.left, r.top, r.right, r.bottom);
            Require(bounds.Width > 0 && bounds.Height > 0, "empty window " + bounds);
            using (var bitmap = new Bitmap(bounds.Width, bounds.Height)) {
                using (var g = Graphics.FromImage(bitmap)) {
                    var dc = g.GetHdc();
                    // PW_RENDERFULLCONTENT can return the previous composited frame after a mode change.
                    try { Require(PrintWindow(window, dc, 0), "PrintWindow failed"); }
                    finally { g.ReleaseHdc(dc); }
                }
                if (shots != null) bitmap.Save(Path.Combine(shots, name + ".png"), ImageFormat.Png);
                captures++;
            }
            Require(Screen.FromRectangle(bounds).WorkingArea.Contains(bounds), name + " off screen " + bounds);
        }

        static Size Measure(Control owner, string label, Font font, TextFormatFlags flags) {
            // NoPadding is only respected by the overload with a device context.
            using (var g = owner.CreateGraphics()) return TextRenderer.MeasureText(g, label, font, Size.Empty, flags);
        }

        // Match the spaces reserved for the icon slot, gap and padding by SoftButton.OnPaint.
        static void CheckButton(SoftButton button) {
            string label = button.Text;
            bool icon = !String.IsNullOrEmpty(button.Icon);
            Require(label.Length > 0 || (icon && !String.IsNullOrWhiteSpace(button.AccessibleName)),
                    "unlabelled action " + button.Bounds);
            float scale = UI.ScaleFor(button);
            var text = Measure(button, label, button.Font,
                icon ? LabelFlags | TextFormatFlags.NoPadding : LabelFlags);
            int width = text.Width + 2 * (int)Math.Round(6 * scale), height = text.Height;
            if (icon) {
                int slot = (int)Math.Round(18 * scale);
                using (var font = ModernUI.CreateIconFont(button.Font.Size + 1)) {
                    var glyph = Measure(button, button.Icon, font, LabelFlags | TextFormatFlags.NoPadding);
                    Require(glyph.Width <= slot, button.AccessibleName + " icon width " + glyph.Width + " exceeds " + slot);
                    height = Math.Max(height, glyph.Height);
                }
                width = slot + 2 * UI.Px(button, 4);
                if (label.Length > 0) width += (int)Math.Round(5 * scale) + text.Width;
            }
            Require(width <= button.Width && height <= button.Height,
                (label.Length > 0 ? label : button.AccessibleName) + " " + button.Size + " needs " + new Size(width, height));
        }

        static void Check(Form window, string name) {
            stage = name;
            Application.DoEvents();
            window.Refresh();
            Require(window.Visible && !window.TopMost, "unexpected visibility or topmost");
            Capture(window.Handle, name);
            foreach (var item in VisibleChildren(window)) {
                var parent = item.Parent;
                Require(parent.ClientRectangle.Contains(item.Bounds),
                    item.GetType().Name + " " + item.Bounds + " clipped by " + parent.ClientSize);
                // The empty search field intentionally has a clickable placeholder over the editor.
                var input = parent as RoundedInputFrame;
                if (input == null || input.Input.Text.Length != 0)
                    foreach (Control other in parent.Controls) if (other != item && other.Visible)
                        Require(!item.Bounds.IntersectsWith(other.Bounds), "overlapping controls " + item.Bounds + " and " + other.Bounds);
                if (item is SoftButton) CheckButton((SoftButton)item);
                var box = item as SoftComboBox;
                if (box != null) {
                    var text = Measure(box, box.Text, box.Font, LabelFlags | TextFormatFlags.NoPadding);
                    int free = box.Width - UI.Px(box, 6) - UI.Px(box, 22);
                    Require(free >= text.Width && box.Height >= text.Height,
                            "episode " + box.Text + " needs " + text + " in " + new Size(free, box.Height));
                }
                if (item is TextBox || item.Dock == DockStyle.Fill)
                    Require(item.Height >= item.Font.Height, "no room for content in " + item.Bounds);
            }
            var hud = window as ScriptOverlayForm;
            if (hud == null) return;
            Require(hud.VisibleTopBarControlCountForTest == (hud.FocusMode ? 2 : 9), "missing toolbar controls");
            foreach (Control panel in hud.Controls) foreach (Control item in panel.Controls)
                if (item.IsHandleCreated) Require(IsWindowVisible(item.Handle) == item.Visible, "stale native control " + item.Text);
        }

        static SoftComboBox OpenEpisodes(Form window, string name) {
            stage = name;
            var box = VisibleChildren(window).OfType<SoftComboBox>().Single();
            try {
                box.DroppedDown = true;
                Application.DoEvents();
                var info = new RoundedComboPopup.ComboInfo();
                info.size = Marshal.SizeOf(info);
                Require(box.DroppedDown && RoundedComboPopup.GetComboBoxInfo(box.Handle, ref info), "episode list not open");
                Require(box.ItemHeight >= box.Font.Height && box.Items.Count > 2, "episode list clipped or missing");
                Capture(info.list, name);
            } finally { box.DroppedDown = false; }
            return box;
        }

        static ScriptDocument Sample() {
            var doc = new ScriptDocument();
            doc.Episodes.AddRange(new[] { "第1集", "第2集", "第123集" });
            foreach (var episode in doc.Episodes) {
                doc.Lines.Add(new ScriptLine { Ep = episode, LineIndex = doc.Lines.Count, Speaker = "小鹿",
                    Zh = "车站就在前面，过了这座桥就到了。", En = "The station is just across the bridge." });
                doc.Lines.Add(new ScriptLine { Ep = episode, LineIndex = doc.Lines.Count, Speaker = "阿明",
                    Zh = "那我们还有时间等她。", En = "Then we still have time to wait for her." });
            }
            return doc;
        }

        static Size CheckPreview(ScriptOverlayForm hud) {
            hud.TogglePreviewWindow();
            var preview = hud.PreviewWindow;
            Check(preview, "preview-default");
            var area = Screen.FromControl(preview).WorkingArea;
            if (area.Width >= UI.Px(preview, 500) && area.Height >= UI.Px(preview, 660))
                Require(preview.Width > preview.MinimumSize.Width && preview.Height > preview.MinimumSize.Height,
                        "minimum overwrote preview default " + preview.Size);
            preview.Size = preview.MinimumSize;
            var dropdown = OpenEpisodes(hud, "overlay-episodes");
            dropdown.SelectedItem = "第1集";
            Require(preview.SelectedEpisodeForTest == "第1集", "preview did not follow episode");
            Check(preview, "preview-minimum");
            OpenEpisodes(preview, "preview-episodes");
            var search = VisibleChildren(preview).OfType<TextBox>().Single();
            search.Text = "车站";
            Require(preview.FilteredCountForTest == 1, "search did not filter the sample");
            Require(VisibleChildren(preview).OfType<SoftButton>().Any(b => b.AccessibleName == "清空搜索"),
                    "no accessible clear action");
            hud.Location = area.Location;
            int width = hud.MinimumSize.Width;
            foreach (var theme in Palette.All) {
                hud.Style(theme);
                hud.Width = Math.Min(width, area.Width);
                width += UI.Px(hud, 80);
                Check(preview, "preview-search-" + theme.Name);
                hud.CheckUnavailable();
                Check(hud, "overlay-theme-" + theme.Name);
            }
            search.Text = "";
            preview.SetShowEnglish(false);
            preview.SetOnlyUnmatched(true);
            Check(preview, "preview-filter");
            preview.SetOnlyUnmatched(false);
            preview.SetShowEnglish(true);
            dropdown.SelectedItem = "第123集";
            Check(hud, "overlay-episode-123");
            var saved = new Size(Math.Min(area.Width, preview.Width + UI.Px(preview, 45)),
                                 Math.Min(area.Height, preview.Height + UI.Px(preview, 60)));
            preview.Size = saved;
            hud.TogglePreviewWindow();
            Require(!hud.PreviewVisible, "cannot hide preview");
            return saved;
        }

        static void CheckHorizontalResize(ScriptOverlayForm hud) {
            hud.Location = Screen.PrimaryScreen.WorkingArea.Location;
            int edge = hud.ToolbarBreakpoint;
            if (edge >= Screen.PrimaryScreen.WorkingArea.Width) return;
            int singleHeight = 0;
            hud.SimulateSizing(true);
            try {
                foreach (int width in new[] { edge + 1, edge - 1, edge }) {
                    hud.Width = width;
                    Check(hud, "overlay-resize-" + width);
                    if (width > edge) singleHeight = hud.Height;
                    var buttons = VisibleChildren(hud).OfType<SoftButton>().ToList();
                    bool oneRow = buttons.Max(b => b.Top) < buttons.Min(b => b.Bottom);
                    Require(oneRow == (width >= edge), "unexpected wrapping during horizontal resize");
                }
            } finally { hud.SimulateSizing(false); }
            Require(hud.Height == singleHeight, "stale second row after drag");
        }

        static void ShowLine(ScriptOverlayForm hud, ScriptLine line) {
            hud.ApplyMonitorStatus(new ScriptOcrStatus { State = ScriptWatchState.Matched, ManualAnchor = true,
                Match = new ScriptMatchResult { Line = line, Mode = ScriptMatchMode.EnglishWithZh, Score = 100 } });
        }

        static int CheckModes(ScriptOverlayForm hud) {
            hud.Location = Screen.PrimaryScreen.WorkingArea.Location;
            hud.Width = hud.MinimumSize.Width;
            hud.CheckUnavailable();
            Check(hud, "overlay-minimum");
            var compact = hud.Size;
            hud.SetClickThrough(true);
            Check(hud, "overlay-click-through");
            hud.RecoverOnScreen(Screen.PrimaryScreen);
            Require(!hud.ClickThrough, "recover left mouse pass-through active");
            hud.Location = Screen.PrimaryScreen.WorkingArea.Location;
            hud.CheckUnavailable(true);
            Check(hud, "overlay-no-timeline");
            hud.CheckUnavailable();
            var line = hud.Document.Lines.Last();
            var body = hud.Controls.Cast<Control>().Single(c => c.Dock == DockStyle.Fill);
            ShowLine(hud, line);
            Check(hud, "overlay-translation");
            Require(hud.TranslationVisible && hud.Height > compact.Height, "no space for translation");
            Require(body.AccessibleName == line.Speaker && body.AccessibleDescription.Contains(line.Zh) &&
                    !body.AccessibleDescription.Contains(line.En), "unexpected translation text");
            int translated = hud.Height;
            hud.SetBilingualMode(true);
            Check(hud, "overlay-bilingual");
            Require(hud.BilingualDisplay && hud.Height > translated && body.AccessibleDescription.Contains(line.En),
                    "second language did not appear");
            hud.SetFontSizeMode(2);
            var normal = hud.Size;
            hud.SetFocusMode(true);
            hud.Width = hud.MinimumSize.Width;
            hud.SetFontSizeMode(2);
            var focus = hud.Size;
            Require(focus.Width < normal.Width, "focus mode cannot shrink");
            for (int i = 0; i < 3; i++) {
                hud.SetFocusMode(false);
                Check(hud, "overlay-normal-" + i);
                Require(hud.Size == normal, "normal bounds drifted from " + normal + " to " + hud.Size);
                hud.SetFocusMode(true);
                Check(hud, "overlay-focus-" + i);
                Require(hud.Size == focus, "focus bounds drifted from " + focus + " to " + hud.Size);
            }
            ShowLine(hud, new ScriptLine { Ep = line.Ep, LineIndex = line.LineIndex, Speaker = line.Speaker,
                Zh = String.Concat(Enumerable.Repeat(line.Zh, 35)), En = "End of the line." });
            Check(hud, "overlay-long-top");
            var scrollbar = VisibleChildren(body).Single(c => c.AccessibleRole == AccessibleRole.ScrollBar);
            // Send WM_MOUSEWHEEL directly to the isolated panel, independent of mouse focus.
            SendMessage(body.Handle, 0x020A, (IntPtr)(-12000 << 16), IntPtr.Zero);
            Check(hud, "overlay-long-bottom");
            hud.CheckUnavailable();
            Check(hud, "overlay-focus-idle");
            Require(!scrollbar.Visible, "scrollbar remained after clearing the line");
            hud.SetFocusMode(false);
            hud.SetBilingualMode(false);
            hud.SetFontSizeMode(0);
            hud.CheckUnavailable();
            Require(hud.Height <= compact.Height, "translation left empty space");
            hud.Width = Math.Min(UI.Px(hud, 820), Screen.PrimaryScreen.WorkingArea.Width);
            hud.RecoverOnScreen(Screen.PrimaryScreen);
            hud.CheckUnavailable();
            Check(hud, "overlay-wide");
            return focus.Width;
        }

        static ScriptOverlayForm Create(Settings prefs) {
            return new ScriptOverlayForm(prefs, Palette.Find("浅樱粉"), SystemIcons.Application,
                                         excludeCapture: false, restoreLastScript: false, offlineLayout: true);
        }

        static void Run() {
            using (var standard = Create(new Settings { ScriptPreviewTopMost = false })) {
                standard.ShowOverlay();
                standard.CheckUnavailable();
                Check(standard, "overlay-default");
                Require(standard.Width > standard.MinimumSize.Width, "minimum overwrote default width");
                standard.HideOverlay();

                standard.TogglePreviewWindow();
                var preview = standard.PreviewWindow;
                Check(preview, "preview-empty");
                var import = VisibleChildren(preview).OfType<SoftButton>().Single(b => b.Text == "导入剧本");
                Require(import.Primary && import.Enabled && !VisibleChildren(preview).OfType<TextBox>().Any(),
                    "empty preview must emphasize import and hide inactive filters");
                preview.Size = preview.MinimumSize;
                Check(preview, "preview-empty-minimum");
                standard.LoadParsedDocument(Sample(), "第1集", false);
                Check(preview, "preview-loaded-minimum");
                Require(!import.Visible && preview.FilteredCountForTest == 2, "viewer still empty after import");
                var search = VisibleChildren(preview).OfType<TextBox>().Single();
                search.Text = "车站";
                Require(preview.FilteredCountForTest == 1, "search lost after import");
                standard.ClearProjectScript();
                Check(preview, "preview-project-cleared");
                Require(import.Visible && search.TextLength == 0 && !search.Visible && preview.FilteredCountForTest == 0,
                    "previous project query survived the project change");
                standard.TogglePreviewWindow();
            }
            var prefs = new Settings { ScriptOverlayWinW = 628, ScriptOverlayWinH = 94, ScriptPreviewTopMost = false, SubtitleMode = 1 };
            int normalWidth, focusWidth;
            Size previewSize;
            using (var hud = Create(prefs)) {
                hud.ShowOverlay();
                hud.CheckUnavailable();
                Check(hud, "overlay-legacy-628");
                if (UI.ScaleFor(hud) <= 2 && Screen.PrimaryScreen.WorkingArea.Width >= 628)
                    Require(hud.Width == 628, "saved 628px width changed to " + hud.Width);
                hud.LoadParsedDocument(Sample(), "全部集数", false);
                previewSize = CheckPreview(hud);
                CheckHorizontalResize(hud);
                focusWidth = CheckModes(hud);
                normalWidth = hud.Width;
                hud.HideOverlay();
            }
            foreach (bool focus in new[] { false, true }) using (var restored = Create(Settings.Load())) {
                restored.ShowOverlay();
                restored.CheckUnavailable();
                string suffix = focus ? "-restored-focus" : "-restored";
                Check(restored, "overlay" + suffix);
                Require(restored.FocusMode == focus && restored.Width == (focus ? focusWidth : normalWidth),
                        "saved mode or physical width changed on restore");
                restored.SetFocusMode(!focus);
                Require(restored.Width == (focus ? normalWidth : focusWidth), "inactive mode lost its width");
                restored.TogglePreviewWindow();
                Check(restored.PreviewWindow, "preview" + suffix);
                Require(restored.PreviewWindow.Size == previewSize, "preview changed from " + previewSize + " to " + restored.PreviewWindow.Size);
                restored.TogglePreviewWindow();
                restored.HideOverlay();
            }
        }

        [STAThread]
        static int Main(string[] args) {
            Console.OutputEncoding = new System.Text.UTF8Encoding(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Settings.Folder = Path.Combine(args[0], "settings");
            Directory.CreateDirectory(Settings.Folder);
            Settings.FilePath = Path.Combine(Settings.Folder, "设置.json");
            if (args.Length > 2) Directory.CreateDirectory(shots = args[2]);
            string mode = args[1];
            // Each simulated ratio gets a fresh 96-DPI process. Both windows adjust
            // their fonts by the ratio of UI.ScaleFor to the actual GDI scale.
            float scale = mode.StartsWith("sim", StringComparison.Ordinal) ? Int32.Parse(mode.Substring(3)) / 100f : 1;
            if (scale != 1)
                typeof(UI).GetField("systemScale", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, scale);
            try {
                using (var g = Graphics.FromHwnd(IntPtr.Zero)) {
                    if (mode != "native") Require(g.DpiX == 96 && UI.ScaleFor(null) == scale, "unexpected test DPI");
                    Console.WriteLine("{0} GDI {1} DPI, UI scale {2}", mode, g.DpiX, UI.ScaleFor(null));
                }
                Run();
                Console.WriteLine("PASS {0}: {1} palettes, {2} PrintWindow captures", mode, Palette.All.Length, captures);
                return 0;
            } catch (Exception ex) {
                Console.Error.WriteLine(ex);
                return 1;
            }
        }
    }
}
