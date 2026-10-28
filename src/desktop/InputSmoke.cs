using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        [DllImport("user32.dll",EntryPoint="SendMessageW")]static extern IntPtr InputMessage(IntPtr window,int message,IntPtr wParam,IntPtr lParam);
        internal void PrepareInputWorkbench(){
            Navigate("文件工具");batchMode.SelectedIndex=1;
            batchInput.Text=String.Join("\r\n",Enumerable.Range(1,60).Select(i=>"第"+i+"集 · 素材与成片"));
            batchInput.SelectionStart=0;batchInput.SelectionLength=0;batchInput.ScrollToCaret();
            WindowChrome.ShowWindow(Handle,5);Activate();navigation["文件工具"].Focus();
            InputMessage(Handle,0x0127,(IntPtr)0x00010002,IntPtr.Zero);Invalidate(true);
        }
        internal void CheckThemedInputs(string folder){
            var saved=CurrentPalette;string previous=batchInput.Text;int mode=batchMode.SelectedIndex;
            try{
                foreach(var palette in Palette.All){
                    CurrentPalette=palette;ApplyTheme();PrepareInputWorkbench();Application.DoEvents();
                    var area=(RoundedTextArea)batchInput.Parent;var editor=area.Editor;
                    Check(editor.LineCount>=60&&area.Controls.OfType<RoundedTextArea.TextScrollThumb>().Single().Visible,"long input has custom scrollbar: "+palette.Name);
                    string text=editor.Text;editor.Select(4,8);int selection=editor.SelectionStart,length=editor.SelectionLength;
                    editor.ScrollToLine(editor.ScrollLimit);Check(editor.FirstLine>0,"thumb reaches end of multiline editor");
                    editor.ScrollWheel(120);Check(editor.FirstLine<editor.ScrollLimit,"wheel scrolls upwards");
                    Check(editor.Text==text&&editor.SelectionStart==selection&&editor.SelectionLength==length,"scrolling preserves text and selection");
                    editor.ScrollToLine(0);Check(editor.FirstLine==0,"scroll returns to first line");
                    editor.Select(text.Length,0);editor.ScrollToCaret();Check(editor.FirstLine>0,"caret navigation scrolls editor");
                    editor.ScrollToLine(0);editor.ReadOnly=true;editor.ScrollToLine(editor.ScrollLimit);Check(editor.FirstLine>0,"read-only details remain scrollable");editor.ReadOnly=false;
                    int oldWidth=area.Width;area.Width=Math.Max(150,oldWidth/2);Application.DoEvents();Check(editor.Width<=area.Width-20,"resize retains scrollbar gutter");area.Width=oldWidth;
                    editor.Text="短内容";Application.DoEvents();Check(!area.Controls.OfType<RoundedTextArea.TextScrollThumb>().Single().Visible,"short input hides unnecessary scrollbar");editor.Text=text;editor.ScrollToLine(0);
                    Check(Descendants(this).OfType<TextBox>().Where(c=>c.Multiline).All(c=>c is ScrollingTextBox&&c.ScrollBars==ScrollBars.None),"all main-window multiline inputs use shared scrollbar");
                    CaptureWindow(this,Path.Combine(folder,"inputs-"+palette.Name+".png"));
                }
            }finally{CurrentPalette=saved;ApplyTheme();batchMode.SelectedIndex=mode;batchInput.Text=previous;}
        }
    }
}
