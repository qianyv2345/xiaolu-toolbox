using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Xiaolu.Desktop;

internal static class SettingsFileSpec {
    static int checks;
    static void Check(bool value,string message){if(!value)throw new Exception(message);checks++;}
    static int Main(string[] args){
        string root=Path.GetFullPath(args[0]);Directory.CreateDirectory(root);
        string path=Path.Combine(root,"中文 设置.json");
        SettingsFile.Write(path,"初始设置");Check(File.ReadAllText(path)=="初始设置","create UTF-8 settings");
        Check(File.ReadAllBytes(path)[0]!=0xef,"no UTF-8 BOM");
        for(int i=0;i<100;i++){SettingsFile.Write(path,"值"+i);Check(File.ReadAllText(path)=="值"+i,"repeated atomic updates");}
        using(var locked=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read)){
            bool failed=false;try{SettingsFile.Write(path,"不能覆盖");}catch(IOException){failed=true;}
            Check(failed,"locked target reports failure after bounded retries");
            Check(File.ReadAllText(path)=="值99","locked target preserves original contents");
            Check(Directory.GetFiles(root,"*.tmp").Length==0,"failed save cleans temporary files");
        }
        SettingsFile.Write(path,"恢复");Check(File.ReadAllText(path)=="恢复","save recovers after lock release");
        var tasks=new Task[8];for(int i=0;i<tasks.Length;i++){int n=i;tasks[i]=Task.Run(()=>{for(int j=0;j<8;j++)SettingsFile.Write(path,"完整记录"+n+":"+j);});}
        Task.WaitAll(tasks);Check(File.ReadAllText(path).StartsWith("完整记录")&&File.ReadAllText(path).EndsWith(":7"),"concurrent writers publish complete records");
        Check(Directory.GetFiles(root,"*.tmp").Length==0,"concurrent saves leave no temporary files");
        Console.WriteLine("PASS "+checks+" settings file checks: repeated writes, Unicode, lock preservation, recovery and concurrent saves");return 0;
    }
}
