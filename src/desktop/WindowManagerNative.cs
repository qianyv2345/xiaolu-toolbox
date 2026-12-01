using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Xiaolu.Desktop {
    internal sealed class WindowIdentity {
        internal IntPtr Handle;
        internal uint Pid, Thread;
        internal string ClassName, Path, ProcessName, Title;
    }
    internal sealed class WindowMonitor {
        internal IntPtr Handle;
        internal string Device, Id;
        internal Rectangle Bounds, Work;
        internal int Dpi;
        internal bool Primary;
        internal string Label { get { return Device.Replace(@"\\.\DISPLAY", "显示器 "); } }
    }

    internal static class WindowNative {
        internal const int ExStyle = -20, Layered = 0x80000, Topmost = 8;
        internal const uint NoSize = 1, NoMove = 2, NoOrder = 4, NoActivate = 0x10, NoOwnerOrder = 0x200;
        internal const uint KeepFocus = NoActivate | NoOwnerOrder;
        internal const uint KeepGeometry = NoSize | NoMove | KeepFocus;
        static readonly uint ownPid = (uint)Process.GetCurrentProcess().Id;

        [StructLayout(LayoutKind.Sequential)] internal struct Rect {
            public int Left, Top, Right, Bottom;
            internal Rectangle Value { get { return Rectangle.FromLTRB(Left, Top, Right, Bottom); } }
        }
        [StructLayout(LayoutKind.Sequential)] struct Placement {
            public int Size, Flags, Show;
            public Point Min, Max;
            public Rect Normal;
        }
        [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)] struct MonitorInfo {
            public int Size; public Rect Bounds, Work; public int Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst=32)] public string Device;
        }
        [StructLayout(LayoutKind.Sequential, CharSet=CharSet.Unicode)] struct DisplayDevice {
            public int Size;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst=32)] public string Name;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] public string Description;
            public int Flags;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] public string Id;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst=128)] public string Key;
        }
        internal delegate void WinEvent(IntPtr hook, uint evt, IntPtr hwnd, int obj, int child, uint thread, uint time);
        internal delegate bool EnumWindow(IntPtr hwnd, IntPtr parameter);
        delegate bool EnumMonitor(IntPtr monitor, IntPtr dc, IntPtr rect, IntPtr parameter);
        [DllImport("user32")] internal static extern bool EnumWindows(EnumWindow callback, IntPtr parameter);
        [DllImport("user32", SetLastError=true)] internal static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr module, WinEvent callback, uint process, uint thread, uint flags);
        [DllImport("user32")] internal static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32")] internal static extern bool IsWindow(IntPtr hwnd);
        [DllImport("user32")] internal static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32")] internal static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32")] internal static extern bool IsZoomed(IntPtr hwnd);
        [DllImport("user32")] internal static extern bool IsHungAppWindow(IntPtr hwnd);
        [DllImport("user32")] internal static extern IntPtr GetForegroundWindow();
        [DllImport("user32")] internal static extern IntPtr GetWindow(IntPtr hwnd, uint command);
        [DllImport("user32")] internal static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
        [DllImport("user32")] static extern IntPtr GetShellWindow();
        [DllImport("user32")] static extern IntPtr GetDesktopWindow();
        [DllImport("user32")] static extern bool GetCursorPos(out Point point);
        [DllImport("user32")] internal static extern IntPtr WindowFromPoint(Point point);
        [DllImport("user32")] internal static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32", CharSet=CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder text, int max);
        [DllImport("user32", CharSet=CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int max);
        [DllImport("user32", ExactSpelling=true)] internal static extern int GetWindowLongW(IntPtr hwnd, int index);
        [DllImport("user32", ExactSpelling=true, SetLastError=true)] static extern int SetWindowLongW(IntPtr hwnd, int index, int value);
        [DllImport("user32", ExactSpelling=true)] internal static extern uint GetClassLongW(IntPtr hwnd, int index);
        [DllImport("kernel32")] static extern void SetLastError(uint error);
        [DllImport("user32", SetLastError=true)] internal static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
        [DllImport("user32", SetLastError=true)] static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
        [DllImport("user32", SetLastError=true)] static extern bool GetWindowPlacement(IntPtr hwnd, ref Placement placement);
        [DllImport("user32", SetLastError=true)] static extern bool SetWindowPlacement(IntPtr hwnd, ref Placement placement);
        [DllImport("user32")] internal static extern bool ShowWindowAsync(IntPtr hwnd, int command);
        [DllImport("user32", CharSet=CharSet.Unicode, SetLastError=true)] internal static extern bool SetProp(IntPtr hwnd, string key, IntPtr value);
        [DllImport("user32", CharSet=CharSet.Unicode)] internal static extern IntPtr GetProp(IntPtr hwnd, string key);
        [DllImport("user32", CharSet=CharSet.Unicode)] internal static extern IntPtr RemoveProp(IntPtr hwnd, string key);
        [DllImport("user32", SetLastError=true)] internal static extern bool GetLayeredWindowAttributes(IntPtr hwnd, out uint color, out byte alpha, out uint flags);
        [DllImport("user32", SetLastError=true)] internal static extern bool SetLayeredWindowAttributes(IntPtr hwnd, uint color, byte alpha, uint flags);
        [DllImport("user32")] static extern bool RedrawWindow(IntPtr hwnd, IntPtr rect, IntPtr region, uint flags);
        [DllImport("kernel32", SetLastError=true)] static extern IntPtr OpenProcess(uint access, bool inherit, uint pid);
        [DllImport("kernel32", CharSet=CharSet.Unicode)] static extern bool QueryFullProcessImageName(IntPtr process, uint flags, StringBuilder text, ref int size);
        [DllImport("kernel32")] static extern bool CloseHandle(IntPtr handle);
        [DllImport("user32")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
        [DllImport("user32")] internal static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
        [DllImport("user32", CharSet=CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        [DllImport("user32", CharSet=CharSet.Unicode)] static extern bool EnumDisplayDevices(string device, int index, ref DisplayDevice info, uint flags);
        [DllImport("user32")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, EnumMonitor callback, IntPtr parameter);
        [DllImport("shcore")] static extern int GetScaleFactorForMonitor(IntPtr monitor, out int scale);
        [DllImport("dwmapi", EntryPoint="DwmGetWindowAttribute")] static extern int FrameRect(IntPtr hwnd, int attribute, out Rect rect, int size);
        [DllImport("dwmapi", EntryPoint="DwmGetWindowAttribute")] static extern int CloakState(IntPtr hwnd, int attribute, out int value, int size);

        // Only geometry/overlay operations use physical pixels. The main WinForms UI keeps its existing DPI context.
        internal struct PhysicalPixels : IDisposable {
            readonly IntPtr previous;
            internal PhysicalPixels(bool enter) {
                try { previous = SetThreadDpiAwarenessContext(new IntPtr(-4)); }
                catch (EntryPointNotFoundException) { previous = IntPtr.Zero; }
            }
            public void Dispose() { if (previous != IntPtr.Zero) SetThreadDpiAwarenessContext(previous); }
        }
        internal static List<WindowMonitor> Monitors() {
            var list = new List<WindowMonitor>();
            using (new PhysicalPixels(true))
                EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, (h, dc, rect, unused) => {
                    var m = new MonitorInfo { Size = Marshal.SizeOf(typeof(MonitorInfo)) };
                    if (!GetMonitorInfo(h, ref m)) return true;
                    int dpi = 96, percent;
                    try { if (GetScaleFactorForMonitor(h, out percent) == 0 && percent > 0) dpi = (int)Math.Round(96 * percent / 100.0); }
                    catch (DllNotFoundException) {} catch (EntryPointNotFoundException) {}
                    var device = new DisplayDevice { Size = Marshal.SizeOf(typeof(DisplayDevice)) };
                    string id = EnumDisplayDevices(m.Device, 0, ref device, 1) ? device.Id : "";
                    list.Add(new WindowMonitor { Handle = h, Device = m.Device, Id = id, Work = m.Work.Value, Bounds = m.Bounds.Value,
                        Primary = (m.Flags & 1) != 0, Dpi = Math.Max(48, Math.Min(768, dpi)) });
                    return true;
                }, IntPtr.Zero);
            return list.OrderBy(m => m.Bounds.Left).ThenBy(m => m.Bounds.Top).ToList();
        }
        internal static string Class(IntPtr h) {
            var text = new StringBuilder(256); GetClassName(h, text, text.Capacity); return text.ToString();
        }
        internal static string Title(IntPtr h) {
            var text = new StringBuilder(2048); GetWindowText(h, text, text.Capacity); return text.ToString();
        }
        internal static bool Cloaked(IntPtr h) {
            int value; return CloakState(h, 14, out value, 4) == 0 && value != 0;
        }
        internal static IntPtr PointerWindow() {
            using (new PhysicalPixels(true)) { Point p; return GetCursorPos(out p) ? WindowFromPoint(p) : IntPtr.Zero; }
        }
        internal static IntPtr Root(IntPtr h) {
            if (h == IntPtr.Zero) return h;
            return GetAncestor(h, 2); // GA_ROOT keeps distinct browser/document windows independent.
        }
        internal static WindowIdentity Identify(IntPtr handle) {
            IntPtr h = Root(handle);
            if (h == IntPtr.Zero || h == GetDesktopWindow() || h == GetShellWindow() || !IsWindowVisible(h)) return null;
            uint pid; uint thread = GetWindowThreadProcessId(h, out pid);
            if (thread == 0 || pid == ownPid || (GetWindowLongW(h, -16) & 0x40000000) != 0 ||
                (GetWindowLongW(h, ExStyle) & (0x80 | 0x08000000)) != 0 || Cloaked(h)) return null;
            IntPtr owner = GetWindow(h, 4);
            if (owner != IntPtr.Zero) {
                uint ownerPid; GetWindowThreadProcessId(owner,out ownerPid);
                // Some normal desktop applications use an invisible owner to group their taskbar windows.
                if (ownerPid != pid || IsWindowVisible(owner)) return null;
            }
            string cls = Class(h), title = Title(h);
            if (String.IsNullOrWhiteSpace(title) || cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd" ||
                cls == "Shell_SecondaryTrayWnd" || cls == "#32768" || cls == "#32769" || cls == "MultitaskingViewFrame") return null;
            string path = "", name = "";
            IntPtr proc = OpenProcess(0x1000, false, pid); // PROCESS_QUERY_LIMITED_INFORMATION
            if (proc != IntPtr.Zero) try {
                var text = new StringBuilder(2048); int capacity = text.Capacity;
                if (QueryFullProcessImageName(proc, 0, text, ref capacity)) path = text.ToString();
            } finally { CloseHandle(proc); }
            if (path.Length > 0) name = Path.GetFileNameWithoutExtension(path);
            else try { using (var process = Process.GetProcessById((int)pid)) name = process.ProcessName; }
                catch (ArgumentException) { return null; } catch (InvalidOperationException) { return null; } catch (Win32Exception) { return null; }
            return new WindowIdentity { Handle = h, Pid = pid, Thread = thread, ClassName = cls, Path = path, ProcessName = name, Title = title };
        }
        internal static void Check(bool success, string action) {
            if (success) return;
            int code = Marshal.GetLastWin32Error();
            throw new InvalidOperationException(action + (code == 5 ? "。目标窗口权限较高，Windows 拒绝了操作。" : "。请确认窗口仍然可用（Windows " + code + "）。"));
        }
        internal static bool IsTop(IntPtr h) { return (GetWindowLongW(h, ExStyle) & Topmost) != 0; }
        internal static void SetTop(IntPtr h, bool top) {
            Check(SetWindowPos(h, new IntPtr(top ? -1 : -2), 0, 0, 0, 0, KeepGeometry), "切换置顶失败");
            if (IsTop(h) != top) throw new InvalidOperationException("应用未接受置顶状态，请检查权限或退出独占全屏。");
        }
        internal static void Show(IntPtr h, bool visible) {
            Check(SetWindowPos(h, IntPtr.Zero, 0, 0, 0, 0, KeepGeometry | NoOrder | (visible ? 0x40u : 0x80u)), "更改可见性失败");
            if (IsWindowVisible(h) != visible) throw new InvalidOperationException("应用未接受可见性更改。");
        }
        internal static void ChangeLayerBit(IntPtr h, bool layered) {
            int style = GetWindowLongW(h, ExStyle);
            SetLastError(0);
            int old = SetWindowLongW(h, ExStyle, layered ? style | Layered : style & ~Layered);
            Check(old != 0 || Marshal.GetLastWin32Error() == 0, "透明度样式更改失败");
            if (!layered) RedrawWindow(h, IntPtr.Zero, IntPtr.Zero, 0x481); // invalidate frame and descendants
        }
        internal static Rectangle Bounds(IntPtr h, bool visibleFrame = false) {
            using (new PhysicalPixels(true)) {
                Rect rect;
                if (visibleFrame && FrameRect(h, 9, out rect, 16) == 0) return rect.Value;
                Check(GetWindowRect(h, out rect), "读取窗口区域失败");
                return rect.Value;
            }
        }
        internal static WindowPosition Position(IntPtr h, WindowMonitor m) {
            using (new PhysicalPixels(true)) {
                if (!IsIconic(h) && !IsZoomed(h)) return WindowPosition.Capture(Bounds(h), m);
                var p = new Placement { Size = Marshal.SizeOf(typeof(Placement)) };
                Check(GetWindowPlacement(h, ref p), "读取还原位置失败");
                Rectangle r = p.Normal.Value;
                r.Offset(m.Work.Left - m.Bounds.Left, m.Work.Top - m.Bounds.Top);
                return WindowPosition.Capture(r, m);
            }
        }
        internal static void Move(IntPtr h, Rectangle rect) {
            using (new PhysicalPixels(true)) {
                Check(SetWindowPos(h, IntPtr.Zero, rect.X, rect.Y, rect.Width, rect.Height, KeepFocus | NoOrder), "移动窗口失败");
            }
        }
        internal static void MoveMinimized(IntPtr h, Rectangle normal, WindowMonitor m) {
            using (new PhysicalPixels(true)) {
                var p = new Placement { Size = Marshal.SizeOf(typeof(Placement)) };
                Check(GetWindowPlacement(h, ref p), "读取最小化窗口位置失败");
                normal.Offset(m.Bounds.Left - m.Work.Left, m.Bounds.Top - m.Work.Top);
                p.Normal = new Rect { Left=normal.Left, Top=normal.Top, Right=normal.Right, Bottom=normal.Bottom };
                p.Show = 7; // SW_SHOWMINNOACTIVE preserves minimization and keyboard focus.
                Check(SetWindowPlacement(h, ref p), "设置窗口还原位置失败");
            }
        }
    }
}
