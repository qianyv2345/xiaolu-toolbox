using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal static class NavigationEffects {
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool SystemParametersInfo(uint action,uint parameter,out int value,uint flags);
        internal static bool Enabled {get{int enabled;return !SystemParametersInfo(0x1042,0,out enabled,0)||enabled!=0;}}
    }
    internal sealed class BufferedPanel:Panel {
        internal BufferedPanel(){DoubleBuffered=true;ResizeRedraw=true;}
    }

    // Move the real page, rather than capturing/repainting a bitmap each frame.
    // Pages keep a fixed size while moving, so child layouts do not run per frame.
    internal sealed class PageHost:Panel {
        readonly Timer motion=new Timer{Interval=10},warmup=new Timer{Interval=30};
        readonly Stopwatch elapsed=new Stopwatch();
        readonly Queue<Control> pending=new Queue<Control>();
        Control active;Form owner;int offset;bool disposed;
        internal bool Animating {get{return motion.Enabled;}}
        internal bool Prepared {get{return pending.Count==0;}}
        internal PageHost(){
            DoubleBuffered=true;ResizeRedraw=true;
            motion.Tick+=(s,e)=>{
                double t=elapsed.Elapsed.TotalMilliseconds/180;
                if(t>=1){Finish();return;}
                active.Left=(int)Math.Round(offset*Math.Pow(1-t,3));
            };
            warmup.Tick+=(s,e)=>{
                var budget=Stopwatch.StartNew();
                while(pending.Count>0&&budget.ElapsedMilliseconds<4){
                    var control=pending.Dequeue();
                    if(!control.IsDisposed){var handle=control.Handle;}
                }
                if(pending.Count==0)warmup.Stop();
            };
        }
        internal void PreparePages(){
            foreach(Control page in Controls)Enqueue(page);
            if(Visible&&pending.Count>0)warmup.Start();
        }
        void Enqueue(Control control){pending.Enqueue(control);foreach(Control child in control.Controls)Enqueue(child);}
        internal void Switch(Control next,bool animate,int direction){
            if(next==active)return;
            Finish();var previous=active;
            SuspendLayout();
            try{
                active=next;next.Dock=DockStyle.None;
                offset=animate?(int)Math.Round(26*DeviceScale)*direction:0;
                next.SetBounds(offset,0,ClientSize.Width,ClientSize.Height);
                next.Visible=true;next.BringToFront();
                if(previous!=null)previous.Visible=false;
            }finally{ResumeLayout(false);}
            if(animate&&Visible&&IsHandleCreated){elapsed.Restart();motion.Start();}else Finish();
        }
        double DeviceScale {get{return DeviceDpi/96.0;}}
        internal void Finish(){
            if(disposed)return;
            motion.Stop();elapsed.Reset();
            if(active!=null)active.SetBounds(0,0,ClientSize.Width,ClientSize.Height);
        }
        protected override void OnSizeChanged(EventArgs e){base.OnSizeChanged(e);Finish();}
        protected override void OnVisibleChanged(EventArgs e){
            base.OnVisibleChanged(e);Finish();
            if(Visible&&pending.Count>0)warmup.Start();else warmup.Stop();
        }
        protected override void OnHandleCreated(EventArgs e){
            base.OnHandleCreated(e);owner=FindForm();
            if(owner!=null){owner.Resize+=OwnerResize;owner.VisibleChanged+=OwnerResize;}
        }
        void OwnerResize(object sender,EventArgs e){
            Finish();if(owner!=null&&owner.Visible&&owner.WindowState!=FormWindowState.Minimized&&pending.Count>0)warmup.Start();else warmup.Stop();
        }
        protected override void OnHandleDestroyed(EventArgs e){
            if(owner!=null){owner.Resize-=OwnerResize;owner.VisibleChanged-=OwnerResize;owner=null;}
            Finish();warmup.Stop();base.OnHandleDestroyed(e);
        }
        protected override void Dispose(bool disposing){
            if(disposing){
                Finish();disposed=true;
                if(owner!=null){owner.Resize-=OwnerResize;owner.VisibleChanged-=OwnerResize;}
                motion.Dispose();warmup.Dispose();pending.Clear();
            }
            base.Dispose(disposing);
        }
    }

    // One short-lived timer drives the sidebar, including interrupted transitions.
    internal sealed class NavigationRail:FlowLayoutPanel {
        const double Duration=200;
        readonly Timer animation=new Timer{Interval=10};
        readonly Stopwatch watch=new Stopwatch();
        readonly Dictionary<SoftButton,float> starts=new Dictionary<SoftButton,float>();
        SoftButton selected;
        float top,fromTop,stretchRatio;
        Form owner;bool disposed;
        internal Palette Palette;
        internal bool Animating {get{return animation.Enabled;}}
        internal float IndicatorTop {get{return top;}}
        internal SoftButton Selected {get{return selected;}}

        internal NavigationRail(){
            DoubleBuffered=true;ResizeRedraw=true;
            animation.Tick+=(s,e)=>{Advance(watch.Elapsed.TotalMilliseconds/Duration);};
        }
        float TargetTop {get{return selected==null?0:selected.Top+(selected.Height-IndicatorHeight)/2f;}}
        int IndicatorHeight {get{return selected==null?20:Math.Max(18,(int)(selected.Height*0.43f));}}
        internal void Select(SoftButton button,bool animate){
            if(button==selected){if(!animate)Finish();return;}
            bool hadSelection=selected!=null;selected=button;
            starts.Clear();
            foreach(Control control in Controls){
                var item=control as SoftButton;if(item==null)continue;
                starts[item]=Math.Max(0,item.SelectionProgress);
                item.Active=item==selected;
            }
            if(!animate||!hadSelection||!Visible||!IsHandleCreated){Finish();return;}
            fromTop=top;stretchRatio=0;watch.Restart();animation.Start();Invalidate();
        }
        void Advance(double progress){
            if(progress>=1){Finish();return;}
            float clamped=(float)Math.Max(0,progress);
            float eased=(float)(1-Math.Pow(1-clamped,3));
            top=fromTop+(TargetTop-fromTop)*eased;
            stretchRatio=(float)Math.Sin(Math.Min(1f,clamped)*Math.PI);
            foreach(var pair in starts){
                float target=pair.Key==selected?1:0;
                pair.Key.SelectionProgress=pair.Value+(target-pair.Value)*eased;pair.Key.Invalidate();
            }
            Invalidate();
        }
        internal void Finish(){
            if(disposed)return;
            animation.Stop();watch.Reset();top=TargetTop;stretchRatio=0;
            foreach(Control control in Controls){
                var item=control as SoftButton;if(item==null)continue;
                item.SelectionProgress=item==selected?1:0;item.Invalidate();
            }
            starts.Clear();Invalidate();
        }
        protected override void OnLayout(LayoutEventArgs e){base.OnLayout(e);if(selected!=null&&!Animating)Finish();}
        protected override void OnVisibleChanged(EventArgs e){base.OnVisibleChanged(e);Finish();}
        protected override void OnHandleCreated(EventArgs e){
            base.OnHandleCreated(e);owner=FindForm();if(owner!=null){owner.Resize+=OwnerResize;owner.VisibleChanged+=OwnerVisibleChanged;}
        }
        void OwnerResize(object sender,EventArgs e){Finish();}
        void OwnerVisibleChanged(object sender,EventArgs e){Finish();}
        protected override void OnHandleDestroyed(EventArgs e){
            if(owner!=null){owner.Resize-=OwnerResize;owner.VisibleChanged-=OwnerVisibleChanged;owner=null;}Finish();base.OnHandleDestroyed(e);
        }
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);if(selected==null)return;
            var p=Palette??Xiaolu.Desktop.Palette.Find("浅樱粉");
            int width=Math.Max(3,(int)Math.Round(selected.Height*0.075));
            int extra=(int)Math.Round(Math.Min(12f,Math.Abs(TargetTop-fromTop)*0.18f)*stretchRatio);
            int indH=IndicatorHeight+extra;
            int indY=(int)Math.Round(top)-extra/2;
            var bounds=new Rectangle(Math.Max(1,selected.Left-width-5),indY,width,indH);
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            Color pEnd=Color.FromArgb(Math.Min(255,p.Accent.R+24),Math.Min(255,p.Accent.G+18),Math.Min(255,p.Accent.B+22));
            using(var shape=RoundedTrayMenu.Shape(bounds,Math.Max(1,width/2)))
            using(var brush=new LinearGradientBrush(bounds,p.Accent,pEnd,90f))e.Graphics.FillPath(brush,shape);
        }
        protected override void Dispose(bool disposing){
            if(disposing){disposed=true;if(owner!=null){owner.Resize-=OwnerResize;owner.VisibleChanged-=OwnerVisibleChanged;}animation.Dispose();watch.Stop();starts.Clear();}
            base.Dispose(disposing);
        }
    }
}
