using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Xiaolu.Desktop;

internal static partial class WindowManagementSpec {
    [DllImport("user32")] static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint key);
    [DllImport("user32")] static extern bool UnregisterHotKey(IntPtr h, int id);
    [DllImport("user32")] static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
    [DllImport("user32")] static extern IntPtr GetDlgItem(IntPtr h, int id);
    [DllImport("user32", CharSet=CharSet.Unicode)] static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
    [DllImport("user32")] static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
    [DllImport("user32")] static extern bool SetForegroundWindow(IntPtr h);
    [DllImport("user32")] static extern bool SetProcessDPIAware();
    [DllImport("user32")] static extern uint MsgWaitForMultipleObjects(uint count, IntPtr handles, bool waitAll, uint timeout, uint mask);
    static int checks;
    static string dir;
    static void Check(bool value, string name) {
        if (!value) throw new Exception(name);
        checks++; Console.WriteLine("PASS " + name);
    }
    static void Pump(int ms) {
        var timer=Stopwatch.StartNew();
        while(timer.ElapsedMilliseconds<ms){ Application.DoEvents(); Thread.Sleep(10); }
    }
    static void IdleSample(WindowManager m,string mode) {
        int scans=m.EnumerationCount;
        using(var proc=Process.GetCurrentProcess()){
            var cpu=proc.TotalProcessorTime;var wall=Stopwatch.StartNew();
            while(wall.ElapsedMilliseconds<5000){
                Application.DoEvents();
                MsgWaitForMultipleObjects(0,IntPtr.Zero,false,(uint)Math.Max(1,5000-wall.ElapsedMilliseconds),0x4ff);
            }
            wall.Stop();
            double ms=(proc.TotalProcessorTime-cpu).TotalMilliseconds;
            Console.WriteLine("IDLE "+mode+" wall_ms="+wall.ElapsedMilliseconds+" process_cpu_ms="+ms+" full_scans="+(m.EnumerationCount-scans));
            Check(m.EnumerationCount==scans,"no idle scans "+mode);
        }
    }
    static void Until(Func<bool> condition,string name) {
        var t=Stopwatch.StartNew();
        while(!condition()&&t.ElapsedMilliseconds<4500)Pump(30);
        Check(condition(),name);
    }
    static void Reject(Action work, string name) {
        try{work();}catch(InvalidOperationException){Check(true,name);return;}
        throw new Exception(name);
    }
    static int Child(string prefix) {
        var screen=Screen.AllScreens.Last().WorkingArea;
        using(var a=new Form { Text=prefix+" A",StartPosition=FormStartPosition.Manual,Bounds=new Rectangle(screen.X+90,screen.Y+100,420,270) })
        using(var b=new Form { Text=prefix+" B",StartPosition=FormStartPosition.Manual,Bounds=new Rectangle(screen.X+600,screen.Y+120,370,250) })
        using(var other=new Form { Text=prefix+" untouched",StartPosition=FormStartPosition.Manual,Bounds=new Rectangle(screen.X+420,screen.Y+570,320,210) }) {
            a.Controls.Add(new TextBox { Dock=DockStyle.Fill,Text="Independent test document",Multiline=true });
            a.Shown+=(s,e)=>{b.Show();other.Show();};
            Application.Run(a);
        }
        return 0;
    }
    static IntPtr ByTitle(string name) {
        IntPtr found=IntPtr.Zero;
        WindowNative.EnumWindows((h,l)=>{if(WindowNative.Title(h)==name){found=h;return false;}return true;},IntPtr.Zero);
        return found;
    }
    static void Stroke(Keys key,bool up) { keybd_event((byte)key,0,up?2u:0,UIntPtr.Zero); }
    static void ExposeAtPointer(IntPtr target) {
        // Move only the fixture, leaving the desktop's physical pointer in place.
        for(int attempt=0;attempt<3;attempt++){
            if(WindowNative.Root(WindowNative.PointerWindow())==target)return;
            using(new WindowNative.PhysicalPixels(true)){
                Point mouse=Cursor.Position;var size=WindowNative.Bounds(target).Size;
                WindowNative.Move(target,new Rectangle(mouse.X-size.Width/2,mouse.Y-size.Height/2,size.Width,size.Height));
            }
            Pump(40);
        }
        if(WindowNative.Root(WindowNative.PointerWindow())!=target)throw new Exception("Test window could not be exposed under the physical pointer.");
    }
    static void Hotkey(Keys key,int downRepeats=1) {
        try{Stroke(Keys.ControlKey,false);Stroke(Keys.Menu,false);for(int i=0;i<downRepeats;i++){Stroke(key,false);Pump(24);}}
        finally{Stroke(key,true);Stroke(Keys.Menu,true);Stroke(Keys.ControlKey,true);}
        Pump(140);
    }
    static void Workbench(string executable) {
        // Load the actual delivery EXE beside the running user's instance, with isolated settings and backend polling off.
        var asm=Assembly.LoadFile(Path.GetFullPath(executable));var settings=asm.GetType("Xiaolu.Desktop.Settings");
        var flags=BindingFlags.Static|BindingFlags.NonPublic;settings.GetField("Folder",flags).SetValue(null,Settings.Folder);
        settings.GetField("FilePath",flags).SetValue(null,Settings.FilePath);
        var type=asm.GetType("Xiaolu.Desktop.MainForm");var inst=BindingFlags.Instance|BindingFlags.NonPublic;
        using(var form=(Form)Activator.CreateInstance(type,inst,null,new object[]{null,true},null)){
            form.Text="窗口管理验收 · "+FileVersionInfo.GetVersionInfo(executable).ProductVersion;
            var tray=(NotifyIcon)type.GetField("tray",inst).GetValue(form);tray.Visible=true;
            form.Shown+=(s,e)=>type.GetMethod("Navigate",inst).Invoke(form,new object[]{"窗口管理"});
            using(var control=new System.Windows.Forms.Timer{Interval=250}){
                control.Tick+=(s,e)=>{
                    string request=Path.Combine(dir,"ui-command.txt");
                    if(!File.Exists(request))return;
                    string cmd=File.ReadAllText(request).Trim();File.Delete(request);
                    if(cmd=="exit"){type.GetMethod("TestClose",inst).Invoke(form,null);return;}
                    if(cmd=="restore"){type.GetMethod("Restore",inst).Invoke(form,null);return;}
                    if(cmd=="tray"){form.Close();return;}
                    if(cmd=="min"){form.WindowState=FormWindowState.Minimized;return;}
                    if(cmd=="small"){form.Size=new Size(1100,720);return;}
                    var pal=asm.GetType("Xiaolu.Desktop.Palette");
                    var color=pal.GetMethod("Find",flags).Invoke(null,new object[]{cmd});
                    type.GetField("CurrentPalette",inst).SetValue(form,color);type.GetMethod("ApplyTheme",inst).Invoke(form,null);
                };control.Start();Application.Run(form);
            }
        }
    }
    static void LiveResolve() {
        var matches=new List<WindowIdentity>();
        WindowNative.EnumWindows((h,l)=>{
            if(WindowNative.Title(h)=="Xiaolu Window QA"){var id=WindowNative.Identify(h);if(id!=null&&id.ProcessName=="msedge")matches.Add(id);}
            return true;
        },IntPtr.Zero);
        if(matches.Count!=1)throw new Exception("Open one dedicated Edge app window titled Xiaolu Window QA first.");
        var browser=matches[0];var workspace=ResolveWorkspaceWindows.Read(true,true);
        using(var resolve=Process.GetProcessById(workspace.ProcessId))Console.WriteLine("Resolve "+resolve.MainModule.FileVersionInfo.FileVersion);
        Check(workspace.Windows.Length==2&&workspace.Windows.Select(w=>WindowNative.MonitorFromWindow(w.Handle,2)).Distinct().Count()==2,"two real Resolve workspace windows on different monitors");
        Check(!WindowNative.IsTop(browser.Handle)&&!WindowNative.IsIconic(browser.Handle),"dedicated Edge reference is an ordinary visible window");
        var initial=WindowNative.Bounds(browser.Handle);var beforeFocus=WindowNative.GetForegroundWindow();
        using(var host=new Form())
        using(var m=new WindowManager(Settings.Load(),host,c=>"",()=>ResolveShortcuts.DefaultDirectory,()=>Palette.All[3])){
            var ui=host.Handle;
            var opt=m.Options.Copy();opt.Enabled=true;opt.RulesOn=true;opt.KeysByAction[0]=0;
            opt.Rules.Add(new WindowRule{Path=browser.Path,ClassName=browser.ClassName,Title="Xiaolu Window QA",Pin=true});m.Configure(opt,false);
            try{
                Check(m.Windows.Count()==1&&m.Windows.Single().Handle==browser.Handle&&WindowNative.IsTop(browser.Handle),"native rule pins only the dedicated real browser");
                Check(beforeFocus==WindowNative.GetForegroundWindow(),"pinning Edge preserves the existing foreground window");
                var w=m.Windows.Single();
                foreach(var editor in workspace.Windows){
                    if(m.Monitor(browser.Handle).Handle!=WindowNative.MonitorFromWindow(editor.Handle,2))m.MoveNext(w);
                    bool raised=WindowNative.GetForegroundWindow()==editor.Handle||SetForegroundWindow(editor.Handle);
                    Pump(300);
                    var front=WindowNative.GetForegroundWindow();uint pid;WindowNative.GetWindowThreadProcessId(front,out pid);
                    var b=WindowNative.Bounds(browser.Handle,true);var center=new Point(b.Left+b.Width/2,b.Top+b.Height/2);
                    Check(editor.Bounds.Contains(center)&&WindowNative.Root(WindowNative.WindowFromPoint(center))==browser.Handle,"real Edge visible at overlapping screen point on "+m.Monitor(browser.Handle).Label);
                    Console.WriteLine("FOCUS "+m.Monitor(browser.Handle).Label+" requested="+raised+" exact="+(front==editor.Handle)+" resolve="+(pid==workspace.ProcessId));
                    if(!raised&&front!=editor.Handle)
                        throw new InvalidOperationException("Windows denied the test host's foreground request. This display's focus check is inconclusive.");
                    Check(front==editor.Handle,"the selected Resolve workspace has keyboard foreground while Edge stays visible");
                }
                m.Batch(WindowAction.Hide);Check(!WindowNative.IsWindowVisible(browser.Handle),"hide real reference window");
                var focus=WindowNative.GetForegroundWindow();m.Batch(WindowAction.Show);
                Check(WindowNative.IsWindowVisible(browser.Handle)&&WindowNative.IsTop(browser.Handle)&&focus==WindowNative.GetForegroundWindow(),"restore Edge over Resolve without focus change");
            }finally{
                m.Dispose();
                if(workspace.Windows.Any(w=>w.Handle==WindowNative.GetForegroundWindow())&&WindowNative.IsWindow(beforeFocus))SetForegroundWindow(beforeFocus);
            }
            Check(!WindowNative.IsTop(browser.Handle)&&WindowNative.Bounds(browser.Handle)==initial,"real browser original z-band and geometry restored on exit");
        }
    }
    static void Native() {
        var cfg=Settings.Load();var defaults=WindowOptions.Read(cfg.WindowManagement);
        Check(!defaults.Enabled&&!defaults.RulesOn&&!defaults.PositionsOn&&!defaults.Border&&!defaults.Sound&&defaults.Toast&&defaults.RestoreOnExit&&defaults.Background&&defaults.KeysByAction.Count(k=>k!=0)==1,"opt-in defaults and single shortcut");
        var data=Data.Obj(Data.Parse(File.ReadAllText(Settings.FilePath)));
        var prefix="WindowQA-"+Guid.NewGuid().ToString("N");
        string path=Assembly.GetExecutingAssembly().Location;
        using(var host=new Form())
        using(var target=Process.Start(new ProcessStartInfo(path,"child "+prefix){UseShellExecute=false}))
        using(var m=new WindowManager(cfg,host,c=>c==(int)(Keys.Control|Keys.Alt|Keys.D)?"import conflict":"",()=>ResolveShortcuts.DefaultDirectory,()=>Palette.All[3])) {
            var hostHandle=host.Handle;var entryFocus=WindowNative.GetForegroundWindow();
            try{
                Until(()=>ByTitle(prefix+" untouched")!=IntPtr.Zero,"three live external windows opened");
                IntPtr a=ByTitle(prefix+" A"),b=ByTitle(prefix+" B"),other=ByTitle(prefix+" untouched");
                var initial=WindowNative.Bounds(a);var opt=defaults.Copy();opt.Enabled=true;opt.Toast=false;
                int pointer=(int)(Keys.Control|Keys.Alt|Keys.F18);
                opt.KeysByAction[(int)WindowAction.Pointer]=pointer;
                m.Configure(opt,false);Check(m.Running&&m.RegisteredCount==2,"native registration, including default");
                var listener=(WindowKeyHost)typeof(WindowManager).GetField("keys",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(m);
                listener.Pressed=action=>{if(action!=WindowAction.Pointer||WindowNative.Root(WindowNative.PointerWindow())==b)m.Execute(action);};
                int chosen=m.Options.KeysByAction[0];Console.WriteLine("Foreground default: "+WindowChord.Describe(chosen));
                Check(!RegisterHotKey(IntPtr.Zero,0x3210,WindowChord.Modifiers(chosen),(uint)(chosen&255)),"default owned by module");
                SetForegroundWindow(other);Pump(150);
                var focus=WindowNative.GetForegroundWindow();var child=FindWindowEx(a,IntPtr.Zero,null,null);
                Check(child!=IntPtr.Zero&&WindowNative.Root(child)==a,"child target resolves to its own top-level window");
                m.Toggle(child);var wa=m.Windows.Single();
                Check(WindowNative.IsTop(a)&&WindowNative.Bounds(a)==initial&&WindowNative.GetForegroundWindow()==focus,"pin preserves focus, size and position");
                m.Toggle(b); // Ensure the pointer target is actually exposed over the dual-screen desktop.
                ExposeAtPointer(b);
                Check(WindowNative.Root(WindowNative.PointerWindow())==b,"physical cursor over inactive second window");
                Hotkey(Keys.F18,4);
                Check(!WindowNative.IsTop(b)&&m.Windows.Count()==1&&WindowNative.GetForegroundWindow()==focus,"real WM_HOTKEY pointer toggle and no repeat");
                m.Toggle(b);
                var wb=m.Windows.Single(w=>w.Handle==b);
                opt=m.Options.Copy();opt.KeysByAction[(int)WindowAction.Pointer]=(int)(Keys.Control|Keys.Alt|Keys.F19);
                m.Configure(opt,false);
                Check(RegisterHotKey(IntPtr.Zero,0x3210,3,(uint)Keys.F18),"old combination released after edit");UnregisterHotKey(IntPtr.Zero,0x3210);
                ExposeAtPointer(b);Hotkey(Keys.F19);Check(!WindowNative.IsTop(b),"rebound key immediately unpins");
                var oldText=File.ReadAllText(Settings.FilePath);
                Check(RegisterHotKey(IntPtr.Zero,0x3210,3,(uint)Keys.F20),"independent conflicting registration");
                try{var clash=m.Options.Copy();clash.KeysByAction[1]=(int)(Keys.Control|Keys.Alt|Keys.F20);
                    Reject(()=>m.Configure(clash,false),"occupied system chord rejected");}finally{UnregisterHotKey(IntPtr.Zero,0x3210);}
                Check(File.ReadAllText(Settings.FilePath)==oldText&&m.RegisteredCount==2,"failed registration leaves config and previous bindings intact");
                string goodPath=Settings.FilePath;
                try {
                    Settings.FilePath=Settings.Folder;var denied=m.Options.Copy();denied.KeysByAction[1]=(int)(Keys.Control|Keys.Alt|Keys.F20);
                    bool rejected=false;try{m.Configure(denied,false);}catch(UnauthorizedAccessException){rejected=true;}catch(IOException){rejected=true;}
                    Check(rejected&&m.Options.KeysByAction[1]==opt.KeysByAction[1],"settings write failure rolls registration back");
                    Check(RegisterHotKey(IntPtr.Zero,0x3210,3,(uint)Keys.F20),"failed save releases newly staged chord");UnregisterHotKey(IntPtr.Zero,0x3210);
                }finally{Settings.FilePath=goodPath;}
                var bad=m.Options.Copy();bad.KeysByAction[1]=chosen;Reject(()=>m.Configure(bad,false),"duplicate action rejected");
                bad.KeysByAction[1]=(int)(Keys.Control|Keys.B);Reject(()=>m.Configure(bad,false),"Resolve blade shortcut protected");
                bad.KeysByAction[1]=(int)(Keys.Control|Keys.Alt|Keys.D);Reject(()=>m.Configure(bad,false),"existing import binding protected");
                m.Toggle(b);ExposeAtPointer(b);Hotkey(Keys.F19);Check(!WindowNative.IsTop(b),"previous binding still receives WM_HOTKEY after failure");m.Toggle(b);
                wb=m.Windows.Single(w=>w.Handle==b);
                m.Opacity(wa,30);Check(WindowAlpha.Read(a).Percent==30&&WindowNative.IsTop(a),"live 30 percent alpha without changing topmost");
                m.Unpin(wa);Check(!WindowNative.IsTop(a)&&WindowAlpha.Read(a).Percent==30,"opacity survives unpinning");
                m.ResetOpacity(wa);Check(!WindowAlpha.Read(a).Layered,"original non-layered style restored");
                WindowNative.ChangeLayerBit(a,true);WindowNative.SetLayeredWindowAttributes(a,0x121212,190,3);
                var alpha=WindowAlpha.Read(a);m.Toggle(a);wa=m.Windows.Single(w=>w.Handle==a);
                m.Opacity(wa,55);m.ResetOpacity(wa);Check(WindowAlpha.Read(a).Same(alpha),"application color key and alpha restored");
                m.Opacity(wa,60);WindowNative.SetLayeredWindowAttributes(a,0x343434,182,3);
                Reject(()=>m.ResetOpacity(wa),"application opacity change takes precedence");
                Check(WindowAlpha.Read(a).ColorKey==0x343434,"outside alpha edit retained");
                WindowNative.ChangeLayerBit(a,false);
                m.Batch(WindowAction.Hide);Check(!WindowNative.IsWindowVisible(a)&&!WindowNative.IsWindowVisible(b)&&WindowNative.IsWindowVisible(other),"hide only the managed pinned windows");
                m.Batch(WindowAction.Show);Check(WindowNative.IsWindowVisible(a)&&WindowNative.IsTop(a)&&WindowNative.IsTop(b)&&WindowNative.GetForegroundWindow()==focus,"show preserves focus and both topmost states");
                IdleSample(m,"enabled_two_pinned");
                focus=WindowNative.GetForegroundWindow();
                var style=m.Options.Copy();style.Border=true;style.Toast=true;style.BorderColor="#FC6C85";style.Thickness=4;m.Configure(style,false);
                Console.WriteLine("Border visible="+(wa.Border!=null&&wa.Border.Visible)+" top="+WindowNative.IsTop(a)+" focus_before="+focus+" focus_after="+WindowNative.GetForegroundWindow());
                Pump(150);Check(wa.Border!=null&&wa.Border.Visible&&WindowNative.GetForegroundWindow()==focus,"non-activating border");
                var ra=WindowNative.Bounds(a,true);var edge=WindowNative.WindowFromPoint(new Point(ra.Left+1,ra.Top+20));
                Check(WindowNative.Root(edge)==a,"border passes hit testing to external window");
                focus=WindowNative.GetForegroundWindow();m.Locate(wa);Pump(150);Check(WindowNative.GetForegroundWindow()==focus,"locator and toast preserve keyboard focus");
                if(m.Monitors.Count>1){
                    var original=m.Monitor(a);focus=WindowNative.GetForegroundWindow();m.MoveNext(wa);Pump(200);
                    Check(m.Monitor(a)!=original&&WindowNative.GetForegroundWindow()==focus,"real cross-monitor move without activation");
                    var saved=m.Capture(wa);var roundtrip=WindowPosition.Read(Data.Parse(Data.Serialize(saved.Write())));
                    Check(roundtrip.Fit(m.Monitor(a))==WindowNative.Bounds(a),"saved geometry restored in monitor-local units");
                    var bm=m.Monitor(b);WindowChrome.ShowWindow(b,3);Pump(150);var previousFocus=WindowNative.GetForegroundWindow();
                    m.MoveNext(wb);Pump(220);
                    Check(WindowNative.IsZoomed(b)&&m.Monitor(b)!=bm&&WindowNative.GetForegroundWindow()==previousFocus,"maximized window moves immediately and remains maximized");
                    WindowChrome.ShowWindow(b,4);Pump(300);
                    Check(!WindowNative.IsZoomed(b)&&m.Monitor(b)!=bm&&wb.PendingPosition==null,"unmaximize restores normal size on destination");
                    bm=m.Monitor(b);WindowChrome.ShowWindow(b,7);Pump(200);previousFocus=WindowNative.GetForegroundWindow();
                    m.MoveNext(wb);Pump(150);
                    Check(WindowNative.IsIconic(b)&&WindowNative.GetForegroundWindow()==previousFocus,"moving minimized window preserves minimization and focus");
                    WindowChrome.ShowWindow(b,4);Pump(250);
                    Check(m.Monitor(b)!=bm,"minimized window restores onto requested display");
                }
                var synthetic=new WindowMonitor{Work=new Rectangle(-1600,-300,1600,860),Dpi=144};
                var p=new WindowPosition{X=1800,Y=-700,Width=4096,Height=900};
                Check(synthetic.Work.Contains(p.Fit(synthetic)),"synthetic mixed DPI, negative origin, disconnected bounds clamped");
                foreach(int dpi in new[]{96,120,144,192}){
                    synthetic.Dpi=dpi;var logical=new WindowPosition{X=32,Y=48,Width=400,Height=240};
                    var re=WindowPosition.Capture(logical.Fit(synthetic),synthetic);
                    Check(re.X==32&&re.Y==48&&re.Width==400&&re.Height==240,"synthetic round-trip at "+dpi+" DPI");
                }
                var rule=new WindowRule{ProcessName="msedge",Pin=true};Check(rule.Validate().Length>0,"browser process-only rule blocked");
                rule=new WindowRule{ProcessName=wa.Id.ProcessName,ClassName=wa.Id.ClassName,Title=prefix+" A",Opacity=64};
                var rules=m.Options.Copy();rules.RulesOn=true;rules.Rules.Add(rule);m.Configure(rules,false);
                Check(WindowAlpha.Read(a).Percent==64&&!WindowNative.IsTop(other)&&m.EnumerationCount==1,"precise auto rule only acts on matching window");
                m.Unpin(wa);Pump(240);Check(!WindowNative.IsTop(a),"matching rule respects later manual unpin");
                WindowNative.SetTop(b,false);m.Refresh();Check(!WindowNative.IsTop(b),"external topmost change is respected");
                WindowNative.SetTop(b,true);m.Toggle(b);Check(!WindowNative.IsTop(b),"toggle reads original topmost state");
                int before=m.EnumerationCount;Pump(1100);Check(m.EnumerationCount==before,"no idle global enumeration");
                Check(Data.Text(Data.Parse(File.ReadAllText(Settings.FilePath)),"untouched")==Data.Text(data,"untouched"),"existing config keys preserved");
                var reloaded=WindowOptions.Read(Settings.Load().WindowManagement);Check(reloaded.Rules.Count==1&&reloaded.KeysByAction[1]==opt.KeysByAction[1]&&reloaded.Thickness==4,"configuration survives reload");
                PostMessage(b,0x10,IntPtr.Zero,IntPtr.Zero);Until(()=>m.Windows.All(w=>w.Handle!=b),"destroy event automatically removes closed window");
                m.Toggle(a);m.SetHidden(wa,true);var disable=m.Options.Copy();disable.Enabled=false;m.Configure(disable,false);
                Check(!m.Running&&m.RegisteredCount==0&&m.Windows.Count()==0&&WindowNative.IsWindowVisible(a)&&!WindowNative.IsTop(a)&&WindowNative.Bounds(a)==initial,"disable releases listeners and restores hidden window, topmost and original position");
                Check(RegisterHotKey(IntPtr.Zero,0x3210,WindowChord.Modifiers(chosen),(uint)(chosen&255)),"disable releases OS hotkey");UnregisterHotKey(IntPtr.Zero,0x3210);
                IdleSample(m,"disabled");
                var again=m.Options.Copy();again.Enabled=true;again.RulesOn=false;again.RestoreOnExit=false;again.Border=false;m.Configure(again,false);
                m.Toggle(a);wa=m.Windows.Single(w=>w.Handle==a);m.SetHidden(wa,true);m.Dispose();
                Check(WindowNative.IsTop(a)&&WindowNative.IsWindowVisible(a),"exit opt-out keeps pin but recovers hidden window");
                Check(RegisterHotKey(IntPtr.Zero,0x3210,WindowChord.Modifiers(chosen),(uint)(chosen&255)),"exit releases final registered hotkey");UnregisterHotKey(IntPtr.Zero,0x3210);
            }finally{
                m.Dispose();
                if(!target.HasExited){var main=ByTitle(prefix+" A");if(main!=IntPtr.Zero)PostMessage(main,0x10,IntPtr.Zero,IntPtr.Zero);if(!target.WaitForExit(3000))target.Kill();}
                if(WindowNative.IsWindow(entryFocus))SetForegroundWindow(entryFocus);
            }
        }
    }
    static void ReopenRules() {
        string title="RuleWindowQA-"+Guid.NewGuid().ToString("N");
        string path=Assembly.GetExecutingAssembly().Location;
        var displays=WindowNative.Monitors();var dest=displays.First();
        var wanted=new Rectangle(dest.Work.X+71,dest.Work.Y+88,450,270);
        var options=new WindowOptions{Enabled=true,RulesOn=true,PositionsOn=true,Toast=false};
        options.KeysByAction[0]=0;
        options.Rules.Add(new WindowRule{Path=path,Title=title+" A",Pin=true,Opacity=63,Position=WindowPosition.Capture(wanted,dest)});
        var cfg=Settings.Load();cfg.WindowManagement=Data.Obj(options.Write());cfg.Save();
        using(var host=new Form())
        using(var m=new WindowManager(Settings.Load(),host,c=>"",()=>ResolveShortcuts.DefaultDirectory,()=>Palette.All[3])){
            var ui=host.Handle;m.Start(false);
            Check(m.Running&&m.RegisteredCount==0,"enabled rules can run with every shortcut unbound");
            for(int incarnation=0;incarnation<2;incarnation++)using(var process=Process.Start(new ProcessStartInfo(path,"child "+title){UseShellExecute=false})){
                try{
                    Until(()=>m.Windows.Any(item=>item.Id.Title==title+" A"&&WindowNative.IsTop(item.Handle)&&WindowAlpha.Read(item.Handle).Percent==63),
                        "new external window matched after settings restart, instance "+incarnation);
                    var w=m.Windows.Single(v=>v.Id.Title==title+" A");
                    Check(WindowNative.Bounds(w.Handle)==wanted&&!WindowNative.IsTop(ByTitle(title+" B")),"rule restored saved size and location on matching window only");
                    if(incarnation==1){
                        var off=m.Options.Copy();off.RulesOn=false;off.PositionsOn=false;m.Configure(off,false);
                        string property=(string)typeof(WindowManager).GetField("property",BindingFlags.NonPublic|BindingFlags.Instance).GetValue(m);
                        WindowNative.RemoveProp(w.Handle,property);m.Refresh();
                        Check(!m.Valid(w)&&!m.Windows.Any()&&WindowNative.IsTop(w.Handle)&&WindowAlpha.Read(w.Handle).Percent==63,"lifetime token loss prevents restoration on a reused handle, even with same PID/thread/class");
                        m.Toggle(w.Handle);var fresh=m.Windows.Single();
                        Reject(()=>m.Unpin(w),"stale UI row rejected");
                        Check(m.Windows.Single()==fresh&&m.Valid(fresh),"stale record cannot remove current window identity");
                        m.Dispose();Check(WindowNative.IsTop(w.Handle),"originally topmost application restored on normal exit");
                    }
                }finally{
                    IntPtr a=ByTitle(title+" A");if(a!=IntPtr.Zero)PostMessage(a,0x10,IntPtr.Zero,IntPtr.Zero);
                    if(!process.WaitForExit(3000))process.Kill();Pump(200);
                }
                Check(!m.Windows.Any(),"destroyed rule instance is forgotten");
            }
        }
    }
    [STAThread] static int Main(string[] args) {
        try{
            SetProcessDPIAware();Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
            if(args[0]=="child")return Child(args[1]);
            dir=args.Last();Settings.Folder=Path.Combine(dir,"settings-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(Settings.Folder);
            Settings.FilePath=Path.Combine(Settings.Folder,"settings.json");File.WriteAllText(Settings.FilePath,"{\"untouched\":\"legacy\"}");
            if(args[0]=="workbench"){Workbench(args[1]);return 0;}
            if(args[0]=="live-workbench"){
                var opt=new WindowOptions();opt.KeysByAction[0]=(int)(Keys.Control|Keys.Alt|Keys.Shift|Keys.F8);
                opt.KeysByAction[1]=(int)(Keys.Control|Keys.Alt|Keys.Shift|Keys.F7);
                var prefs=Settings.Load();prefs.WindowManagement=Data.Obj(opt.Write());prefs.Save();
                Workbench(args[1]);return 0;
            }
            if(args[0]=="live"){LiveResolve();Console.WriteLine("PASS "+checks+" real Resolve/Edge window checks");return 0;}
            if(args[0]=="product"){Product(args[1]);Console.WriteLine("PASS "+checks+" packaged UI/lifecycle checks");return 0;}
            Native();ReopenRules();Console.WriteLine("PASS "+checks+" window management checks");return 0;
        }catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
}
