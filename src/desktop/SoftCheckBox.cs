using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    // Keep native checkbox input/accessibility; draw its glyph with the app palette.
    internal sealed class SoftCheckBox:CheckBox {
        internal Palette Palette;
        float hoverRatio=0f,hoverFrom=0f,targetHover=0f;
        Timer hoverTimer;System.Diagnostics.Stopwatch hoverWatch;
        int GlyphSize{get{return Math.Max(14,(int)Math.Round(Font.Height*0.85));}}
        internal SoftCheckBox(){SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);Cursor=Cursors.Hand;}
        void UpdateHover(bool enter){
            targetHover=enter?1f:0f;
            if(!Enabled||!NavigationEffects.Enabled){hoverRatio=hoverFrom=targetHover;if(hoverTimer!=null)hoverTimer.Stop();Invalidate();return;}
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
        public override Size GetPreferredSize(Size proposedSize){var text=TextRenderer.MeasureText(Text,Font,Size.Empty,TextFormatFlags.SingleLine|TextFormatFlags.NoPadding);return new Size(Padding.Horizontal+GlyphSize+7+text.Width+12,Padding.Vertical+Math.Max(GlyphSize,text.Height)+6);}
        protected override void OnPaint(PaintEventArgs e){
            var p=Palette??Xiaolu.Desktop.Palette.Find("浅樱粉");var g=e.Graphics;g.Clear(BackColor);g.SmoothingMode=SmoothingMode.AntiAlias;
            int size=GlyphSize;var box=new Rectangle(Padding.Left+1,(Height-size)/2,size,size);
            bool selected=CheckState!=CheckState.Unchecked;
            Color fill=selected?(Enabled?p.Accent:p.Selection):ModernUI.ColorLerp(p.Surface,p.Selection,hoverRatio*0.45f);
            Color border=!Enabled?p.Muted:selected?p.Accent:ModernUI.ColorLerp(p.Line,p.Accent,hoverRatio);
            using(var path=RoundedTrayMenu.Shape(box,4))using(var brush=new SolidBrush(fill))using(var pen=new Pen(border,1)){g.FillPath(brush,path);g.DrawPath(pen,path);}
            if(selected){
                Color ink=Enabled?p.OnAccent:p.Muted;
                using(var pen=new Pen(ink,Math.Max(1.7f,size/8f))){pen.StartCap=pen.EndCap=LineCap.Round;pen.LineJoin=LineJoin.Round;
                    if(CheckState==CheckState.Indeterminate)g.DrawLine(pen,box.Left+size*.27f,box.Top+size*.5f,box.Left+size*.73f,box.Top+size*.5f);
                    else g.DrawLines(pen,new[]{new PointF(box.Left+size*.23f,box.Top+size*.5f),new PointF(box.Left+size*.43f,box.Top+size*.7f),new PointF(box.Left+size*.79f,box.Top+size*.3f)});
                }
            }
            var textRect=new Rectangle(box.Right+7,Padding.Top,Math.Max(0,Width-box.Right-7-Padding.Right),Math.Max(0,Height-Padding.Vertical));
            TextRenderer.DrawText(g,Text,Font,textRect,Enabled?p.Text:p.Muted,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPadding|(ShowKeyboardCues?TextFormatFlags.Default:TextFormatFlags.HidePrefix));
            if(Focused&&ShowFocusCues)ModernUI.DrawKeyboardFocus(g,ClientRectangle,p.Accent,1);
        }
        // TextRenderer already measures the font in device pixels. A stored
        // minimum from the design pass must not be scaled a second time.
        protected override void ScaleControl(SizeF factor, BoundsSpecified specified) {
            if (AutoSize) MinimumSize = Size.Empty;
            base.ScaleControl(factor, specified);
            FitAutoSize();
        }
        void FitAutoSize() {
            if (!AutoSize) return;
            Size preferred = GetPreferredSize(Size.Empty);
            if (MinimumSize != preferred) MinimumSize = preferred;
            if (Size != preferred) Size = preferred;
        }
        protected override void OnAutoSizeChanged(EventArgs e){base.OnAutoSizeChanged(e);FitAutoSize();}
        protected override void OnFontChanged(EventArgs e){base.OnFontChanged(e);FitAutoSize();}
        protected override void OnTextChanged(EventArgs e){base.OnTextChanged(e);FitAutoSize();}
        protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);UpdateHover(true);}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);UpdateHover(false);}
        protected override void OnVisibleChanged(EventArgs e){base.OnVisibleChanged(e);if(!Visible){if(hoverTimer!=null)hoverTimer.Stop();hoverRatio=hoverFrom=targetHover=0;}}
        protected override void Dispose(bool disposing){if(disposing&&hoverTimer!=null){hoverTimer.Dispose();hoverTimer=null;}base.Dispose(disposing);}
        protected override void OnCheckedChanged(EventArgs e){base.OnCheckedChanged(e);Invalidate();}
        protected override void OnEnabledChanged(EventArgs e){base.OnEnabledChanged(e);if(!Enabled)UpdateHover(false);Invalidate();}
        protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
        protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
        protected override void OnChangeUICues(UICuesEventArgs e){base.OnChangeUICues(e);Invalidate();}
    }
}
