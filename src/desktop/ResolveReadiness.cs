using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace Xiaolu.Desktop {
    internal enum ResolveLaunchState {
        NotRunning,
        StartingOrManager,
        Settling,
        Ready
    }

    internal sealed class ResolveProcessInfo {
        internal int ProcessId;
        internal DateTime StartUtc;
        internal bool HasStartTime;
    }

    internal sealed class ResolveWindowInfo {
        internal int ProcessId;
        internal IntPtr Handle;
        internal string Title;
        internal string ClassName;
        internal int Width;
        internal int Height;
        internal bool Visible;
        internal bool Minimized;
        internal bool Enabled;
        internal bool Responding;
    }

    internal sealed class ResolveReadinessEvaluation {
        internal ResolveLaunchState State;
        internal int ActiveProcessId;
        internal string WorkspaceTitle;
        internal bool HasLiveProcess { get { return State != ResolveLaunchState.NotRunning; } }
    }

    internal sealed class ResolveReadinessGate {
        internal const double StartupSettleSeconds = 40.0;
        internal const double SwitchSettleSeconds = 1.5;
        internal const double FreshProcessGraceSeconds = 15.0;

        bool initialized, interrupted;
        internal static bool NeedsProbe(bool workerRunning, int probedPid, int livePid) {
            return !workerRunning || probedPid != livePid;
        }
        int lastReadyPid;
        string lastReadyTitle = "";
        DateTime settleUntilUtc = DateTime.MinValue;

        internal static bool IsWorkspaceTitle(string title) {
            if (String.IsNullOrWhiteSpace(title)) return false;
            string trimmed = title.Trim();
            if (!trimmed.StartsWith("DaVinci Resolve", StringComparison.OrdinalIgnoreCase)) return false;
            int sep = trimmed.IndexOf(" - ", StringComparison.Ordinal);
            return sep > 0 && sep + 3 < trimmed.Length;
        }

        internal static bool IsLiveWindow(ResolveWindowInfo w) {
            if (w == null || !w.Visible) return false;
            return w.Minimized || (w.Width >= 100 && w.Height >= 60);
        }

        internal static bool IsReadyWorkspaceWindow(ResolveWindowInfo w) {
            if (w == null || !w.Visible || !w.Enabled || !w.Responding) return false;
            if (!IsWorkspaceTitle(w.Title)) return false;
            return w.Minimized || (w.Width >= 600 && w.Height >= 400);
        }

        internal static int[] LiveProcessIds(ResolveProcessInfo[] processes, ResolveWindowInfo[] windows, DateTime nowUtc) {
            if (processes == null || processes.Length == 0) return new int[0];
            var windowedPids = new HashSet<int>();
            if (windows != null) {
                foreach (var w in windows) {
                    if (IsLiveWindow(w)) windowedPids.Add(w.ProcessId);
                }
            }
            var result = new List<int>();
            foreach (var p in processes) {
                if (p == null) continue;
                bool recent = p.HasStartTime && (nowUtc - p.StartUtc).TotalSeconds >= -5 && (nowUtc - p.StartUtc).TotalSeconds <= FreshProcessGraceSeconds;
                if (windowedPids.Contains(p.ProcessId) || recent) result.Add(p.ProcessId);
            }
            return result.ToArray();
        }

        internal ResolveReadinessEvaluation Evaluate(ResolveProcessInfo[] processes, ResolveWindowInfo[] windows, DateTime nowUtc) {
            var livePids = new HashSet<int>(LiveProcessIds(processes, windows, nowUtc));
            if (livePids.Count == 0) {
                initialized = true;
                lastReadyPid = 0;
                lastReadyTitle = "";
                settleUntilUtc = DateTime.MinValue;
                return new ResolveReadinessEvaluation { State = ResolveLaunchState.NotRunning };
            }

            ResolveWindowInfo workspace = null;
            if (windows != null) {
                workspace = windows.FirstOrDefault(w => livePids.Contains(w.ProcessId) && IsReadyWorkspaceWindow(w));
            }
            if (workspace == null) {
                interrupted = true;
                initialized = true;
                return new ResolveReadinessEvaluation {
                    State = ResolveLaunchState.StartingOrManager,
                    ActiveProcessId = livePids.First()
                };
            }

            string title = (workspace.Title ?? "").Trim();
            ResolveProcessInfo proc = processes.FirstOrDefault(p => p != null && p.ProcessId == workspace.ProcessId);
            bool alreadyEstablished = !initialized && proc != null && proc.HasStartTime && (nowUtc - proc.StartUtc).TotalSeconds > 90.0;
            initialized = true;

            if (workspace.ProcessId != lastReadyPid) {
                lastReadyPid = workspace.ProcessId;
                lastReadyTitle = title;
                settleUntilUtc = alreadyEstablished ? nowUtc : nowUtc.AddSeconds(StartupSettleSeconds);
            } else if (!String.Equals(title, lastReadyTitle, StringComparison.Ordinal)) {
                lastReadyTitle = title;
                if (settleUntilUtc < nowUtc.AddSeconds(SwitchSettleSeconds)) settleUntilUtc = nowUtc.AddSeconds(SwitchSettleSeconds);
            }

            // A nonresponsive window must recover before any new script calls.
            if (interrupted && settleUntilUtc < nowUtc.AddSeconds(4)) settleUntilUtc = nowUtc.AddSeconds(4);
            interrupted = false;
            if (nowUtc < settleUntilUtc) {
                return new ResolveReadinessEvaluation {
                    State = ResolveLaunchState.Settling,
                    ActiveProcessId = workspace.ProcessId,
                    WorkspaceTitle = title
                };
            }

            return new ResolveReadinessEvaluation {
                State = ResolveLaunchState.Ready,
                ActiveProcessId = workspace.ProcessId,
                WorkspaceTitle = title
            };
        }

        internal static int AfterResponseMs(int normalDelay, long elapsedMs) {
            if (elapsedMs >= 5000) return Math.Max(normalDelay, 8000);
            if (elapsedMs >= 1000) return Math.Max(normalDelay, 3000);
            return normalDelay;
        }

        internal static int NextPollDelayMs(ResolveLaunchState state, bool checking, bool syncRunning, bool rendering, bool hasExportJob, bool sortActive, int consecutiveFailures) {
            if (consecutiveFailures > 0) {
                if (consecutiveFailures == 1) return 3000;
                if (consecutiveFailures == 2) return 5000;
                return 8000;
            }
            if (state == ResolveLaunchState.NotRunning) return 2000;
            if (state == ResolveLaunchState.StartingOrManager || state == ResolveLaunchState.Settling) return 1500;
            if (checking) return 250;
            if (syncRunning || rendering || hasExportJob || sortActive) return 1000;
            return 2500;
        }

        internal static void SnapshotSystem(out ResolveProcessInfo[] processes, out ResolveWindowInfo[] windows) {
            var procList = new List<ResolveProcessInfo>();
            var pidSet = new HashSet<int>();
            var raw = Process.GetProcessesByName("Resolve");
            foreach (var p in raw) {
                try {
                    var info = new ResolveProcessInfo { ProcessId = p.Id };
                    try { info.StartUtc = p.StartTime.ToUniversalTime(); info.HasStartTime = true; } catch { }
                    procList.Add(info);
                    pidSet.Add(p.Id);
                } catch {
                } finally {
                    p.Dispose();
                }
            }
            processes = procList.ToArray();
            if (pidSet.Count == 0) {
                windows = new ResolveWindowInfo[0];
                return;
            }
            var winList = new List<ResolveWindowInfo>();
            EnumWindows((hwnd, lParam) => {
                uint pid;
                GetWindowThreadProcessId(hwnd, out pid);
                if (!pidSet.Contains((int)pid)) return true;
                bool visible = IsWindowVisible(hwnd);
                if (!visible) return true;
                RECT rect;
                int width = 0, height = 0;
                if (GetWindowRect(hwnd, out rect)) {
                    width = Math.Max(0, rect.Right - rect.Left);
                    height = Math.Max(0, rect.Bottom - rect.Top);
                }
                bool minimized = IsIconic(hwnd);
                bool enabled = IsWindowEnabled(hwnd);
                string title = ReadWindowText(hwnd);
                string cls = ReadClassName(hwnd);
                bool responding = true;
                if (IsWorkspaceTitle(title) && enabled) {
                    IntPtr dummy;
                    responding = SendMessageTimeout(hwnd, 0, IntPtr.Zero, IntPtr.Zero, 2, 100, out dummy) != IntPtr.Zero;
                }
                winList.Add(new ResolveWindowInfo {
                    ProcessId = (int)pid,
                    Handle = hwnd,
                    Title = title,
                    ClassName = cls,
                    Width = width,
                    Height = height,
                    Visible = visible,
                    Minimized = minimized,
                    Enabled = enabled,
                    Responding = responding
                });
                return true;
            }, IntPtr.Zero);
            windows = winList.ToArray();
        }

        internal ResolveReadinessEvaluation EvaluateSystem() {
            ResolveProcessInfo[] processes;
            ResolveWindowInfo[] windows;
            SnapshotSystem(out processes, out windows);
            return Evaluate(processes, windows, DateTime.UtcNow);
        }

        internal static int[] FindLiveSystemProcessIds() {
            ResolveProcessInfo[] processes;
            ResolveWindowInfo[] windows;
            SnapshotSystem(out processes, out windows);
            return LiveProcessIds(processes, windows, DateTime.UtcNow);
        }

        delegate bool EnumWindowsProc(IntPtr hwnd, IntPtr lParam);
        [StructLayout(LayoutKind.Sequential)] struct RECT { internal int Left, Top, Right, Bottom; }
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindowsProc callback, IntPtr lParam);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsWindowEnabled(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT rect);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowTextLength(IntPtr hwnd);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, StringBuilder text, int maxCount);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder text, int maxCount);
        [DllImport("user32.dll")] static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);

        static string ReadWindowText(IntPtr hwnd) {
            int len = GetWindowTextLength(hwnd);
            if (len <= 0) return "";
            var sb = new StringBuilder(len + 1);
            GetWindowText(hwnd, sb, sb.Capacity);
            return sb.ToString();
        }
        static string ReadClassName(IntPtr hwnd) {
            var sb = new StringBuilder(128);
            GetClassName(hwnd, sb, sb.Capacity);
            return sb.ToString();
        }
    }
}
