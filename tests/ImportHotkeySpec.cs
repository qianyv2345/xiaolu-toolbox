using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Xiaolu.Desktop;
class ImportHotkeySpec {
 static int checks;
 static void Check(bool ok,string text){if(!ok)throw new Exception(text);checks++;Console.WriteLine("PASS "+text);}
 [DllImport("user32.dll")]static extern bool PostMessage(IntPtr hwnd,uint message,IntPtr w,IntPtr l);
 [STAThread]static void Main(){
  Application.EnableVisualStyles();Settings.Folder=Path.GetFullPath("work/import-key-spec-settings");Settings.FilePath=Path.Combine(Settings.Folder,"设置.json");
  foreach(Keys value in new[]{Keys.None,Keys.Control|Keys.Alt|Keys.D,Keys.F6,Keys.Control|Keys.Shift|Keys.F7})Check(ImportHotkey.Valid(value),"allowed shortcut "+value);
  foreach(Keys value in new[]{Keys.A,Keys.Shift|Keys.A,Keys.ControlKey,Keys.Alt|Keys.Escape,Keys.LWin})Check(!ImportHotkey.Valid(value),"invalid shortcut "+value);
  bool called=false;Keys first=Keys.Control|Keys.Alt|Keys.Shift|Keys.F7,other=Keys.Control|Keys.Alt|Keys.Shift|Keys.F8;
  using(var key=new ImportHotkey(()=>called=true))using(var collision=new ImportHotkey(()=>{})){
   Check(key.Set(first),"native RegisterHotKey succeeds");Check(!collision.Set(first),"occupied combination rejected");
   PostMessage(key.Handle,0x0312,new IntPtr(0x5843),IntPtr.Zero);Application.DoEvents();Check(called,"WM_HOTKEY dispatch reaches callback");
   Check(key.Set(Keys.None),"disable unregisters shortcut");Check(collision.Set(first),"disabled shortcut becomes available");collision.Clear();
   using(var form=new MainForm(null,true)){
    var field=typeof(MainForm).GetField("importHotkey",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic);field.SetValue(form,key);
    Check(form.ApplyImportShortcut(first)=="","custom shortcut saves");Check(Settings.Load().ImportShortcut==(int)first,"custom shortcut persists across load");
    Check(collision.Set(other),"claim alternative key");Check(form.ApplyImportShortcut(other)!="","occupied custom shortcut reports failure");Check(form.Preferences.ImportShortcut==(int)first&&key.Registered,"failed change restores previous key and setting");
    string previous=Settings.FilePath;Settings.FilePath=Settings.Folder;collision.Clear();Check(form.ApplyImportShortcut(other)!="","failed disk save reports failure");Check(form.Preferences.ImportShortcut==(int)first&&key.Registered,"failed save restores previous registered shortcut");Settings.FilePath=previous;
    Check(form.ApplyImportShortcut(Keys.None)==""&&Settings.Load().ImportShortcut==0&&!key.Registered,"disable persists and releases native registration");
    form.TestClose();
   }
  }
  Console.WriteLine("PASS "+checks+" import hotkey checks; no Resolve calls");
 }
}
