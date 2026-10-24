using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xiaolu.Jianying;

internal static class JianyingClipboardSpec {
    [DllImport("user32.dll")]static extern uint GetWindowThreadProcessId(IntPtr h,out uint process);
    [DllImport("kernel32.dll")]static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")]static extern bool AttachThreadInput(uint a,uint b,bool attach);
    static int checks;static Exception failure;
    static void Check(bool ok,string message){if(!ok)throw new Exception(message);checks++;}
    static async Task MustFail(Func<Task> action,string expected,string message){bool failed=false;try{await action();}catch(InvalidOperationException error){failed=error.Message.Contains(expected);}Check(failed,message);}
    [STAThread]static int Main(){
        var old=Clipboard.GetDataObject();var backup=new DataObject();if(old!=null)foreach(string f in old.GetFormats(false))backup.SetData(f,false,old.GetData(f,false));
        Application.EnableVisualStyles();
        using(var form=new Form{Text="小鹿剪映输入隔离测试（非剪映项目）",Width=620,Height=400,TopMost=true})
        using(var input=new TextBox{Multiline=true,Dock=DockStyle.Fill,MaxLength=10000}){
            form.Controls.Add(input);
            form.Shown+=async(s,e)=>{
                try{
                    uint pid;uint foregroundThread=GetWindowThreadProcessId(NativeDesktop.GetForegroundWindow(),out pid),ownThread=GetCurrentThreadId();
                    bool attached=foregroundThread!=ownThread&&AttachThreadInput(ownThread,foregroundThread,true);
                    try{NativeDesktop.Activate(form.Handle);form.Activate();input.Focus();}finally{if(attached)AttachThreadInput(ownThread,foregroundThread,false);}
                    await Task.Delay(200);input.Focus();NativeDesktop.RequireForeground(form.Handle);
                    var original=new DataObject();original.SetText("原剪贴板");original.SetFileDropList(new System.Collections.Specialized.StringCollection{@"C:\clipboard-test-do-not-create.txt"});Clipboard.SetDataObject(original,true);
                    string manuscript=String.Join("\r\n\r\n",Enumerable.Repeat("长文稿：空格 保留，标点“原样”😀。",65));
                    await ManuscriptInput.PasteAndVerify(form.Handle,manuscript,CancellationToken.None,m=>{});
                    Check(ManuscriptInput.Normalize(input.Text)==ManuscriptInput.Normalize(manuscript),"long manuscript readback");
                    Check(Clipboard.GetText()=="原剪贴板"&&Clipboard.GetFileDropList().Count==1,"clipboard text and file list restored");
                    input.MaxLength=256;
                    await MustFail(()=>ManuscriptInput.PasteAndVerify(form.Handle,new string('字',500),CancellationToken.None,m=>{}),"文稿回读不一致","truncated paste blocked");
                    input.MaxLength=10000;
                    var cts=new CancellationTokenSource();
                    try{await ManuscriptInput.PasteAndVerify(form.Handle,"取消输入",cts.Token,m=>{if(m.StartsWith("整段"))cts.Cancel();});throw new Exception("cancellation missing");}catch(OperationCanceledException){checks++;}
                    Check(Clipboard.GetText()=="原剪贴板","clipboard restored on cancellation");
                }catch(Exception error){failure=error;}
                finally{form.Close();}
            };
            Application.Run(form);
        }
        if(old==null)Clipboard.Clear();else Clipboard.SetDataObject(backup,true);
        if(failure!=null){Console.Error.WriteLine(failure);return 1;}
        Console.WriteLine("PASS "+checks+" isolated Windows clipboard/input checks (no Jianying project)");return 0;
    }
}
