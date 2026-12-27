using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal static class TrayMenuSpec {
        [STAThread]
        static int Main(string[] args) {
            Console.OutputEncoding = new System.Text.UTF8Encoding(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Settings.Folder = Path.Combine(args[0], "profile");
            Directory.CreateDirectory(Settings.Folder);
            Settings.FilePath = Path.Combine(Settings.Folder, "设置.json");
            File.WriteAllText(Settings.FilePath, "{\"theme\":\"浅樱粉\",\"projects\":{}}");
            int code = 1;
            try {
                // A separate virtualized process per fractional simulation keeps the
                // scale fixed before any layout code or cached DPI metrics are used.
                float factor = args[1] == "sim125" ? 1.25f : args[1] == "sim150" ? 1.5f : 1f;
                if (factor != 1)
                    typeof(UI).GetField("systemScale", BindingFlags.NonPublic | BindingFlags.Static).SetValue(null, factor);
                using (var font = factor == 1 ? null : new Font("Microsoft YaHei UI", 10 * factor))
                using (var main = new MainForm(null, true)) {
                    main.Shown += (s, e) => {
                        try {
                            main.ExerciseMenus(args[1], args.Length > 2 ? args[2] : null, font);
                            code = 0;
                        } catch (Exception ex) { Console.Error.WriteLine(ex); }
                        finally { main.TestClose(); }
                    };
                    Application.Run(main);
                }
            } catch (Exception ex) { Console.Error.WriteLine(ex); }
            return code;
        }
    }

    internal sealed partial class MainForm {
        [DllImport("user32.dll", EntryPoint = "PrintWindow")]
        static extern bool PrintMenuWindow(IntPtr window, IntPtr dc, uint flags);
        [DllImport("user32.dll", EntryPoint = "SendMessageW")]
        static extern IntPtr MenuMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
        int menuChecks;
        string menuScreens;
        void MenuCheck(bool valid, string what) {
            if (!valid) throw new InvalidOperationException("Popup failure: " + what);
            menuChecks++;
        }
        static void MenuKey(RoundedTrayMenu menu, Keys key) {
            var message = Message.Create(menu.Handle, 0x100, (IntPtr)key, IntPtr.Zero);
            menu.PreProcessMessage(ref message);
            Application.DoEvents();
        }
        void CaptureMenu(RoundedTrayMenu menu, string name) {
            if (menuScreens == null) return;
            menu.Refresh();
            using (var bitmap = new Bitmap(menu.Width, menu.Height)) {
                using (var graphics = Graphics.FromImage(bitmap)) {
                    IntPtr dc = graphics.GetHdc();
                    try {
                        if (!PrintMenuWindow(menu.Handle, dc, 2)) throw new Exception("PrintWindow failed");
                    } finally { graphics.ReleaseHdc(dc); }
                }
                bitmap.Save(Path.Combine(menuScreens, name + ".png"), ImageFormat.Png);
            }
        }
        void CheckMenu(RoundedTrayMenu menu, string name, bool scrolls = false) {
            Application.DoEvents();
            MenuCheck(menu.Visible && menu.IsHandleCreated, name + " opened");
            var area = Screen.FromControl(menu).WorkingArea;
            MenuCheck(area.Contains(menu.Bounds), name + " outside " + area + " at " + menu.Bounds);
            MenuCheck(menu.BackColor == menu.Colors.Surface, name + " palette");
            MenuCheck(menu.Region != null && !menu.Region.IsVisible(0, 0), name + " corners");
            foreach (var item in menu.Items.OfType<ToolStripMenuItem>().Where(i => i.Available)) {
                if (!scrolls)
                    MenuCheck(menu.ClientRectangle.Contains(item.Bounds), name + " clipped " + item.Text + " " + item.Bounds + " / " + menu.ClientSize);
                var space = MenuCaption.TextBounds(menu, item);
                var text = TextRenderer.MeasureText(MenuCaption.Text(item), item.Font, Size.Empty,
                    TextFormatFlags.NoPadding | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
                MenuCheck(space.Height >= text.Height + UI.Px(menu, 8), name + " short row " + item.Text);
                MenuCheck(space.Width >= text.Width, name + " narrow row " + item.Text + " " + text.Width + " > " + space.Width);
                MenuCheck(item.AccessibilityObject.Role == AccessibleRole.MenuItem, name + " item semantics");
            }
            CaptureMenu(menu, name);
        }

        internal void ExerciseMenus(string mode, string folder, Font simulated) {
            menuScreens = folder;
            MenuCheck(testMode && !tray.Visible, "offline test with hidden NotifyIcon");
#if RECORDING
            captureTimer.Stop();
#endif
            Navigate("达芬奇");
            SelectResolveView("时间线");
            content.Finish();
            resolveContent.Finish();
            Application.DoEvents();
            var tools = Descendants(this).OfType<SoftButton>().Single(b => b.Text == "更多工具" && b.Visible);
            var actions = (RoundedTrayMenu)tools.ContextMenuStrip;
            var recovery = (RoundedTrayMenu)scriptOverlayBtn.ContextMenuStrip;
            var group = trayMenu.Items.OfType<ToolStripMenuItem>().Single(i => i.Text == "窗口管理");
            var submenu = (RoundedTrayMenu)group.DropDown;
            if (simulated != null) {
                trayMenu.Font = submenu.Font = tools.Font = recovery.Font = simulated;
                MenuCheck(UI.ScaleFor(trayMenu) == simulated.SizeInPoints / 10f, "fractional metrics");
            }
            var area = Screen.FromControl(this).WorkingArea;
            var bottomRight = new Point(area.Right - 2, area.Bottom - 2);
            foreach (var palette in Palette.All) {
                CurrentPalette = palette;
                ApplyTheme();
                string prefix = palette.Name + "-";
                trayMenu.Show(bottomRight);
                MenuCheck(trayMenu.Colors == palette && !scriptOverlayTrayLock.Enabled, "tray opening refresh");
                MenuCheck((trayMenu.Items[trayMenu.Items.Count - 1].Tag as string) == "exit", "exit remains last");
                MenuCheck(trayMenu.Items[trayMenu.Items.Count - 1].ForeColor != palette.Text, "exit contrast");
                CheckMenu(trayMenu, prefix + "tray");
                group.Select();
                group.ShowDropDown();
                CheckMenu(submenu, prefix + "windows");
                MenuCheck(submenu.Right <= trayMenu.Left + 2, "submenu flips left " + submenu.Bounds + " / " + trayMenu.Bounds);
                CaptureMenu(trayMenu, prefix + "tray-selected");
                group.HideDropDown();
                trayMenu.Close();
                tools.PerformClick();
                actions.Items[0].Select();
                MenuKey(actions, Keys.Down);
                MenuCheck(actions.Items[1].Selected, "native keyboard navigation");
                CheckMenu(actions, prefix + "tools");
                MenuKey(actions, Keys.Escape);
                MenuCheck(!actions.Visible, "Escape closes dropdown");
                recovery.Show(scriptOverlayBtn, new Point(0, scriptOverlayBtn.Height));
                CheckMenu(recovery, prefix + "context");
                recovery.Close();
            }
#if RECORDING
            captureTrayStop.Available = captureTrayStop.Enabled = true;
            trayMenu.Show(new Point(area.Left + 2, area.Top + 2));
            MenuCheck(captureTrayStop.Visible, "recording stop command visible");
            captureTrayStop.Select();
            CheckMenu(trayMenu, "recording-tray");
            group.ShowDropDown();
            CheckMenu(submenu, "recording-tray-windows");
            MenuCheck(submenu.Left >= trayMenu.Right - 2, "submenu opens on the right");
            group.HideDropDown();
            trayMenu.Close();
            captureTrayStop.Available = false;
            using (var preview = new CaptureFloatingWindow(Icon, () => System.Threading.Tasks.Task.FromResult(0),
                () => {}, () => System.Threading.Tasks.Task.FromResult(0), () => {}, () => {}, false)) {
                preview.Style(Palette.Find("曜石黑"));
                preview.UpdateState(Xiaolu.Recording.CaptureState.Paused, TimeSpan.Zero, false, true, true, false);
                var floating = (RoundedTrayMenu)preview.Actions;
                if (simulated != null) {
                    floating.Font = simulated;
                    ((ToolStripMenuItem)floating.Items[4]).DropDown.Font = simulated;
                }
                floating.Show(bottomRight);
                CheckMenu(floating, "floating");
                var sizes = (ToolStripMenuItem)floating.Items[4];
                sizes.ShowDropDown();
                var choices = (RoundedTrayMenu)sizes.DropDown;
                CheckMenu(choices, "floating-sizes");
                MenuCheck(MenuCaption.Checked(choices.Items[1]) && (int)choices.Items[1].Tag == 100, "trailing check and integer Tag");
                sizes.HideDropDown();
                floating.Close();
                Application.DoEvents();
            }
#endif
            Size lastSize = Size.Empty;
            foreach (var screen in Screen.AllScreens) {
                var bounds = screen.WorkingArea;
                foreach (int x in new[] { bounds.Left + 2, bounds.Right - 2 })
                    foreach (int y in new[] { bounds.Top + 2, bounds.Bottom - 2 }) {
                        trayMenu.Show(new Point(x, y));
                        MenuCheck(trayMenu.Visible && bounds.Contains(trayMenu.Bounds),
                            "edge on " + screen.DeviceName + " at " + x + "," + y + " shown at " + trayMenu.Bounds);
                        if (!lastSize.IsEmpty) MenuCheck(trayMenu.Size == lastSize, "no cumulative scaling");
                        lastSize = trayMenu.Size;
                        trayMenu.Close();
                    }
            }
            ExerciseDynamicPopup(area);

            Console.WriteLine("Menu tests " + mode + ", DPI scale " + UI.ScaleFor(this) + ", " + menuChecks + " checks, " + Screen.AllScreens.Length + " display(s).");
        }

        static void MenuMouse(RoundedTrayMenu menu, int message, int x, int y) {
            MenuMessage(menu.Handle, message, message == 0x0202 ? IntPtr.Zero : (IntPtr)1, (IntPtr)((y << 16) | x));
            Application.DoEvents();
        }

        void ExerciseDynamicPopup(Rectangle area) {
            var point = new Point(area.Left + 4, area.Bottom - 2);
            using (var menu = new RoundedTrayMenu { Font = trayMenu.Font }) {
                Activate();
                Application.DoEvents();
                int clicks = 0;
                var first = menu.Items.Add("✓ 当前剧集", null, (s, e) => clicks++);
                var longItem = menu.Items.Add("项目");
                menu.Items.Add("禁用项").Enabled = false;
                string title = "自动匹配「第 20 集 · 小鹿与森林 & 朋友」剧本";
                menu.Opening += (s, e) => longItem.Text = title;
                menu.Show(point);
                first.Select();
                CheckMenu(menu, "script");
                MenuCheck(MenuCaption.Checked(first) && MenuCaption.Text(first) == "当前剧集", "prefix check");
                menu.ApplyTheme(Palette.Find("曜石黑"));
                CheckMenu(menu, "script-dark");
                first.Select();
                MenuKey(menu, Keys.Enter);
                MenuCheck(clicks == 1 && !menu.Visible, "native Enter dispatch exactly once " + clicks + " shown=" + menu.Visible);
                int oldWidth = menu.Width;
                title = new string('长', 240);
                menu.Show(point);
                MenuCheck(menu.Width > oldWidth && area.Contains(menu.Bounds) && longItem.ToolTipText == title,
                    "overlong label bounded with full tooltip");
                CaptureMenu(menu, "long-caption");
                menu.Close();
                title = "项目";
                menu.Show(point);
                MenuCheck(menu.Width < oldWidth && String.IsNullOrEmpty(longItem.ToolTipText), "shrink and clear old tooltip");
                menu.Close();
                menu.Items.Clear();
                int count = Math.Max(65, area.Height / UI.Px(menu, 32) + 6);
                for (int i = 1; i <= count; i++)
                    menu.Items.Add((i == 2 ? "✓ " : "   ") + "第 " + i + " 集", null, (s, e) => clicks++);
                menu.Show(point);
                CheckMenu(menu, "episodes", true);
                var thumb = menu.ScrollThumb;
                MenuCheck(!thumb.IsEmpty && thumb.Width == UI.Px(menu, 6), "scroll thumb at system DPI");
                int x = thumb.Left - UI.Px(menu, 2);
                MenuMouse(menu, 0x0201, x, thumb.Bottom + 8);
                MenuMouse(menu, 0x0202, x, thumb.Bottom + 8);
                MenuCheck(menu.ScrollThumb.Y > thumb.Y && clicks == 1 && menu.Visible, "track page click does not choose a row");
                var moved = menu.ScrollThumb;
                MenuMouse(menu, 0x0201, x, moved.Top + 2);
                MenuMouse(menu, 0x0200, x, thumb.Top + 2);
                MenuMouse(menu, 0x0202, x, thumb.Top + 2);
                MenuCheck(menu.DisplayRectangle.Contains(menu.Items[0].Bounds) && clicks == 1 && menu.Visible,
                    "drag returns to top without activating a row");
                if (SystemInformation.MouseWheelScrollLines != 0) {
                    for (int i = 0; i <= count; i++) MenuMessage(menu.Handle, 0x020A, (IntPtr)(-120 * 65536), IntPtr.Zero);
                    MenuCheck(menu.DisplayRectangle.Contains(menu.Items[count - 1].Bounds), "wheel reaches final entry");
                    CaptureMenu(menu, "episodes-bottom");
                    for (int i = 0; i <= count; i++) MenuMessage(menu.Handle, 0x020A, (IntPtr)(120 * 65536), IntPtr.Zero);
                    MenuCheck(menu.DisplayRectangle.Contains(menu.Items[0].Bounds), "wheel returns to top");
                }
                menu.Close();
            }
        }
    }
}
