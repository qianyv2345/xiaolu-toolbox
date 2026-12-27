using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal static class WindowManagerPageSpec {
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
                            await owner.CheckWindowManagerPage();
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
        internal async Task CheckWindowManagerPage() {
            int checks = 0;
            Action<bool, string> expect = (ok, label) => {
                if (!ok) throw new InvalidOperationException(label);
                checks++;
            };
            expect(testMode && !windowManager.Options.Enabled, "isolated manager starts disabled");
            Navigate("窗口管理");
            SetStatus("第一行状态\n第二行状态\n第三行状态");
            var normal = Size;
            Size = MinimumSize;
            await Task.Yield();
            var grid = (RoundedGrid)windowGrid;
            expect(!windowSwitch.Checked && grid.EmptyMessage.Contains("启用窗口管理"), "disabled empty state");
            expect(!windowHide.Enabled && !windowShow.Enabled && !windowUnpin.Enabled, "no batch commands without windows");
            expect(!windowOpacity.Enabled && !windowMove.Enabled && !windowSavePosition.Enabled && !windowNewRule.Enabled,
                "no selection commands without windows");
            expect(grid.Height >= grid.ColumnHeadersHeight + 4 * grid.RowTemplate.Height, "room for four rows and global status");

            Action<bool> checkHeader = enabled => {
                var a = windowSwitch.Bounds;
                var b = windowRunState.Bounds;
                var text = TextRenderer.MeasureText(windowRunState.Text, windowRunState.Font, Size.Empty,
                    TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                expect(windowSwitch.Checked == enabled && windowRunState.Text.StartsWith(enabled ? "运行中" : "已关闭"),
                    "switch and service status agree");
                expect(windowSwitch.Parent == windowRunState.Parent && b.Left - a.Right >= windowSwitch.Margin.Right &&
                    b.Width >= text.Width && b.Height >= text.Height && Math.Abs((a.Top + a.Bottom) - (b.Top + b.Bottom)) <= 2,
                    "aligned header, complete status at " + windowSwitch.Parent.Font.Size + " pt");
            };
            checkHeader(false);
            var font = windowSwitch.Parent.Font;
            foreach (float scale in new[] { 1.25f, 1.5f, 2f }) {
                using (var larger = new Font(font.FontFamily, font.Size * scale, font.Style)) {
                    try {
                        windowSwitch.Parent.Font = larger;
                        windowSwitch.Parent.PerformLayout();
                        checkHeader(false);
                    } finally { windowSwitch.Parent.Font = font; }
                }
            }

            using (var icon = SystemIcons.Application.ToBitmap()) {
                updatingWindows = true;
                try {
                    var fake = new WindowOptions { Enabled = true };
                    ApplyWindowStatus(fake, false, 0, "", "");
                    expect(grid.EmptyMessage.Contains("暂停"), "paused management guidance");
                    fake.KeysByAction[0] = 0;
                    ApplyWindowStatus(fake, true, 1, "", "");
                    expect(grid.EmptyMessage.Contains("全局快捷键") && windowShortcut.Text.Contains("未绑定"), "unbound foreground key");
                    fake.KeysByAction[0] = WindowChord.Default;
                    ApplyWindowStatus(fake, true, 0, "快捷键冲突", "快捷键冲突");
                    expect(!grid.EmptyMessage.Contains(WindowChord.Describe(WindowChord.Default)) && windowFeedback.Text == "快捷键冲突",
                        "do not suggest unavailable keys or repeat the same warning");
                    ApplyWindowStatus(fake, true, 1, "", "");
                    expect(grid.EmptyMessage.Contains(WindowChord.Describe(WindowChord.Default)), "ready state shows configured shortcut");
                    string title = "A & B " + new string('窗', 180);
                    string path = @"D:\模拟窗口 & 测试\示例程序.exe";
                    string warning = "快捷键冲突 & 详情 " + new string('警', 100);
                    string message = "上次操作 " + new string('长', 160);
                    string displays = String.Join("　", Enumerable.Repeat("显示器 1（主屏） 3840 × 2160　200%", 8));
                    for (int i = 0; i < 24; i++) {
                        var row = grid.Rows[grid.Rows.Add(icon, "示例程序", title + i, "显示器 1", "已置顶", "应用控制", "取消置顶", "定位")];
                        row.Cells["app"].ToolTipText = path;
                    }
                    grid.CurrentCell = grid.Rows[2].Cells["title"];
                    ApplyWindowStatus(fake, true, 3, warning, message);
                    windowDisplays.Text = displays;
                    ApplyWindowActions(false, true, true);
                    expect(!windowHide.Enabled && windowShow.Enabled && windowUnpin.Enabled, "restore remains available without hide targets");
                    expect(windowUnpin.Danger && windowUnpin.Left - windowShow.Right >= UI.Px(this, 16), "unpin is separated from restore");
                    ApplyWindowSelection(true, -1, false, 1);
                    expect(!windowOpacity.Enabled && windowOpacityLabel.Text == "应用控制" && !windowResetAlpha.Enabled && !windowMove.Enabled,
                        "app-controlled opacity and one display");
                    expect(windowSavePosition.Enabled && windowNewRule.Enabled, "valid selection enables rule actions");
                    expect(TextRenderer.MeasureText(windowOpacityLabel.Text, windowOpacityLabel.Font).Width <= windowOpacityLabel.Width &&
                        grid.Columns["alpha"].Width >= TextRenderer.MeasureText("应用控制", grid.Font).Width + UI.Px(grid, 10),
                        "application opacity fits both controls");
                    expect(!windowSelection.UseMnemonic && !windowFeedback.UseMnemonic && windowSelection.Text == title + 2, "literal long window title");
                    string details = WindowDetails();
                    expect(new[] { title + 2, path, warning, message, displays, WindowChord.Describe(WindowChord.Default) }
                        .All(value => details.Contains(value)), "details retain full title, path, messages, monitors and shortcut");

                    ApplyWindowActions(true, true, true);
                    ApplyWindowSelection(true, 67, true, 2);
                    expect(windowOpacity.Enabled && windowOpacity.Value == 67 && windowResetAlpha.Enabled && windowMove.Enabled,
                        "supported transparency and multiple displays");
                    foreach (var palette in Palette.All) {
                        CurrentPalette = palette;
                        ApplyTheme();
                        Size = MinimumSize;
                        await Task.Yield();
                        checkHeader(true);
                        var page = pages[currentPage];
                        var bounds = page.RectangleToScreen(page.ClientRectangle);
                        var controls = Descendants(page).Where(c => c.Visible &&
                            (c is SoftButton || c is TrackBar || c is SoftCheckBox || c is DataGridView || c is Label)).ToList();
                        var clipped = controls.Where(c => !c.Parent.ClientRectangle.Contains(c.Bounds) ||
                            !bounds.Contains(c.RectangleToScreen(c.ClientRectangle))).ToList();
                        expect(clipped.Count == 0, palette.Name + " minimum layout fits " + bounds + " " +
                            String.Join(", ", clipped.Select(c => c.GetType().Name + "/" + c.Name + " " +
                                c.Text.Substring(0, Math.Min(c.Text.Length, 24)) + " " + c.Bounds + " inside " +
                                c.Parent.ClientRectangle + " at " + c.RectangleToScreen(c.ClientRectangle))));
                        expect(windowShortcut.Width >= TextRenderer.MeasureText(windowShortcut.Text, windowShortcut.Font).Width &&
                            windowShortcut.Text.StartsWith("置顶快捷键"), palette.Name + " foreground shortcut remains legible");
                        // These are initial WinForms bounds. Control.Scale uses midpoint-to-even:
                        // at 175%, the standard 38px design height becomes 66.5 -> 66.
                        int buttonHeight = (int)Math.Round(38 * UI.ScaleFor(this), MidpointRounding.ToEven);
                        var tooSmall = controls.OfType<SoftButton>().Where(b =>
                            b.Width < TextRenderer.MeasureText(b.Text, b.Font).Width + UI.Px(b, 12) || b.Height < buttonHeight);
                        expect(!tooSmall.Any(), palette.Name + " button labels and hit areas: " + String.Join(", ", tooSmall.Select(b =>
                            b.Text + " " + b.Size + " needs " + (TextRenderer.MeasureText(b.Text, b.Font).Width + UI.Px(b, 12)) +
                            "x" + buttonHeight)));
                        expect(!grid.Controls.OfType<HScrollBar>().Any(bar => bar.Visible), palette.Name + " grid fits without horizontal scrolling");
                        grid.FirstDisplayedScrollingRowIndex = 12;
                        grid.Refresh();
                        Size = normal;
                        await Task.Yield();
                        checkHeader(true);
                    }
                    var minimum = MinimumSize;
                    MinimumSize = new Size(UI.Px(this, 823), minimum.Height);
                    Size = MinimumSize;
                    await Task.Yield();
                    expect(windowShortcut.Text == WindowChord.Describe(WindowChord.Default) &&
                        windowShortcut.Width >= TextRenderer.MeasureText(windowShortcut.Text, windowShortcut.Font).Width,
                        "portrait shortcut keeps the whole key combination");
                    MinimumSize = minimum;
                    Size = normal;
                    await Task.Yield();
                    expect(windowShortcut.Text.StartsWith("置顶快捷键"), "shortcut caption restores on a wider display");
                    using (var dialog = CreateWindowUnpinDialog(24)) {
                        expect(dialog.AcceptButton == dialog.CancelButton && !((SoftButton)dialog.AcceptButton).Danger, "safe unpin default");
                        dialog.Shown += (s, e) => dialog.BeginInvoke((Action)(() => dialog.AcceptButton.PerformClick()));
                        expect(dialog.ShowDialog(this) == DialogResult.Cancel, "default action returns without unpinning");
                    }
                } finally {
                    grid.Rows.Clear();
                    updatingWindows = false;
                }
            }
            UpdateWindowView();
            checkHeader(false);
            WindowCommand(() => { }, "已完成");
            expect(windowFeedback.Text == "已完成", "silent commands provide completion feedback");
            WindowCommand(() => windowManager.LastMessage = "操作警告", "已完成");
            expect(windowFeedback.Text == "操作警告", "specific outcome takes priority over generic feedback");
            WindowCommand(() => windowManager.LastMessage = "操作警告", "已完成");
            expect(windowFeedback.Text == "操作警告", "repeated warnings stay visible after retry");
            WindowCommand(() => { throw new InvalidOperationException("模拟失败"); }, "已完成");
            expect(windowFeedback.Text == "模拟失败", "failed commands never display success");
            expect(!windowManager.Options.Enabled && !windowManager.Running && windowManager.RegisteredCount == 0 &&
                windowManager.EnumerationCount == 0 && !windowManager.Windows.Any(), "native service remained off");
            Console.WriteLine("WindowManagerPageSpec PASS {0} checks at {1} DPI", checks, 96 * UI.ScaleFor(this));
        }
    }
}
