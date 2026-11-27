#if RECORDING
using System;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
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
        readonly Timer animation=new Timer{Interval=10},hoverTimer=new Timer{Interval=10};
        readonly Stopwatch tween=new Stopwatch(),hoverTween=new Stopwatch();
        readonly OwnedIconFont iconFont=new OwnedIconFont();
        readonly RoundedTrayMenu menu=new RoundedTrayMenu();
        readonly ToolStripMenuItem modeItem,pauseItem,stopItem,sizeItem;
        readonly float dpiScale;Palette palette;Font capsuleFont;
        bool compact=true,active,preparing,invoking,pressed,moved,pressedAction,hovering,hoverAction;
        float hoverRatio,hoverFrom,hoverTarget;
        int percent=100;Point dragStart,windowStart;long pressedAt;
        Size fromSize,targetSize;CaptureState recordingState;string timeText="00:00:00",lastStateLabel="就绪",lastTimeDrawn="00:00:00";
        bool lastDrawnPreparing,lastDrawnActive,lastDrawnStart,lastDrawnPause,lastDrawnStop;CaptureState lastDrawnState;
        internal ContextMenuStrip Actions {get{return menu;}}
        internal bool Compact {get{return compact;}}
        internal int SizePercent {get{return percent;}}
        internal bool Animating {get{return animation.Enabled;}}
        internal bool Capsule {get{return compact&&active;}}
        bool StopGlyph {get{return active&&recordingState!=CaptureState.Starting&&recordingState!=CaptureState.Stopping&&!preparing;}}
        internal Rectangle CompactActionBounds {get{int diameter=S(StopGlyph?16:36);return new Rectangle(S(30)-diameter/2,(Height-diameter)/2,diameter,diameter);}}
        internal bool HitCompactAction(Point point){
            var bounds=CompactActionBounds;if(StopGlyph){bounds.Inflate(S(14),S(14));return bounds.Contains(point);}if(!bounds.Contains(point))return false;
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
            state=new Label{Text="就绪",TextAlign=ContentAlignment.MiddleCenter,Margin=Padding.Empty};
            clock=new Label{Text=timeText,TextAlign=ContentAlignment.MiddleLeft,Margin=Padding.Empty};
            main=UI.Button("主窗",(s,e)=>restore());collapse=UI.Button("收起",(s,e)=>SetPresentation(true));
            close=UI.Button("",(s,e)=>HideFloating());close.Icon=Icons.Clear;close.AccessibleName="关闭悬浮窗";
            main.Ghost=true;collapse.Ghost=true;close.Ghost=true;close.Danger=true;
            StartButton=UI.Button("开始",async(s,e)=>await ActivateCompact(),122,true);StartButton.Icon=Icons.Record;
            PauseButton=UI.Button("暂停",(s,e)=>pause());PauseButton.Icon=Icons.Pause;
            StopButton=UI.Button("结束",async(s,e)=>await InvokeStop());StopButton.Icon=Icons.Stop;StopButton.Danger=true;
            foreach(Control control in new Control[]{state,clock,main,collapse,close,StartButton,PauseButton,StopButton})Controls.Add(control);
            foreach(Control button in new Control[]{main,collapse,close,StartButton,PauseButton,StopButton})button.MouseUp+=(s,e)=>{if(e.Button==MouseButtons.Right)menu.Show(Cursor.Position);};
            foreach(Control surface in new Control[]{this,state,clock}){
                surface.MouseDown+=(s,e)=>BeginPress((Control)s,e);
                surface.MouseMove+=(s,e)=>MovePress((Control)s,e);
                surface.MouseUp+=async(s,e)=>await EndPress((Control)s,e);
                surface.MouseLeave+=(s,e)=>HandleHoverLeave();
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
            hoverTimer.Tick+=(s,e)=>AnimateHover();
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
            Place(state,31,11,64,26);Place(clock,108,9,130,30);Place(main,244,10,56,28);Place(collapse,306,10,56,28);Place(close,368,10,34,28);
            Place(StartButton,14,59,122,42);Place(PauseButton,146,59,122,42);Place(StopButton,278,59,124,42);
            foreach(Control control in Controls){
                var old=control.Font;
                float sizePt=control==clock?15.5f:control==state?8.5f:(control==main||control==collapse||control==close)?9f:9.5f;
                FontStyle style=(control==clock||control==state)?FontStyle.Bold:FontStyle.Regular;
                control.Font=new Font(Font.FontFamily,sizePt*percent/100f,style);
                if(old!=null&&old!=Font)old.Dispose();
            }
            if(capsuleFont!=null)capsuleFont.Dispose();
            capsuleFont=new Font(Font.FontFamily,11.5f*percent/100f,FontStyle.Bold);
            var scaled=new Bitmap(S(36),S(36));
            using(var graphics=Graphics.FromImage(scaled)){
                graphics.SmoothingMode=SmoothingMode.AntiAlias;
                graphics.InterpolationMode=InterpolationMode.HighQualityBicubic;
                graphics.PixelOffsetMode=PixelOffsetMode.HighQuality;
                graphics.DrawImage(logo,new Rectangle(0,0,scaled.Width,scaled.Height));
            }
            if(logoDisplay!=null)logoDisplay.Dispose();logoDisplay=scaled;
        }
        void ResizePresentation(bool animate){
            Size wanted=compact?new Size(S(active?204:60),S(60)):new Size(S(416),S(116));
            if(targetSize==wanted&&(animation.Enabled||ClientSize==wanted))return;
            targetSize=wanted;
            hoverTimer.Stop();hovering=false;hoverRatio=0f;hoverTarget=0f;
            foreach(Control child in Controls)child.Visible=false;
            if(!animate||!Visible||!NavigationEffects.Enabled){animation.Stop();ClientSize=wanted;FinishPresentation();return;}
            fromSize=ClientSize;tween.Restart();animation.Start();Invalidate();
        }
        void AnimateFrame(){
            double t=Math.Min(1,tween.Elapsed.TotalMilliseconds/200),ease=1-Math.Pow(1-t,3);
            ClientSize=new Size((int)Math.Round(fromSize.Width+(targetSize.Width-fromSize.Width)*ease),(int)Math.Round(fromSize.Height+(targetSize.Height-fromSize.Height)*ease));
            KeepOnScreen();Invalidate();if(t>=1){animation.Stop();FinishPresentation();}
        }
        void FinishPresentation(){foreach(Control child in Controls)child.Visible=!compact;KeepOnScreen();Invalidate();}
        void StartHover(bool nextHover,bool nextAction){
            if(!compact||animation.Enabled||pressed){hoverTimer.Stop();hovering=false;hoverRatio=0f;return;}
            bool redrawAction=hoverAction!=nextAction;
            hovering=nextHover;hoverAction=nextAction;
            float goal=nextHover?1f:0f;
            if(!Visible||!NavigationEffects.Enabled){hoverTimer.Stop();hoverRatio=goal;hoverTarget=goal;Invalidate();return;}
            if(Math.Abs(hoverTarget-goal)<0.01f&&hoverTimer.Enabled){if(redrawAction)Invalidate();return;}
            hoverFrom=hoverRatio;hoverTarget=goal;hoverTween.Restart();hoverTimer.Start();
            if(redrawAction)Invalidate();
        }
        void AnimateHover(){
            float t=ModernUI.CubicOut(hoverTween.Elapsed.TotalMilliseconds,130.0);
            hoverRatio=hoverFrom+(hoverTarget-hoverFrom)*t;
            if(t>=1f){hoverRatio=hoverTarget;hoverTimer.Stop();}
            Invalidate();
        }
        void HandleHoverLeave(){
            if(IsDisposed||!IsHandleCreated)return;
            Point local=PointToClient(Cursor.Position);
            if(ClientRectangle.Contains(local))return;
            StartHover(false,false);
        }
        internal async Task ActivateCompact(){
            if(invoking||preparing||recordingState==CaptureState.Starting||recordingState==CaptureState.Stopping)return;
            if(active){await InvokeStop();return;}if(!StartButton.Enabled)return;
            invoking=true;try{await startRecording();}finally{invoking=false;Invalidate();}
        }
        async Task InvokeStop(){if(invoking||!StopButton.Enabled)return;invoking=true;try{await stopRecording();}finally{invoking=false;Invalidate();}}
        void BeginPress(Control surface,MouseEventArgs e){
            if(e.Button!=MouseButtons.Left||animation.Enabled)return;
            hoverTimer.Stop();hoverRatio=0f;hovering=false;
            pressed=true;moved=false;pressedAction=HitCompactAction(PointToClient(surface.PointToScreen(e.Location)));
            dragStart=Cursor.Position;windowStart=Location;pressedAt=Stopwatch.GetTimestamp();surface.Capture=true;Invalidate();
        }
        void MovePress(Control surface,MouseEventArgs e){
            if(!pressed){
                if(compact&&!animation.Enabled){
                    Point local=PointToClient(surface.PointToScreen(e.Location));
                    StartHover(ClientRectangle.Contains(local),HitCompactAction(local));
                }
                return;
            }
            var point=Cursor.Position;int dx=point.X-dragStart.X,dy=point.Y-dragStart.Y;
            if(Math.Abs(dx)+Math.Abs(dy)>4)moved=true;
            if(!moved)return;
            Cursor=Cursors.SizeAll;Location=new Point(windowStart.X+dx,windowStart.Y+dy);KeepOnScreen();
        }
        async Task EndPress(Control surface,MouseEventArgs e){
            if(e.Button==MouseButtons.Right){surface.Capture=false;pressed=false;menu.Show(Cursor.Position);return;}
            if(e.Button!=MouseButtons.Left||!pressed)return;
            bool tap=!moved&&(Stopwatch.GetTimestamp()-pressedAt)*1000.0/Stopwatch.Frequency<300;
            bool releaseAction=HitCompactAction(PointToClient(surface.PointToScreen(e.Location)));
            pressed=false;surface.Capture=false;Cursor=Cursors.Hand;KeepOnScreen();Invalidate();
            if(tap&&compact&&!animation.Enabled&&pressedAction==releaseAction){if(releaseAction)await ActivateCompact();else if(!active)SetPresentation(false);}
        }
        void HideFloating(){hoverTimer.Stop();animation.Stop();menu.Close();Hide();if(hidden!=null)hidden();}
        internal void ShowFloating(){KeepOnScreen();Show();}
        void KeepOnScreen(){var area=Screen.FromPoint(new Point(Left+Width/2,Top+Height/2)).WorkingArea;Location=new Point(Math.Max(area.Left,Math.Min(Left,area.Right-Width)),Math.Max(area.Top,Math.Min(Top,area.Bottom-Height)));}
        internal void Style(Palette value){if(palette==value)return;palette=value;value.Apply(this);UpdateColors();StyleMenu(menu);Invalidate();}
        Color StatusColor(Palette p){
            if(recordingState==CaptureState.Recording||recordingState==CaptureState.Failed)return Color.FromArgb(228,62,82);
            if(recordingState==CaptureState.Paused)return Color.FromArgb(217,119,6);
            if(preparing||recordingState==CaptureState.Starting||recordingState==CaptureState.Stopping)return p.Accent;
            return p.Muted;
        }
        void UpdateColors(){
            var p=palette??Palette.Find("浅樱粉");
            bool isDark=p.Background.GetBrightness()<0.4f;
            BackColor=p.Surface;
            state.BackColor=Color.Transparent;
            clock.BackColor=Color.Transparent;
            clock.ForeColor=p.Text;
            if(recordingState==CaptureState.Recording||recordingState==CaptureState.Failed)state.ForeColor=isDark?Color.FromArgb(255,123,114):Color.FromArgb(207,34,46);
            else if(recordingState==CaptureState.Paused)state.ForeColor=isDark?Color.FromArgb(245,158,11):Color.FromArgb(180,83,9);
            else if(preparing||recordingState==CaptureState.Starting||recordingState==CaptureState.Stopping)state.ForeColor=p.Accent;
            else state.ForeColor=p.Muted;
        }
        void StyleMenu(RoundedTrayMenu target){target.ApplyTheme(palette??Palette.Find("浅樱粉"));}
        internal void UpdateState(CaptureState value,TimeSpan elapsed,bool start,bool pause,bool stop,bool isPreparing){
            recordingState=value;preparing=isPreparing;
            bool wasActive=active;active=preparing||value==CaptureState.Starting||value==CaptureState.Recording||value==CaptureState.Paused||value==CaptureState.Stopping;
            timeText=((int)elapsed.TotalHours).ToString("D2")+elapsed.ToString(@"\:mm\:ss");
            string statusText=preparing||value==CaptureState.Starting?"准备中":value==CaptureState.Recording?"录制中":value==CaptureState.Paused?"已暂停":value==CaptureState.Stopping?"保存中":value==CaptureState.Failed?"录制失败":"就绪";
            if(value==lastDrawnState&&isPreparing==lastDrawnPreparing&&active==lastDrawnActive&&start==lastDrawnStart&&pause==lastDrawnPause&&stop==lastDrawnStop&&timeText==lastTimeDrawn&&statusText==lastStateLabel)return;
            lastDrawnState=value;lastDrawnPreparing=isPreparing;lastDrawnActive=active;lastDrawnStart=start;lastDrawnPause=pause;lastDrawnStop=stop;lastTimeDrawn=timeText;lastStateLabel=statusText;
            clock.Text=timeText;state.Text=statusText;
            StartButton.Enabled=start;PauseButton.Enabled=pause;StopButton.Enabled=stop;PauseButton.Text=value==CaptureState.Paused?"继续":"暂停";
            UpdateColors();
            if(wasActive!=active)ResizePresentation(true);UpdateAccessibility();Invalidate();
        }
        void UpdateAccessibility(){string text=compact?(active?state.Text+" "+timeText+"；点内侧按钮结束并保存，点外圈或时间展开面板":"点中心 Logo 开始录制，点外圈展开面板"):"录屏悬浮面板";AccessibleName=text;}
        static GraphicsPath CreateShapePath(RectangleF bounds,float radius,bool circle){
            var path=new GraphicsPath();
            if(circle||bounds.Width<=bounds.Height+1f&&radius>=bounds.Width/2f-0.5f){path.AddEllipse(bounds);return path;}
            float d=Math.Max(2f,Math.Min(radius*2f,Math.Min(bounds.Width,bounds.Height)));
            path.AddArc(bounds.X,bounds.Y,d,d,180,90);
            path.AddArc(bounds.Right-d,bounds.Y,d,d,270,90);
            path.AddArc(bounds.Right-d,bounds.Bottom-d,d,d,0,90);
            path.AddArc(bounds.X,bounds.Bottom-d,d,d,90,90);
            path.CloseFigure();
            return path;
        }
        protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);if(excludeCapture)SetWindowDisplayAffinity(Handle,0x11);}
        protected override void OnVisibleChanged(EventArgs e){base.OnVisibleChanged(e);if(!Visible){hoverTimer.Stop();animation.Stop();}}
        protected override void OnResize(EventArgs e){
            base.OnResize(e);if(Width<24||Height<24)return;
            bool isCircle=compact&&!active&&Math.Abs(Width-Height)<=2;
            float radius=compact?Height/2f:Math.Min(Height/2f,S(16));
            using(var shape=CreateShapePath(new RectangleF(0,0,Width,Height),radius,isCircle)){
                var old=Region;Region=new Region(shape);if(old!=null)old.Dispose();
            }
        }
        protected override void OnPaint(PaintEventArgs e){
            var p=palette??Palette.Find("浅樱粉");
            bool isDark=p.Background.GetBrightness()<0.4f;
            e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            e.Graphics.PixelOffsetMode=PixelOffsetMode.HighQuality;
            bool isCircle=compact&&!active&&Math.Abs(Width-Height)<=2;
            float outerRadius=compact?Height/2f:Math.Min(Height/2f,S(16));
            Color baseBorder=ModernUI.ColorLerp(p.Line,isDark?Color.White:p.Text,isDark?0.15f:0.08f);
            Color dotCol=StatusColor(p);
            Color borderColor=baseBorder;
            if(compact&&active)borderColor=ModernUI.ColorLerp(baseBorder,dotCol,0.22f+((!hoverAction&&hovering)?hoverRatio*0.35f:0f));
            else if(compact&&!hoverAction&&hoverRatio>0.01f)borderColor=ModernUI.ColorLerp(baseBorder,p.Accent,0.52f*hoverRatio);
            e.Graphics.Clear(borderColor);

            float inset=1.25f;
            RectangleF inner=new RectangleF(inset,inset,Width-inset*2f,Height-inset*2f);
            float innerRadius=Math.Max(2f,outerRadius-inset);
            using(var innerPath=CreateShapePath(inner,innerRadius,isCircle)){
                if(compact){
                    Color topCol=p.Surface,bottomCol=ModernUI.ColorLerp(p.Surface,p.ChromeSurface,isDark?0.36f:0.55f);
                    using(var bgBrush=new LinearGradientBrush(inner,topCol,bottomCol,90f))e.Graphics.FillPath(bgBrush,innerPath);
                    if(!active&&!hoverAction&&hoverRatio>0.01f)using(var glowBrush=new SolidBrush(Color.FromArgb((int)(24*hoverRatio),p.Accent)))e.Graphics.FillPath(glowBrush,innerPath);
                }else{
                    using(var bgBrush=new SolidBrush(p.Surface))e.Graphics.FillPath(bgBrush,innerPath);
                }
                RectangleF rim=new RectangleF(2.1f,2.1f,Width-4.2f,Height-4.2f);
                using(var rimPath=CreateShapePath(rim,Math.Max(1.5f,innerRadius-0.9f),isCircle))
                using(var rimPen=new Pen(Color.FromArgb(isDark?20:120,Color.White),1f))e.Graphics.DrawPath(rimPen,rimPath);
            }

            if(!compact){
                Color divCol=Color.FromArgb(125,p.Line);
                using(var pen=new Pen(divCol,1f))e.Graphics.DrawLine(pen,S(14),S(48),Width-S(14),S(48));
                Rectangle pill=new Rectangle(S(14),S(11),S(86),S(26));
                bool activeDot=recordingState==CaptureState.Recording||recordingState==CaptureState.Paused||preparing||recordingState==CaptureState.Starting||recordingState==CaptureState.Stopping;
                Color pillBg=activeDot?Color.FromArgb(isDark?44:24,dotCol):p.ChromeSurface;
                Color pillBorder=activeDot?Color.FromArgb(isDark?95:70,dotCol):p.Line;
                using(var pillPath=RoundedTrayMenu.Shape(pill,S(13))){
                    using(var br=new SolidBrush(pillBg))e.Graphics.FillPath(br,pillPath);
                    using(var pen=new Pen(pillBorder,1f))e.Graphics.DrawPath(pen,pillPath);
                }
                int ds=Math.Max(5,S(6));
                Rectangle dotRect=new Rectangle(pill.X+S(9),pill.Y+(pill.Height-ds)/2,ds,ds);
                if(recordingState==CaptureState.Recording){
                    int halo=Math.Max(ds+4,S(10));
                    using(var hb=new SolidBrush(Color.FromArgb(55,dotCol)))e.Graphics.FillEllipse(hb,dotRect.X-(halo-ds)/2,dotRect.Y-(halo-ds)/2,halo,halo);
                }
                using(var db=new SolidBrush(dotCol))e.Graphics.FillEllipse(db,dotRect);
                return;
            }

            var action=CompactActionBounds;
            if(StopGlyph){
                Color stopCol=recordingState==CaptureState.Paused?Color.FromArgb(217,119,6):Color.FromArgb(228,62,82);
                int wellSize=S(36);
                Rectangle wellRect=new Rectangle(S(30)-wellSize/2,(Height-wellSize)/2,wellSize,wellSize);
                float actGlow=hoverAction?hoverRatio:0f;
                int wellAlpha=(isDark?38:24)+(int)(32*actGlow)+(pressed&&pressedAction?24:0);
                using(var wb=new SolidBrush(Color.FromArgb(wellAlpha,stopCol)))e.Graphics.FillEllipse(wb,wellRect);
                using(var wp=new Pen(Color.FromArgb((isDark?105:75)+(int)(70*actGlow),stopCol),1f))e.Graphics.DrawEllipse(wp,wellRect);
                using(var stopShape=RoundedTrayMenu.Shape(action,Math.Max(3,S(4)))){
                    Color c1=stopCol;
                    Color c2=recordingState==CaptureState.Paused?Color.FromArgb(245,158,11):ModernUI.ColorLerp(stopCol,p.Accent,0.65f);
                    if(pressed&&pressedAction){c1=ModernUI.ColorLerp(c1,Color.Black,0.16f);c2=ModernUI.ColorLerp(c2,Color.Black,0.16f);}
                    using(var brush=new LinearGradientBrush(action,c1,c2,135f))e.Graphics.FillPath(brush,stopShape);
                }
            }else if(!active){
                float actGlow=hoverAction?hoverRatio:0f;
                if(actGlow>0.01f){
                    Rectangle halo=action;halo.Inflate(S(4),S(4));
                    using(var hb=new SolidBrush(Color.FromArgb((int)(46*actGlow),p.Accent)))e.Graphics.FillEllipse(hb,halo);
                }
                using(var clip=new GraphicsPath()){
                    clip.AddEllipse(action);
                    var gState=e.Graphics.Save();
                    e.Graphics.SetClip(clip,CombineMode.Intersect);
                    e.Graphics.DrawImage(logoDisplay,action);
                    e.Graphics.Restore(gState);
                }
                Color logoRim=ModernUI.ColorLerp(Color.FromArgb(isDark?95:70,p.Line),p.Accent,0.18f+0.78f*actGlow);
                using(var lp=new Pen(logoRim,1.2f+0.4f*actGlow))e.Graphics.DrawEllipse(lp,action);
                int badge=Math.Max(6,S(8)),knockout=badge+Math.Max(2,S(3));
                int bx=action.Right-S(6),by=action.Bottom-S(6);
                using(var kb=new SolidBrush(p.Surface))e.Graphics.FillEllipse(kb,bx-knockout/2,by-knockout/2,knockout,knockout);
                Color badgeCol=ModernUI.ColorLerp(p.Accent,Color.FromArgb(228,62,82),actGlow*0.4f);
                using(var bb=new SolidBrush(badgeCol))e.Graphics.FillEllipse(bb,bx-badge/2,by-badge/2,badge,badge);
            }else{
                int waitD=S(14);Rectangle waitRect=new Rectangle(S(30)-waitD/2,(Height-waitD)/2,waitD,waitD);
                using(var wb=new SolidBrush(Color.FromArgb(140,p.Accent)))e.Graphics.FillEllipse(wb,waitRect);
            }
            if(active&&Width>S(120)){
                using(var div=new Pen(Color.FromArgb(115,p.Line),1f))e.Graphics.DrawLine(div,S(55),S(15),S(55),Height-S(15));
                int ds=Math.Max(6,S(7));
                Rectangle sdot=new Rectangle(S(65),Height/2-ds/2,ds,ds);
                if(recordingState==CaptureState.Recording){
                    int halo=Math.Max(ds+4,S(13));
                    using(var hb=new SolidBrush(Color.FromArgb(50,dotCol)))e.Graphics.FillEllipse(hb,sdot.X-(halo-ds)/2,sdot.Y-(halo-ds)/2,halo,halo);
                }
                using(var db=new SolidBrush(dotCol))e.Graphics.FillEllipse(db,sdot);
                string text=preparing||recordingState==CaptureState.Starting?"准备中…":recordingState==CaptureState.Stopping?"保存中…":timeText;
                Color textCol=recordingState==CaptureState.Paused?p.Muted:p.Text;
                Rectangle textRect=new Rectangle(S(76),0,Width-S(102),Height);
                TextRenderer.DrawText(e.Graphics,text,capsuleFont??Font,textRect,textCol,TextFormatFlags.NoPadding|TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix);
                Color chevCol=ModernUI.ColorLerp(Color.FromArgb(120,p.Muted),p.Accent,(!hoverAction&&hovering)?hoverRatio:0f);
                TextRenderer.DrawText(e.Graphics,Icons.ChevronRight,iconFont.Get(9f*percent/100f),new Rectangle(Width-S(25),0,S(16),Height),chevCol,TextFormatFlags.NoPadding|TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter|TextFormatFlags.SingleLine);
            }
        }
        protected override void OnFormClosing(FormClosingEventArgs e){if(e.CloseReason==CloseReason.UserClosing){e.Cancel=true;HideFloating();}base.OnFormClosing(e);}
        protected override void Dispose(bool disposing){
            if(disposing){
                if(logoDisplay!=null)logoDisplay.Dispose();
                if(capsuleFont!=null)capsuleFont.Dispose();
                logo.Dispose();animation.Dispose();hoverTimer.Dispose();iconFont.Dispose();menu.Dispose();
                foreach(Control control in Controls)if(control.Font!=Font)control.Font.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
#endif
