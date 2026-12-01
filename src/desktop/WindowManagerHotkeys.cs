using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal static class WindowChord {
        internal const int Win = 0x80000;
        internal const int Default = (int)(Keys.Control | Keys.Alt | Keys.T);
        internal static uint Modifiers(int value) {
            return ((value & (int)Keys.Control) != 0 ? 2u : 0) | ((value & (int)Keys.Alt) != 0 ? 1u : 0)
                | ((value & (int)Keys.Shift) != 0 ? 4u : 0) | ((value & Win) != 0 ? 8u : 0);
        }
        internal static int FromMessage(IntPtr param) {
            long v = param.ToInt64();
            return (int)((v >> 16) & 255) | ((v & 2) != 0 ? (int)Keys.Control : 0) | ((v & 1) != 0 ? (int)Keys.Alt : 0)
                | ((v & 4) != 0 ? (int)Keys.Shift : 0) | ((v & 8) != 0 ? Win : 0);
        }
        internal static string Describe(int chord) {
            if (chord == 0) return "未绑定";
            return ((chord & Win) != 0 ? "Win + " : "") + new KeysConverter().ConvertToString((Keys)(chord & ~Win));
        }
        internal static bool ModifierKey(Keys k) {
            return k == Keys.ShiftKey || k == Keys.ControlKey || k == Keys.Menu || k == Keys.LWin || k == Keys.RWin ||
                (k >= Keys.LShiftKey && k <= Keys.RMenu);
        }
        internal static string Validate(int c) {
            if (c == 0) return "";
            Keys key = (Keys)(c & 65535);
            uint mods = Modifiers(c);
            if ((c & ~(255 | Win | (int)(Keys.Shift | Keys.Control | Keys.Alt))) != 0 || key < Keys.Back || ModifierKey(key) || key == Keys.None ||
                !Enum.IsDefined(typeof(Keys), key)) return "请录入带有普通键的有效组合。";
            if ((mods == 0 || mods == 4) && !(key >= Keys.F1 && key <= Keys.F24)) return "请搭配 Ctrl、Alt 或 Win，以保留打字与剪辑按键。";
            if (key == Keys.F12 || ((mods==1 || mods==5) && key==Keys.Tab) || (mods==1 && (key==Keys.F4 || key==Keys.Escape || key==Keys.Space)) ||
                (mods==3 && key==Keys.Delete) || ((mods==2 || mods==6) && key==Keys.Escape) ||
                (mods==8 && (key>=Keys.D0 && key<=Keys.D9 || new[]{Keys.A,Keys.D,Keys.E,Keys.G,Keys.I,Keys.L,Keys.M,Keys.P,Keys.R,Keys.S,
                    Keys.T,Keys.U,Keys.V,Keys.X,Keys.Tab,Keys.Space,Keys.Up,Keys.Down,Keys.Left,Keys.Right,Keys.PrintScreen}.Contains(key))) ||
                (mods==12 && key==Keys.S) || (mods==10 && (key==Keys.D || key==Keys.F4 || key==Keys.Left || key==Keys.Right)))
                return "该组合由 Windows 保留，请更换快捷键。";
            return "";
        }
        internal static HashSet<int> ResolveKeys(string directory) {
            var result = new HashSet<int>();
            // Common edit, transport, trim, page and timeline bindings also work with a built-in preset.
            foreach (Keys key in new[] { Keys.A, Keys.B, Keys.C, Keys.D, Keys.F, Keys.I, Keys.J, Keys.K, Keys.L, Keys.M, Keys.O,
                Keys.S, Keys.T, Keys.V, Keys.X, Keys.Y, Keys.Z, Keys.Back, Keys.Delete, Keys.Home, Keys.End, Keys.Left, Keys.Right,
                Keys.OemOpenBrackets, Keys.OemCloseBrackets, Keys.Oemplus, Keys.OemMinus }) result.Add((int)(Keys.Control | key));
            foreach (Keys key in new[] { Keys.D, Keys.F, Keys.I, Keys.N, Keys.O, Keys.S, Keys.T, Keys.V, Keys.Z }) result.Add((int)(Keys.Control | Keys.Shift | key));
            for (Keys key = Keys.D1; key <= Keys.D9; key++) { result.Add((int)(Keys.Shift | key)); result.Add((int)(Keys.Alt | key)); }
            for (Keys key = Keys.F1; key <= Keys.F11; key++) result.Add((int)key);
            bool loaded = false;
            try {
                foreach (uint qt in ResolveShortcuts.Read(directory).FirstStrokes) {
                    // Qt stores Meta and the numeric keypad separately from Ctrl/Alt/Shift.
                    uint plain = qt & ~0x30000000u;
                    int win = (qt & 0x10000000u) != 0 ? Win : 0;
                    try { result.Add((int)ResolveShortcuts.ToKeys(plain | ((qt & 0x20000000u) != 0 ? 0x10000000u : 0)) | win); }
                    catch (InvalidOperationException) {
                        Keys extra;
                        switch (plain & 0x01ffffff) {
                            case 0x2d: extra = Keys.OemMinus; break; case 0x3d: case 0x2b: extra = Keys.Oemplus; break;
                            case 0x60: extra = Keys.Oemtilde; break; case 0x01000006: extra = Keys.Insert; break;
                            case 0x01000016: extra = Keys.PageUp; break; case 0x01000017: extra = Keys.PageDown; break;
                            default: continue;
                        }
                        result.Add((int)(ResolveShortcuts.ToKeys((plain & 0x0e000000u) | 0x41u) & Keys.Modifiers) | (int)extra | win);
                    }
                }
                loaded = true;
            } catch (IOException) {} catch (UnauthorizedAccessException) {} catch (FormatException) {} catch (System.Xml.XmlException) {} catch (ArgumentException) {} catch (InvalidDataException) {}
            if (!loaded && Directory.Exists(directory)) result.Add(Default); // Resolve's Fairlight sessionTrackStop binding.
            return result;
        }
    }

    internal sealed class WindowKeyHost : NativeWindow, IDisposable {
        [DllImport("user32", SetLastError=true)] static extern bool RegisterHotKey(IntPtr hwnd, int id, uint modifiers, uint key);
        [DllImport("user32")] static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        readonly Dictionary<int,int> ids = new Dictionary<int,int>();
        readonly Dictionary<int,WindowAction> routes = new Dictionary<int,WindowAction>();
        internal Action<WindowAction> Pressed;
        internal WindowKeyHost() { CreateHandle(new CreateParams { Caption = "Xiaolu Window Management", Parent = new IntPtr(-3) }); }
        internal int Count { get { return ids.Count; } }
        internal bool Has(int chord) { return ids.ContainsKey(chord); }
        internal bool Available(int chord) {
            if (Has(chord)) return true;
            try { Reserve(chord); Release(chord); return true; }
            catch (InvalidOperationException) { return false; }
        }
        int Reserve(int chord) {
            int id = 0x5800;
            while (ids.ContainsValue(id)) id++;
            if (!RegisterHotKey(Handle, id, WindowChord.Modifiers(chord) | 0x4000u, (uint)(chord & 255)))
                throw new InvalidOperationException(WindowChord.Describe(chord) + " 已被系统或其他程序占用。");
            ids.Add(chord, id); return id;
        }
        void Release(int chord) { UnregisterHotKey(Handle, ids[chord]); ids.Remove(chord); }
        // Stage new chords while all old ones are still owned. Swapping two actions needs no re-registration.
        internal void Configure(int[] keys, Func<int,string> conflict, Action save, bool keep) {
            var desired = new Dictionary<int,WindowAction>();
            var added = new List<int>();
            try {
                for (int i = 0; i < keys.Length; i++) {
                    int chord = keys[i]; if (chord == 0) continue;
                    string issue = conflict(chord);
                    if (issue.Length != 0) throw new InvalidOperationException(WindowOptions.Labels[i] + "：" + issue);
                    if (desired.ContainsKey(chord)) throw new InvalidOperationException(WindowChord.Describe(chord) + " 已绑定其他窗口操作。");
                    desired.Add(chord, (WindowAction)i);
                    if (!ids.ContainsKey(chord)) { Reserve(chord); added.Add(chord); }
                }
                if (save != null) save();
            } catch { foreach (int chord in added) Release(chord); throw; }
            foreach (int chord in ids.Keys.ToArray()) if (!keep || !desired.ContainsKey(chord)) Release(chord);
            routes.Clear();
            if (keep) foreach (var pair in desired) routes.Add(pair.Key, pair.Value);
        }
        internal string Reconcile(int[] keys, Func<int,string> conflict) {
            var errors = new List<string>();
            var desired = new Dictionary<int,WindowAction>();
            for (int i = 0; i < keys.Length; i++) {
                int chord = keys[i]; if (chord == 0) continue;
                try {
                    string reason = conflict(chord);
                    if (reason.Length > 0) throw new InvalidOperationException(reason);
                    if (desired.ContainsKey(chord)) throw new InvalidOperationException("与另一窗口操作重复");
                    if (!Has(chord)) Reserve(chord);
                    desired.Add(chord, (WindowAction)i);
                } catch (InvalidOperationException error) { errors.Add(WindowOptions.Labels[i] + "：" + error.Message); }
            }
            foreach (int chord in ids.Keys.ToArray()) if (!desired.ContainsKey(chord)) Release(chord);
            routes.Clear(); foreach (var pair in desired) routes.Add(pair.Key, pair.Value);
            return String.Join("　", errors);
        }
        protected override void WndProc(ref Message message) {
            if (message.Msg == 0x0312) {
                int chord = WindowChord.FromMessage(message.LParam), id;
                WindowAction action;
                if (ids.TryGetValue(chord, out id) && message.WParam.ToInt32() == id && routes.TryGetValue(chord, out action) && Pressed != null) Pressed(action);
                return;
            }
            base.WndProc(ref message);
        }
        public void Dispose() { foreach (int chord in ids.Keys.ToArray()) Release(chord); routes.Clear(); DestroyHandle(); }
    }

    // While the recorder has focus, existing toolbox WM_HOTKEY messages are input too.
    // This avoids triggering a recording or a Resolve action during configuration.
    internal sealed class WindowKeyBox : TextBox, IMessageFilter {
        [DllImport("user32")] static extern short GetKeyState(int key);
        [StructLayout(LayoutKind.Sequential)] struct InputDevice { public ushort Page, Usage; public uint Flags; public IntPtr Target; }
        [StructLayout(LayoutKind.Sequential)] struct InputHeader { public uint Type, Size; public IntPtr Device, Param; }
        [StructLayout(LayoutKind.Sequential)] struct KeyboardPacket {
            public InputHeader Header; public ushort Scan, Flags, Reserved, Key; public uint Message, Extra;
        }
        [DllImport("user32")] static extern bool RegisterRawInputDevices(ref InputDevice device, uint count, uint size);
        [DllImport("user32")] static extern uint GetRawInputData(IntPtr raw, uint command, out KeyboardPacket packet, ref uint size, uint headerSize);
        bool raw;
        internal int Value;
        internal WindowKeyBox() { ReadOnly = true; ShortcutsEnabled = false; Width = 240; AccessibleName = "录入全局组合键"; }
        internal void ShowKey(int chord) { Value = chord; Text = WindowChord.Describe(chord); }
        protected override void OnEnter(EventArgs e) {
            base.OnEnter(e); Application.AddMessageFilter(this);
            // Foreground-only raw input also sees a chord registered to another application.
            // Never register INPUTSINK or suppress the target application's normal keyboard input.
            var device = new InputDevice { Page=1, Usage=6, Target=Handle };
            raw = RegisterRawInputDevices(ref device,1,(uint)Marshal.SizeOf(typeof(InputDevice)));
        }
        void StopCapture() {
            Application.RemoveMessageFilter(this);
            if (raw) { var d=new InputDevice{Page=1,Usage=6,Flags=1};RegisterRawInputDevices(ref d,1,(uint)Marshal.SizeOf(typeof(InputDevice)));raw=false; }
        }
        protected override void OnLeave(EventArgs e) { StopCapture(); base.OnLeave(e); }
        protected override void Dispose(bool disposing) { if (disposing) StopCapture(); base.Dispose(disposing); }
        protected override void WndProc(ref Message msg) {
            if (msg.Msg == 0xff && raw && Focused) {
                KeyboardPacket data;
                uint size=(uint)Marshal.SizeOf(typeof(KeyboardPacket));
                if (GetRawInputData(msg.LParam,0x10000003,out data,ref size,(uint)Marshal.SizeOf(typeof(InputHeader)))!=UInt32.MaxValue &&
                    data.Header.Type==1 && (data.Flags&1)==0 && data.Key<255) {
                    Keys k=(Keys)data.Key;
                    if (!WindowChord.ModifierKey(k) && k!=Keys.Tab && k!=Keys.Escape) CaptureKey(k | ModifierKeys);
                }
            }
            base.WndProc(ref msg);
        }
        void CaptureKey(Keys keys) { ShowKey((int)keys | (GetKeyState((int)Keys.LWin)<0 || GetKeyState((int)Keys.RWin)<0 ? WindowChord.Win : 0)); }
        public bool PreFilterMessage(ref Message msg) {
            if (Focused && msg.Msg == 0x0312) { ShowKey(WindowChord.FromMessage(msg.LParam)); return true; }
            return false;
        }
        protected override bool ProcessCmdKey(ref Message msg, Keys keys) {
            if (keys == Keys.Tab || keys == (Keys.Shift | Keys.Tab) || keys == Keys.Escape) return base.ProcessCmdKey(ref msg, keys);
            if (!WindowChord.ModifierKey(keys & Keys.KeyCode))
                CaptureKey(keys);
            return true;
        }
    }
}
