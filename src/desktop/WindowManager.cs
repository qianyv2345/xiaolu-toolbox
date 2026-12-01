using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Media;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed class WindowManager : IDisposable {
        readonly Settings settings;
        readonly Func<int,string> toolboxConflict;
        readonly Func<string> resolveDirectory;
        readonly Func<Palette> palette;
        readonly Control dispatcher;
        readonly string property = "Xiaolu.WindowManager." + Guid.NewGuid().ToString("N");
        readonly Dictionary<IntPtr,ManagedWindow> windows = new Dictionary<IntPtr,ManagedWindow>();
        readonly Dictionary<WindowRule,string> ruleStamps = new Dictionary<WindowRule,string>();
        long serial;
        WindowManagerEvents events;
        WindowKeyHost keys;
        FileSystemWatcher profileWatch;
        Timer profileDebounce;
        WindowOverlay toast, locator;
        bool listening, suspended, disposed, displaySubscribed, needsDefault;
        string ruleConfig = "";
        internal WindowOptions Options { get; private set; }
        internal List<WindowMonitor> Monitors { get; private set; }
        internal IEnumerable<ManagedWindow> Windows { get { return windows.Values; } }
        internal int RegisteredCount { get { return keys == null ? 0 : keys.Count; } }
        internal bool Running { get { return listening; } }
        internal int EnumerationCount { get; private set; }
        internal string LastMessage = "", KeyWarning = "";
        internal event Action Changed;
        internal WindowManager(Settings prefs, Control host, Func<int,string> conflict, Func<string> directory, Func<Palette> theme) {
            settings = prefs; dispatcher = host; toolboxConflict = conflict; resolveDirectory = directory; palette = theme;
            Options = WindowOptions.Read(prefs.WindowManagement);
            needsDefault = Data.Get(prefs.WindowManagement, "keys") == null;
            Monitors = new List<WindowMonitor>();
        }
        internal void Start(bool inBackground) {
            suspended = inBackground && !Options.Background;
            if (Options.Enabled) {
                PrepareDefault();
                EnsureEvents();
                if (!suspended) StartListening();
                UpdateRules();
            }
        }
        void EnsureEvents() {
            if (events == null) events = new WindowManagerEvents(ProcessEvents);
            if (!displaySubscribed) {
                Microsoft.Win32.SystemEvents.DisplaySettingsChanged += OnDisplaysChanged; displaySubscribed = true;
            }
            if (Monitors.Count == 0) RefreshMonitors();
        }
        void OnDisplaysChanged(object sender, EventArgs e) {
            if (disposed || !dispatcher.IsHandleCreated) return;
            try { dispatcher.BeginInvoke(new Action(() => { if (!disposed && events != null) { RefreshMonitors(); Refresh(); } })); }
            catch (InvalidOperationException) {}
        }
        internal void RefreshMonitors() { Monitors = WindowNative.Monitors(); }
        internal WindowMonitor Monitor(IntPtr h) {
            IntPtr handle = WindowNative.MonitorFromWindow(h, 2);
            return Monitors.FirstOrDefault(m => m.Handle == handle) ?? Monitors.FirstOrDefault(m => m.Primary) ?? Monitors.FirstOrDefault();
        }
        Func<int,string> Validator() {
            var resolve = WindowChord.ResolveKeys(resolveDirectory());
            return chord => {
                string error = WindowChord.Validate(chord);
                if (error.Length == 0) error = toolboxConflict(chord);
                if (error.Length == 0 && resolve.Contains(chord)) error = WindowChord.Describe(chord) + " 已用于达芬奇剪辑，请换一个组合。";
                return error;
            };
        }
        internal int DefaultForeground() {
            var check = Validator();
            var candidates = new[] { WindowChord.Default, WindowChord.Win | (int)(Keys.Control | Keys.T),
                (int)(Keys.Control | Keys.Alt | Keys.Shift | Keys.T), WindowChord.Win | (int)(Keys.Alt | Keys.T) };
            var host = keys ?? new WindowKeyHost();
            try { return candidates.FirstOrDefault(c => check(c).Length == 0 && host.Available(c)); }
            finally { if (host != keys) host.Dispose(); }
        }
        internal void PrepareDefault() {
            if (!needsDefault) return;
            int chord = DefaultForeground();
            Options.KeysByAction[0] = chord; needsDefault = false;
            if (chord != WindowChord.Default) LastMessage = chord == 0 ? "候选组合均已被占用，请在「全局快捷键」录入按键。"
                : "Ctrl+Alt+T 已被占用。当前窗口置顶使用 " + WindowChord.Describe(chord) + "。";
        }
        void StartListening() {
            if (keys != null) return;
            keys = new WindowKeyHost { Pressed = Execute };
            KeyWarning = keys.Reconcile(Options.KeysByAction, Validator());
            listening = true;
            WatchProfile();
            if (KeyWarning.Length > 0) Report(KeyWarning, IntPtr.Zero, true);
        }
        void StopListening() {
            if (profileWatch != null) { profileWatch.Dispose(); profileWatch = null; }
            if (profileDebounce != null) { profileDebounce.Dispose(); profileDebounce = null; }
            if (keys != null) { keys.Dispose(); keys = null; }
            listening = false;
        }
        void WatchProfile() {
            string path = resolveDirectory();
            if (profileWatch != null && String.Equals(profileWatch.Path, path, StringComparison.OrdinalIgnoreCase)) return;
            if (profileWatch != null) { profileWatch.Dispose(); profileWatch = null; }
            if (!Directory.Exists(path)) return;
            if (profileDebounce == null) {
                profileDebounce = new Timer { Interval = 500 };
                profileDebounce.Tick += (s,e) => {
                    profileDebounce.Stop(); if (!listening || disposed || keys == null) return;
                    string issue = keys.Reconcile(Options.KeysByAction, Validator());
                    if (issue != KeyWarning) { KeyWarning = issue; Report(issue.Length == 0 ? "快捷键已恢复。" : issue, IntPtr.Zero, issue.Length > 0); }
                };
            }
            try {
                profileWatch = new FileSystemWatcher(path, "*.xml") { SynchronizingObject = dispatcher,
                    NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName };
                FileSystemEventHandler change = (s,e) => {
                    if (!listening || profileDebounce == null) return;
                    var renamed = e as RenamedEventArgs;
                    if (!ProfileFile(e.Name) && (renamed == null || !ProfileFile(renamed.OldName))) return;
                    profileDebounce.Stop(); profileDebounce.Start();
                };
                profileWatch.Changed += change; profileWatch.Created += change; profileWatch.Deleted += change;
                profileWatch.Renamed += (s,e) => change(s,e); profileWatch.EnableRaisingEvents = true;
            } catch (Exception e) {
                if (!(e is IOException || e is ArgumentException || e is UnauthorizedAccessException)) throw;
                if (profileWatch != null) { profileWatch.Dispose(); profileWatch = null; }
                LastMessage = "达芬奇快捷键已检查。方案目录暂不可监听，编辑窗口快捷键时会再次检查。";
            }
        }
        static bool ProfileFile(string name) {
            return String.Equals(name,"keyboard.preset.xml",StringComparison.OrdinalIgnoreCase) || String.Equals(name,"config.user.xml",StringComparison.OrdinalIgnoreCase);
        }
        internal void BackgroundChanged(bool background) {
            bool next = background && !Options.Background;
            if (suspended == next || disposed) return;
            suspended = next;
            if (!Options.Enabled) return;
            if (suspended) StopListening(); else StartListening();
            UpdateRules(); Notify();
        }
        void Persist(WindowOptions next) {
            var old = settings.WindowManagement;
            settings.WindowManagement = Data.Obj(next.Write());
            try { settings.Save(); } catch { settings.WindowManagement = old; throw; }
        }
        internal void Configure(WindowOptions next, bool inBackground) {
            if (needsDefault) {
                bool automatic = next.KeysByAction[0] == WindowChord.Default;
                PrepareDefault();
                if (automatic) next.KeysByAction[0] = Options.KeysByAction[0];
            }
            bool oldEnabled = Options.Enabled, want = next.Enabled && (!inBackground || next.Background);
            bool keysChanged = !Options.KeysByAction.SequenceEqual(next.KeysByAction);
            if (keysChanged || (want && !listening)) {
                WindowKeyHost host = keys ?? new WindowKeyHost { Pressed = Execute };
                try { host.Configure(next.KeysByAction, Validator(), () => Persist(next), want); }
                catch { if (host != keys) host.Dispose(); throw; }
                if (want) { keys = host; listening = true; KeyWarning = ""; }
                else if (host != keys) host.Dispose();
            } else Persist(next);
            Options = next; suspended = inBackground && !next.Background;
            if (!want) StopListening();
            if (next.Enabled) {
                EnsureEvents(); if (listening) WatchProfile(); UpdateRules(); Refresh();
            } else if (oldEnabled || events != null) {
                string errors = ReleaseWindows(true);
                StopEvents(); KeyWarning = ""; ruleConfig = "";
                if (errors.Length > 0) LastMessage = errors;
            }
            Notify();
        }
        void StopEvents() {
            if (displaySubscribed) { Microsoft.Win32.SystemEvents.DisplaySettingsChanged -= OnDisplaysChanged; displaySubscribed = false; }
            if (events != null) { events.Dispose(); events = null; }
            if (locator != null) { locator.Dispose(); locator = null; }
            if (toast != null) { toast.Dispose(); toast = null; }
        }
        void Notify() { if (Changed != null && !disposed) Changed(); }
        void Report(string text, IntPtr h, bool error = false) {
            LastMessage = text;
            var monitor = Monitor(h);
            if ((Options.Toast || error) && monitor != null && !disposed) {
                if (toast == null) toast = new WindowOverlay(false);
                toast.Message(text, monitor, palette());
            }
            Notify();
        }
        internal bool Valid(ManagedWindow w) {
            uint pid;
            return w != null && WindowNative.IsWindow(w.Handle) && WindowNative.GetProp(w.Handle, property) == w.Token &&
                WindowNative.GetWindowThreadProcessId(w.Handle, out pid) == w.Id.Thread && pid == w.Id.Pid;
        }
        ManagedWindow Track(WindowIdentity id) {
            ManagedWindow w;
            if (windows.TryGetValue(id.Handle, out w)) { if (Valid(w)) return w; Forget(w); }
            w = new ManagedWindow(id, new IntPtr(++serial));
            try { events.WatchProcess(id.Pid); }
            catch (InvalidOperationException e) { LastMessage = e.Message + "。可手动刷新窗口列表。"; }
            try {
                WindowNative.Check(WindowNative.SetProp(id.Handle, property, w.Token), "无法标记该窗口");
                if (!Valid(w) || WindowNative.Class(id.Handle) != id.ClassName) throw new InvalidOperationException("窗口已被重新创建，请重新选择。");
                windows.Add(id.Handle, w);
            } catch {
                if (WindowNative.GetProp(id.Handle, property) == w.Token) WindowNative.RemoveProp(id.Handle, property);
                if (!windows.Values.Any(other => other.Id.Pid == id.Pid)) events.ForgetProcess(id.Pid);
                throw;
            }
            return w;
        }
        void Forget(ManagedWindow w) {
            if (w.Border != null) { w.Border.Dispose(); w.Border = null; }
            ManagedWindow current;
            if (!windows.TryGetValue(w.Handle, out current) || !Object.ReferenceEquals(current,w)) return;
            if (Valid(w)) WindowNative.RemoveProp(w.Handle, property);
            windows.Remove(w.Handle);
            if (events != null && !windows.Values.Any(other => other.Id.Pid == w.Id.Pid)) events.ForgetProcess(w.Id.Pid);
        }
        void Guard(ManagedWindow w) {
            if (!Valid(w)) throw new InvalidOperationException("窗口已关闭或已重新创建，请刷新后选择。");
            if (WindowNative.IsHungAppWindow(w.Handle)) throw new InvalidOperationException("窗口暂未响应，请稍后重试。");
        }
        ManagedWindow Target(IntPtr handle) {
            if (!Options.Enabled || events == null) throw new InvalidOperationException("请先启用窗口管理。");
            var id = WindowNative.Identify(handle);
            if (id == null) throw new InvalidOperationException("请选用普通应用主窗口。桌面、工具箱和临时弹窗无法受管。");
            if (WindowNative.IsHungAppWindow(id.Handle)) throw new InvalidOperationException("窗口暂未响应，请稍后重试。");
            var w = Track(id); Guard(w); return w;
        }
        void SetPin(ManagedWindow w, bool pin) {
            Guard(w);
            if (!pin && w.Hidden) RestoreVisibility(w);
            if (WindowNative.IsTop(w.Handle) != pin) WindowNative.SetTop(w.Handle, pin);
            w.LastTop = pin == w.OriginalTop ? (bool?)null : pin;
            w.PinManaged = pin;
        }
        internal void Toggle(IntPtr h) {
            var w = Target(h);
            try {
                bool pin = !WindowNative.IsTop(w.Handle); SetPin(w, pin);
                if (Options.Sound) SystemSounds.Asterisk.Play();
                Report((pin ? "已置顶　" : "已取消置顶　") + w.Id.Title, w.Handle);
            } finally { Finish(w); }
        }
        internal void Unpin(ManagedWindow w) { try { SetPin(w, false); } finally { Finish(w); } }
        internal void Opacity(ManagedWindow w, int percent) { Guard(w); try { w.ApplyAlpha(percent); } finally { Finish(w); } }
        internal void ResetOpacity(ManagedWindow w) { Guard(w); try { w.RestoreAlpha(); } finally { Finish(w); } }
        void Finish(ManagedWindow w) {
            if (!Valid(w) || !w.Needed) Forget(w); else UpdateBorder(w);
            UpdateBorderHook(); Notify();
        }
        void RestoreVisibility(ManagedWindow w) {
            Guard(w);
            if (w.Hidden && !WindowNative.IsWindowVisible(w.Handle)) WindowNative.Show(w.Handle, true);
            w.Hidden = false;
        }
        internal void SetHidden(ManagedWindow w, bool hide) {
            Guard(w);
            if (hide && w.PinManaged && WindowNative.IsTop(w.Handle) && WindowNative.IsWindowVisible(w.Handle) && !WindowNative.IsIconic(w.Handle)) {
                WindowNative.Show(w.Handle, false); w.Hidden = true;
            } else if (!hide && w.Hidden) RestoreVisibility(w);
            Finish(w);
        }
        internal void Batch(WindowAction action) {
            var failed = new List<string>(); int count = 0;
            foreach (var w in windows.Values.ToArray()) {
                if (!Valid(w)) { Forget(w); continue; }
                try {
                    if (action == WindowAction.UnpinAll && w.PinManaged) { Unpin(w); count++; }
                    else if (action == WindowAction.Show && w.Hidden) { SetHidden(w, false); count++; }
                    else if (action == WindowAction.Hide && w.PinManaged && !w.Hidden && WindowNative.IsTop(w.Handle) &&
                             WindowNative.IsWindowVisible(w.Handle) && !WindowNative.IsIconic(w.Handle)) { SetHidden(w, true); count++; }
                } catch (InvalidOperationException e) { failed.Add(w.Id.ProcessName + "：" + e.Message); }
            }
            Report(WindowOptions.Labels[(int)action] + "，已处理 " + count + " 个窗口。" + String.Join("　", failed), WindowNative.GetForegroundWindow(), failed.Count > 0);
        }
        internal void Locate(ManagedWindow w) {
            Guard(w);
            if (w.Hidden || !WindowNative.IsWindowVisible(w.Handle) || WindowNative.IsIconic(w.Handle) || WindowNative.Cloaked(w.Handle))
                throw new InvalidOperationException("窗口已隐藏、最小化或位于其他桌面，请先恢复窗口。");
            var m = Monitor(w.Handle); if (m == null) return;
            if (locator == null) locator = new WindowOverlay(true);
            locator.Outline(w.Handle, WindowNative.Bounds(w.Handle, true), palette().Accent, Math.Max(3, 5 * m.Dpi / 96), 1200);
            Report(w.Id.Title + "　·　" + m.Label, w.Handle);
        }
        internal WindowPosition Capture(ManagedWindow w) {
            Guard(w); var m = Monitor(w.Handle);
            if (m == null) throw new InvalidOperationException("当前没有可用显示器。");
            return WindowNative.Position(w.Handle, m);
        }
        WindowMonitor Destination(WindowPosition p, IntPtr h) {
            WindowMonitor m = !String.IsNullOrEmpty(p.MonitorId)
                ? Monitors.FirstOrDefault(item => String.Equals(item.Id, p.MonitorId, StringComparison.OrdinalIgnoreCase))
                : Monitors.FirstOrDefault(item => item.Device == p.Device);
            return m ?? Monitor(h);
        }
        void MoveTo(ManagedWindow w, WindowPosition p, WindowMonitor m) {
            Guard(w); if (m == null) throw new InvalidOperationException("当前没有可用显示器。");
            Rectangle target = p.Fit(m);
            if (WindowNative.IsIconic(w.Handle)) {
                var original = w.OriginalPosition ?? Capture(w);
                WindowNative.MoveMinimized(w.Handle, target, m);
                w.OriginalPosition = original; w.LastMinimizedPosition = Capture(w); w.LastBounds = target; w.PendingPosition = null; return;
            }
            if (WindowNative.IsZoomed(w.Handle)) {
                var current = Monitor(w.Handle);
                if (current != null && current.Handle != m.Handle) {
                    var original = w.OriginalPosition ?? Capture(w);
                    MoveMaximized(w.Handle, current, m);
                    w.OriginalPosition = original; w.LastBounds = WindowNative.Bounds(w.Handle);
                }
                w.PendingPosition = p; return; // Apply the saved normal size when the user unmaximizes.
            }
            if (WindowNative.Bounds(w.Handle) != target) {
                var original = w.OriginalPosition ?? Capture(w);
                WindowNative.Move(w.Handle, target);
                w.OriginalPosition = original; w.LastBounds = WindowNative.Bounds(w.Handle);
            }
            w.PendingPosition = w.LastMinimizedPosition = null;
        }
        static void MoveMaximized(IntPtr h, WindowMonitor source, WindowMonitor dest) {
            var bounds = WindowNative.Bounds(h); var work = source.Work;
            // Include the native maximized resize borders. SWP_NOACTIVATE also works for an inactive maximized window.
            double scale = dest.Dpi / (double)source.Dpi;
            var target = Rectangle.FromLTRB(dest.Work.Left + (int)Math.Round((bounds.Left-work.Left)*scale),
                dest.Work.Top + (int)Math.Round((bounds.Top-work.Top)*scale), dest.Work.Right + (int)Math.Round((bounds.Right-work.Right)*scale),
                dest.Work.Bottom + (int)Math.Round((bounds.Bottom-work.Bottom)*scale));
            WindowNative.Move(h,target);
        }
        internal void MoveNext(ManagedWindow w) {
            Guard(w); RefreshMonitors();
            if (Monitors.Count < 2) throw new InvalidOperationException("当前只检测到一块显示器。");
            var current = Monitor(w.Handle);
            var dest = Monitors[(Monitors.IndexOf(current) + 1) % Monitors.Count];
            var p = Capture(w); p.Device = dest.Device; p.MonitorId = dest.Id;
            MoveTo(w, p, dest); Finish(w);
            Report((WindowNative.IsIconic(w.Handle) ? "还原窗口时将显示在" : "已移动至") + dest.Label, w.Handle);
        }
        internal void Execute(WindowAction action) {
            if (!listening) return;
            IntPtr h = WindowNative.GetForegroundWindow();
            ManagedWindow w = null;
            try {
                switch (action) {
                    case WindowAction.Foreground: Toggle(h); break;
                    case WindowAction.Pointer: Toggle(WindowNative.PointerWindow()); break;
                    case WindowAction.ResetOpacity:
                        if (windows.TryGetValue(WindowNative.Root(h), out w) && Valid(w)) ResetOpacity(w);
                        else Report("当前窗口没有工具箱设置的透明度。", h);
                        break;
                    case WindowAction.NextMonitor: w = Target(h); MoveNext(w); break;
                    default: Batch(action); break;
                }
            } catch (Exception e) { if (w != null && !w.Needed) Forget(w); Report(e.Message, h, true); }
        }
        void UpdateBorderHook() {
            if (events != null) events.Borders(Options.Border && windows.Values.Any(w => w.PinManaged));
        }
        void UpdateBorder(ManagedWindow w) {
            bool show = Options.Border && w.PinManaged && !w.Hidden && WindowNative.IsTop(w.Handle) &&
                WindowNative.IsWindowVisible(w.Handle) && !WindowNative.IsIconic(w.Handle) && !WindowNative.Cloaked(w.Handle);
            if (!show) { if (w.Border != null) { w.Border.Dispose(); w.Border = null; } return; }
            var m = Monitor(w.Handle); if (m == null) return;
            if (w.Border == null) w.Border = new WindowOverlay(true);
            Color color = String.IsNullOrEmpty(Options.BorderColor) ? palette().Accent : ColorTranslator.FromHtml(Options.BorderColor);
            w.Border.Outline(w.Handle, WindowNative.Bounds(w.Handle, true), color, Math.Max(1, Options.Thickness * m.Dpi / 96));
        }
        internal void Refresh() {
            if (events == null) return;
            ProcessEvents(windows.Keys.ToArray(), true);
        }
        void UpdateRules() {
            bool on = listening && Options.Rules.Any(r => r.Effective(Options));
            try { events.Rules(on); }
            catch (InvalidOperationException e) { on = false; LastMessage = e.Message + "。当前仍可手动置顶。"; }
            string config = on ? Data.Serialize(Data.Map("pin",Options.RulesOn,"positions",Options.PositionsOn,"rules",Options.Rules.Select(r=>r.Write()).ToArray())) : "";
            ruleStamps.Clear();
            if (on) foreach (var r in Options.Rules.Where(rule=>rule.Effective(Options))) {
                ruleStamps.Add(r,Data.Serialize(Data.Map("match",r.Write(),"pin",Options.RulesOn,"positions",Options.PositionsOn)));
            }
            if (config != ruleConfig) {
                ruleConfig = config;
                if (on) {
                    foreach (var w in windows.Values) if (w.RuleStamp!=null&&!ruleStamps.ContainsValue(w.RuleStamp)) w.RuleStamp=null;
                    var handles = new List<IntPtr>(); EnumerationCount++;
                    WindowNative.EnumWindows((h,unused) => { handles.Add(h); return true; }, IntPtr.Zero);
                    ProcessEvents(handles.ToArray(), false);
                } else if (!suspended) {
                    foreach (var w in windows.Values.ToArray()) { if (w.RuleStamp != null) w.PendingPosition = null; w.RuleStamp = null; if (!w.Needed) Forget(w); }
                }
            }
            UpdateBorderHook();
        }
        void ApplyRule(WindowIdentity id, WindowRule r) {
            var w = Track(id);
            string stamp = ruleStamps[r];
            if (w.RuleStamp == stamp) return;
            Guard(w); w.RuleStamp = stamp; // A title change or manual unpin must not reassert the same rule.
            var failures = new List<string>();
            try { if (Options.RulesOn && r.Pin) SetPin(w, true); } catch (InvalidOperationException e) { failures.Add(e.Message); }
            try { if (Options.RulesOn && r.Opacity > 0) w.ApplyAlpha(r.Opacity); } catch (InvalidOperationException e) { failures.Add(e.Message); }
            try { if (Options.PositionsOn && r.Position != null) MoveTo(w, r.Position, Destination(r.Position, w.Handle)); }
            catch (InvalidOperationException e) { failures.Add(e.Message); }
            if (failures.Count > 0) Report(id.ProcessName + "：" + String.Join("　", failures), id.Handle, true);
        }
        void ProcessEvents(IntPtr[] handles, bool order) {
            if (events == null || disposed) return;
            bool changed = false;
            foreach (IntPtr h in handles) {
                ManagedWindow w;
                windows.TryGetValue(h, out w);
                try {
                    if (w != null && !Valid(w)) { Forget(w); w = null; changed = true; }
                    if (w != null) {
                        w.Id.Title = WindowNative.Title(h);
                        if (w.Hidden && WindowNative.IsWindowVisible(h)) w.Hidden = false;
                        if (w.PinManaged && !WindowNative.IsTop(h)) { w.PinManaged = false; w.LastTop = null; }
                        if (w.PendingPosition != null && !WindowNative.IsIconic(h) && !WindowNative.IsZoomed(h))
                            MoveTo(w, w.PendingPosition, Destination(w.PendingPosition, h));
                        changed = true;
                    }
                    if (ruleConfig.Length != 0 && WindowNative.IsWindowVisible(h) && !WindowNative.Cloaked(h)) {
                        var id = w == null ? null : w.Id;
                        if (id == null) {
                            string title=WindowNative.Title(h), cls=WindowNative.Class(h);
                            if (ruleStamps.Keys.Any(r=>(r.ClassName.Length==0||r.ClassName==cls) &&
                                (r.Title.Length==0||title.IndexOf(r.Title,StringComparison.OrdinalIgnoreCase)>=0))) id=WindowNative.Identify(h);
                        }
                        var rule = id == null ? null : Options.Rules.FirstOrDefault(r => ruleStamps.ContainsKey(r) && r.Matches(id));
                        if (rule != null) { ApplyRule(id, rule); changed = true; windows.TryGetValue(h, out w); }
                    }
                    if (w != null) { if (!w.Needed) Forget(w); else if (!order) UpdateBorder(w); }
                } catch (Exception e) { Report(e.Message, h, true); }
            }
            if (order) foreach (var w in windows.Values.ToArray()) if (Valid(w)) UpdateBorder(w);
            UpdateBorderHook(); if (changed || order) Notify();
        }
        string ReleaseWindows(bool restore) {
            var failures = new List<string>();
            foreach (var w in windows.Values.ToArray()) {
                if (Valid(w)) {
                    Action<Action> attempt = work => { try { Guard(w); work(); } catch (Exception e) { failures.Add(w.Id.ProcessName + "：" + e.Message); } };
                    if (w.Hidden) {
                        // A non-responsive target can process a queued non-activating show after the toolbox exits.
                        try { RestoreVisibility(w); } catch (Exception e) {
                            if (!Valid(w) || !WindowNative.ShowWindowAsync(w.Handle, 8)) failures.Add(w.Id.ProcessName + "：" + e.Message);
                        }
                    }
                    if (restore) {
                        if (w.OriginalAlpha.HasValue) attempt(() => w.RestoreAlpha());
                        if (w.LastTop.HasValue) attempt(() => { if (WindowNative.IsTop(w.Handle) == w.LastTop.Value) WindowNative.SetTop(w.Handle, w.OriginalTop); });
                        if (w.OriginalPosition != null && w.LastBounds.HasValue) attempt(() => {
                            var m = Destination(w.OriginalPosition, w.Handle); if (m == null) return;
                            if (WindowNative.IsIconic(w.Handle)) {
                                if (w.LastMinimizedPosition != null && Data.Serialize(Capture(w).Write()) == Data.Serialize(w.LastMinimizedPosition.Write()))
                                    WindowNative.MoveMinimized(w.Handle, w.OriginalPosition.Fit(m), m);
                            } else if (WindowNative.Bounds(w.Handle) == w.LastBounds.Value) {
                                if (WindowNative.IsZoomed(w.Handle)) MoveMaximized(w.Handle, Monitor(w.Handle), m);
                                else WindowNative.Move(w.Handle, w.OriginalPosition.Fit(m));
                            }
                        });
                    }
                }
                Forget(w);
            }
            return String.Join("　", failures);
        }
        public void Dispose() {
            if (disposed) return;
            disposed = true; StopListening(); LastMessage = ReleaseWindows(Options.RestoreOnExit); StopEvents();
        }
    }
}
