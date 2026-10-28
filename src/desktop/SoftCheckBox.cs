using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    // Keep native checkbox input/accessibility; draw its glyph with the app palette.
    internal sealed class SoftCheckBox:CheckBox {
        internal Palette Palette;
        int GlyphSize{get{return Math.Max(14,(int)Math.Round(Font.Height*0.85));}}
        internal SoftCheckBox(){SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);Cursor=Cursors.Hand;}
        public override Size GetPreferredSize(Size proposedSize){var text=TextRenderer.MeasureText(Text,Font,Size.Empty,TextFormatFlags.SingleLine|TextFormatFlags.NoPadding);return new Size(Padding.Horizontal+GlyphSize+7+text.Width+12,Padding.Vertical+Math.Max(GlyphSize,text.Height)+6);}
        protected override void OnPaint(PaintEventArgs e){
            var p=Palette??Xiaolu.Desktop.Palette.Find("浅樱粉");var g=e.Graphics;g.Clear(BackColor);g.SmoothingMode=SmoothingMode.AntiAlias;
            int size=GlyphSize;var box=new Rectangle(Padding.Left+1,(Height-size)/2,size,size);
            bool selected=CheckState!=CheckState.Unchecked,hover=ClientRectangle.Contains(PointToClient(Cursor.Position));
            Color fill=selected?(Enabled?p.Accent:p.Selection):p.Surface;
            using(var path=RoundedTrayMenu.Shape(box,4))using(var brush=new SolidBrush(fill))using(var pen=new Pen(!Enabled?p.Muted:selected?p.Accent:hover?p.Accent:p.Line,1)){g.FillPath(brush,path);g.DrawPath(pen,path);}
            if(selected){
                Color ink=!Enabled?p.Muted:(p.Accent.R*0.2126+p.Accent.G*0.7152+p.Accent.B*0.0722>170?Color.FromArgb(32,36,45):Color.White);
                using(var pen=new Pen(ink,Math.Max(1.7f,size/8f))){pen.StartCap=pen.EndCap=LineCap.Round;pen.LineJoin=LineJoin.Round;
                    if(CheckState==CheckState.Indeterminate)g.DrawLine(pen,box.Left+size*.27f,box.Top+size*.5f,box.Left+size*.73f,box.Top+size*.5f);
                    else g.DrawLines(pen,new[]{new PointF(box.Left+size*.23f,box.Top+size*.5f),new PointF(box.Left+size*.43f,box.Top+size*.7f),new PointF(box.Left+size*.79f,box.Top+size*.3f)});
                }
            }
            var textRect=new Rectangle(box.Right+7,Padding.Top,Math.Max(0,Width-box.Right-7-Padding.Right),Math.Max(0,Height-Padding.Vertical));
            TextRenderer.DrawText(g,Text,Font,textRect,Enabled?p.Text:p.Muted,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPadding|(ShowKeyboardCues?TextFormatFlags.Default:TextFormatFlags.HidePrefix));
            if(Focused&&ShowFocusCues)ModernUI.DrawKeyboardFocus(g,ClientRectangle,p.Accent,1);
        }
        void FitAutoSize(){if(AutoSize)MinimumSize=GetPreferredSize(Size.Empty);}
        protected override void OnAutoSizeChanged(EventArgs e){base.OnAutoSizeChanged(e);FitAutoSize();}
        protected override void OnFontChanged(EventArgs e){base.OnFontChanged(e);FitAutoSize();}
        protected override void OnTextChanged(EventArgs e){base.OnTextChanged(e);FitAutoSize();}
        protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);Invalidate();}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);Invalidate();}
        protected override void OnCheckedChanged(EventArgs e){base.OnCheckedChanged(e);Invalidate();}
        protected override void OnEnabledChanged(EventArgs e){base.OnEnabledChanged(e);Invalidate();}
        protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
        protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
        protected override void OnChangeUICues(UICuesEventArgs e){base.OnChangeUICues(e);Invalidate();}
    }
}
