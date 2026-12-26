using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Runtime.InteropServices;

namespace Xiaolu.Desktop {
    internal sealed class RoundedInputFrame:Panel {
        internal readonly Control Input;internal Palette Palette;
        float appliedScale=1f,hoverRatio=0f,hoverFrom=0f,targetHover=0f;
        Timer hoverTimer;System.Diagnostics.Stopwatch hoverWatch;
        internal RoundedInputFrame(Control input){
            Input=input;Width=input.Width;Height=38;Margin=new Padding(0,0,8,0);TabStop=false;
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer|ControlStyles.ResizeRedraw,true);
            var text=input as TextBox;if(text!=null){text.BorderStyle=BorderStyle.None;text.AutoSize=false;}
            var number=input as NumericUpDown;if(number!=null)number.BorderStyle=BorderStyle.None;
            input.Margin=Padding.Empty;Controls.Add(input);input.Enter+=(s,e)=>Invalidate();input.Leave+=(s,e)=>Invalidate();input.EnabledChanged+=(s,e)=>Invalidate();
            input.MouseEnter+=(s,e)=>UpdateHover(true);input.MouseLeave+=(s,e)=>UpdateHover(false);
            input.FontChanged+=(s,e)=>PerformLayout();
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
        void SyncDpiSize(){
            float scale=DeviceDpi/96f;
            if(Math.Abs(scale-appliedScale)<0.01f)return;
            appliedScale=scale;
            int minH=Math.Max(28,(int)Math.Round(38*scale));
            if(Height<minH&&Dock==DockStyle.None)Height=minH;
        }
        protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);SyncDpiSize();}
        protected override void OnDpiChangedAfterParent(EventArgs e){base.OnDpiChangedAfterParent(e);SyncDpiSize();PerformLayout();}
        protected override void OnLayout(LayoutEventArgs e){
            base.OnLayout(e);if(Input==null)return;
            float scale=DeviceDpi/96f;
            int padX=Math.Max(8,(int)Math.Round(11*scale)),padY=Math.Max(2,(int)Math.Round(2*scale));
            int height=Input is ComboBox?Input.PreferredSize.Height:Math.Max((int)Math.Round(22*scale),Input.Font.Height+4);
            Input.SetBounds(padX,Math.Max(padY,(Height-height)/2),Math.Max(12,Width-padX*2),Math.Min(Math.Max(4,Height-padY*2),height));
        }
        protected override void OnPaint(PaintEventArgs e){
            var p=Palette??Xiaolu.Desktop.Palette.Find("浅樱粉");e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;e.Graphics.Clear(Parent==null?p.Background:Parent.BackColor);
            int radius=Math.Max(4,(int)Math.Round(9*(DeviceDpi/96f)));
            Color border=ContainsFocus?p.Accent:ModernUI.ColorLerp(p.Line,p.Accent,hoverRatio*0.55f);
            using(var shape=RoundedTrayMenu.Shape(new Rectangle(0,0,Width-1,Height-1),radius))using(var brush=new SolidBrush(p.Surface))using(var pen=new Pen(border,ContainsFocus?1.5f:1f)){
                e.Graphics.FillPath(brush,shape);e.Graphics.DrawPath(pen,shape);
            }
        }
    }
    internal sealed class SoftComboBox:ComboBox {
        [StructLayout(LayoutKind.Sequential)]
        struct PAINTSTRUCT {
            internal IntPtr hdc;
            internal bool fErase;
            internal RoundedComboPopup.Rect rcPaint;
            internal bool fRestore;
            internal bool fIncUpdate;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
            internal byte[] rgbReserved;
        }
        [DllImport("user32.dll")]static extern IntPtr BeginPaint(IntPtr hWnd, out PAINTSTRUCT lpPaint);
        [DllImport("user32.dll")]static extern bool EndPaint(IntPtr hWnd, ref PAINTSTRUCT lpPaint);

        internal Palette Palette;
        readonly RoundedComboPopup popup=new RoundedComboPopup();
        internal bool PopupRounded {get{return popup.Rounded;}}
        internal bool PopupBorderless {get{return popup.Borderless;}}
        protected override void OnDropDown(EventArgs e){
            base.OnDropDown(e);var info=new RoundedComboPopup.ComboInfo();info.size=Marshal.SizeOf(info);
            if(RoundedComboPopup.GetComboBoxInfo(Handle,ref info)&&info.list!=IntPtr.Zero){popup.Palette=Palette??Tag as Palette??Xiaolu.Desktop.Palette.Find("浅樱粉");popup.Attach(info.list);popup.Round(true);}
        }
        protected override void OnSelectedIndexChanged(EventArgs e){base.OnSelectedIndexChanged(e);Invalidate();}
        protected override void Dispose(bool disposing){if(disposing)popup.Detach();base.Dispose(disposing);}
        protected override void WndProc(ref Message m){
            if(m.Msg==0x0014){m.Result=(IntPtr)1;return;}
            if(m.Msg==0x000f&&DropDownStyle==ComboBoxStyle.DropDownList&&IsHandleCreated){
                PAINTSTRUCT ps;
                IntPtr hdc=BeginPaint(Handle,out ps);
                if(hdc!=IntPtr.Zero){
                    try{
                        using(var g=Graphics.FromHdc(hdc))PaintClosed(g);
                    }finally{
                        EndPaint(Handle,ref ps);
                    }
                }
                m.Result=IntPtr.Zero;
                return;
            }
            if((m.Msg==0x0317||m.Msg==0x0318)&&DropDownStyle==ComboBoxStyle.DropDownList&&IsHandleCreated){
                if(m.WParam!=IntPtr.Zero){
                    using(var g=Graphics.FromHdc(m.WParam))PaintClosed(g);
                }
                m.Result=IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
        }
        void PaintClosed(Graphics g){
            var p=Palette??Tag as Palette??Xiaolu.Desktop.Palette.Find("浅樱粉");using(var brush=new SolidBrush(p.Surface))g.FillRectangle(brush,ClientRectangle);
            string value=SelectedIndex>=0?Convert.ToString(Items[SelectedIndex]):"";
            TextRenderer.DrawText(g,value,Font,new Rectangle(0,0,Math.Max(1,Width-25),Height),Enabled?p.Text:p.Muted,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine);
            g.SmoothingMode=SmoothingMode.AntiAlias;int x=Width-13,y=Height/2;
            using(var pen=new Pen(p.Muted,1.5f))g.DrawLines(pen,new[]{new Point(x-4,y-2),new Point(x,y+2),new Point(x+4,y-2)});
        }
    }
    internal sealed class RoundedComboPopup:NativeWindow {
        [StructLayout(LayoutKind.Sequential)]internal struct Rect{internal int left,top,right,bottom;}
        [StructLayout(LayoutKind.Sequential)]internal struct ComboInfo{internal int size;internal Rect item,button;internal uint buttonState;internal IntPtr combo,edit,list;}
        [DllImport("user32.dll")]internal static extern bool GetComboBoxInfo(IntPtr combo,ref ComboInfo info);
        [DllImport("user32.dll")]static extern bool GetWindowRect(IntPtr window,out Rect rect);
        [DllImport("gdi32.dll")]static extern IntPtr CreateRoundRectRgn(int left,int top,int right,int bottom,int width,int height);
        [DllImport("user32.dll")]static extern int SetWindowRgn(IntPtr window,IntPtr region,bool redraw);
        [DllImport("gdi32.dll")]static extern bool DeleteObject(IntPtr region);
        [DllImport("user32.dll")]static extern IntPtr GetWindowDC(IntPtr window);
        [DllImport("user32.dll")]static extern int ReleaseDC(IntPtr window,IntPtr dc);
        [DllImport("user32.dll")]static extern int GetWindowLong(IntPtr window,int index);
        [DllImport("user32.dll")]static extern int SetWindowLong(IntPtr window,int index,int value);
        [DllImport("user32.dll")]static extern bool SetWindowPos(IntPtr window,IntPtr after,int x,int y,int width,int height,uint flags);
        [DllImport("dwmapi.dll")]static extern int DwmSetWindowAttribute(IntPtr window,int attribute,ref int value,int size);
        const int NativeBorder=0x00800000,NativeEdges=0x00020301;
        internal bool Borderless {get{return Handle!=IntPtr.Zero&&(GetWindowLong(Handle,-16)&NativeBorder)==0&&(GetWindowLong(Handle,-20)&NativeEdges)==0;}}
        internal Palette Palette;
        bool applying;int lastWidth,lastHeight;internal bool Rounded;
        internal void Attach(IntPtr handle){if(Handle==handle)return;Detach();AssignHandle(handle);lastWidth=lastHeight=0;}
        internal void Detach(){if(Handle!=IntPtr.Zero)ReleaseHandle();Rounded=false;}
        internal void Round(bool force=false){
            if(applying||Handle==IntPtr.Zero)return;Rect bounds;if(!GetWindowRect(Handle,out bounds))return;
            int width=bounds.right-bounds.left,height=bounds.bottom-bounds.top;if(width<24||height<20||(!force&&width==lastWidth&&height==lastHeight))return;
            applying=true;try{
                // Remove the frame itself: painting over it leaves a dark edge
                // during the native dropdown's show animation and theme redraw.
                int style=GetWindowLong(Handle,-16),extended=GetWindowLong(Handle,-20);
                if((style&NativeBorder)!=0||(extended&NativeEdges)!=0){
                    SetWindowLong(Handle,-16,style&~NativeBorder);SetWindowLong(Handle,-20,extended&~NativeEdges);
                    SetWindowPos(Handle,IntPtr.Zero,0,0,0,0,0x0037);
                }
                int disabled=1;DwmSetWindowAttribute(Handle,2,ref disabled,4);DwmSetWindowAttribute(Handle,3,ref disabled,4);
                GetWindowRect(Handle,out bounds);width=bounds.right-bounds.left;height=bounds.bottom-bounds.top;
                IntPtr region=CreateRoundRectRgn(0,0,width+1,height+1,20,20);
                if(region!=IntPtr.Zero){if(SetWindowRgn(Handle,region,true)!=0){Rounded=true;lastWidth=width;lastHeight=height;}else DeleteObject(region);}
            }finally{applying=false;}
        }
        void PaintBorder(){
            Rect bounds;if(Handle==IntPtr.Zero||!GetWindowRect(Handle,out bounds))return;IntPtr dc=GetWindowDC(Handle);if(dc==IntPtr.Zero)return;
            try{using(var g=Graphics.FromHdc(dc)){
                var p=Palette??Xiaolu.Desktop.Palette.Find("浅樱粉");g.SmoothingMode=SmoothingMode.AntiAlias;
                using(var path=RoundedTrayMenu.Shape(new Rectangle(0,0,bounds.right-bounds.left-1,bounds.bottom-bounds.top-1),10))using(var pen=new Pen(p.Line,2))g.DrawPath(pen,path);
            }}finally{ReleaseDC(Handle,dc);}
        }
        protected override void WndProc(ref Message m){
            // The native list's nonclient paint uses the Windows highlight blue.
            if(m.Msg==0x0085){PaintBorder();m.Result=IntPtr.Zero;return;}
            base.WndProc(ref m);if(m.Msg==0x0047||m.Msg==0x0005||m.Msg==0x0018)Round();
            if(m.Msg==0x000f||m.Msg==0x0086)PaintBorder();
        }
    }
    internal sealed class RoundedGrid:DataGridView {
        readonly GridScrollThumb thumb;bool repaintQueued;float appliedScale=1f;int hoveredRow=-1;
        internal RoundedGrid(){DoubleBuffered=true;SetStyle(ControlStyles.ResizeRedraw,true);thumb=new GridScrollThumb(this);Controls.Add(thumb);}
        void SyncDpiMetrics(){
            float scale=DeviceDpi/96f;if(Math.Abs(scale-appliedScale)<0.01f)return;
            float factor=scale/appliedScale;appliedScale=scale;
            RowTemplate.Height=Math.Max(24,(int)Math.Round(RowTemplate.Height*factor));
            ColumnHeadersHeight=Math.Max(28,(int)Math.Round(ColumnHeadersHeight*factor));
            foreach(DataGridViewColumn col in Columns)if(col is DataGridViewCheckBoxColumn&&col.AutoSizeMode==DataGridViewAutoSizeColumnMode.None)col.Width=Math.Max(40,(int)Math.Round(col.Width*factor));
        }
        protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);SyncDpiMetrics();}
        protected override void OnDpiChangedAfterParent(EventArgs e){base.OnDpiChangedAfterParent(e);SyncDpiMetrics();}
        protected override void OnLayout(LayoutEventArgs e){base.OnLayout(e);UpdateThumb();}
        void SetHoveredRow(int next){
            if(next==hoveredRow)return;
            int prev=hoveredRow;hoveredRow=next;
            InvalidateRowSafe(prev);InvalidateRowSafe(hoveredRow);
        }
        void InvalidateRowSafe(int index){
            if(index<0||index>=Rows.Count)return;
            try{Rectangle r=GetRowDisplayRectangle(index,true);if(r.Height>0)Invalidate(r);}catch{}
        }
        protected override void OnMouseMove(MouseEventArgs e){
            base.OnMouseMove(e);
            var hit=HitTest(e.X,e.Y);
            SetHoveredRow(hit.Type==DataGridViewHitTestType.Cell?hit.RowIndex:-1);
        }
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);SetHoveredRow(-1);}
        protected override void OnScroll(ScrollEventArgs e){
            base.OnScroll(e);UpdateThumb();Invalidate(true);
            // ScrollWindow copies pixels, including our fixed rounded outline.
            // Repaint the whole viewport after that native scroll has completed.
            if(!repaintQueued&&IsHandleCreated&&!IsDisposed){repaintQueued=true;BeginInvoke((Action)(()=>{repaintQueued=false;if(IsDisposed)return;Invalidate(true);Update();}));}
        }
        internal void UpdateThumb(){
            if(thumb==null)return;VScrollBar native=null;
            foreach(Control child in Controls)if(child is VScrollBar){native=(VScrollBar)child;break;}
            thumb.Native=native;thumb.Visible=native!=null&&native.Visible;
            if(thumb.Visible){thumb.Bounds=native.Bounds;thumb.BringToFront();thumb.Invalidate();}
        }
        protected override void OnCellPainting(DataGridViewCellPaintingEventArgs e){
            base.OnCellPainting(e);if(e.ColumnIndex>=0)e.Handled=true;
        }
        protected override void OnSizeChanged(EventArgs e){
            base.OnSizeChanged(e);if(Width<24||Height<24)return;
            int radius=Math.Max(4,(int)Math.Round(10*(DeviceDpi/96f)));
            using(var shape=RoundedTrayMenu.Shape(new Rectangle(0,0,Width,Height),radius)){
                Region previous=Region;Region=new Region(shape);if(previous!=null)previous.Dispose();
            }
        }
        void PaintFlatCells(Graphics g){
            var p=Tag as Palette??Palette.Find("浅樱粉");var saved=g.Save();
            int right=Width;foreach(Control child in Controls)if(child is VScrollBar&&child.Visible)right=Math.Min(right,child.Left);
            g.SetClip(new Rectangle(0,0,Math.Max(0,right),Height));using(var brush=new SolidBrush(p.Surface))g.FillRectangle(brush,new Rectangle(0,0,right,Height));
            Color headerBg=p.HeaderRow,headerText=ModernUI.ColorLerp(p.Muted,p.Text,0.38f);
            foreach(DataGridViewColumn column in Columns){if(!column.Visible)continue;Rectangle header=GetCellDisplayRectangle(column.Index,-1,true);if(ColumnHeadersVisible)DrawFlatCell(g,header,headerBg,headerText,column.HeaderText,false,false,p,false);
                for(int rowIndex=FirstDisplayedScrollingRowIndex;rowIndex>=0&&rowIndex<Rows.Count;rowIndex++){
                    if(!Rows[rowIndex].Visible)continue;Rectangle rect=GetCellDisplayRectangle(column.Index,rowIndex,false);if(rect.Top>=Height)break;if(rect.Bottom<=ColumnHeadersHeight)continue;
                    var state=g.Save();g.SetClip(new Rectangle(0,ColumnHeadersVisible?ColumnHeadersHeight:0,right,Math.Max(0,Height-(ColumnHeadersVisible?ColumnHeadersHeight:0))),CombineMode.Intersect);
                    var row=Rows[rowIndex];var cell=row.Cells[column.Index];
                    Color baseFill=rowIndex%2==1?p.SubtleRow:p.Surface;
                    Color fill=row.Selected?p.Selection:rowIndex==hoveredRow?ModernUI.ColorLerp(baseFill,p.Selection,0.52f):baseFill;
                    bool imageColumn=column is DataGridViewImageColumn,actionColumn=column is DataGridViewButtonColumn;
                    DrawFlatCell(g,rect,fill,p.Text,imageColumn||actionColumn?"":Convert.ToString(cell.FormattedValue),column is DataGridViewCheckBoxColumn,Convert.ToString(cell.Value)=="True",p,rowIndex==hoveredRow,column.DefaultCellStyle.WrapMode==DataGridViewTriState.True);
                    if(imageColumn&&cell.Value is Image){
                        int size=Math.Max(1,Math.Min(Math.Min(rect.Width,rect.Height)-4,(int)Math.Round(20*DeviceDpi/96.0)));
                        g.DrawImage((Image)cell.Value,new Rectangle(rect.X+(rect.Width-size)/2,rect.Y+(rect.Height-size)/2,size,size));
                    }else if(actionColumn&&!String.IsNullOrEmpty(Convert.ToString(cell.Value))){
                        Rectangle action=Rectangle.Inflate(rect,-4,-4);
                        if(action.Width>4&&action.Height>4)using(var path=RoundedTrayMenu.Shape(action,Math.Max(3,action.Height/4)))
                        using(var brush=new SolidBrush(p.Surface))using(var pen=new Pen(Focused&&CurrentCell==cell?p.Accent:p.Line)){
                            g.FillPath(brush,path);g.DrawPath(pen,path);
                            TextRenderer.DrawText(g,Convert.ToString(cell.Value),Font,action,p.Text,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis);
                        }
                    }
                    g.Restore(state);
                }
            }
            if(ColumnHeadersVisible&&ColumnHeadersHeight>1&&right>2)using(var pen=new Pen(Color.FromArgb(140,p.Line),1f))g.DrawLine(pen,0,ColumnHeadersHeight-1,right,ColumnHeadersHeight-1);
            g.Restore(saved);
        }
        void DrawFlatCell(Graphics g,Rectangle rect,Color fill,Color text,string value,bool check,bool on,Palette p,bool hover,bool multiline=false){
            if(rect.Width<=0||rect.Height<=0)return;var background=rect;background.Inflate(1,1);using(var brush=new SolidBrush(fill))g.FillRectangle(brush,background);
            if(check){
                int boxSize=Math.Max(14,(int)Math.Round(16*(DeviceDpi/96f)));
                var box=new Rectangle(rect.Left+(rect.Width-boxSize)/2,rect.Top+(rect.Height-boxSize)/2,boxSize,boxSize);g.SmoothingMode=SmoothingMode.AntiAlias;
                Color border=on?p.Accent:hover?ModernUI.ColorLerp(p.Line,p.Accent,0.65f):p.Line;
                using(var path=RoundedTrayMenu.Shape(box,4))using(var brush=new SolidBrush(on?p.Accent:p.Surface))using(var pen=new Pen(border)){g.FillPath(brush,path);g.DrawPath(pen,path);}
                if(on)using(var pen=new Pen(ModernUI.ContrastInk(p.Accent),Math.Max(1.7f,boxSize/8f))){pen.StartCap=pen.EndCap=LineCap.Round;pen.LineJoin=LineJoin.Round;g.DrawLines(pen,new[]{new PointF(box.Left+boxSize*0.23f,box.Top+boxSize*0.5f),new PointF(box.Left+boxSize*0.43f,box.Top+boxSize*0.7f),new PointF(box.Left+boxSize*0.79f,box.Top+boxSize*0.3f)});}
            }else{
                int pad=Math.Max(4,(int)Math.Round(5*(DeviceDpi/96f)));
                rect.Inflate(-pad,0);
                if(rect.Width<=0)return;
                var flags=TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix;
                if(multiline){
                    flags|=TextFormatFlags.WordBreak|TextFormatFlags.TextBoxControl;
                    int h=TextRenderer.MeasureText(g,value,Font,new Size(rect.Width,Int32.MaxValue),flags).Height;
                    rect.Y+=Math.Max(0,(rect.Height-h)/2);
                    rect.Height=Math.Min(h,rect.Height);
                }else flags|=TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine;
                TextRenderer.DrawText(g,value,Font,rect,text,flags);
            }
        }
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);PaintFlatCells(e.Graphics);UpdateThumb();if(Width<24||Height<24)return;var palette=Tag as Palette??Palette.Find("浅樱粉");e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            int radius=Math.Max(4,(int)Math.Round(10*(DeviceDpi/96f)));
            using(var shape=RoundedTrayMenu.Shape(new Rectangle(0,0,Width-1,Height-1),radius)){
                using(var corners=new Region(ClientRectangle)){corners.Exclude(shape);using(var brush=new SolidBrush(Parent==null?palette.Background:Parent.BackColor))e.Graphics.FillRegion(brush,corners);}
                using(var pen=new Pen(palette.Line))e.Graphics.DrawPath(pen,shape);
            }
        }
    }
    // Keep the grid's native scrollbar for its range/layout and scroll events,
    // and cover it with a themed, arrow-free interactive thumb.
    internal sealed class GridScrollThumb:Control {
        readonly RoundedGrid grid;internal VScrollBar Native;bool dragging,hover;int grab;
        internal GridScrollThumb(RoundedGrid owner){grid=owner;TabStop=false;SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);}
        int Limit {get{return Native==null?0:Math.Max(Native.Minimum,Native.Maximum-Native.LargeChange+1);}}
        int ThumbWidth {get{return Math.Max(6,(int)Math.Round(6*DeviceDpi/96.0));}}
        Rectangle Thumb {
            get{int track=Math.Max(1,Height-12),w=Math.Min(Width-2,ThumbWidth);int size=Native==null?track:Math.Min(track,Math.Max(28,(int)((long)track*Native.LargeChange/Math.Max(1,Native.Maximum-Native.Minimum+1))));
                int top=6+(Native==null||Limit<=Native.Minimum?0:(int)((long)(track-size)*(Native.Value-Native.Minimum)/(Limit-Native.Minimum)));
                return new Rectangle(Math.Max(1,(Width-w)/2),top,w,size);}
        }
        protected override void OnPaint(PaintEventArgs e){
            var p=grid.Tag as Palette??Palette.Find("浅樱粉");e.Graphics.Clear(p.Surface);e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            Color ink=dragging?p.Accent:hover?ModernUI.ColorLerp(p.Line,p.Accent,.55f):ModernUI.ColorLerp(p.Line,p.Muted,.24f);
            var thumb=Thumb;using(var shape=RoundedTrayMenu.Shape(thumb,Math.Max(3,thumb.Width/2)))using(var brush=new SolidBrush(ink))e.Graphics.FillPath(brush,shape);
        }
        void MoveTo(int value){
            if(Native==null)return;value=Math.Max(Native.Minimum,Math.Min(Limit,value));
            int offset=0,target=0;for(int i=0;i<grid.Rows.Count;i++){if(!grid.Rows[i].Visible||grid.Rows[i].Frozen)continue;target=i;if(offset+grid.Rows[i].Height>value)break;offset+=grid.Rows[i].Height;}
            if(grid.Rows.Count>0)grid.FirstDisplayedScrollingRowIndex=target;Invalidate();
        }
        protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);if(e.Button!=MouseButtons.Left||Native==null)return;
            Rectangle rect=Thumb;Rectangle hit=new Rectangle(0,rect.Top,Width,rect.Height);if(hit.Contains(e.Location)){dragging=true;grab=e.Y-rect.Top;Capture=true;}
            else MoveTo(Native.Value+(e.Y<rect.Top?-Native.LargeChange:Native.LargeChange));Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e){base.OnMouseMove(e);if(!dragging||Native==null)return;int travel=Height-12-Thumb.Height;if(travel>0)MoveTo(Native.Minimum+(int)((long)Math.Max(0,Math.Min(travel,e.Y-6-grab))*(Limit-Native.Minimum)/travel));}
        protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);dragging=false;Capture=false;Invalidate();}
        protected override void OnMouseCaptureChanged(EventArgs e){base.OnMouseCaptureChanged(e);if(!Capture){dragging=false;Invalidate();}}
        protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);hover=true;Invalidate();}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);hover=false;Invalidate();}
        protected override void OnMouseWheel(MouseEventArgs e){base.OnMouseWheel(e);if(Native!=null)MoveTo(Native.Value-Math.Sign(e.Delta)*Math.Max(1,SystemInformation.MouseWheelScrollLines)*Native.SmallChange);}
        internal void VerifyScroll(){int before=grid.FirstDisplayedScrollingRowIndex;MoveTo(Limit);if(grid.FirstDisplayedScrollingRowIndex<=before)throw new Exception("Scrollbar did not move rows");MoveTo(0);if(grid.FirstDisplayedScrollingRowIndex!=0)throw new Exception("Scrollbar did not return to top");}
    }

}
