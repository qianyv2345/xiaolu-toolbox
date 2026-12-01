using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    // Out-of-context hooks run on the installing UI thread. Collapse move/title bursts before doing any work.
    internal sealed class WindowManagerEvents : IDisposable {
        readonly WindowNative.WinEvent callback;
        readonly Action<IntPtr[],bool> update;
        readonly Timer timer = new Timer { Interval = 65 };
        readonly HashSet<IntPtr> pending = new HashSet<IntPtr>();
        readonly Dictionary<uint,List<IntPtr>> processes = new Dictionary<uint,List<IntPtr>>();
        readonly List<IntPtr> ruleHooks = new List<IntPtr>();
        IntPtr foreground;
        bool reorder, disposed;
        internal WindowManagerEvents(Action<IntPtr[],bool> receive) {
            update = receive; callback = OnEvent;
            timer.Tick += (s,e) => { timer.Stop(); var batch = pending.ToArray(); pending.Clear(); bool order = reorder; reorder = false; update(batch, order); };
        }
        IntPtr Hook(uint first, uint last, uint process) {
            IntPtr hook = WindowNative.SetWinEventHook(first, last, IntPtr.Zero, callback, process, 0, 2); // OUTOFCONTEXT | SKIPOWNPROCESS
            WindowNative.Check(hook != IntPtr.Zero, "无法监听窗口变化");
            return hook;
        }
        static void Clear(List<IntPtr> hooks) { foreach (IntPtr hook in hooks) WindowNative.UnhookWinEvent(hook); hooks.Clear(); }
        internal void WatchProcess(uint pid) {
            if (processes.ContainsKey(pid)) return;
            var list = new List<IntPtr>();
            try {
                list.Add(Hook(0x8001, 0x8003, pid)); // destroy / show / hide
                list.Add(Hook(0x800a, 0x800c, pid)); // state / location / name
                list.Add(Hook(0x16, 0x17, pid));     // minimize start / end
                processes.Add(pid, list);
            } catch { Clear(list); throw; }
        }
        internal void ForgetProcess(uint pid) {
            List<IntPtr> hooks;
            if (processes.TryGetValue(pid, out hooks)) { Clear(hooks); processes.Remove(pid); }
        }
        internal void Rules(bool enabled) {
            if (!enabled) { Clear(ruleHooks); return; }
            if (ruleHooks.Count != 0) return;
            try { ruleHooks.Add(Hook(0x8002, 0x8002, 0)); ruleHooks.Add(Hook(0x800c, 0x800c, 0)); }
            catch { Clear(ruleHooks); throw; }
        }
        internal void Borders(bool enabled) {
            if (enabled && foreground == IntPtr.Zero) foreground = Hook(3, 3, 0);
            if (!enabled && foreground != IntPtr.Zero) { WindowNative.UnhookWinEvent(foreground); foreground = IntPtr.Zero; }
        }
        void OnEvent(IntPtr hook, uint evt, IntPtr h, int obj, int child, uint thread, uint time) {
            if (disposed || h == IntPtr.Zero || obj != 0 || child != 0) return;
            if (evt == 3) reorder = true;
            else {
                if (evt != 0x8001 && WindowNative.Root(h) != h) return;
                pending.Add(h);
            }
            if (!timer.Enabled) timer.Start();
        }
        public void Dispose() {
            disposed = true; timer.Dispose(); pending.Clear(); Clear(ruleHooks); Borders(false);
            foreach (var list in processes.Values) Clear(list); processes.Clear();
        }
    }
}
