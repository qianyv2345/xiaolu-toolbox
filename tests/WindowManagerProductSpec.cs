using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Windows.Forms;
using Xiaolu.Desktop;

internal static partial class WindowManagementSpec {
    static IEnumerable<Control> Children(Control root) {
        foreach(Control child in root.Controls){yield return child;foreach(var descendant in Children(child))yield return descendant;}
    }
    static void CheckWindowHeader(CheckBox toggle, Label status, bool enabled, string view) {
        var switchRect=toggle.RectangleToScreen(toggle.ClientRectangle);
        var statusRect=status.RectangleToScreen(status.ClientRectangle);
        var textSize=TextRenderer.MeasureText(status.Text,status.Font,Size.Empty,TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix);
        int gap=statusRect.Left-switchRect.Right;
        var row=Rectangle.FromLTRB(switchRect.Left-4,Math.Min(switchRect.Top,statusRect.Top)-2,
            Math.Min(statusRect.Right,statusRect.Left+textSize.Width+8),Math.Max(switchRect.Bottom,statusRect.Bottom)+2);
        var form=toggle.FindForm();
        if(new[]{row.Location,new Point(row.Right-1,row.Bottom-1)}.All(p=>WindowNative.Root(WindowNative.WindowFromPoint(p))==form.Handle)){
            using(var capture=new Bitmap(row.Width,row.Height))using(var graphics=Graphics.FromImage(capture)){
                graphics.CopyFromScreen(row.Location,Point.Empty,row.Size);
                capture.Save(Path.Combine(dir,"header-"+form.GetType().Assembly.GetName().Version+"-"+view+".png"),ImageFormat.Png);
            }
        }
        Console.WriteLine("HEADER "+view+" gap="+gap+" expected="+toggle.Margin.Right+" state="+status.Text);
        Check(toggle.Checked==enabled&&status.Text.StartsWith(enabled?"运行中":"已关闭"),view+" switch and status agree");
        int centerOffset=Math.Abs((switchRect.Top+switchRect.Bottom)-(statusRect.Top+statusRect.Bottom));
        Check(gap>=toggle.Margin.Right&&statusRect.Width>=textSize.Width&&statusRect.Height>=textSize.Height&&centerOffset<=2,
            view+" whole status text fits beside the vertically aligned checkbox");
    }
    static void KeyDialog(Form owner,Type type,BindingFlags flags) {
        Exception fail=null;
        using(var timer=new System.Windows.Forms.Timer{Interval=160}){
            timer.Tick+=(s,e)=>{
                timer.Stop();
                var dialog=Application.OpenForms.Cast<Form>().Single(f=>f.Text=="窗口管理 · 全局快捷键");
                try{
                    var field=(TextBox)dialog.Controls.Find("WindowKeyForeground",true).Single();
                    dialog.TopMost=true;dialog.Activate();SetForegroundWindow(dialog.Handle);field.Focus();Pump(110);
                    if(WindowNative.GetForegroundWindow()==dialog.Handle&&field.Focused){
                        Hotkey(Keys.F20);
                        Check(field.Text==WindowChord.Describe((int)(Keys.Control|Keys.Alt|Keys.F20)),"focused recorder reads Ctrl/Alt key combination");
                        Hotkey(Keys.F18);
                        Check(field.Text==WindowChord.Describe((int)(Keys.Control|Keys.Alt|Keys.F18)),"existing global chord is recorded while editing");
                    }else{
                        // The test must not send input to the editor's real desktop when Windows denies foreground activation.
                        var capture=field.GetType().GetMethod("ProcessCmdKey",BindingFlags.Instance|BindingFlags.NonPublic);
                        capture.Invoke(field,new object[]{Message.Create(field.Handle,0x100,new IntPtr((int)Keys.F20),IntPtr.Zero),Keys.Control|Keys.Alt|Keys.F20});
                        Check(field.Text==WindowChord.Describe((int)(Keys.Control|Keys.Alt|Keys.F20)),"recorder command-key path (local message simulation)");
                    }
                    Children(field.Parent.Parent).OfType<Button>().Single(b=>b.Text=="清除").PerformClick();
                    Check(field.Text=="未绑定","clear binding in production dialog");
                    Children(field.Parent.Parent).OfType<Button>().Single(b=>b.Text=="默认").PerformClick();
                    Check(field.Text!="未绑定","restore a conflict-free default in production dialog");
                    Children(dialog).OfType<Button>().Single(b=>b.Text=="保存快捷键").PerformClick();
                }catch(Exception error){fail=error;}finally{if(!dialog.IsDisposed)dialog.Close();}
            };
            timer.Start();type.GetMethod("WindowKeysDialog",flags).Invoke(owner,null);
        }
        if(fail!=null)throw fail;
    }
    static void Product(string executable) {
        var assembly=Assembly.LoadFile(Path.GetFullPath(executable));
        var instance=BindingFlags.Public|BindingFlags.NonPublic|BindingFlags.Instance;
        var stat=BindingFlags.NonPublic|BindingFlags.Static;
        var settings=assembly.GetType("Xiaolu.Desktop.Settings");
        settings.GetField("Folder",stat).SetValue(null,Settings.Folder);settings.GetField("FilePath",stat).SetValue(null,Settings.FilePath);
        var opt=new WindowOptions();opt.KeysByAction[(int)WindowAction.Hide]=(int)(Keys.Control|Keys.Alt|Keys.F21);
        opt.KeysByAction[(int)WindowAction.Show]=(int)(Keys.Control|Keys.Alt|Keys.F22);
        opt.KeysByAction[0]=(int)(Keys.Control|Keys.Alt|Keys.F18);opt.Toast=true;opt.Border=true;
        var prefs=Settings.Load();prefs.WindowManagement=Data.Obj(opt.Write());prefs.Save();
        var type=assembly.GetType("Xiaolu.Desktop.MainForm");var pal=assembly.GetType("Xiaolu.Desktop.Palette");
        var prefix="PackagedWindowQA-"+Guid.NewGuid().ToString("N");string host=Assembly.GetExecutingAssembly().Location;
        using(var child=Process.Start(new ProcessStartInfo(host,"child "+prefix){UseShellExecute=false}))
        using(var form=(Form)Activator.CreateInstance(type,instance,null,new object[]{null,true},null)){
            IntPtr before=WindowNative.GetForegroundWindow();
            var manager=type.GetField("windowManager",instance).GetValue(form);
            Func<string,object[],object> call=(name,args)=>manager.GetType().GetMethod(name,instance).Invoke(manager,args);
            try{
                Until(()=>ByTitle(prefix+" A")!=IntPtr.Zero,"packaged test target available");
                IntPtr a=ByTitle(prefix+" A");form.Show();Pump(250);type.GetMethod("Navigate",instance).Invoke(form,new object[]{"窗口管理"});
                var tray=(NotifyIcon)type.GetField("tray",instance).GetValue(form);tray.Visible=true;
                var enable=(CheckBox)form.Controls.Find("WindowManagerEnabled",true).Single();
                var runState=(Label)type.GetField("windowRunState",instance).GetValue(form);
                form.TopMost=true;Pump(230);
                CheckWindowHeader(enable,runState,false,"默认关闭");
                var normalFont=enable.Parent.Font;
                foreach(float scale in new[]{1.25f,1.5f,2f}){
                    using(var larger=new Font(normalFont.FontFamily,normalFont.Size*scale,normalFont.Style)){
                        try{enable.Parent.Font=larger;enable.Parent.PerformLayout();Pump(50);
                            CheckWindowHeader(enable,runState,false,"字号"+Math.Round(100*scale));}
                        finally{enable.Parent.Font=normalFont;}
                    }
                }
                enable.AccessibilityObject.DoDefaultAction();
                Check((bool)manager.GetType().GetProperty("Running",instance).GetValue(manager,null),"production page switch starts native service");
                enable.AccessibilityObject.DoDefaultAction();
                CheckWindowHeader(enable,runState,false,"切回关闭");
                enable.AccessibilityObject.DoDefaultAction();
                call("Toggle",new object[]{a});Pump(220);
                var grid=(DataGridView)form.Controls.Find("ManagedWindows",true).Single();
                Check(grid.Rows.Count==1&&grid.Rows[0].Cells["icon"].Value is Image&&grid.Rows[0].Cells["state"].Value.ToString()=="已置顶","app icon, title and true pin status in packaged grid");
                var alpha=(TrackBar)form.Controls.Find("WindowOpacity",true).Single();alpha.Value=65;
                Check(WindowAlpha.Read(a).Percent==65,"production slider applies external alpha");
                Rectangle area=Screen.PrimaryScreen.WorkingArea;
                form.TopMost=true;
                foreach(string theme in new[]{"浅樱粉","曜石黑","纯净白","雾霭蓝","浅薄荷"}){
                    type.GetField("CurrentPalette",instance).SetValue(form,pal.GetMethod("Find",stat).Invoke(null,new object[]{theme}));
                    type.GetMethod("ApplyTheme",instance).Invoke(form,null);
                    form.Size=theme=="浅樱粉"?new Size(1360,880):new Size(1100,720);
                    form.Location=new Point(area.Left+24,area.Top+24);form.Activate();Pump(120);
                    var rect=form.RectangleToScreen(form.ClientRectangle);
                    Check(rect.Contains(grid.RectangleToScreen(grid.ClientRectangle))&&rect.Contains(alpha.RectangleToScreen(alpha.ClientRectangle)),theme+" grid and slider inside page");
                    CheckWindowHeader(enable,runState,true,theme);
                    // Real desktop pixels are meaningful only when the target is foreground and not covered.
                    if(new[]{new Point(rect.Left+15,rect.Top+20),new Point(rect.Right-15,rect.Bottom-25),
                        new Point(rect.Left+rect.Width/2,rect.Top+rect.Height/2)}.All(pt=>WindowNative.Root(WindowNative.WindowFromPoint(pt))==form.Handle)){
                        using(var img=new Bitmap(rect.Width,rect.Height))using(var g=Graphics.FromImage(img)){
                            g.CopyFromScreen(rect.Location,Point.Empty,rect.Size);
                            img.Save(Path.Combine(dir,"actual-"+theme+".png"),ImageFormat.Png);
                        }
                        Console.WriteLine("DESKTOP_PIXELS "+theme);
                    }
                }
                form.TopMost=false;
                KeyDialog(form,type,instance);
                var owner=type.GetField("windowManager",instance).GetValue(form);
                var old=manager.GetType().GetProperty("Options",instance).GetValue(owner,null);
                var local=old.GetType().GetMethod("Copy",instance).Invoke(old,null);
                local.GetType().GetField("Background",instance).SetValue(local,false);
                call("Configure",new object[]{local,false});form.WindowState=FormWindowState.Minimized;Pump(180);
                Check(!(bool)manager.GetType().GetProperty("Running",instance).GetValue(owner,null),"optional background pause releases hotkeys on minimize");
                form.WindowState=FormWindowState.Normal;Pump(130);
                Check((bool)manager.GetType().GetProperty("Running",instance).GetValue(owner,null),"restoring page re-registers hotkeys");
                local.GetType().GetField("Background",instance).SetValue(local,true);call("Configure",new object[]{local,false});
                form.WindowState=FormWindowState.Minimized;Pump(150);
                Check(form.Visible&&form.ShowInTaskbar,"minimized toolbox remains on taskbar");
                Hotkey(Keys.F21);Check(!WindowNative.IsWindowVisible(a),"global hide while minimized");
                Hotkey(Keys.F22);Check(WindowNative.IsWindowVisible(a),"global show while minimized");
                form.WindowState=FormWindowState.Normal;form.Close();Pump(120);Check(!form.Visible&&!form.IsDisposed&&tray.Visible,"close hides to real tray");
                Hotkey(Keys.F21);Check(!WindowNative.IsWindowVisible(a),"hotkey with main window hidden to tray");
                var group=tray.ContextMenuStrip.Items.OfType<ToolStripMenuItem>().Single(x=>x.Text=="窗口管理");
                group.DropDownItems.Cast<ToolStripItem>().Single(x=>x.Text.StartsWith("恢复")).PerformClick();Pump(100);
                Check(WindowNative.IsWindowVisible(a)&&WindowNative.IsTop(a),"tray restore command targets only managed window");
                type.GetMethod("TestClose",instance).Invoke(form,null);Pump(140);
                Check(!WindowNative.IsTop(a)&&!WindowAlpha.Read(a).Layered&&WindowNative.IsWindowVisible(a),"packaged FormClosed restores external properties");
                Check(RegisterHotKey(IntPtr.Zero,0x3230,3,(uint)Keys.F21),"packaged shutdown releases hotkey");UnregisterHotKey(IntPtr.Zero,0x3230);
                Check(!Application.OpenForms.Cast<Form>().Any(f=>f.GetType().Name=="WindowOverlay"),"packaged shutdown disposes feedback windows");
            }finally{
                if(!form.IsDisposed)type.GetMethod("TestClose",instance).Invoke(form,null);
                if(!child.HasExited){var a=ByTitle(prefix+" A");if(a!=IntPtr.Zero)PostMessage(a,0x10,IntPtr.Zero,IntPtr.Zero);if(!child.WaitForExit(3000))child.Kill();}
                if(WindowNative.IsWindow(before))SetForegroundWindow(before);
            }
        }
    }
}
