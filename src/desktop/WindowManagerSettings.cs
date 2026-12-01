using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal enum WindowAction { Foreground, Pointer, Hide, Show, UnpinAll, ResetOpacity, NextMonitor }

    internal sealed class WindowOptions {
        internal static readonly string[] Labels = { "当前窗口置顶 / 取消", "鼠标指向窗口置顶 / 取消", "暂时隐藏置顶窗口", "恢复隐藏窗口", "取消全部受管窗口置顶", "恢复当前窗口透明度", "移至下一显示器" };
        internal readonly int[] KeysByAction = new int[Labels.Length];
        internal bool Enabled, RulesOn, PositionsOn, Border, Sound;
        internal bool Toast = true, RestoreOnExit = true, Background = true;
        internal int Thickness = 3;
        internal string BorderColor = "";
        internal readonly List<WindowRule> Rules = new List<WindowRule>();

        internal WindowOptions() { KeysByAction[0] = WindowChord.Default; }
        static bool Flag(object data, string key, bool fallback) {
            object value = Data.Get(data, key);
            return value is bool ? (bool)value : fallback;
        }
        internal static WindowOptions Read(object data) {
            var options = new WindowOptions {
                Enabled = Data.Bool(data, "enabled"), RulesOn = Data.Bool(data, "rulesOn"),
                PositionsOn = Data.Bool(data, "positionsOn"), Border = Data.Bool(data, "border"),
                Sound = Data.Bool(data, "sound"), Toast = Flag(data, "toast", true),
                Background = Flag(data, "background", true), RestoreOnExit = Flag(data, "restoreOnExit", true),
                Thickness = Math.Max(1, Math.Min(12, Data.Number(data, "thickness", 3)))
            };
            string color = Data.Text(data, "color");
            int rgb;
            if (color.Length == 7 && color[0] == '#' && Int32.TryParse(color.Substring(1), System.Globalization.NumberStyles.HexNumber, null, out rgb))
                options.BorderColor = color;
            object keys = Data.Get(data, "keys");
            for (int i = 0; i < Labels.Length; i++)
                options.KeysByAction[i] = Data.Number(keys, ((WindowAction)i).ToString(), options.KeysByAction[i]);
            foreach (object item in Data.Items(Data.Get(data, "rules"))) options.Rules.Add(WindowRule.Read(item));
            return options;
        }
        internal object Write() {
            var keys = new Dictionary<string,object>();
            for (int i = 0; i < Labels.Length; i++) keys[((WindowAction)i).ToString()] = KeysByAction[i];
            return Data.Map("enabled", Enabled, "rulesOn", RulesOn, "positionsOn", PositionsOn, "border", Border,
                "sound", Sound, "toast", Toast, "restoreOnExit", RestoreOnExit, "background", Background,
                "thickness", Thickness, "color", BorderColor, "keys", keys, "rules", Rules.Select(r => r.Write()).ToArray());
        }
        internal WindowOptions Copy() { return Read(Data.Parse(Data.Serialize(Write()))); }
    }

    internal sealed class WindowRule {
        internal string Path = "", ProcessName = "", ClassName = "", Title = "";
        internal bool Enabled = true, Pin = true;
        internal int Opacity;
        internal WindowPosition Position;
        internal string Description { get { return String.Join(" · ", new[] { Path, ProcessName, ClassName, Title }.Where(s => s.Length > 0)); } }
        internal static WindowRule Read(object d) {
            int opacity = Data.Number(d, "opacity");
            return new WindowRule { Path = Data.Text(d, "path").Trim(), ProcessName = Data.Text(d, "process").Trim(),
                ClassName = Data.Text(d, "class").Trim(), Title = Data.Text(d, "title").Trim(), Enabled = Data.Bool(d, "enabled"),
                Pin = Data.Bool(d, "pin"), Opacity = opacity >= 30 && opacity <= 100 ? opacity : 0, Position = WindowPosition.Read(Data.Get(d, "position")) };
        }
        internal object Write() {
            return Data.Map("path", Path, "process", ProcessName, "class", ClassName, "title", Title,
                "enabled", Enabled, "pin", Pin, "opacity", Opacity, "position", Position == null ? null : Position.Write());
        }
        static bool Browser(string process, string cls) {
            string[] browsers = { "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "browser", "chromium", "iexplore", "360se", "360chrome", "qqbrowser", "waterfox", "librewolf", "arc" };
            return browsers.Contains(ProcessStem(process), StringComparer.OrdinalIgnoreCase) ||
                cls.StartsWith("Chrome_WidgetWin", StringComparison.OrdinalIgnoreCase) || cls.StartsWith("MozillaWindow", StringComparison.OrdinalIgnoreCase);
        }
        static string ProcessStem(string name) { return name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? name.Substring(0, name.Length - 4) : name; }
        internal string Validate() {
            if (Path.Length == 0 && ProcessName.Length == 0 && ClassName.Length == 0) return "请填写程序完整路径、进程名称或窗口类名。";
            if (Path.Length > 0 && !System.IO.Path.IsPathRooted(Path)) return "程序路径需要使用绝对路径。";
            if (Title.Length == 0 && (Browser(ProcessName, ClassName) || Browser(System.IO.Path.GetFileName(Path), ClassName)))
                return "浏览器类窗口需要标题关键词，以区分同一程序的多个窗口。";
            if (!Pin && Opacity == 0 && Position == null) return "请指定置顶、透明度或已保存的位置。";
            return "";
        }
        internal bool Matches(WindowIdentity id) {
            if (!Enabled || (Path.Length == 0 && ProcessName.Length == 0 && ClassName.Length == 0)) return false;
            if (Title.Length == 0 && Browser(id.ProcessName, id.ClassName)) return false;
            return (Path.Length == 0 || String.Equals(Path, id.Path, StringComparison.OrdinalIgnoreCase))
                && (ProcessName.Length == 0 || String.Equals(ProcessStem(ProcessName), id.ProcessName, StringComparison.OrdinalIgnoreCase))
                && (ClassName.Length == 0 || String.Equals(ClassName, id.ClassName, StringComparison.Ordinal))
                && (Title.Length == 0 || id.Title.IndexOf(Title, StringComparison.OrdinalIgnoreCase) >= 0);
        }
        internal bool Effective(WindowOptions options) {
            return Enabled && ((options.RulesOn && (Pin || Opacity > 0)) || (options.PositionsOn && Position != null));
        }
    }

    // Work-area offsets and dimensions are in 96-DPI units, never virtual-desktop pixels.
    internal sealed class WindowPosition {
        internal string Device, MonitorId;
        internal int X, Y, Width, Height;
        internal object Write() { return Data.Map("device", Device, "monitorId", MonitorId, "x", X, "y", Y, "width", Width, "height", Height); }
        internal static WindowPosition Read(object d) {
            int width = Data.Number(d, "width"), height = Data.Number(d, "height");
            if (width <= 0 || height <= 0 || width > 65535 || height > 65535) return null;
            return new WindowPosition { Device = Data.Text(d, "device"), MonitorId = Data.Text(d, "monitorId"),
                X = Math.Max(-65535, Math.Min(65535, Data.Number(d, "x"))), Y = Math.Max(-65535, Math.Min(65535, Data.Number(d, "y"))), Width = width, Height = height };
        }
        internal static WindowPosition Capture(Rectangle rect, WindowMonitor m) {
            double scale = 96.0 / m.Dpi;
            return new WindowPosition { Device = m.Device, MonitorId = m.Id, X = (int)Math.Round((rect.X - m.Work.X) * scale),
                Y = (int)Math.Round((rect.Y - m.Work.Y) * scale), Width = (int)Math.Round(rect.Width * scale), Height = (int)Math.Round(rect.Height * scale) };
        }
        internal Rectangle Fit(WindowMonitor m) {
            double scale = m.Dpi / 96.0;
            int w = Math.Max(1, Math.Min(m.Work.Width, (int)Math.Round(Width * scale)));
            int h = Math.Max(1, Math.Min(m.Work.Height, (int)Math.Round(Height * scale)));
            int x = Math.Max(m.Work.Left, Math.Min(m.Work.Right - w, m.Work.Left + (int)Math.Round(X * scale)));
            int y = Math.Max(m.Work.Top, Math.Min(m.Work.Bottom - h, m.Work.Top + (int)Math.Round(Y * scale)));
            return new Rectangle(x, y, w, h);
        }
    }
}
