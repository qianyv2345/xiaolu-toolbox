using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using ComIDataObject = System.Runtime.InteropServices.ComTypes.IDataObject;

namespace Xiaolu.Jianying {
    // Clipboard operations stay on the WinForms STA context; never run this on Task.Run.
    internal static class ManuscriptInput {
        [DllImport("user32.dll")]static extern uint GetClipboardSequenceNumber();
        [DllImport("user32.dll")]static extern IntPtr GetClipboardOwner();
        [DllImport("user32.dll")]static extern int CountClipboardFormats();
        [DllImport("ole32.dll")]static extern int OleGetClipboard(out ComIDataObject data);
        [DllImport("ole32.dll")]static extern void ReleaseStgMedium(ref STGMEDIUM medium);
        [DllImport("kernel32.dll",SetLastError=true)]static extern IntPtr GlobalLock(IntPtr handle);
        [DllImport("kernel32.dll")]static extern bool GlobalUnlock(IntPtr handle);
        [DllImport("kernel32.dll")]static extern UIntPtr GlobalSize(IntPtr handle);
        static readonly HashSet<string> SkippedClipboardFormats=new HashSet<string>(StringComparer.OrdinalIgnoreCase){
            "DataObject","Ole Private Data","Object Descriptor","Link Source Descriptor",
            "Embed Source","Embedded Object","Link Source","OwnerLink","ObjectLink",
            "FileContents","EnhancedMetafile","MetafilePict","Palette"
        };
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
        internal static DataObject Snapshot(){
            if(CountClipboardFormats()==0)return null;
            ComIDataObject source;
            int hr=OleGetClipboard(out source);
            if(hr!=0||source==null)throw new ExternalException("无法读取系统剪贴板。",hr);
            try{return SnapshotFromComDataObject(source);}
            finally{if(Marshal.IsComObject(source))Marshal.ReleaseComObject(source);}
        }
        internal static bool TrySnapshot(out DataObject snapshot){
            for(int attempt=0;attempt<3;attempt++){
                try{snapshot=Snapshot();return true;}
                catch(ExternalException){if(attempt<2)Thread.Sleep(25);}
                catch{break;}
            }
            snapshot=null;return false;
        }
        // Read clipboard via COM IDataObject with explicit STGMEDIUM.tymed validation.
        // WinForms OleConverter.GetDataFromOleIStream passes non-IStream handles
        // straight to Marshal.GetObjectForIUnknown, crashing clr.dll (0xC0000005).
        internal static DataObject SnapshotFromComDataObject(ComIDataObject source){
            if(source==null)return null;
            IEnumFORMATETC enumerator=null;
            try{enumerator=source.EnumFormatEtc(DATADIR.DATADIR_GET);}catch{return null;}
            if(enumerator==null)return null;
            var copy=new DataObject();bool hasAny=false;var seen=new HashSet<ushort>();
            try{
                var arr=new FORMATETC[1];var fetched=new int[1];
                while(true){
                    int next;try{next=enumerator.Next(1,arr,fetched);}catch{break;}
                    if(next!=0||fetched[0]<=0)break;
                    FORMATETC fe=arr[0];
                    if((fe.dwAspect&DVASPECT.DVASPECT_CONTENT)==0||fe.lindex!=-1)continue;
                    ushort cf=unchecked((ushort)fe.cfFormat);
                    if(!seen.Add(cf))continue;
                    if(cf==3||cf==9||cf==14||(cf>=0x80&&cf<=0x3FF))continue;
                    string format=DataFormats.GetFormat(cf).Name;
                    if(String.IsNullOrEmpty(format)||SkippedClipboardFormats.Contains(format))continue;
                    if(cf==2){
                        if((fe.tymed&TYMED.TYMED_GDI)==0)continue;
                        var gdiQuery=new FORMATETC{cfFormat=fe.cfFormat,dwAspect=DVASPECT.DVASPECT_CONTENT,lindex=-1,tymed=TYMED.TYMED_GDI};
                        if(!QueryGetDataSafe(source,ref gdiQuery))continue;
                        STGMEDIUM gdiMed=default(STGMEDIUM);
                        try{
                            source.GetData(ref gdiQuery,out gdiMed);
                            if(gdiMed.tymed==TYMED.TYMED_GDI&&gdiMed.unionmember!=IntPtr.Zero){
                                using(var bmp=Image.FromHbitmap(gdiMed.unionmember)){copy.SetData(DataFormats.Bitmap,false,new Bitmap(bmp));hasAny=true;}
                            }
                        }catch{}
                        finally{if(gdiMed.tymed!=TYMED.TYMED_NULL)ReleaseStgMedium(ref gdiMed);}
                        continue;
                    }
                    if((fe.tymed&TYMED.TYMED_HGLOBAL)==0)continue;
                    var hgQuery=new FORMATETC{cfFormat=fe.cfFormat,dwAspect=DVASPECT.DVASPECT_CONTENT,lindex=-1,tymed=TYMED.TYMED_HGLOBAL};
                    if(!QueryGetDataSafe(source,ref hgQuery))continue;
                    STGMEDIUM hgMed=default(STGMEDIUM);
                    try{
                        source.GetData(ref hgQuery,out hgMed);
                        if(hgMed.tymed!=TYMED.TYMED_HGLOBAL||hgMed.unionmember==IntPtr.Zero)continue;
                        byte[] bytes=ReadHGlobalBytes(hgMed.unionmember);
                        if(bytes==null)continue;
                        if(cf==15){
                            string[] files=ParseDropFiles(bytes);
                            if(files!=null){copy.SetData(DataFormats.FileDrop,false,files);hasAny=true;}
                        }else if(cf==13){
                            copy.SetData(DataFormats.UnicodeText,false,DecodeNullTerminatedUnicode(bytes));hasAny=true;
                        }else if(cf==1){
                            copy.SetData(DataFormats.Text,false,DecodeNullTerminatedAnsi(bytes,Encoding.Default));hasAny=true;
                        }else if(cf==7){
                            copy.SetData(DataFormats.OemText,false,DecodeNullTerminatedAnsi(bytes,Encoding.GetEncoding(CultureInfo.CurrentCulture.TextInfo.OEMCodePage)));hasAny=true;
                        }else{
                            copy.SetData(format,false,new MemoryStream(bytes));hasAny=true;
                        }
                    }catch{}
                    finally{if(hgMed.tymed!=TYMED.TYMED_NULL)ReleaseStgMedium(ref hgMed);}
                }
            }finally{if(Marshal.IsComObject(enumerator))Marshal.ReleaseComObject(enumerator);}
            return hasAny?copy:null;
        }
        static bool QueryGetDataSafe(ComIDataObject source,ref FORMATETC query){
            try{return source.QueryGetData(ref query)==0;}catch{return false;}
        }
        static byte[] ReadHGlobalBytes(IntPtr hGlobal){
            ulong rawSize=GlobalSize(hGlobal).ToUInt64();
            if(rawSize==0||rawSize>64UL*1024*1024)return null;
            IntPtr ptr=GlobalLock(hGlobal);
            if(ptr==IntPtr.Zero)return null;
            try{byte[] bytes=new byte[(int)rawSize];Marshal.Copy(ptr,bytes,0,bytes.Length);return bytes;}
            finally{GlobalUnlock(hGlobal);}
        }
        static string DecodeNullTerminatedUnicode(byte[] bytes){
            int end=bytes.Length-(bytes.Length%2);
            for(int i=0;i+1<end;i+=2)if(bytes[i]==0&&bytes[i+1]==0){end=i;break;}
            return Encoding.Unicode.GetString(bytes,0,end);
        }
        static string DecodeNullTerminatedAnsi(byte[] bytes,Encoding encoding){
            int end=Array.IndexOf<byte>(bytes,0);
            if(end<0)end=bytes.Length;
            return encoding.GetString(bytes,0,end);
        }
        static string[] ParseDropFiles(byte[] bytes){
            if(bytes.Length<22)return null;
            uint offset=BitConverter.ToUInt32(bytes,0);
            if(offset<20||offset>=bytes.Length)return null;
            bool wide=BitConverter.ToInt32(bytes,16)!=0;
            var files=new List<string>();
            int pos=(int)offset;
            if(wide){
                while(pos+1<bytes.Length){
                    int end=pos;
                    while(end+1<bytes.Length&&(bytes[end]!=0||bytes[end+1]!=0))end+=2;
                    if(end==pos)break;
                    files.Add(Encoding.Unicode.GetString(bytes,pos,end-pos));
                    pos=end+2;
                }
            }else{
                while(pos<bytes.Length){
                    int end=Array.IndexOf<byte>(bytes,0,pos);
                    if(end<0)end=bytes.Length;
                    if(end==pos)break;
                    files.Add(Encoding.Default.GetString(bytes,pos,end-pos));
                    pos=end+1;
                }
            }
            return files.Count>0?files.ToArray():null;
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
