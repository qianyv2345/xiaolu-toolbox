using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    // DWM paints the real caption underneath this input-transparent colour wash.
    internal sealed class CaptionTint:Form {
        const double TintOpacity=0.28;
        Color start,end;
        internal CaptionTint(){
            FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;
            AutoScaleMode=AutoScaleMode.None;DoubleBuffered=true;ResizeRedraw=true;Opacity=TintOpacity;
        }
        protected override bool ShowWithoutActivation{get{return true;}}
        protected override CreateParams CreateParams{get{var p=base.CreateParams;p.ExStyle|=0x08000000|0x80|0x20|0x80000;return p;}}
        static int OverlayChannel(int target,int background){
            return Math.Max(0,Math.Min(255,(int)Math.Round(background+(target-background)/TintOpacity)));
        }
        internal void Follow(Form host,Rectangle area,Palette palette){
            if(palette==null||palette.Mesh==null||area.Width<2||area.Height<2||SystemInformation.HighContrast){Hide();return;}
            Color right=WindowChrome.CaptionBase(palette);
            Color left=ModernUI.ColorLerp(palette.Mesh.TopLeft,Color.White,0.14f);
            Color tint=Color.FromArgb(OverlayChannel(left.R,right.R),OverlayChannel(left.G,right.G),OverlayChannel(left.B,right.B));
            if(start!=tint||end!=right){start=tint;end=right;Invalidate();}
            if(Bounds!=area)Bounds=area;
            if(TopMost!=host.TopMost)TopMost=host.TopMost;
            if(!Visible)Show(host);
        }
        protected override void OnPaint(PaintEventArgs e){
            if(Width<2||Height<2)return;
            using(var brush=new LinearGradientBrush(ClientRectangle,start,end,0f))
                e.Graphics.FillRectangle(brush,ClientRectangle);
        }
    }
    // A non-activating owned surface in the native caption. The standard caption,
    // resize borders, system menu and Windows caption buttons remain native.
    internal sealed class CaptionPin:Form {
        readonly Form host;readonly Action click;
        readonly CaptionTint tint=new CaptionTint();
        internal Palette Palette;internal bool Pinned;
        bool hover,pressed;
        [StructLayout(LayoutKind.Sequential)]struct Rect {internal int Left,Top,Right,Bottom;}
        [DllImport("dwmapi.dll",EntryPoint="DwmGetWindowAttribute")]static extern int CaptionBounds(IntPtr window,int attribute,out Rect rect,int size);
        [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr window,out Rect rect);
        [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,int flags);
        internal CaptionPin(Form owner,Action action){
            host=owner;click=action;FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;StartPosition=FormStartPosition.Manual;AutoScaleMode=AutoScaleMode.None;
            AccessibleRole=AccessibleRole.PushButton;AccessibleName="窗口置顶";Text="";DoubleBuffered=true;
            host.LocationChanged+=Follow;host.SizeChanged+=Follow;host.VisibleChanged+=Follow;host.HandleCreated+=Follow;host.Activated+=Follow;host.Shown+=Follow;
        }
        protected override bool ShowWithoutActivation {get{return true;}}
        protected override CreateParams CreateParams {get{var p=base.CreateParams;p.ExStyle|=0x08000000|0x00000080;return p;}}
        internal void SetState(Palette palette,bool pinned){Palette=palette;Pinned=pinned;AccessibleName=pinned?"取消窗口置顶":"将窗口置顶";Follow(this,EventArgs.Empty);Invalidate();}
        void Follow(object sender,EventArgs args){
            if(IsDisposed||host.IsDisposed)return;
            if(!host.IsHandleCreated||!host.Visible||host.WindowState==FormWindowState.Minimized){tint.Hide();Hide();return;}
            Rect window,buttons;
            if(!GetWindowRect(host.Handle,out window)||CaptionBounds(host.Handle,5,out buttons,Marshal.SizeOf(typeof(Rect)))!=0||buttons.Right<=buttons.Left){tint.Hide();Hide();return;}
            int width=Math.Max(20,(buttons.Right-buttons.Left)/3),height=buttons.Bottom-buttons.Top;
            if(height<=0){tint.Hide();Hide();return;}
            if(TopMost!=host.TopMost)TopMost=host.TopMost;
            Bounds=new Rectangle(window.Left+buttons.Left-width,window.Top+buttons.Top,width,height);
            Point client=host.PointToScreen(Point.Empty);
            tint.Follow(host,Rectangle.FromLTRB(client.X,Top,Left,Math.Min(Bottom,client.Y)),Palette);
            if(!Visible)Show(host);
            // Showing/repositioning an owned no-activate window can demote its
            // owner on WinForms. Keep both native styles aligned with the switch.
            var order=new IntPtr(host.TopMost?-1:-2);
            SetWindowPos(host.Handle,order,0,0,0,0,0x213);
            if(tint.Visible)SetWindowPos(tint.Handle,host.TopMost?new IntPtr(-1):IntPtr.Zero,0,0,0,0,0x213);
            SetWindowPos(Handle,order,0,0,0,0,0x213);
        }
        internal void InvokeClick(){click();}
        internal void TestClick(){var e=new MouseEventArgs(MouseButtons.Left,1,Width/2,Height/2,0);OnMouseDown(e);OnMouseUp(e);}
        protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;Invalidate();}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=false;pressed=false;Invalidate();}
        protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);if(e.Button==MouseButtons.Left){pressed=true;Capture=true;Invalidate();}}
        protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);bool invoke=pressed&&e.Button==MouseButtons.Left&&ClientRectangle.Contains(e.Location);pressed=false;Capture=false;Invalidate();if(invoke)InvokeClick();}
        protected override void OnPaint(PaintEventArgs e){
            var p=Palette??Xiaolu.Desktop.Palette.Find("浅樱粉");
            // Native caption buttons use a translucent neutral overlay, rather
            // than the content surface/selection colors. Keep the pin accent in
            // the glyph so pinned and unpinned buttons share the same hover.
            bool dark=p.Background.GetBrightness()<0.4f;
            int tint=dark?255:0,alpha=pressed?26:hover?10:0;
            var caption=WindowChrome.CaptionBase(p);
            var background=Color.FromArgb(
                (caption.R*(255-alpha)+tint*alpha+127)/255,
                (caption.G*(255-alpha)+tint*alpha+127)/255,
                (caption.B*(255-alpha)+tint*alpha+127)/255);
            e.Graphics.Clear(background);
            var state=e.Graphics.Save();e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            e.Graphics.TranslateTransform(Width/2f,Height/2f);float scale=Math.Max(1f,Height/30f);e.Graphics.ScaleTransform(scale,scale);
            using(var pen=new Pen(Pinned?p.Accent:p.Text,1.1f)){
                e.Graphics.DrawLines(pen,new[]{new PointF(-3,-5),new PointF(3,-5),new PointF(2,-5),new PointF(2,-1),new PointF(4,2),new PointF(-4,2),new PointF(-2,-1),new PointF(-2,-5)});
                e.Graphics.DrawLine(pen,0,2,0,6);
            }
            e.Graphics.Restore(state);
        }
        protected override void Dispose(bool disposing){
            if(disposing){host.LocationChanged-=Follow;host.SizeChanged-=Follow;host.VisibleChanged-=Follow;host.HandleCreated-=Follow;host.Activated-=Follow;host.Shown-=Follow;tint.Dispose();}
            base.Dispose(disposing);
        }
    }
}
