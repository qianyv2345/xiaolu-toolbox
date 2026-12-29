using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace Xiaolu.Desktop {
    internal sealed class ChromePanel:Panel {
        internal bool RightDivider;
        internal ChromePanel(){DoubleBuffered=true;ResizeRedraw=true;}
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);
            if(!RightDivider||Width<4||Height<4)return;
            var p=Tag as Palette??Palette.Find("浅樱粉");
            using(var pen=new Pen(Color.FromArgb(145,p.Line),1f))e.Graphics.DrawLine(pen,Width-1,0,Width-1,Height);
        }
    }
    internal sealed class Palette {
        internal string Name;internal Color Background,Surface,Text,Muted,Line,Accent,Selection;
        internal Palette(string name,string background,string surface,string text,string muted,string line,string accent,string selection){Name=name;Background=C(background);Surface=C(surface);Text=C(text);Muted=C(muted);Line=C(line);Accent=C(accent);Selection=C(selection);}
        static Color C(string hex){return ColorTranslator.FromHtml(hex);}
        internal Color IllustrationAccent {
            get { return Background.GetBrightness() < .4f ? C("#84CDBB") :
                (Accent.G > Accent.B ? C("#788AC7") : C("#549D9B")); }
        }
        internal Color SecondaryText { get { return ModernUI.ColorLerp(Muted,Text,0.30f); } }
        internal Color AccentText { get { return ModernUI.ColorLerp(Accent, Text, 0.44f); } }
        // Labels, icons, focus rings and checks on a solid accent surface.
        internal Color OnAccent { get { return Color.White; } }
        // Keep subtitles readable over footage while retaining the selected theme accent.
        internal static Palette ScriptWindow(Palette theme) {
            var source = theme ?? Find("浅樱粉");
            var surface = C("#242936");
            return new Palette(source.Name, "#191D26", ColorTranslator.ToHtml(surface),
                "#F4F6FA", "#AAB5C9", "#3B4456", ColorTranslator.ToHtml(source.Accent),
                ColorTranslator.ToHtml(ModernUI.ColorLerp(surface, source.Accent, .21f)));
        }
        internal Color ChromeSurface{get{return ModernUI.ColorLerp(Background,Surface,0.52f);}}
        internal Color SubtleRow{get{return ModernUI.ColorLerp(Surface,Background,0.36f);}}
        internal Color HeaderRow{get{return ModernUI.ColorLerp(Surface,Background,0.58f);}}
        internal static readonly Palette[] All={
            new Palette("曜石黑","#17191E","#22252C","#EEEEF3","#A3A9B6","#383D48","#879DF5","#394362"),
            new Palette("纯净白","#F4F5F8","#FFFFFF","#252A35","#778091","#DDE1E9","#5E76D6","#E5EBFF"),
            new Palette("雾霭蓝","#EDF3FA","#FCFDFF","#24354E","#72839B","#CCD9EB","#5C87C6","#DEEAFB"),
            new Palette("浅樱粉","#F6EDF2","#FFFFFF","#3E222D","#916575","#E5D3DB","#FC6C85","#FFE6EE"),
            new Palette("浅薄荷","#EFF8F3","#FCFFFD","#2B493B","#7B9587","#CFE4D6","#3DA574","#DCEFE3")};
        internal static Palette Find(string name){foreach(var p in All)if(p.Name==name)return p;return All[3];}
        internal void Apply(Control root){Apply(root,Background);}
        void Apply(Control root,Color surface){
            Color nextSurface=root is RoundCardPanel?Surface:surface;
            root.BackColor=root is TextBoxBase||root is ComboBox||root is DataGridView?Surface:nextSurface;root.ForeColor=Text;
            var chrome=root as ChromePanel;if(chrome!=null){chrome.Tag=this;chrome.Invalidate();}
            var check=root as SoftCheckBox;if(check!=null){check.Palette=this;check.Invalidate();}
            var progress=root as SoftProgressBar;if(progress!=null){progress.Palette=this;progress.Invalidate();}
            var button=root as SoftButton;if(button!=null){button.ResetAnimation();button.Palette=this;button.Invalidate();var menu=button.ContextMenuStrip as RoundedTrayMenu;if(menu!=null)menu.ApplyTheme(this);}
            var card=root as RoundCardPanel;if(card!=null){card.Palette=this;card.Invalidate();}
            var badge=root as StatusBadge;if(badge!=null){badge.Palette=this;badge.Invalidate();}
            var split=root as SplitToolbarPanel;if(split!=null){split.Palette=this;split.Invalidate();}
            var frame=root as RoundedInputFrame;if(frame!=null){frame.Palette=this;frame.Invalidate();}
            var textArea=root as RoundedTextArea;if(textArea!=null)textArea.ApplyPalette(this);
            var combo=root as ComboBox;if(combo!=null){combo.Tag=this;var rounded=combo as SoftComboBox;if(rounded!=null)rounded.Palette=this;combo.Invalidate();}
            var grid=root as DataGridView;if(grid!=null){grid.Tag=this;grid.CellBorderStyle=DataGridViewCellBorderStyle.None;grid.AdvancedCellBorderStyle.All=DataGridViewAdvancedCellBorderStyle.None;grid.AdvancedColumnHeadersBorderStyle.All=DataGridViewAdvancedCellBorderStyle.None;grid.BackgroundColor=Surface;grid.GridColor=Surface;grid.DefaultCellStyle.BackColor=Surface;grid.DefaultCellStyle.ForeColor=Text;grid.DefaultCellStyle.SelectionBackColor=Selection;grid.DefaultCellStyle.SelectionForeColor=Text;grid.AlternatingRowsDefaultCellStyle.BackColor=SubtleRow;grid.ColumnHeadersDefaultCellStyle.BackColor=HeaderRow;grid.ColumnHeadersDefaultCellStyle.ForeColor=Muted;grid.EnableHeadersVisualStyles=false;}
            foreach(Control child in root.Controls)Apply(child,nextSurface);
        }
    }
    internal sealed class SoftButton:Button {
        internal Palette Palette;internal bool Navigation,Ghost,Danger,ExternalIndicator;internal string Icon;
        internal float SelectionProgress=-1;readonly OwnedIconFont iconFont=new OwnedIconFont();
        bool primary;
        internal bool Primary {
            get { return primary; }
            set {
                if (primary == value) return;
                primary = value;
                Invalidate();
            }
        }
        bool active,pressed,hoverActive,pressActive,selActive;
        float hoverRatio=0f,targetHover=0f,hoverFrom=0f,pressRatio=0f,pressFrom=0f,targetPress=0f,selRatio=0f,selFrom=0f,targetSel=0f;
        Timer animTimer;System.Diagnostics.Stopwatch hoverWatch,pressWatch,selWatch;
        internal bool Active {
            get{return active;}
            set{
                if(active==value)return;
                active=value;
                if(Navigation&&!ExternalIndicator)StartSelection(value?1f:0f);
                else Invalidate();
            }
        }
        public SoftButton(){FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;Height=38;Width=120;Cursor=Cursors.Hand;SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);}
        void EnsureTimer(){
            if(animTimer!=null)return;
            animTimer=new Timer{Interval=10};
            animTimer.Tick+=(s,e)=>TickAnimations();
        }
        void TickAnimations(){
            if(hoverActive){
                float eased=ModernUI.CubicOut(hoverWatch.Elapsed.TotalMilliseconds,160);
                hoverRatio=hoverFrom+(targetHover-hoverFrom)*eased;
                if(eased>=1f){hoverRatio=targetHover;hoverActive=false;}
            }
            if(pressActive){
                float eased=ModernUI.CubicOut(pressWatch.Elapsed.TotalMilliseconds,100);
                pressRatio=pressFrom+(targetPress-pressFrom)*eased;
                if(eased>=1f){pressRatio=targetPress;pressActive=false;}
            }
            if(selActive){
                float eased=ModernUI.CubicOut(selWatch.Elapsed.TotalMilliseconds,180);
                selRatio=selFrom+(targetSel-selFrom)*eased;
                SelectionProgress=selRatio;
                if(eased>=1f){selRatio=targetSel;SelectionProgress=targetSel;selActive=false;}
            }
            if(!hoverActive&&!pressActive&&!selActive)animTimer.Stop();
            Invalidate();
        }
        void StartSelection(float target){
            targetSel=target;
            if(!NavigationEffects.Enabled||!Visible||!IsHandleCreated){
                selRatio=selFrom=SelectionProgress=target;selActive=false;Invalidate();return;
            }
            float cur=SelectionProgress>=0?SelectionProgress:(active?0f:1f);
            if(Math.Abs(cur-target)<0.001f){SelectionProgress=target;selActive=false;Invalidate();return;}
            selFrom=cur;selRatio=cur;selActive=true;
            if(selWatch==null)selWatch=new System.Diagnostics.Stopwatch();
            selWatch.Restart();EnsureTimer();if(!animTimer.Enabled)animTimer.Start();
        }
        void UpdateHover(bool enter){
            targetHover=enter?1f:0f;
            if(!NavigationEffects.Enabled){
                hoverRatio=hoverFrom=targetHover;hoverActive=false;Invalidate();return;
            }
            if(Math.Abs(hoverRatio-targetHover)<0.001f)return;
            hoverFrom=hoverRatio;hoverActive=true;
            if(hoverWatch==null)hoverWatch=new System.Diagnostics.Stopwatch();
            hoverWatch.Restart();EnsureTimer();if(!animTimer.Enabled)animTimer.Start();
        }
        void UpdatePress(bool down){
            pressed=down;targetPress=down?1f:0f;
            if(down||!NavigationEffects.Enabled){
                pressRatio=pressFrom=targetPress;pressActive=false;Invalidate();return;
            }
            if(Math.Abs(pressRatio-targetPress)<0.001f){pressActive=false;Invalidate();return;}
            pressFrom=pressRatio;pressActive=true;
            if(pressWatch==null)pressWatch=new System.Diagnostics.Stopwatch();
            pressWatch.Restart();EnsureTimer();if(!animTimer.Enabled)animTimer.Start();
        }
        protected override void OnEnabledChanged(EventArgs e) {
            base.OnEnabledChanged(e);
            if (!Enabled) ResetAnimation();
            Invalidate();
        }
        internal void ResetAnimation() {
            if (animTimer != null) animTimer.Stop();
            hoverActive = pressActive = selActive = pressed = false;
            hoverRatio = hoverFrom = targetHover = 0;
            pressRatio = pressFrom = targetPress = 0;
            if (Navigation && !ExternalIndicator) selRatio = selFrom = targetSel = SelectionProgress = Active ? 1f : 0f;
        }
        protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);if(Enabled)UpdateHover(true);}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);UpdatePress(false);UpdateHover(false);}
        protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);if(e.Button==MouseButtons.Left)UpdatePress(true);}
        protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);UpdatePress(false);}
        protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
        protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
        protected override void OnChangeUICues(UICuesEventArgs e){base.OnChangeUICues(e);Invalidate();}
        protected override void Dispose(bool disposing){if(disposing){if(animTimer!=null)animTimer.Dispose();iconFont.Dispose();}base.Dispose(disposing);}
        protected override void OnVisibleChanged(EventArgs e){base.OnVisibleChanged(e);if(!Visible)ResetAnimation();}
        static Color Shift(Color c,int delta){return Color.FromArgb(c.A,Math.Max(0,Math.Min(255,c.R+delta)),Math.Max(0,Math.Min(255,c.G+delta)),Math.Max(0,Math.Min(255,c.B+delta)));}
        protected override void OnPaint(PaintEventArgs e){
            float selection=SelectionProgress>=0?SelectionProgress:(Active?1f:0f);
            float scale=UI.ScaleFor(this);
            var p=Palette??Xiaolu.Desktop.Palette.Find("纯净白");e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;e.Graphics.Clear(Parent==null?p.Background:Parent.BackColor);
            Rectangle rect=new Rectangle(0,0,Width-1,Height-1);if(rect.Width<2||rect.Height<2)return;
            int radius=Math.Max(4,(int)Math.Round((Navigation?10:8)*scale));
            Color parentBg=Parent==null?p.Background:Parent.BackColor;
            using(var path=RoundedTrayMenu.Shape(rect,radius)){
                if(Primary&&!Enabled){
                    using(var brush=new SolidBrush(ModernUI.ColorLerp(p.Selection,p.Line,0.35f)))e.Graphics.FillPath(brush,path);
                    using(var pen=new Pen(p.Line,1f))e.Graphics.DrawPath(pen,path);
                }else if(Primary){
                    // Shade the surface on hover and press so the light label stays legible.
                    int depth = (int)Math.Round(8 * hoverRatio + 18 * pressRatio);
                    Color c1 = Shift(p.Accent, -26 - depth), c2 = Shift(p.Accent, -14 - depth);
                    using(var brush=new LinearGradientBrush(rect,c1,c2,135f))e.Graphics.FillPath(brush,path);
                    using(var pen=new Pen(Color.FromArgb(65,Shift(p.Accent,-25)),1f))e.Graphics.DrawPath(pen,path);
                }else if(Navigation){
                    Color idle=ModernUI.ColorLerp(parentBg,p.Selection,hoverRatio*0.65f);
                    Color activeTop=p.Selection,activeBottom=Shift(p.Selection,8);
                    Color c1=ModernUI.ColorLerp(idle,activeTop,selection),c2=ModernUI.ColorLerp(idle,activeBottom,selection);
                    if(pressRatio>0.01f){c1=ModernUI.ColorLerp(c1,Shift(c1,-14),pressRatio);c2=ModernUI.ColorLerp(c2,Shift(c2,-14),pressRatio);}
                    using(var brush=new LinearGradientBrush(rect,c1,c2,90f))e.Graphics.FillPath(brush,path);
                    if(selection>0.05f)using(var pen=new Pen(Color.FromArgb((int)(85*selection),p.Accent),1f))e.Graphics.DrawPath(pen,path);
                }else if(Enabled && Active){
                    // Inline toggle state is distinct from both the action button and the navigation rail.
                    Color fill=ModernUI.ColorLerp(p.Selection,p.Accent,.09f*hoverRatio+.09f*pressRatio);
                    using(var brush=new SolidBrush(fill))e.Graphics.FillPath(brush,path);
                    using(var pen=new Pen(ModernUI.ColorLerp(p.Line,p.Accent,.5f+.2f*hoverRatio),1f))
                        e.Graphics.DrawPath(pen,path);
                }else{
                    bool dark=p.Background.GetBrightness()<0.4f;
                    Color baseFill=Ghost?parentBg:p.Surface;
                    Color targetFill=Danger?(dark?Color.FromArgb(78,34,42):Color.FromArgb(255,235,238)):p.Selection;
                    Color fill=ModernUI.ColorLerp(baseFill,targetFill,Ghost?hoverRatio*0.78f:hoverRatio);
                    if(pressRatio>0.01f)fill=ModernUI.ColorLerp(fill,Shift(fill,-16),pressRatio);
                    if(Ghost){
                        if(hoverRatio>0.01f||pressRatio>0.01f){
                            using(var brush=new SolidBrush(fill))e.Graphics.FillPath(brush,path);
                            using(var pen=new Pen(Color.FromArgb((int)(110*Math.Max(hoverRatio,pressRatio)),p.Line),1f))e.Graphics.DrawPath(pen,path);
                        }
                    }else{
                        Color topSheen=ModernUI.ColorLerp(Shift(fill,dark?8:5),fill,hoverRatio);
                        using(var brush=new LinearGradientBrush(rect,topSheen,fill,90f))e.Graphics.FillPath(brush,path);
                        Color edgeColor=!Enabled?p.Line:Danger?ModernUI.ColorLerp(p.Line,Color.FromArgb(215,55,65),0.45f+hoverRatio*0.5f):ModernUI.ColorLerp(p.Line,p.Accent,hoverRatio*0.65f);
                        using(var pen=new Pen(edgeColor,1f))e.Graphics.DrawPath(pen,path);
                    }
                }
            }
            if(Navigation&&!ExternalIndicator&&selection>0.05f){
                int barW=(int)Math.Round(Math.Max(18,Math.Min(Width*0.42f,44*scale))*selection);
                int barH=Math.Max(3,(int)Math.Round(3*scale));
                Rectangle barRect=new Rectangle((Width-barW)/2,Height-barH-1,barW,barH);
                using(var bar=RoundedTrayMenu.Shape(barRect,Math.Max(1,barH/2)))using(var barBrush=new SolidBrush(Color.FromArgb((int)(255*selection),p.Accent)))e.Graphics.FillPath(barBrush,bar);
            }
            if(Navigation&&Active&&!ExternalIndicator&&selection<0f){
                int pillW=Math.Max(3,(int)Math.Round(3*scale)),pillH=Math.Max(14,(int)Math.Round(20*scale));
                Rectangle pillRect=new Rectangle((int)Math.Round(4*scale),(Height-pillH)/2,pillW,pillH);
                Color pEnd=Shift(p.Accent,18);
                using(var pill=RoundedTrayMenu.Shape(pillRect,Math.Max(1,pillW/2)))using(var pillBrush=new LinearGradientBrush(pillRect,p.Accent,pEnd,90f))e.Graphics.FillPath(pillBrush,pill);
            }
            Color fg = !Enabled ? p.Muted : Primary ? p.OnAccent : Danger ? Color.FromArgb(215,55,65)
                : Navigation ? ModernUI.ColorLerp(p.Text, p.AccentText, selection) : Active ? p.AccentText : p.Text;
            Color iconInk = !Enabled || Primary || Danger ? fg
                : Navigation ? ModernUI.ColorLerp(p.SecondaryText, p.AccentText, Math.Max(selection, hoverRatio * .75f))
                : ModernUI.ColorLerp(fg, p.Accent, hoverRatio * .45f);
            TextFormatFlags textFlags=TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis;
            if (Navigation && ExternalIndicator && Width < UI.Px(this, 68)) {
                TextRenderer.DrawText(e.Graphics, Icon, iconFont.Get(Font.Size + 2), ClientRectangle, iconInk,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            } else if(Navigation){
                int textLeft=(int)Math.Round(16*scale);
                if(!String.IsNullOrEmpty(Icon)){
                    var icFont=iconFont.Get(Font.Size+1);
                    int icLeft=(int)Math.Round(14*scale),icWidth=(int)Math.Round(20*scale),gap=(int)Math.Round(5*scale);
                    Rectangle icRect=new Rectangle(icLeft,0,icWidth,Height);
                    TextRenderer.DrawText(e.Graphics,Icon,icFont,icRect,iconInk,TextFormatFlags.NoPadding|TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter|TextFormatFlags.SingleLine);
                    textLeft=icLeft+icWidth+gap;
                }
                int right = Width - UI.Px(this, 10);
                TextRenderer.DrawText(e.Graphics,Text,Font,new Rectangle(textLeft,0,Math.Max(1,right-textLeft),Height),fg,textFlags|TextFormatFlags.Left|TextFormatFlags.NoPadding);
            }else if(!String.IsNullOrEmpty(Icon)){
                var icFont=iconFont.Get(Font.Size+1);
                int icWidth=(int)Math.Round(18*scale),minPad=String.IsNullOrEmpty(Text)?Math.Max(2,(int)Math.Round(4*scale)):(int)Math.Round(10*scale);
                int gap=String.IsNullOrEmpty(Text)?0:(int)Math.Round(5*scale);
                Size textSize=String.IsNullOrEmpty(Text)?Size.Empty:TextRenderer.MeasureText(e.Graphics,Text,Font,Size.Empty,TextFormatFlags.SingleLine|TextFormatFlags.NoPrefix|TextFormatFlags.NoPadding);
                int groupWidth=icWidth+gap+textSize.Width;
                minPad = Math.Min(minPad, Math.Max(UI.Px(this, 4), (Width - groupWidth) / 2));
                int icLeft=Math.Max(minPad,(Width-groupWidth)/2);
                bool trailing=ContextMenuStrip is RoundedTrayMenu;
                int labelWidth=Math.Min(textSize.Width,Math.Max(1,Width-minPad*2-icWidth-gap));
                Rectangle icRect=new Rectangle(trailing?icLeft+labelWidth+gap:icLeft,0,icWidth,Height);
                TextRenderer.DrawText(e.Graphics,Icon,icFont,icRect,iconInk,TextFormatFlags.NoPadding|TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter|TextFormatFlags.SingleLine);
                if(!String.IsNullOrEmpty(Text)){
                    int textLeft=trailing?icLeft:icLeft+icWidth+gap;
                    int textWidth=trailing?labelWidth:Math.Max(1,Width-textLeft-minPad);
                    TextRenderer.DrawText(e.Graphics,Text,Font,new Rectangle(textLeft,0,textWidth,Height),fg,textFlags|TextFormatFlags.Left|TextFormatFlags.NoPadding);
                }
            }else{
                int pad=Math.Max(4,(int)Math.Round(6*scale));
                TextRenderer.DrawText(e.Graphics,Text,Font,new Rectangle(pad,0,Math.Max(1,Width-pad*2),Height),fg,textFlags|TextFormatFlags.HorizontalCenter);
            }
            if(Focused&&ShowFocusCues)ModernUI.DrawKeyboardFocus(e.Graphics,ClientRectangle,Primary?fg:p.Accent,Math.Max(2,(int)Math.Round(3*scale)));
        }
    }
    internal sealed class WrapToolbar:FlowLayoutPanel {
        internal int BaseRowHeight=48;
        bool syncing;
        internal WrapToolbar(){Dock=DockStyle.Fill;WrapContents=true;Margin=Padding.Empty;Padding=new Padding(0,4,0,2);}
        protected override void OnLayout(LayoutEventArgs levent){base.OnLayout(levent);SyncParentRowHeight();}
        protected override void OnSizeChanged(EventArgs e){base.OnSizeChanged(e);SyncParentRowHeight();}
        protected override void OnVisibleChanged(EventArgs e){base.OnVisibleChanged(e);if(Visible)SyncParentRowHeight();}
        internal void SyncParentRowHeight(){
            if(syncing)return;
            var table=Parent as TableLayoutPanel;if(table==null||!Visible||Width<=16)return;
            syncing=true;
            try{
                float scale=UI.ScaleFor(this);
                int bottom=0;foreach(Control c in Controls)if(c.Visible&&c.Bottom>bottom)bottom=c.Bottom;
                int needed=Math.Max((int)Math.Round(BaseRowHeight*scale),bottom+Padding.Bottom+(int)Math.Round(6*scale));
                int row=table.GetRow(this);
                bool changed=false;
                if(row>=0&&row<table.RowStyles.Count&&table.RowStyles[row].SizeType==SizeType.Absolute&&Math.Abs(table.RowStyles[row].Height-needed)>1){
                    table.RowStyles[row].Height=needed;changed=true;
                }
                var card=table.Parent as RoundCardPanel;
                var outer=card==null?null:card.Parent as TableLayoutPanel;
                if(outer!=null){
                    int sum=card.Padding.Vertical+card.Margin.Vertical;
                    foreach(RowStyle style in table.RowStyles)if(style.SizeType==SizeType.Absolute)sum+=(int)Math.Ceiling(style.Height);
                    int outerRow=outer.GetRow(card);
                    if(outerRow>=0&&outerRow<outer.RowStyles.Count&&outer.RowStyles[outerRow].SizeType==SizeType.Absolute&&Math.Abs(outer.RowStyles[outerRow].Height-sum)>1){
                        outer.RowStyles[outerRow].Height=sum;changed=true;
                    }
                }
                if(changed){table.PerformLayout();if(outer!=null)outer.PerformLayout();if(IsHandleCreated)BeginInvoke((Action)(()=>{if(!IsDisposed){table.PerformLayout();if(outer!=null&&!outer.IsDisposed)outer.PerformLayout();}}));}
            }finally{syncing=false;}
        }
    }
    internal sealed class SplitToolbarPanel:Panel {
        bool rowLayoutPending;
        internal readonly FlowLayoutPanel LeftBar=new FlowLayoutPanel{WrapContents=true,Margin=Padding.Empty,Padding=Padding.Empty};
        internal readonly FlowLayoutPanel RightBar=new FlowLayoutPanel{WrapContents=true,Margin=Padding.Empty,Padding=Padding.Empty};
        internal Palette Palette;internal int BaseRowHeight=54;internal bool ShowDivider=true;
        internal SplitToolbarPanel(){
            Dock=DockStyle.Fill;Margin=Padding.Empty;DoubleBuffered=true;ResizeRedraw=true;
            Controls.Add(LeftBar);Controls.Add(RightBar);
        }
        static int LineWidth(FlowLayoutPanel bar){int w=0;foreach(Control c in bar.Controls)if(c.Visible)w+=c.Width+c.Margin.Horizontal;return w;}
        static int SingleHeight(FlowLayoutPanel bar,int minH){int h=0;foreach(Control c in bar.Controls)if(c.Visible&&c.Height+c.Margin.Vertical>h)h=c.Height+c.Margin.Vertical;return Math.Max(minH,h);}
        static int WrappedHeight(FlowLayoutPanel bar,int avail,int minH){
            int x=0,y=0,lineH=0;
            foreach(Control c in bar.Controls){
                if(!c.Visible)continue;
                int cw=c.Width+c.Margin.Horizontal,ch=c.Height+c.Margin.Vertical;
                if(x>0&&x+cw>avail){y+=lineH;x=0;lineH=0;}
                x+=cw;if(ch>lineH)lineH=ch;
            }
            return Math.Max(minH,y+lineH);
        }
        protected override void OnLayout(LayoutEventArgs levent){base.OnLayout(levent);Arrange();}
        protected override void OnSizeChanged(EventArgs e){base.OnSizeChanged(e);Arrange();}
        protected override void OnHandleDestroyed(EventArgs e){
            rowLayoutPending=false;
            base.OnHandleDestroyed(e);
        }
        void SyncRowAfterLayout(){
            rowLayoutPending=false;
            var table=Parent as TableLayoutPanel;
            if(IsDisposed||Disposing||table==null||table.IsDisposed||table.Disposing)return;
            int row=table.GetRow(this);
            if(row>=0&&row<table.RowStyles.Count&&table.RowStyles[row].SizeType==SizeType.Absolute
                &&Math.Abs(Height-table.RowStyles[row].Height)>1)table.PerformLayout();
        }
        void Arrange(){
            int w=ClientSize.Width;if(w<=16)return;
            float scale=UI.ScaleFor(this);
            int minH=(int)Math.Round(38*scale),leftW=LineWidth(LeftBar),rightW=LineWidth(RightBar);
            int gap=(int)Math.Round(16*scale),topPad=(int)Math.Round(4*scale),bottomPad=(int)Math.Round(10*scale),vGap=(int)Math.Round(4*scale);
            int baseH=(int)Math.Round(BaseRowHeight*scale);
            int needed;
            if(leftW+gap+rightW<=w){
                int h=Math.Max(SingleHeight(LeftBar,minH),SingleHeight(RightBar,minH));
                LeftBar.SetBounds(0,topPad,leftW,h);
                RightBar.SetBounds(w-rightW,topPad,rightW,h);
                needed=Math.Max(baseH,topPad+h+bottomPad);
            }else{
                int leftH=WrappedHeight(LeftBar,w,minH),rightH=WrappedHeight(RightBar,w,minH);
                LeftBar.SetBounds(0,topPad,w,leftH);
                RightBar.SetBounds(0,topPad+leftH+vGap,w,rightH);
                needed=Math.Max(baseH,topPad+leftH+vGap+rightH+bottomPad);
            }
            var table=Parent as TableLayoutPanel;
            if(table!=null){
                int row=table.GetRow(this);
                if(row>=0&&row<table.RowStyles.Count&&table.RowStyles[row].SizeType==SizeType.Absolute&&Math.Abs(table.RowStyles[row].Height-needed)>1){
                    table.RowStyles[row].Height=needed;
                    // The parent may already be arranging this row (notably on restore).
                    // Recheck the latest height once when that layout pass has unwound.
                    if(IsHandleCreated&&!Disposing&&!rowLayoutPending&&Math.Abs(Height-needed)>1){
                        rowLayoutPending=true;
                        BeginInvoke((Action)SyncRowAfterLayout);
                    }
                }
            }
        }
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);
            if(!ShowDivider||Width<4||Height<4)return;
            var p=Palette??Xiaolu.Desktop.Palette.Find("浅樱粉");
            using(var pen=new Pen(Color.FromArgb(145,p.Line),1f))e.Graphics.DrawLine(pen,0,Height-1,Width,Height-1);
        }
    }
    internal static class UI {
        // The .NET Framework app is system-DPI aware. Without a separate
        // app.config, DeviceDpi may remain 96 although GDI draws at 192 DPI.
        static readonly float gdiScale = ReadSystemScale();
        static readonly float systemScale = gdiScale;

        static float ReadSystemScale() {
            using (var desktop = Graphics.FromHwnd(IntPtr.Zero))
                return Math.Max(1f, desktop.DpiX / 96f);
        }

        internal static float ScaleFor(Control control) {
            return control != null && control.DeviceDpi > 96 ? control.DeviceDpi / 96f : systemScale;
        }

        // Point fonts in manually laid out windows already include GDI scaling.
        internal static float FontPoints(Control control, float points) {
            return points * (ScaleFor(control) / gdiScale);
        }

        // For custom painting and sizes assigned after layout only. WinForms
        // scales the initial control bounds, padding and absolute table rows.
        internal static int Px(Control control, int logical) {
            return (int)Math.Round(logical * ScaleFor(control), MidpointRounding.AwayFromZero);
        }

        // Row styles set before the form's initial scale are design pixels.
        // The same event handler can also run after the dialog is visible.
        internal static int RowHeight(Form form, int logical) {
            var themed = form as ThemedForm;
            return themed != null && !themed.LayoutPrepared ? logical : Px(form, logical);
        }

        internal static RoundCardPanel Card(int padX=16,int padY=12,bool border=true,int radius=12){return new RoundCardPanel{Dock=DockStyle.Fill,Radius=radius,ShowBorder=border,Padding=new Padding(padX,padY,padX,padY),Margin=new Padding(0,0,0,10)};}
        internal static TableLayoutPanel CardStack(out RoundCardPanel card,int padX=16,int padY=12,bool border=true,int radius=12,params int[] heights){
            card=Card(padX,padY,border,radius);var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=heights.Length,Padding=Padding.Empty,Margin=Padding.Empty};
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));foreach(int height in heights)layout.RowStyles.Add(height==0?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.Absolute,height));
            card.Controls.Add(layout);return layout;
        }
        internal static SoftButton Button(string text,EventHandler action=null,int width=120,bool primary=false){var button=new SoftButton{Text=text,Width=width,Primary=primary,Margin=new Padding(0,0,8,0)};if(action!=null)button.Click+=action;return button;}
        internal static SoftButton MenuButton(string text,int width,RoundedTrayMenu menu){
            var button=Button(text,null,width);
            button.Icon=Icons.ChevronDown;
            button.AccessibleRole=AccessibleRole.ButtonDropDown;
            button.ContextMenuStrip=menu;
            menu.Opening+=(s,e)=>menu.FitToToolbarButton(button);
            button.Click+=(s,e)=>{
                if(menu.Visible)menu.Close();
                else menu.Show(button,new Point(0,button.Height),ToolStripDropDownDirection.BelowRight);
            };
            button.PreviewKeyDown+=(s,e)=>{if(e.KeyCode==Keys.Down)e.IsInputKey=true;};
            button.KeyDown+=(s,e)=>{
                if(e.KeyCode!=Keys.Down)return;
                e.SuppressKeyPress=true;
                button.PerformClick();
                if(menu.Visible&&menu.Items.Count>0)menu.Items[0].Select();
            };
            button.Disposed+=(s,e)=>menu.Dispose();
            return button;
        }
        internal static Label Label(string text,int width=100){return new Label{Text=text,AutoSize=false,Width=width,Height=32,TextAlign=ContentAlignment.MiddleLeft,Margin=new Padding(0,2,8,0),UseMnemonic=false};}
        internal static Control Wrap(Control control){return control is TextBox||control is ComboBox||control is NumericUpDown?(Control)new RoundedInputFrame(control):control;}
        internal static FlowLayoutPanel Row(params Control[] controls){var row=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false,Padding=new Padding(0,4,0,4),Margin=Padding.Empty};foreach(var control in controls)row.Controls.Add(Wrap(control));return row;}
        internal static WrapToolbar WrapRow(int baseHeight=48,params Control[] controls){
            var row=new WrapToolbar{BaseRowHeight=baseHeight};
            foreach(var control in controls){var item=Wrap(control);item.Margin=new Padding(item.Margin.Left,item.Margin.Top,Math.Max(8,item.Margin.Right),Math.Max(6,item.Margin.Bottom));row.Controls.Add(item);}
            return row;
        }
        internal static TableLayoutPanel FlexRow(Control[] controls,params float[] weights){
            var row=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=controls.Length,RowCount=1,Margin=Padding.Empty,Padding=new Padding(0,4,0,4)};
            row.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            for(int i=0;i<controls.Length;i++){
                Control item=Wrap(controls[i]);bool last=i==controls.Length-1;
                float w=i<weights.Length?weights[i]:0;
                // Percent rows can be a single pixel high as a table is assembled.
                // Preserve a control's design height through that first layout pass.
                if (!item.AutoSize && (item is Label || item is SoftButton))
                    item.MinimumSize = new Size(item.MinimumSize.Width, Math.Max(item.Height, item.MinimumSize.Height));
                item.Margin=new Padding(0,0,last?0:8,0);
                if (item.Dock == DockStyle.None) item.Anchor = AnchorStyles.Left;
                if(w>0){
                    row.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,w));
                    item.Anchor=AnchorStyles.Left|AnchorStyles.Right;
                }else if(item.AutoSize){
                    row.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
                }else{
                    int colWidth=item.Width+item.Margin.Horizontal;
                    row.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,colWidth));
                }
                row.Controls.Add(item,i,0);
            }
            return row;
        }
        internal static TableLayoutPanel Stack(Control parent,params int[] heights){
            var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=heights.Length,Padding=new Padding(18),Margin=Padding.Empty};layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            foreach(int height in heights)layout.RowStyles.Add(height==0?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.Absolute,height));parent.Controls.Add(layout);return layout;
        }
        internal static ComboBox Combo(int width,params string[] items){
            var box=new SoftComboBox{DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat,DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=Px(null,25),DropDownHeight=Px(null,400),Width=width,Margin=new Padding(0,1,8,0)};
            box.Items.AddRange(items);if(items.Length>0)box.SelectedIndex=0;return box;
        }
        internal static TextBox Text(int width=180){return new TextBox{Width=width,Margin=new Padding(0,5,8,0)};}
        internal static NumericUpDown Number(int value,int min=0,int max=1000000000,int width=110){return new NumericUpDown{Minimum=min,Maximum=max,Value=value,Width=width,Margin=new Padding(0,4,8,0)};}
        internal static DataGridView Grid(){
            return new RoundedGrid{Dock=DockStyle.Fill,AllowUserToAddRows=false,AllowUserToDeleteRows=false,AllowUserToResizeRows=false,AutoGenerateColumns=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,RowHeadersVisible=false,SelectionMode=DataGridViewSelectionMode.FullRowSelect,MultiSelect=true,ReadOnly=true,BorderStyle=BorderStyle.None,CellBorderStyle=DataGridViewCellBorderStyle.None,ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None,ColumnHeadersHeight=40,ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing,RowTemplate={Height=34},Margin=new Padding(0,8,0,8)};
        }
        internal static void Column(DataGridView grid,string name,string title,int width=100){grid.Columns.Add(new DataGridViewTextBoxColumn{Name=name,HeaderText=title,FillWeight=width,SortMode=DataGridViewColumnSortMode.NotSortable});}
        internal static void CheckColumn(DataGridView grid){grid.Columns.Add(new DataGridViewCheckBoxColumn{Name="checked",HeaderText="全选",Width=62,AutoSizeMode=DataGridViewAutoSizeColumnMode.None,SortMode=DataGridViewColumnSortMode.NotSortable});}
        internal static Form Dialog(Form owner,string title,int width=1100,int height=700){return new ThemedForm{Text=title,Icon=owner.Icon,Font=owner.Font,AutoScaleMode=AutoScaleMode.Dpi,StartPosition=FormStartPosition.CenterParent,Size=new Size(width,height),MinimumSize=new Size(Math.Min(width,800),Math.Min(height,520))};}
        internal static void ShowInfo(Form owner,Palette palette,string title,string message,bool warning=false){
            using(var dialog=Dialog(owner,title,520,240)){
                dialog.MinimumSize=new Size(420,200);dialog.MaximizeBox=false;dialog.MinimizeBox=false;
                var layout=Stack(dialog,0,46);
                var body=new RoundedTextArea{Dock=DockStyle.Fill};body.Editor.ReadOnly=true;body.Editor.Text=(message??"").Replace("\r\n","\n").Replace("\n","\r\n");
                layout.Controls.Add(body,0,0);
                var ok=Button("知道了",(s,e)=>dialog.Close(),110,!warning);if(warning)ok.Danger=true;
                layout.Controls.Add(Row(ok),0,1);dialog.AcceptButton=ok;dialog.CancelButton=ok;
                var theme=palette??Palette.Find("浅樱粉");theme.Apply(dialog);((ThemedForm)dialog).ApplyWindowTheme(theme);
                dialog.ShowDialog(owner);
            }
        }
        internal static bool AskConfirm(Form owner,Palette palette,string title,string message,string yesText="确定",string noText="取消"){
            using(var dialog=Dialog(owner,title,540,250)){
                dialog.MinimumSize=new Size(440,210);dialog.MaximizeBox=false;dialog.MinimizeBox=false;
                var layout=Stack(dialog,0,46);
                var body=new RoundedTextArea{Dock=DockStyle.Fill};body.Editor.ReadOnly=true;body.Editor.Text=(message??"").Replace("\r\n","\n").Replace("\n","\r\n");
                layout.Controls.Add(body,0,0);
                var yes=Button(yesText,(s,e)=>{dialog.DialogResult=DialogResult.Yes;dialog.Close();},130,true);
                var no=Button(noText,(s,e)=>{dialog.DialogResult=DialogResult.No;dialog.Close();},100);
                layout.Controls.Add(Row(yes,no),0,1);dialog.AcceptButton=yes;dialog.CancelButton=no;
                var theme=palette??Palette.Find("浅樱粉");theme.Apply(dialog);((ThemedForm)dialog).ApplyWindowTheme(theme);
                return dialog.ShowDialog(owner)==DialogResult.Yes;
            }
        }
    }
    internal static class PathPicker {
        [StructLayout(LayoutKind.Sequential,CharSet=CharSet.Unicode)]
        struct FileFilter{
            [MarshalAs(UnmanagedType.LPWStr)]public string Name;
            [MarshalAs(UnmanagedType.LPWStr)]public string Pattern;
        }
        [ComImport,Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]class FileOpenDialog{}
        [ComImport,Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]interface IShellItem{
            void BindToHandler(IntPtr a,IntPtr b,ref Guid c,out IntPtr d);void GetParent(out IShellItem item);void GetDisplayName(uint kind,out IntPtr text);void GetAttributes(uint mask,out uint attrs);void Compare(IShellItem item,uint hint,out int order);
        }
        [ComImport,Guid("D57C7288-D4AD-4768-BE02-9D969532D960"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]interface IFileOpenDialog{
            [PreserveSig]int Show(IntPtr owner);void SetFileTypes(uint count,[MarshalAs(UnmanagedType.LPArray,SizeParamIndex=0)]FileFilter[] specs);void SetFileTypeIndex(uint index);void GetFileTypeIndex(out uint index);void Advise(IntPtr sink,out uint cookie);void Unadvise(uint cookie);
            void SetOptions(uint options);void GetOptions(out uint options);void SetDefaultFolder(IShellItem item);void SetFolder(IShellItem item);void GetFolder(out IShellItem item);void GetCurrentSelection(out IShellItem item);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)]string value);void GetFileName(out IntPtr value);void SetTitle([MarshalAs(UnmanagedType.LPWStr)]string title);void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)]string title);void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)]string title);
            void GetResult(out IShellItem item);void AddPlace(IShellItem item,uint alignment);void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)]string ext);void Close(int result);void SetClientGuid(ref Guid id);void ClearClientData();void SetFilter(IntPtr filter);void GetResults(out IShellItemArray results);void GetSelectedItems(out IntPtr results);
        }
        [DllImport("shell32.dll",CharSet=CharSet.Unicode,PreserveSig=false)]static extern void SHCreateItemFromParsingName(string path,IntPtr context,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out IShellItem item);
        [ComImport,Guid("B63EA76D-1F85-456F-A19C-48159EFA858B"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]interface IShellItemArray{
            void BindToHandler(IntPtr context,ref Guid handler,ref Guid iid,out IntPtr value);void GetPropertyStore(int flags,ref Guid iid,out IntPtr value);void GetPropertyDescriptionList(IntPtr key,ref Guid iid,out IntPtr value);void GetAttributes(uint flags,uint mask,out uint attributes);void GetCount(out uint count);void GetItemAt(uint index,out IShellItem item);void EnumItems(out IntPtr enumerator);
        }
        static readonly Dictionary<string,Task<string>> shareChecks=new Dictionary<string,Task<string>>(StringComparer.OrdinalIgnoreCase);
        static string SharedPath(string path,bool parent){
            if(String.IsNullOrWhiteSpace(path))return "";
            try{
                string full=Path.GetFullPath(path.Trim()),root=Path.GetPathRoot(full);
                if(full.StartsWith(@"\\?\")||full.StartsWith(@"\\.\"))return "";
                if(!full.StartsWith(@"\\")&&(root.Length!=3||new DriveInfo(root).DriveType!=DriveType.Network))return "";
                if(full.StartsWith(@"\\")&&root.Trim('\\').Split('\\').Length<2)return "";
                string trimmed=full.TrimEnd('\\','/');
                return parent&&trimmed.Length>root.TrimEnd('\\').Length?Path.GetDirectoryName(trimmed):full;
            }catch(ArgumentException){return "";}catch(IOException){return "";}catch(NotSupportedException){return "";}catch(UnauthorizedAccessException){return "";}
        }
        static async Task<string> FolderCandidate(string path,bool parent){
            string shared=SharedPath(path,parent);
            if(shared=="")return LocalFolder(path,parent);
            Task<string> probe;
            lock(shareChecks){
                if(!shareChecks.TryGetValue(shared,out probe)){
                    if(shareChecks.Count>=4)return "";
                    probe=Task.Run(()=>Directory.Exists(shared)?shared:"");
                    shareChecks.Add(shared,probe);
                    probe.ConfigureAwait(false).GetAwaiter().OnCompleted(()=>{lock(shareChecks)shareChecks.Remove(shared);});
                }
            }
            return await Task.WhenAny(probe,Task.Delay(1200)).ConfigureAwait(false)==probe?await probe.ConfigureAwait(false):"";
        }
        internal static async Task<string> StartFolderAsync(string preferred,string fallback="",bool useParent=false){
            string start=await FolderCandidate(preferred,useParent).ConfigureAwait(false);
            if(start==""&&!String.Equals(preferred,fallback,StringComparison.OrdinalIgnoreCase))start=await FolderCandidate(fallback,false).ConfigureAwait(false);
            return start!=""?start:Path.GetPathRoot(Environment.SystemDirectory);
        }
        internal static string StartFolder(string preferred,string fallback="",bool useParent=false){
            return StartFolderAsync(preferred,fallback,useParent).GetAwaiter().GetResult();
        }
        static string LocalFolder(string path,bool useParent){
            if(String.IsNullOrWhiteSpace(path))return "";
            try{
                string full=Path.GetFullPath(path.Trim());
                string root=Path.GetPathRoot(full);
                if(root.Length!=3||root[1]!=':'||new DriveInfo(root).DriveType!=DriveType.Fixed)return "";
                string[] parts=full.Substring(root.Length).Split(new[]{'\\','/'},StringSplitOptions.RemoveEmptyEntries);
                string current=root;
                // Never descend into a junction, symbolic link, or another reparse point.
                int count=useParent&&parts.Length>0?parts.Length-1:parts.Length;
                for(int i=0;i<count;i++){
                    string next=Path.Combine(current,parts[i]);
                    FileAttributes attributes;
                    try{attributes=File.GetAttributes(next);}
                    catch(IOException){break;}
                    catch(UnauthorizedAccessException){break;}
                    if((attributes&FileAttributes.ReparsePoint)!=0||(attributes&FileAttributes.Directory)==0)break;
                    current=next;
                }
                return current;
            }catch(ArgumentException){return "";}
            catch(NotSupportedException){return "";}
            catch(IOException){return "";}
            catch(UnauthorizedAccessException){return "";}
        }
        internal static async Task<string> ChooseFolderAsync(Form owner,string title,string preferred,string fallback="",bool useParent=false){
            var paths=await ChooseFoldersAsync(owner,title,preferred,fallback,useParent,false);
            return paths==null||paths.Length==0?null:paths[0];
        }
        internal static async Task<string[]> ChooseFoldersAsync(Form owner,string title,string preferred,string fallback="",bool useParent=false,bool multiple=true){
            Settings settings=null;
            for(Form parent=owner;parent!=null;parent=parent.Owner){
                var main=parent as MainForm;if(main!=null){settings=main.Preferences;break;}
            }
            if(String.IsNullOrWhiteSpace(fallback)&&settings!=null)fallback=settings.LastDirectory;
            var pending=StartFolderAsync(preferred,fallback,useParent);
            bool lockOwner=!pending.IsCompleted&&owner.Enabled,wasVisible=owner.Visible;
            if(lockOwner)owner.Enabled=false;
            string initial;
            try{initial=await pending;}finally{if(lockOwner&&!owner.IsDisposed)owner.Enabled=true;}
            if(owner.IsDisposed||(wasVisible&&!owner.Visible))return null;
            var paths=Choose(owner,title,initial,multiple,null,"");
            if(paths!=null&&paths.Length>0&&settings!=null&&settings.LastDirectory!=paths[0]){
                settings.LastDirectory=paths[0];settings.Save();
            }
            return paths;
        }
        internal static string ChooseFile(IWin32Window owner,string title,string filter,string start="",string fileName=""){
            string[] parts=filter.Split('|');
            var filters=new FileFilter[parts.Length/2];
            for(int i=0;i<filters.Length;i++)filters[i]=new FileFilter{Name=parts[i*2],Pattern=parts[i*2+1]};
            var paths=Choose(owner,title,StartFolder(start),false,filters,fileName);
            return paths==null||paths.Length==0?null:paths[0];
        }
        static string ItemPath(IShellItem item){IntPtr path;item.GetDisplayName(0x80058000,out path);try{return Marshal.PtrToStringUni(path);}finally{Marshal.FreeCoTaskMem(path);}}
        static void SetInitialFolder(IFileOpenDialog picker,string path){
            IShellItem item;Guid iid=typeof(IShellItem).GUID;
            SHCreateItemFromParsingName(path,IntPtr.Zero,ref iid,out item);
            try{picker.SetFolder(item);}finally{Marshal.ReleaseComObject(item);}
        }
        static string[] Choose(IWin32Window owner,string title,string initial,bool multiple,FileFilter[] filters,string fileName){
            object dialog=null;try{
                dialog=new FileOpenDialog();var picker=(IFileOpenDialog)dialog;
                uint flags;picker.GetOptions(out flags);
                bool folders=filters==null;
                picker.SetOptions(flags|0x40|0x800|0x1000|(folders?0x20u:0u)|(multiple?0x200u:0u));
                picker.SetTitle(title);
                if(folders)picker.SetOkButtonLabel(multiple?"选择文件夹":"选择此文件夹");
                else{
                    picker.SetFileTypes((uint)filters.Length,filters);
                    if(fileName!="")picker.SetFileName(fileName);
                }
                try{SetInitialFolder(picker,initial);}
                catch(Exception e){
                    if(!(e is COMException||e is IOException||e is UnauthorizedAccessException))throw;
                    SetInitialFolder(picker,Path.GetPathRoot(Environment.SystemDirectory));
                }
                if(picker.Show(owner.Handle)!=0)return null;
                var paths=new List<string>();
                if(multiple){IShellItemArray results;picker.GetResults(out results);try{uint count;results.GetCount(out count);for(uint index=0;index<count;index++){IShellItem item;results.GetItemAt(index,out item);try{paths.Add(ItemPath(item));}finally{Marshal.ReleaseComObject(item);}}}finally{Marshal.ReleaseComObject(results);}}
                else{IShellItem item;picker.GetResult(out item);try{paths.Add(ItemPath(item));}finally{Marshal.ReleaseComObject(item);}}
                return paths.ToArray();
            }finally{if(dialog!=null)Marshal.FinalReleaseComObject(dialog);}
        }

    }
}
