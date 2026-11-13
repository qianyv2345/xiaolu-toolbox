using System;
using System.IO;
using System.Threading;
using Microsoft.Win32;
using Xiaolu.Desktop;
class ExplorerImportSpec {
 static void Check(bool value,string text){if(!value)throw new Exception(text);Console.WriteLine("PASS "+text);}
 static int Main(){
  string directory=Path.GetFullPath("work/explorer-spec");Directory.CreateDirectory(directory);string path=Path.Combine(directory,"音效 打雷 & 02.WAV");File.WriteAllText(path,"fixture");
  Check(ExplorerImport.Validate(path)==path,"Chinese and spaced path preserved");
  string mislabeled=Path.Combine(directory,"实际为M4A.mp3");File.WriteAllBytes(mislabeled,new byte[]{0,0,0,28,102,116,121,112,77,52,65,32});
  bool mismatch=false;try{ExplorerImport.Validate(mislabeled);}catch(ArgumentException error){mismatch=error.Message.Contains(".m4a");}Check(mismatch,"M4A mislabeled as MP3 gives actionable format error without import");
  foreach(string invalid in new[]{directory,Path.Combine(directory,"missing.wav"),"relative.wav",""}){bool rejected=false;try{ExplorerImport.Validate(invalid);}catch(ArgumentException){rejected=true;}Check(rejected,"invalid file rejected");}
  string verb=@"Software\XiaoluToolboxTests\Explorer-"+Guid.NewGuid().ToString("N");
  try{
   ExplorerImport.Register(@"D:\工具 箱\小鹿.exe",verb);
   using(var key=Registry.CurrentUser.OpenSubKey(verb+@"\command"))Check((string)key.GetValue("")=="\"D:\\工具 箱\\小鹿.exe\" --import-media \"%1\"","registry quotes executable and single path");
   using(var key=Registry.CurrentUser.OpenSubKey(verb))Check((string)key.GetValue("MultiSelectModel")=="Single","Explorer single selection only");
  }finally{ExplorerImport.Unregister(verb);}
  using(var received=new AutoResetEvent(false)){
   string actual=null,category=null;using(var receiver=new ExplorerImport((value,kind)=>{actual=value;category=kind;received.Set();})){
    ExplorerImport.Forward(path);Check(received.WaitOne(3000)&&actual==path,"native named pipe sends exact filename and acknowledges");
    ExplorerImport.Forward(path);Check(received.WaitOne(3000)&&actual==path,"second invocation reaches existing instance");
    ExplorerImport.Forward(path,"music");Check(received.WaitOne(3000)&&actual==path&&category=="music","categorized music request preserves exact path");
    ExplorerImport.Forward(path,"sfx");Check(received.WaitOne(3000)&&actual==path&&category=="sfx","categorized sound effects request preserves exact path");
    ExplorerImport.Forward(path);Check(received.WaitOne(3000)&&category=="","legacy current-folder request never inherits a category");
    bool invalid=false;try{ExplorerImport.Forward(path,"unknown");}catch(ArgumentException){invalid=true;}Check(invalid,"unknown import categories reject before sending");
   }
  }
  Console.WriteLine("PASS Explorer import checks; no Resolve project accessed");return 0;
 }
}
