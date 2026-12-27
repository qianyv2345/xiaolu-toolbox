using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed class SoftProgressBar:Control {
        int current,maximum=100;ProgressBarStyle style=ProgressBarStyle.Continuous;
        readonly Timer animation=new Timer{Interval=12};
        readonly System.Diagnostics.Stopwatch sweep=new System.Diagnostics.Stopwatch();
        internal Palette Palette;
        internal int Maximum {get{return maximum;}set{if(value<1)throw new ArgumentOutOfRangeException("Maximum");if(maximum==value)return;maximum=value;current=Math.Min(current,maximum);Invalidate();}}
        internal int Value {get{return current;}set{int next=Math.Max(0,Math.Min(maximum,value));if(next==current)return;current=next;AccessibleDescription=current+" / "+maximum;Invalidate();}}
        internal ProgressBarStyle Style {get{return style;}set{if(style==value)return;style=value;UpdateAnimation();Invalidate();}}
        internal SoftProgressBar(){
            Size=new Size(260,30);TabStop=false;AccessibleRole=AccessibleRole.ProgressBar;
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
            animation.Tick+=(s,e)=>Invalidate();
        }
        void UpdateAnimation(){
            bool run=Visible&&Enabled&&style==ProgressBarStyle.Marquee&&NavigationEffects.Enabled;
            if(run&&!sweep.IsRunning)sweep.Restart();
            else if(!run)sweep.Reset();
            animation.Enabled=run;
        }
        protected override void OnVisibleChanged(EventArgs e){base.OnVisibleChanged(e);UpdateAnimation();}
        protected override void OnEnabledChanged(EventArgs e){base.OnEnabledChanged(e);UpdateAnimation();Invalidate();}
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);var p=Palette??Xiaolu.Desktop.Palette.Find("浅樱粉");var g=e.Graphics;
            g.Clear(Parent==null?p.Background:Parent.BackColor);g.SmoothingMode=SmoothingMode.AntiAlias;
            int labelWidth=UI.Px(this,style==ProgressBarStyle.Marquee?64:48),barHeight=UI.Px(this,10);
            var track=new Rectangle(0,Math.Max(0,(Height-barHeight)/2),Math.Max(1,Width-labelWidth-UI.Px(this,8)),Math.Min(barHeight,Height));
            if(track.Width<2||track.Height<2)return;
            using(var shape=RoundedTrayMenu.Shape(track,Math.Min(track.Height,track.Width)/2))using(var background=new SolidBrush(p.Selection)){
                g.FillPath(background,shape);var state=g.Save();g.SetClip(shape,CombineMode.Intersect);
                int fill=(int)Math.Round((double)track.Width*current/maximum),left=track.Left;
                if(style==ProgressBarStyle.Marquee){
                    double t=(sweep.Elapsed.TotalMilliseconds%1350)/1350.0;
                    fill=Math.Max(12,track.Width/3);
                    left=(int)((track.Width+fill)*t)-fill;
                    if(!NavigationEffects.Enabled)left=(track.Width-fill)/2;
                }
                if(fill>0){
                    var rect=new Rectangle(left,track.Top,fill,track.Height);
                    Color endAccent=Color.FromArgb(Math.Min(255,p.Accent.R+20),Math.Min(255,p.Accent.G+28),Math.Min(255,p.Accent.B+24));
                    using(var ink=new LinearGradientBrush(new Rectangle(track.Left,track.Top,Math.Max(2,track.Width),Math.Max(2,track.Height)),p.Accent,endAccent,0f)){
                        if(!Enabled){using(var muted=new SolidBrush(p.Muted))FillSegment(g,muted,rect,track.Height);}
                        else FillSegment(g,ink,rect,track.Height);
                    }
                }
                g.Restore(state);
            }
            string text=style==ProgressBarStyle.Marquee?"处理中":Math.Round(100.0*current/maximum)+"%";
            TextRenderer.DrawText(g,text,Font,new Rectangle(Width-labelWidth,0,labelWidth,Height),p.Muted,TextFormatFlags.VerticalCenter|TextFormatFlags.Right|TextFormatFlags.SingleLine|TextFormatFlags.NoPadding);
        }
        static void FillSegment(Graphics g,Brush brush,Rectangle rect,int trackHeight){
            if(rect.Width<trackHeight)g.FillRectangle(brush,rect);
            else using(var filled=RoundedTrayMenu.Shape(rect,trackHeight/2))g.FillPath(brush,filled);
        }
        protected override void Dispose(bool disposing){if(disposing)animation.Dispose();base.Dispose(disposing);}
    }
}
