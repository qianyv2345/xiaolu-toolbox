using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed class SoftProgressBar:Control {
        int current,maximum=100,phase;ProgressBarStyle style=ProgressBarStyle.Continuous;
        readonly Timer animation=new Timer{Interval=40};
        internal Palette Palette;
        internal int Maximum {get{return maximum;}set{if(value<1)throw new ArgumentOutOfRangeException("Maximum");if(maximum==value)return;maximum=value;current=Math.Min(current,maximum);Invalidate();}}
        internal int Value {get{return current;}set{int next=Math.Max(0,Math.Min(maximum,value));if(next==current)return;current=next;AccessibleDescription=current+" / "+maximum;Invalidate();}}
        internal ProgressBarStyle Style {get{return style;}set{if(style==value)return;style=value;UpdateAnimation();Invalidate();}}
        internal SoftProgressBar(){
            Size=new Size(260,30);TabStop=false;AccessibleRole=AccessibleRole.ProgressBar;
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
            animation.Tick+=(s,e)=>{phase=(phase+1)%60;Invalidate();};
        }
        void UpdateAnimation(){animation.Enabled=Visible&&Enabled&&style==ProgressBarStyle.Marquee&&NavigationEffects.Enabled;}
        protected override void OnVisibleChanged(EventArgs e){base.OnVisibleChanged(e);UpdateAnimation();}
        protected override void OnEnabledChanged(EventArgs e){base.OnEnabledChanged(e);UpdateAnimation();Invalidate();}
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);var p=Palette??Xiaolu.Desktop.Palette.Find("浅樱粉");var g=e.Graphics;
            g.Clear(Parent==null?p.Background:Parent.BackColor);g.SmoothingMode=SmoothingMode.AntiAlias;
            int labelWidth=style==ProgressBarStyle.Marquee?64:48;
            var track=new Rectangle(0,Math.Max(0,(Height-10)/2),Math.Max(1,Width-labelWidth-8),Math.Min(10,Height));
            if(track.Width<2||track.Height<2)return;
            using(var shape=RoundedTrayMenu.Shape(track,Math.Min(track.Height,track.Width)/2))using(var background=new SolidBrush(p.Selection)){
                g.FillPath(background,shape);var state=g.Save();g.SetClip(shape,CombineMode.Intersect);
                int fill=(int)Math.Round((double)track.Width*current/maximum),left=track.Left;
                if(style==ProgressBarStyle.Marquee){fill=Math.Max(12,track.Width/3);left=(int)((track.Width+fill)*phase/59.0)-fill;}
                if(fill>0)using(var ink=new SolidBrush(Enabled?p.Accent:p.Muted)){
                    var rect=new Rectangle(left,track.Top,fill,track.Height);
                    if(fill<track.Height)g.FillRectangle(ink,rect);
                    else using(var filled=RoundedTrayMenu.Shape(rect,track.Height/2))g.FillPath(ink,filled);
                }
                g.Restore(state);
            }
            string text=style==ProgressBarStyle.Marquee?"处理中":Math.Round(100.0*current/maximum)+"%";
            TextRenderer.DrawText(g,text,Font,new Rectangle(Width-labelWidth,0,labelWidth,Height),p.Muted,TextFormatFlags.VerticalCenter|TextFormatFlags.Right|TextFormatFlags.SingleLine|TextFormatFlags.NoPadding);
        }
        protected override void Dispose(bool disposing){if(disposing)animation.Dispose();base.Dispose(disposing);}
    }
}
