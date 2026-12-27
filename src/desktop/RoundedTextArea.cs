using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    // Keep the native editor for selection, IME, undo and accessibility, but use
    // the same arrow-free six-pixel thumb as the timeline grid.
    internal sealed class RoundedTextArea:Panel {
        internal readonly ScrollingTextBox Editor;
        readonly TextScrollThumb thumb;
        internal Palette Palette;
        float hoverRatio=0f,hoverFrom=0f,targetHover=0f;
        Timer hoverTimer;System.Diagnostics.Stopwatch hoverWatch;
        internal RoundedTextArea(){
            Dock=DockStyle.Fill;TabStop=false;
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
            Editor=new ScrollingTextBox{Multiline=true,AcceptsReturn=true,BorderStyle=BorderStyle.None,ScrollBars=ScrollBars.None,WordWrap=true,AutoSize=false};
            thumb=new TextScrollThumb(this);Controls.Add(Editor);Controls.Add(thumb);
            Editor.ViewChanged+=(s,e)=>UpdateScroll();
            Editor.Enter+=(s,e)=>Invalidate();Editor.Leave+=(s,e)=>Invalidate();
            Editor.MouseEnter+=(s,e)=>UpdateHover(true);Editor.MouseLeave+=(s,e)=>UpdateHover(false);
        }
        void UpdateHover(bool enter){
            targetHover=enter?1f:0f;
            if(!NavigationEffects.Enabled){hoverRatio=hoverFrom=targetHover;if(hoverTimer!=null)hoverTimer.Stop();Invalidate();return;}
            if(Math.Abs(hoverRatio-targetHover)<0.001f)return;
            hoverFrom=hoverRatio;
            if(hoverWatch==null)hoverWatch=new System.Diagnostics.Stopwatch();
            hoverWatch.Restart();
            if(hoverTimer==null){
                hoverTimer=new Timer{Interval=10};
                hoverTimer.Tick+=(s,e)=>{
                    float eased=ModernUI.CubicOut(hoverWatch.Elapsed.TotalMilliseconds,140);
                    hoverRatio=hoverFrom+(targetHover-hoverFrom)*eased;
                    if(eased>=1f){hoverRatio=targetHover;hoverTimer.Stop();}
                    Invalidate();
                };
            }
            if(!hoverTimer.Enabled)hoverTimer.Start();
        }
        protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);UpdateHover(true);}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);UpdateHover(false);}
        protected override void OnVisibleChanged(EventArgs e){base.OnVisibleChanged(e);if(!Visible){if(hoverTimer!=null)hoverTimer.Stop();hoverRatio=hoverFrom=targetHover=0;}}
        protected override void Dispose(bool disposing){if(disposing&&hoverTimer!=null){hoverTimer.Dispose();hoverTimer=null;}base.Dispose(disposing);}
        internal void ApplyPalette(Palette palette){Palette=palette;Editor.BackColor=palette.Surface;Editor.ForeColor=palette.Text;thumb.Invalidate();Invalidate();}
        protected override void OnLayout(LayoutEventArgs e){
            base.OnLayout(e);if(Editor==null||thumb==null)return;
            float scale=UI.ScaleFor(this);
            int padX=Math.Max(8,(int)Math.Round(11*scale)),padY=Math.Max(5,(int)Math.Round(8*scale)),railW=Math.Max(12,(int)Math.Round(16*scale)),railGap=Math.Max(4,(int)Math.Round(5*scale));
            // Reserve the narrow rail even when empty so wrapping never jumps.
            Editor.SetBounds(padX,padY,Math.Max(1,Width-padX*2-railW),Math.Max(1,Height-padY*2));
            thumb.SetBounds(Math.Max(0,Width-railW-railGap),railGap,railW,Math.Max(1,Height-railGap*2));UpdateScroll();
        }
        internal void UpdateScroll(){if(thumb==null||Editor==null)return;thumb.Visible=Editor.IsHandleCreated&&Editor.LineCount>Editor.VisibleLines;thumb.Enabled=Editor.Enabled;thumb.Invalidate();}
        protected override void OnPaint(PaintEventArgs e){
            var p=Palette??Xiaolu.Desktop.Palette.Find("浅樱粉");e.Graphics.Clear(Parent==null?p.Background:Parent.BackColor);e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            if(Width<3||Height<3)return;
            int radius=Math.Max(4,(int)Math.Round(9*(UI.ScaleFor(this))));
            Color border=ContainsFocus?p.Accent:ModernUI.ColorLerp(p.Line,p.Accent,hoverRatio*0.55f);
            using(var shape=RoundedTrayMenu.Shape(new Rectangle(0,0,Width-1,Height-1),radius))using(var fill=new SolidBrush(p.Surface))using(var pen=new Pen(border,ContainsFocus?1.5f:1f)){
                e.Graphics.FillPath(fill,shape);e.Graphics.DrawPath(pen,shape);
            }
        }
        internal sealed class TextScrollThumb:Control {
            readonly RoundedTextArea owner;bool dragging,hover;int grab;
            internal TextScrollThumb(RoundedTextArea area){owner=area;TabStop=false;SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);}
            internal Rectangle Thumb {
                get{int track=Math.Max(1,Height-12),w=Math.Min(Width-2,Math.Max(6,(int)Math.Round(6*UI.ScaleFor(this)))),size=Math.Min(track,Math.Max(20,(int)((long)track*owner.Editor.VisibleLines/Math.Max(1,owner.Editor.LineCount))));
                    int top=6+(owner.Editor.ScrollLimit==0?0:(int)((long)(track-size)*Math.Min(owner.Editor.ScrollLimit,owner.Editor.FirstLine)/owner.Editor.ScrollLimit));
                    return new Rectangle(Math.Max(1,(Width-w)/2),top,w,size);}
            }
            protected override void OnPaint(PaintEventArgs e){
                var p=owner.Palette??Xiaolu.Desktop.Palette.Find("浅樱粉");e.Graphics.Clear(p.Surface);e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
                Color ink=dragging?p.Accent:hover?ModernUI.ColorLerp(p.Line,p.Accent,.55f):ModernUI.ColorLerp(p.Line,p.Muted,.24f);
                var thumb=Thumb;using(var shape=RoundedTrayMenu.Shape(thumb,Math.Max(3,thumb.Width/2)))using(var brush=new SolidBrush(ink))e.Graphics.FillPath(brush,shape);
            }
            protected override void OnMouseDown(MouseEventArgs e){
                base.OnMouseDown(e);if(e.Button!=MouseButtons.Left)return;Rectangle rect=Thumb;Rectangle hit=new Rectangle(0,rect.Top,Width,rect.Height);
                if(hit.Contains(e.Location)){dragging=true;grab=e.Y-rect.Top;Capture=true;}
                else owner.Editor.ScrollToLine(owner.Editor.FirstLine+(e.Y<rect.Top?-owner.Editor.VisibleLines:owner.Editor.VisibleLines));Invalidate();
            }
            protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);if(!dragging)return;int travel=Height-12-Thumb.Height;if(travel>0)owner.Editor.ScrollToLine((int)((long)Math.Max(0,Math.Min(travel,e.Y-6-grab))*owner.Editor.ScrollLimit/travel));}
            protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);dragging=false;Capture=false;Invalidate();}
            protected override void OnMouseCaptureChanged(EventArgs e){base.OnMouseCaptureChanged(e);if(!Capture){dragging=false;Invalidate();}}
            protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;Invalidate();}
            protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=false;Invalidate();}
            protected override void OnMouseWheel(MouseEventArgs e){base.OnMouseWheel(e);owner.Editor.ScrollWheel(e.Delta);}
        }
    }
    internal sealed class ScrollingTextBox:TextBox {
        [DllImport("user32.dll")]static extern IntPtr SendMessage(IntPtr window,int message,IntPtr wParam,IntPtr lParam);
        [StructLayout(LayoutKind.Sequential)]struct Rect {internal int Left,Top,Right,Bottom;}
        [DllImport("user32.dll",EntryPoint="SendMessageW")]static extern IntPtr GetRect(IntPtr window,int message,IntPtr wParam,ref Rect rect);
        internal event EventHandler ViewChanged;
        int wheelRemainder;
        internal int LineCount{get{return IsHandleCreated?Math.Max(1,(int)SendMessage(Handle,0x00BA,IntPtr.Zero,IntPtr.Zero)):1;}}
        internal int FirstLine{get{return IsHandleCreated?(int)SendMessage(Handle,0x00CE,IntPtr.Zero,IntPtr.Zero):0;}}
        internal int VisibleLines{
            get{if(!IsHandleCreated)return 1;var rect=new Rect();GetRect(Handle,0x00B2,IntPtr.Zero,ref rect);
                return Math.Max(1,(rect.Bottom-rect.Top)/Math.Max(1,Font.Height));}
        }
        internal int ScrollLimit{get{return Math.Max(0,LineCount-VisibleLines);}}
        internal void ScrollToLine(int line){if(!IsHandleCreated)return;int target=Math.Max(0,Math.Min(ScrollLimit,line));SendMessage(Handle,0x00B6,IntPtr.Zero,(IntPtr)(target-FirstLine));NotifyView();}
        internal void ScrollWheel(int delta){int lines=SystemInformation.MouseWheelScrollLines;if(lines==0)return;wheelRemainder+=delta;int steps=wheelRemainder/120;wheelRemainder%=120;if(steps!=0)ScrollToLine(FirstLine-steps*(lines<0?VisibleLines:lines));}
        void NotifyView(){if(ViewChanged!=null)ViewChanged(this,EventArgs.Empty);}
        protected override void OnTextChanged(EventArgs e){base.OnTextChanged(e);NotifyView();}
        protected override void OnFontChanged(EventArgs e){base.OnFontChanged(e);NotifyView();}
        protected override void OnEnabledChanged(EventArgs e){base.OnEnabledChanged(e);NotifyView();}
        protected override void WndProc(ref Message m){
            if(m.Msg==0x020A){ScrollWheel((short)((m.WParam.ToInt64()>>16)&0xffff));m.Result=IntPtr.Zero;return;}
            base.WndProc(ref m);
            if(m.Msg==0x0005||m.Msg==0x0100||m.Msg==0x0101||m.Msg==0x0200||m.Msg==0x0202||m.Msg==0x0115||m.Msg==0x00B1||m.Msg==0x00B7||m.Msg==0x00C2)NotifyView();
        }
        protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);NotifyView();}
    }
}
