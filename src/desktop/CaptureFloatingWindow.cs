#if RECORDING
using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xiaolu.Recording;

namespace Xiaolu.Desktop {
    // One recorder, three presentations. Changing shape never starts a second recorder.
    internal sealed class CaptureFloatingWindow:Form {
        internal readonly SoftButton StartButton,PauseButton,StopButton;
        readonly Bitmap logo;Bitmap logoDisplay;readonly Label clock,state;readonly SoftButton main,collapse,close;
        readonly Func<Task> startRecording,stopRecording;readonly Action hidden;
        readonly Action<bool,int> preferences;readonly bool excludeCapture;
        readonly Timer animation=new Timer{Interval=15};readonly Stopwatch tween=new Stopwatch();
        readonly RoundedTrayMenu menu=new RoundedTrayMenu();
        readonly ToolStripMenuItem modeItem,pauseItem,stopItem,sizeItem;
        readonly float dpiScale;Palette palette;bool compact=true,active,preparing,invoking,pressed,moved,pressedAction;
        int percent=100;Point dragStart,windowStart;long pressedAt;
        Size fromSize,targetSize;CaptureState recordingState;string timeText="00:00:00";
        internal ContextMenuStrip Actions {get{return menu;}}
        internal bool Compact {get{return compact;}}
        internal int SizePercent {get{return percent;}}
        internal bool Animating {get{return animation.Enabled;}}
        internal bool Capsule {get{return compact&&active;}}
        bool StopGlyph {get{return active&&recordingState!=CaptureState.Starting&&recordingState!=CaptureState.Stopping&&!preparing;}}
        internal Rectangle CompactActionBounds {get{int diameter=S(StopGlyph?18:36);return new Rectangle(S(30)-diameter/2,(Height-diameter)/2,diameter,diameter);}}
        internal bool HitCompactAction(Point point){
            var bounds=CompactActionBounds;if(StopGlyph){bounds.Inflate(S(13),S(13));return bounds.Contains(point);}if(!bounds.Contains(point))return false;
            double x=(point.X-bounds.Left-bounds.Width/2.0)/(bounds.Width/2.0),y=(point.Y-bounds.Top-bounds.Height/2.0)/(bounds.Height/2.0);return x*x+y*y<=1;
        }
        [DllImport("user32.dll")]static extern bool SetWindowDisplayAffinity(IntPtr window,uint affinity);
        protected override bool ShowWithoutActivation{get{return true;}}
        protected override CreateParams CreateParams{get{var value=base.CreateParams;value.ExStyle|=0x80;return value;}}
        internal CaptureFloatingWindow(Icon icon,Func<Task> start,Action pause,Func<Task> stop,Action restore,Action hide,bool exclude=true,Action<bool,int> changed=null,Action logs=null,Func<Task> exit=null){
            using(var source=typeof(CaptureFloatingWindow).Assembly.GetManifestResourceStream("Payload.toolbox-logo.png")){
                if(source==null)logo=icon.ToBitmap();else using(var image=Image.FromStream(source))logo=new Bitmap(image);
            }
            Text="小鹿录屏悬浮窗";Icon=icon;hidden=hide;excludeCapture=exclude;preferences=changed;startRecording=start;stopRecording=stop;
            FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;StartPosition=FormStartPosition.Manual;
            using(var graphics=CreateGraphics())dpiScale=graphics.DpiX/96f;
            Font=new Font("Microsoft YaHei UI",10);AutoScaleMode=AutoScaleMode.None;DoubleBuffered=true;Cursor=Cursors.Hand;
            state=new Label{Text="就绪",TextAlign=ContentAlignment.MiddleLeft};clock=new Label{Text=timeText,TextAlign=ContentAlignment.MiddleCenter};
            main=UI.Button("主窗",(s,e)=>restore());collapse=UI.Button("收起",(s,e)=>SetPresentation(true));close=UI.Button("✕",(s,e)=>HideFloating());
            main.Ghost=true;collapse.Ghost=true;close.Ghost=true;close.Danger=true;
            StartButton=UI.Button("开始",async(s,e)=>await ActivateCompact(),98,true);StartButton.Icon=Icons.Record;
            PauseButton=UI.Button("暂停",(s,e)=>pause());PauseButton.Icon=Icons.Pause;
            StopButton=UI.Button("结束",async(s,e)=>await InvokeStop());StopButton.Icon=Icons.Stop;StopButton.Danger=true;
            foreach(Control control in new Control[]{state,clock,main,collapse,close,StartButton,PauseButton,StopButton})Controls.Add(control);
            foreach(Control button in new Control[]{main,collapse,close,StartButton,PauseButton,StopButton})button.MouseUp+=(s,e)=>{if(e.Button==MouseButtons.Right)menu.Show(Cursor.Position);};
            foreach(Control surface in new Control[]{this,state,clock}){
                surface.MouseDown+=(s,e)=>BeginPress((Control)s,e);
                surface.MouseMove+=(s,e)=>MovePress();
                surface.MouseUp+=async(s,e)=>await EndPress((Control)s,e);
                surface.MouseCaptureChanged+=(s,e)=>{if(!((Control)s).Capture){pressed=false;Cursor=Cursors.Hand;}};
            }
            menu.Items.Add("打开工具箱",null,(s,e)=>restore());
            modeItem=(ToolStripMenuItem)menu.Items.Add("展开悬浮面板",null,(s,e)=>SetPresentation(!compact));
            pauseItem=(ToolStripMenuItem)menu.Items.Add("暂停录制",null,(s,e)=>pause());
            stopItem=(ToolStripMenuItem)menu.Items.Add("结束录制并保存",null,async(s,e)=>await InvokeStop());
            sizeItem=(ToolStripMenuItem)menu.Items.Add("悬浮控件大小");
            var sizes=new RoundedTrayMenu();sizeItem.DropDown=sizes;
            foreach(int size in new[]{75,100,125,150}){int chosen=size;var item=new ToolStripMenuItem(size+"%"+(size==100?"（默认）":""),null,(s,e)=>SetSizePercent(chosen));item.Tag=size;sizes.Items.Add(item);}
            menu.Items.Add("隐藏悬浮控件",null,(s,e)=>HideFloating());
            if(logs!=null)menu.Items.Add("查看日志",null,(s,e)=>logs());
            if(exit!=null){menu.Items.Add(new ToolStripSeparator());menu.Items.Add("退出工具箱",null,async(s,e)=>await exit()).Tag="exit";}
            menu.Opening+=(s,e)=>{modeItem.Text=compact?"展开悬浮面板":"收起为悬浮球";pauseItem.Visible=stopItem.Visible=active;pauseItem.Enabled=PauseButton.Enabled;stopItem.Enabled=StopButton.Enabled;pauseItem.Text=recordingState==CaptureState.Paused?"继续录制":"暂停录制";sizeItem.Text="悬浮控件大小 · "+percent+"%";foreach(ToolStripItem item in sizes.Items)item.Text=Convert.ToInt32(item.Tag)+"%"+(Convert.ToInt32(item.Tag)==percent?"  ✓":"");StyleMenu(menu);};
            animation.Tick+=(s,e)=>AnimateFrame();
            LayoutPanel();ResizePresentation(false);
            Location=new Point(Screen.PrimaryScreen.WorkingArea.Right-Width-24,Screen.PrimaryScreen.WorkingArea.Top+24);
            UpdateAccessibility();
        }
        internal void SetPresentation(bool ball){if(compact==ball)return;compact=ball;ResizePresentation(true);Changed();}
        internal void SetSizePercent(int value){value=Math.Max(75,Math.Min(150,value/25*25));if(percent==value)return;percent=value;LayoutPanel();ResizePresentation(true);Changed();}
        internal void RestorePreferences(bool ball,int size){compact=ball;percent=Math.Max(75,Math.Min(150,size/25*25));LayoutPanel();ResizePresentation(false);}
        void Changed(){UpdateAccessibility();if(preferences!=null)preferences(compact,percent);}
        int S(int value){return Math.Max(1,(int)Math.Round(value*percent/100.0*dpiScale));}
        void Place(Control control,int x,int y,int w,int h){control.Bounds=new Rectangle(S(x),S(y),S(w),S(h));}
        void LayoutPanel(){
            Place(state,14,9,72,30);Place(clock,86,9,138,30);Place(main,232,9,52,30);Place(collapse,288,9,52,30);Place(close,348,9,38,30);
            Place(StartButton,14,54,116,40);Place(PauseButton,142,54,116,40);Place(StopButton,270,54,116,40);
            foreach(Control control in Controls){var old=control.Font;control.Font=new Font(Font.FontFamily,(control==clock?17:10)*percent/100f,control==clock?FontStyle.Bold:FontStyle.Regular);if(old!=Font)old.Dispose();}
            var scaled=new Bitmap(S(36),S(36));using(var graphics=Graphics.FromImage(scaled)){
                graphics.InterpolationMode=System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;graphics.PixelOffsetMode=System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                graphics.DrawImage(logo,new Rectangle(0,0,scaled.Width,scaled.Height));
            }
            if(logoDisplay!=null)logoDisplay.Dispose();logoDisplay=scaled;
        }
        void ResizePresentation(bool animate){
            Size wanted=compact?new Size(S(active?196:60),S(60)):new Size(S(400),S(108));
            if(targetSize==wanted&&(animation.Enabled||ClientSize==wanted))return;
            targetSize=wanted;
            foreach(Control child in Controls)child.Visible=false;
            if(!animate||!Visible){animation.Stop();ClientSize=wanted;FinishPresentation();return;}
            fromSize=ClientSize;tween.Restart();animation.Start();Invalidate();
        }
        void AnimateFrame(){
            double t=Math.Min(1,tween.Elapsed.TotalMilliseconds/200),ease=1-Math.Pow(1-t,3);
            ClientSize=new Size((int)Math.Round(fromSize.Width+(targetSize.Width-fromSize.Width)*ease),(int)Math.Round(fromSize.Height+(targetSize.Height-fromSize.Height)*ease));
            KeepOnScreen();Invalidate();if(t>=1){animation.Stop();FinishPresentation();}
        }
        void FinishPresentation(){foreach(Control child in Controls)child.Visible=!compact;KeepOnScreen();Invalidate();}
        internal async Task ActivateCompact(){
            if(invoking||preparing||recordingState==CaptureState.Starting||recordingState==CaptureState.Stopping)return;
            if(active){await InvokeStop();return;}if(!StartButton.Enabled)return;
            invoking=true;try{await startRecording();}finally{invoking=false;Invalidate();}
        }
        async Task InvokeStop(){if(invoking||!StopButton.Enabled)return;invoking=true;try{await stopRecording();}finally{invoking=false;Invalidate();}}
        void BeginPress(Control surface,MouseEventArgs e){
            if(e.Button!=MouseButtons.Left||animation.Enabled)return;pressed=true;moved=false;pressedAction=HitCompactAction(PointToClient(surface.PointToScreen(e.Location)));dragStart=Cursor.Position;windowStart=Location;pressedAt=Stopwatch.GetTimestamp();surface.Capture=true;
        }
        void MovePress(){
            if(!pressed)return;var point=Cursor.Position;int dx=point.X-dragStart.X,dy=point.Y-dragStart.Y;
            if(Math.Abs(dx)+Math.Abs(dy)>4)moved=true;
            if(!moved)return;
            Cursor=Cursors.SizeAll;Location=new Point(windowStart.X+dx,windowStart.Y+dy);KeepOnScreen();
        }
        async Task EndPress(Control surface,MouseEventArgs e){
            if(e.Button==MouseButtons.Right){surface.Capture=false;pressed=false;menu.Show(Cursor.Position);return;}
            if(e.Button!=MouseButtons.Left||!pressed)return;
            bool tap=!moved&&(Stopwatch.GetTimestamp()-pressedAt)*1000.0/Stopwatch.Frequency<300;
            bool releaseAction=HitCompactAction(PointToClient(surface.PointToScreen(e.Location)));
            pressed=false;surface.Capture=false;Cursor=Cursors.Hand;KeepOnScreen();
            if(tap&&compact&&!animation.Enabled&&pressedAction==releaseAction){if(releaseAction)await ActivateCompact();else if(!active)SetPresentation(false);}
        }
        void HideFloating(){menu.Close();Hide();if(hidden!=null)hidden();}
        internal void ShowFloating(){KeepOnScreen();Show();}
        void KeepOnScreen(){var area=Screen.FromPoint(new Point(Left+Width/2,Top+Height/2)).WorkingArea;Location=new Point(Math.Max(area.Left,Math.Min(Left,area.Right-Width)),Math.Max(area.Top,Math.Min(Top,area.Bottom-Height)));}
        internal void Style(Palette value){if(palette==value)return;palette=value;value.Apply(this);UpdateColors();StyleMenu(menu);Invalidate();}
        void UpdateColors(){
            var p=palette??Palette.Find("浅樱粉");BackColor=p.Surface;state.BackColor=p.Surface;clock.BackColor=p.Surface;clock.ForeColor=p.Text;
            if(recordingState==CaptureState.Recording)state.ForeColor=Color.FromArgb(235,65,85);
            else if(recordingState==CaptureState.Paused)state.ForeColor=Color.FromArgb(220,135,40);
            else state.ForeColor=p.Muted;
        }
        void StyleMenu(RoundedTrayMenu target){target.BackColor=(palette??Palette.Find("浅樱粉")).Surface;target.Renderer=new FloatingMenuRenderer(palette??Palette.Find("浅樱粉"));foreach(ToolStripItem item in target.Items){item.ForeColor=Convert.ToString(item.Tag)=="exit"?Color.FromArgb(222,66,87):(palette??Palette.Find("浅樱粉")).Text;var parent=item as ToolStripMenuItem;if(parent!=null&&parent.DropDown is RoundedTrayMenu)StyleMenu((RoundedTrayMenu)parent.DropDown);}}
        internal void UpdateState(CaptureState value,TimeSpan elapsed,bool start,bool pause,bool stop,bool isPreparing){
            recordingState=value;preparing=isPreparing;
            bool wasActive=active;active=preparing||value==CaptureState.Starting||value==CaptureState.Recording||value==CaptureState.Paused||value==CaptureState.Stopping;
            timeText=((int)elapsed.TotalHours).ToString("D2")+elapsed.ToString(@"\:mm\:ss");clock.Text=timeText;
            state.Text=preparing||value==CaptureState.Starting?"准备中":value==CaptureState.Recording?"● 录制中":value==CaptureState.Paused?"已暂停":value==CaptureState.Stopping?"保存中":value==CaptureState.Failed?"录制失败":"就绪";
            StartButton.Enabled=start;PauseButton.Enabled=pause;StopButton.Enabled=stop;PauseButton.Text=value==CaptureState.Paused?"继续":"暂停";
            UpdateColors();
            if(wasActive!=active)ResizePresentation(true);UpdateAccessibility();Invalidate();
        }
        void UpdateAccessibility(){string text=compact?(active?state.Text+" "+timeText+"；点内侧按钮结束并保存，点外圈或时间展开面板":"点中心 Logo 开始录制，点外圈展开面板"):"录屏悬浮面板";AccessibleName=text;}
        protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);if(excludeCapture)SetWindowDisplayAffinity(Handle,0x11);}
        protected override void OnResize(EventArgs e){base.OnResize(e);if(Width<24||Height<24)return;int radius=compact?Height/2:Math.Min(Height/2,16);using(var shape=RoundedTrayMenu.Shape(ClientRectangle,radius)){var old=Region;Region=new Region(shape);if(old!=null)old.Dispose();}}
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);var p=palette??Palette.Find("浅樱粉");e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            int radius=compact?Height/2:Math.Min(Height/2,16);
            Rectangle windowRect=new Rectangle(0,0,Width-1,Height-1);
            using(var shape=RoundedTrayMenu.Shape(windowRect,radius)){
                using(var brush=new SolidBrush(p.Surface))e.Graphics.FillPath(brush,shape);
                using(var pen=new Pen(p.Line,1.2f))e.Graphics.DrawPath(pen,shape);
            }
            if(!compact){
                using(var pen=new Pen(p.Line,1f))e.Graphics.DrawLine(pen,S(14),S(46),Width-S(14),S(46));
                return;
            }
            var action=CompactActionBounds;
            if(StopGlyph){
                using(var stopShape=RoundedTrayMenu.Shape(action,4)){
                    Color c1=recordingState==CaptureState.Paused?p.Muted:p.Accent;
                    Color c2=recordingState==CaptureState.Paused?p.Muted:Color.FromArgb(Math.Min(255,p.Accent.R+15),Math.Min(255,p.Accent.G+50),Math.Min(255,p.Accent.B+45));
                    using(var brush=new System.Drawing.Drawing2D.LinearGradientBrush(action,c1,c2,135f))e.Graphics.FillPath(brush,stopShape);
                }
            }else{
                using(var brush=new TextureBrush(logoDisplay,System.Drawing.Drawing2D.WrapMode.Clamp)){
                    brush.TranslateTransform(action.Left,action.Top);e.Graphics.FillEllipse(brush,action);
                }
            }
            if(active&&Width>S(110))using(var font=new Font(Font.FontFamily,12*percent/100f,FontStyle.Bold)){
                string text=preparing||recordingState==CaptureState.Starting?"准备中…":recordingState==CaptureState.Stopping?"保存中…":timeText;
                TextRenderer.DrawText(e.Graphics,text,font,new Rectangle(S(48),0,Width-S(54),Height),recordingState==CaptureState.Paused?p.Muted:p.Text,TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter|TextFormatFlags.SingleLine);
            }
        }
        protected override void OnFormClosing(FormClosingEventArgs e){if(e.CloseReason==CloseReason.UserClosing){e.Cancel=true;HideFloating();}base.OnFormClosing(e);}
        protected override void Dispose(bool disposing){if(disposing){if(logoDisplay!=null)logoDisplay.Dispose();logo.Dispose();animation.Dispose();menu.Dispose();foreach(Control control in Controls)if(control.Font!=Font)control.Font.Dispose();}base.Dispose(disposing);}
    }
    internal sealed class FloatingMenuRenderer:ToolStripProfessionalRenderer {
        readonly Palette palette;internal FloatingMenuRenderer(Palette value){palette=value;RoundedEdges=false;}
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e){e.Graphics.Clear(palette.Surface);}
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e){e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;using(var path=RoundedTrayMenu.Shape(new Rectangle(0,0,e.ToolStrip.Width-1,e.ToolStrip.Height-1),12))using(var pen=new Pen(palette.Line))e.Graphics.DrawPath(pen,path);}
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e){if(!e.Item.Selected)return;e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;using(var path=RoundedTrayMenu.Shape(new Rectangle(0,2,e.Item.Width-1,e.Item.Height-4),8))using(var brush=new SolidBrush(palette.Selection))e.Graphics.FillPath(brush,path);}
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e){e.ArrowColor=palette.Text;base.OnRenderArrow(e);}
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e){using(var pen=new Pen(palette.Line))e.Graphics.DrawLine(pen,8,e.Item.Height/2,e.Item.Width-8,e.Item.Height/2);}
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e){TextRenderer.DrawText(e.Graphics,e.Text,e.TextFont,new Rectangle(12,0,e.Item.Width-24,e.Item.Height),e.Item.Enabled?e.Item.ForeColor:palette.Muted,TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine);}
    }
}
#endif
