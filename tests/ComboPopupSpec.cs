using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    // Exercise real WinForms ComboBox and ComboLBox handles on the test desktop.
    // This fixture does not create MainForm, connect an editor, or register hotkeys.
    internal sealed class ComboPopupSpec : ThemedForm {
        [DllImport("user32.dll")] static extern IntPtr SendMessageW(IntPtr window, int msg, IntPtr param, IntPtr data);
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr window, IntPtr dc, uint flags);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr window, out RoundedComboPopup.Rect bounds);
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window, out RoundedComboPopup.Rect bounds);
        [DllImport("user32.dll")] static extern int GetWindowRgn(IntPtr window, IntPtr region);
        [DllImport("gdi32.dll")] static extern IntPtr CreateRectRgn(int x, int y, int right, int bottom);
        [DllImport("gdi32.dll")] static extern bool DeleteObject(IntPtr obj);
        [DllImport("user32.dll")] static extern IntPtr GetWindowDC(IntPtr window);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr window, IntPtr dc);
        [DllImport("gdi32.dll")] static extern int GetPixel(IntPtr dc, int x, int y);
        const int KeyDownMessage = 0x100, MouseMoveMessage = 0x200, ButtonDown = 0x201, ButtonUp = 0x202;
        const int GetItemHeight = 0x01a1, GetTop = 0x018e;
        readonly SoftComboBox mode, devices, sources;
        readonly string screenshots;
        int checks, commits, changes, exit = 1;
        int Px(int n) { return UI.Px(this, n); }
        void Expect(bool ok, string label) {
            if (!ok) throw new InvalidOperationException(label);
            checks++;
        }
        ComboPopupSpec(string folder, float factor) {
            screenshots = folder;
            Font = new Font("Microsoft YaHei UI", 10 * factor);
            Size = new Size(520, 490);
            StartPosition = FormStartPosition.CenterScreen;
            mode = (SoftComboBox)UI.Combo(268, "整屏录制", "指定窗口", "屏幕区域");
            devices = (SoftComboBox)UI.Combo(170, Enumerable.Range(1, 52).Select(i =>
                "显示器 " + i + "　录屏 & 混音设备　" + (i == 7 ? new string('长', 144) : "工作区")).ToArray());
            sources = (SoftComboBox)UI.Combo(136);
            var layout = UI.Stack(this, 52, 52, 0, 52);
            layout.Controls.Add(UI.Row(UI.Label("采集方式"), mode), 0, 0);
            layout.Controls.Add(UI.Row(UI.Label("录制目标"), sources), 0, 1);
            layout.Controls.Add(UI.Row(UI.Label("显示设备"), devices), 0, 3);
            mode.SelectionChangeCommitted += (s, e) => commits++;
            mode.SelectedIndexChanged += (s, e) => changes++;
            Shown += async (s, e) => {
                try {
                    await CheckThemesAndSelection();
                    await CheckScrolling();
                    await CheckContentChanges();
                    Console.WriteLine("ComboPopupSpec PASS {0} checks at {1} DPI", checks, UI.ScaleFor(this) * 96);
                    exit = 0;
                } catch (Exception error) { Console.Error.WriteLine(error); }
                finally { Close(); }
            };
        }
        static int Send(IntPtr h, int msg, int param = 0, int data = 0) {
            return (int)SendMessageW(h, msg, (IntPtr)param, (IntPtr)data);
        }
        static void Mouse(IntPtr h, int msg, int x, int y, bool held = false) {
            Send(h, msg, msg == ButtonDown || held ? 1 : 0, (x & 0xffff) | (y << 16));
        }
        static IntPtr ListHandle(ComboBox box) {
            var info = new RoundedComboPopup.ComboInfo();
            info.size = Marshal.SizeOf(info);
            if (!RoundedComboPopup.GetComboBoxInfo(box.Handle, ref info)) throw new Exception("GetComboBoxInfo");
            return info.list;
        }
        static Rectangle BoundsOf(IntPtr h, bool client = false) {
            RoundedComboPopup.Rect r;
            if (!(client ? GetClientRect(h, out r) : GetWindowRect(h, out r))) throw new Exception("window bounds");
            return Rectangle.FromLTRB(r.left, r.top, r.right, r.bottom);
        }
        static Bitmap Print(IntPtr h) {
            var size = BoundsOf(h);
            var bitmap = new Bitmap(size.Width, size.Height);
            using (var graphics = Graphics.FromImage(bitmap)) {
                var dc = graphics.GetHdc();
                try { if (!PrintWindow(h, dc, 2)) throw new Exception("PrintWindow"); }
                finally { graphics.ReleaseHdc(dc); }
            }
            return bitmap;
        }
        static Region WindowShape(IntPtr h) {
            var region = CreateRectRgn(0, 0, 0, 0);
            try {
                if (GetWindowRgn(h, region) <= 1) throw new Exception("missing popup region");
                return Region.FromHrgn(region);
            } finally { DeleteObject(region); }
        }
        void CapturePopup(SoftComboBox box, string name) {
            if (screenshots == null) return;
            IntPtr field = box.Parent.Handle, list = ListHandle(box);
            var a = BoundsOf(field);
            var b = BoundsOf(list);
            var bounds = Rectangle.Union(a, b);
            bounds.Inflate(Px(8), Px(8));
            // PrintWindow produces rectangular images. Respect the actual Win32
            // region so pixels outside the rounded window are excluded.
            using (var result = new Bitmap(bounds.Width, bounds.Height))
            using (var g = Graphics.FromImage(result))
            using (var input = Print(field))
            using (var popup = Print(list))
            using (var shape = WindowShape(list)) {
                g.Clear(box.Parent.Parent.BackColor);
                g.DrawImageUnscaled(input, a.X - bounds.X, a.Y - bounds.Y);
                shape.Translate(b.X - bounds.X, b.Y - bounds.Y);
                g.Clip = shape;
                g.DrawImageUnscaled(popup, b.X - bounds.X, b.Y - bounds.Y);
                result.Save(Path.Combine(screenshots, name + ".png"), ImageFormat.Png);
            }
        }
        void CheckBorder(SoftComboBox box) {
            IntPtr h = ListHandle(box);
            Expect(box.DroppedDown && IsWindowVisible(h) && box.PopupRounded && box.PopupBorderless, "native rounded list");
            var rect = BoundsOf(h);
            using (var region = WindowShape(h))
                Expect(!region.IsVisible(0, 0) && region.IsVisible(rect.Width / 2, 0), "rounded window corners");
            int x = Px(48);
            int paper = ColorTranslator.ToWin32(box.Palette.Surface);
            int highlight = ColorTranslator.ToWin32(SystemColors.Highlight);
            Func<int, bool> edge = pixel => pixel > 0 && pixel != paper && pixel != highlight;
            // At fractional scales a one-pixel stroke may cover either side of a rounded coordinate.
            var band = Enumerable.Range(0, Px(2));
            IntPtr dc = GetWindowDC(h);
            try {
                Expect(band.Any(y => edge(GetPixel(dc, x, y))), "live popup outline");
            } finally { ReleaseDC(h, dc); }
            using (var popup = Print(h))
                Expect(band.Any(y => edge(ColorTranslator.ToWin32(popup.GetPixel(x, y)))), "printed popup outline");
        }
        async Task CheckThemesAndSelection() {
            mode.Focus();
            foreach (var palette in Palette.All) {
                palette.Apply(this);
                mode.DroppedDown = true;
                await Task.Delay(65);
                CheckBorder(mode);
                var field = BoundsOf(mode.Parent.Handle);
                var box = BoundsOf(mode.Handle);
                var list = ListHandle(mode);
                var popup = BoundsOf(list);
                Expect(Math.Abs(box.Top + box.Bottom - field.Top - field.Bottom) <= 2, "native input is vertically centered");
                Expect(popup.Width >= field.Width && popup.Left == field.Left && popup.Top > field.Bottom, "frame alignment and gap");
                int row = Send(list, GetItemHeight);
                var client = BoundsOf(list, true);
                Expect(row >= Px(34) && client.Height == row * mode.Items.Count && client.Width == popup.Width - Px(5) * 2,
                    "short list uses full rows without scroll gutter");
                Mouse(list, MouseMoveMessage, Px(28), row / 2);
                Mouse(list, MouseMoveMessage, Px(32), row + row / 2);
                await Task.Delay(55);
                CapturePopup(mode, palette.Name + "-采集方式");
                using (var image = Print(list)) {
                    int x = Px(126), y = Px(5) + row / 2;
                    Expect(image.GetPixel(x, y).ToArgb() == palette.Selection.ToArgb(), "current selection retains its background");
                    Expect(image.GetPixel(x, y + row).ToArgb() != palette.Surface.ToArgb(), "hovered option has separate emphasis");
                    Expect(image.GetPixel(popup.Width - Px(22), y - Px(5)).ToArgb() == palette.Accent.ToArgb(), "selection marker");
                }
                Send(mode.Handle, KeyDownMessage, (int)Keys.Escape);
                Expect(mode.SelectedIndex == 0 && !mode.DroppedDown && commits == 0 && changes == 0, "hover and Escape do not commit");
            }
            mode.DroppedDown = true;
            await Task.Delay(40);
            CheckBorder(mode);
            Palette.Find("曜石黑").Apply(this);
            await Task.Delay(50);
            CheckBorder(mode);
            using (var image = Print(ListHandle(mode)))
                Expect(image.GetPixel(Px(128), Px(24)).ToArgb() == mode.Palette.Selection.ToArgb(), "open popup adopts new palette");

            IntPtr h = ListHandle(mode);
            int y2 = Send(h, GetItemHeight) + Px(9);
            Mouse(h, MouseMoveMessage, Px(24), y2);
            Mouse(h, ButtonDown, Px(24), y2);
            Mouse(h, ButtonUp, Px(24), y2);
            Expect(!mode.DroppedDown && mode.SelectedIndex == 1 && changes == 1 && commits == 1, "single mouse selection");
            Mouse(mode.Parent.Handle, ButtonDown, 1, Px(14));
            Mouse(mode.Parent.Handle, ButtonUp, 1, Px(14));
            await Task.Delay(40);
            Expect(mode.DroppedDown && mode.SelectedIndex == 1, "frame padding opens current selection");
            CheckBorder(mode);
            Send(mode.Handle, KeyDownMessage, (int)Keys.Down);
            Send(mode.Handle, KeyDownMessage, (int)Keys.Enter);
            Expect(mode.SelectedIndex == 2 && !mode.DroppedDown && changes == 2 && commits == 2, "arrow and Enter commit once");
            var tab = Message.Create(mode.Handle, KeyDownMessage, (IntPtr)Keys.Tab, IntPtr.Zero);
            await Task.Delay(40);
            bool processed = mode.PreProcessMessage(ref tab);
            await Task.Delay(40);
            Expect(processed && !mode.Focused, "Tab leaves the combo");
            mode.Enabled = false;
            Mouse(mode.Parent.Handle, ButtonDown, 1, Px(12));
            Mouse(mode.Parent.Handle, ButtonUp, 1, Px(12));
            Expect(!mode.DroppedDown && commits == 2, "disabled frame cannot open");
        }

        async Task CheckScrolling() {
            var screen = Screen.FromControl(this).WorkingArea;
            Location = new Point(screen.Right - Width, screen.Bottom - Height);
            await Task.Delay(40);
            devices.SelectedIndex = 1;
            devices.Focus();
            devices.DroppedDown = true;
            await Task.Delay(70);
            CheckBorder(devices);
            IntPtr h = ListHandle(devices);
            var popup = BoundsOf(h);
            var field = BoundsOf(devices.Parent.Handle);
            var client = BoundsOf(h, true);
            int height = Send(h, GetItemHeight), rows = client.Height / height;
            Expect(screen.Contains(popup) && popup.Bottom < field.Top && popup.Width > field.Width, "wide list fits above near bottom right");
            Expect(client.Height % height == 0 && popup.Width - client.Width >= Px(20), "whole rows with scroll gutter");
            CapturePopup(devices, "长列表-顶部");
            int before = Send(h, GetTop);
            Send(h, 0x020a, -60 << 16);
            Expect(Send(h, GetTop) == before, "trackpad ticks accumulate until a whole step");
            Send(h, 0x020a, -60 << 16);
            int wheeled = Send(h, GetTop);
            int lines = SystemInformation.MouseWheelScrollLines;
            Expect(wheeled == before + (lines < 0 ? rows : Math.Min(lines, rows)) && devices.SelectedIndex == 1,
                "wheel uses the system scroll step without selecting");
            int x = client.Width + Px(6);
            Mouse(h, ButtonDown, x, client.Height - Px(4));
            Mouse(h, ButtonUp, x, client.Height - Px(4));
            Expect(Send(h, GetTop) == Math.Min(devices.Items.Count - rows, wheeled + rows), "track click advances one page");
            Send(h, 0x0197, 0);
            Mouse(h, ButtonDown, x, Px(7));
            Mouse(h, MouseMoveMessage, x, client.Height - 1, true);
            Mouse(h, ButtonUp, x, client.Height - 1);
            Expect(Send(h, GetTop) == devices.Items.Count - rows && devices.SelectedIndex == 1, "drag thumb to last row without commit");
            for (int i = 0; i < 20; i++) Send(h, 0x020a, (i % 2 == 0 ? 120 : -120) << 16);
            Send(devices.Handle, KeyDownMessage, (int)Keys.Home);
            Expect(devices.SelectedIndex == 0 && Send(h, GetTop) == 0, "Home scrolls to start");
            Send(devices.Handle, KeyDownMessage, (int)Keys.End);
            Expect(devices.SelectedIndex == devices.Items.Count - 1 && Send(h, GetTop) == devices.Items.Count - rows, "End reaches last option");
            await Task.Delay(45);
            CheckBorder(devices);
            CapturePopup(devices, "长列表-末尾");
            Send(devices.Handle, KeyDownMessage, (int)Keys.Enter);
            Expect(!devices.DroppedDown && devices.SelectedIndex == devices.Items.Count - 1, "last selection is retained");
        }

        async Task CheckContentChanges() {
            sources.Focus();
            sources.DroppedDown = true;
            await Task.Delay(60);
            CheckBorder(sources);
            Expect(sources.Items.Count == 0 && sources.SelectedIndex == -1, "empty list does not insert selectable placeholders");
            CapturePopup(sources, "空列表");
            sources.DroppedDown = false;
            EventHandler onOpen = (s, e) => {
                sources.Items.AddRange(new object[] { "短项", "演示设备 & 项目　第二个来源　1920 × 1080　工作区 1" });
                sources.SelectedIndex = 1;
            };
            sources.DropDown += onOpen;
            sources.DroppedDown = true;
            await Task.Delay(65);
            sources.DropDown -= onOpen;
            var h = ListHandle(sources);
            Expect(BoundsOf(h).Width > BoundsOf(sources.Parent.Handle).Width && BoundsOf(h, true).Height == 2 * Send(h, GetItemHeight),
                "measure choices populated during DropDown");
            CapturePopup(sources, "动态来源");
            sources.DroppedDown = false;
            Expect(sources.SelectedIndex == 1 && sources.Text.Contains("&"), "literal label and index survive reopening");

            int normal = sources.Height;
            sources.Parent.Height = Px(28);
            sources.Parent.PerformLayout();
            Expect(sources.Top >= Px(2) && sources.Bottom <= sources.Parent.Height - Px(2), "compact toolbar border remains visible");
            sources.DroppedDown = true;
            await Task.Delay(40);
            Expect(Send(ListHandle(sources), GetItemHeight) >= Px(34), "compact field preserves full row height");
            CapturePopup(sources, "紧凑工具栏");
            sources.DroppedDown = false;
            sources.Parent.Height = Px(38);
            sources.Parent.PerformLayout();
            Expect(sources.Height == normal, "field restores its native size");
        }

        [STAThread]
        static int Main(string[] args) {
            Console.OutputEncoding = new System.Text.UTF8Encoding(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            Control.CheckForIllegalCrossThreadCalls = true;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string mode = args.Length > 0 ? args[0] : "native";
            float factor = mode == "sim125" ? 1.25f : mode == "sim150" ? 1.5f : 1f;
            if (factor != 1f) {
                // Use 96-DPI virtualization and scale both logical metrics and fonts.
                typeof(UI).GetField("systemScale", System.Reflection.BindingFlags.NonPublic |
                    System.Reflection.BindingFlags.Static).SetValue(null, factor);
            }
            using (var form = new ComboPopupSpec(args.Length > 1 ? args[1] : null, factor)) {
                Application.Run(form);
                return form.exit;
            }
        }
    }
}
