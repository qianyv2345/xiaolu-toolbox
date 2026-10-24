using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Jianying {
    // Clipboard operations stay on the WinForms STA context; never run this on Task.Run.
    internal static class ManuscriptInput {
        [DllImport("user32.dll")]static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")]static extern IntPtr GetClipboardOwner();
        static async Task<T> ClipboardReady<T>(IntPtr window,Func<T> action,CancellationToken token){
            DateTime end=DateTime.UtcNow.AddSeconds(2);
            while(true){
                token.ThrowIfCancellationRequested();NativeDesktop.RequireForeground(window);
                try{return action();}catch(ExternalException){if(DateTime.UtcNow>=end)throw new InvalidOperationException("剪贴板持续被占用，未提交匹配；请稍后重试。");}
                await Task.Delay(80,token);
            }
        }
        static Task<bool> Write(IntPtr window,string text,CancellationToken token){
            return ClipboardReady(window,()=>{var data=new DataObject();data.SetText(text,TextDataFormat.UnicodeText);Clipboard.SetDataObject(data,true,0,0);return true;},token);
        }
        static DataObject Snapshot(){
            IDataObject source=Clipboard.GetDataObject();if(source==null)return null;
            var copy=new DataObject();foreach(string format in source.GetFormats(false)){
                object value=source.GetData(format,false);var stream=value as System.IO.MemoryStream;
                if(stream!=null)value=new System.IO.MemoryStream(stream.ToArray());
                copy.SetData(format,false,value);
            }
            return copy;
        }
        static bool Owns(uint sequence,string text,int process){
            if(GetClipboardSequenceNumber()==sequence)return true;
            // Reading a delayed clipboard format may itself increment the sequence.
            return NativeDesktop.ProcessId(GetClipboardOwner())==process&&Clipboard.ContainsText(TextDataFormat.UnicodeText)&&Clipboard.GetText(TextDataFormat.UnicodeText)==text;
        }
        internal static string Normalize(string text){return (text??"").Replace("\r\n","\n").Replace('\r','\n').Replace('\u2029','\n');}
        internal static void Verify(string expected,string actual){
            string wanted=Normalize(expected),found=Normalize(actual);
            if(wanted!=found)throw new InvalidOperationException("文稿回读不一致：预期 "+wanted.Length+" 字符，实际 "+found.Length+" 字符（含换行）；未提交匹配。");
        }
        internal static async Task PasteAndVerify(IntPtr window,string text,CancellationToken token,Action<string> report){
            token.ThrowIfCancellationRequested();NativeDesktop.RequireForeground(window);
            // Keep all existing clipboard formats, including images and file lists.
            DataObject previous=await ClipboardReady(window,Snapshot,token);uint owned=0;string clipboardText="";int clipboardProcess=Process.GetCurrentProcess().Id;
            try{
                clipboardText=Normalize(text);await Write(window,clipboardText,token);owned=GetClipboardSequenceNumber();
                report("整段粘贴文稿（"+Normalize(text).Length+" 字符）");
                token.ThrowIfCancellationRequested();
                NativeDesktop.Key(window,65,17);NativeDesktop.Key(window,86,17);
                await Task.Delay(300,token);NativeDesktop.RequireForeground(window);
                if(!Owns(owned,clipboardText,clipboardProcess))throw new InvalidOperationException("输入期间剪贴板被其他程序修改，未提交匹配。");
                report("复制回读，核对文稿完整内容");
                // A unique marker prevents a failed Ctrl+C from passing using the pasted source.
                string marker="XL-VERIFY-"+Guid.NewGuid().ToString("N");
                clipboardText=marker;await Write(window,marker,token);owned=GetClipboardSequenceNumber();
                NativeDesktop.Key(window,65,17);NativeDesktop.Key(window,67,17);
                DateTime end=DateTime.UtcNow.AddSeconds(4),nextCopy=DateTime.UtcNow.AddMilliseconds(350);
                do{
                    await Task.Delay(80,token);NativeDesktop.RequireForeground(window);
                    if(GetClipboardSequenceNumber()==owned){
                        // A busy editor can process the first copy before selection settles.
                        if(DateTime.UtcNow>=nextCopy){NativeDesktop.Key(window,65,17);NativeDesktop.Key(window,67,17);nextCopy=DateTime.UtcNow.AddMilliseconds(350);}
                        continue;
                    }
                    IntPtr owner=GetClipboardOwner();
                    if(owner==IntPtr.Zero||NativeDesktop.ProcessId(owner)!=NativeDesktop.ProcessId(window))
                        throw new InvalidOperationException("无法确认文稿回读来自剪映，未提交匹配。");
                    owned=GetClipboardSequenceNumber();clipboardProcess=NativeDesktop.ProcessId(window);
                    if(!Clipboard.ContainsText(TextDataFormat.UnicodeText))throw new InvalidOperationException("未读回文稿文本，未提交匹配。");
                    string actual=await ClipboardReady(window,()=>Clipboard.GetText(TextDataFormat.UnicodeText),token);
                    clipboardText=actual;
                    // Delayed rendering can change the sequence while retrieving copied text.
                    if(NativeDesktop.ProcessId(GetClipboardOwner())==NativeDesktop.ProcessId(window))owned=GetClipboardSequenceNumber();
                    Verify(text,actual);
                    // Collapse the selection without modifying the manuscript.
                    NativeDesktop.Key(window,39);report("文稿完整内容核对通过");return;
                }while(DateTime.UtcNow<end);
                throw new InvalidOperationException("文稿复制回读超时，未提交匹配。");
            }finally{
                // Do not overwrite a clipboard change made by another application.
                try{if(owned!=0&&Owns(owned,clipboardText,clipboardProcess)){if(previous==null)Clipboard.Clear();else Clipboard.SetDataObject(previous,true,5,50);}}catch{report("剪贴板恢复未完成；文稿核对结果不受影响");}
            }
        }
    }
}
