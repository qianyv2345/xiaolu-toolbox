using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Runtime.InteropServices;

namespace Xiaolu.Desktop {
    internal sealed class RoundedInputFrame:Panel {
        internal readonly Control Input;internal Palette Palette;
        internal bool ManualHeight;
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
            float scale=UI.ScaleFor(this);
            if(Math.Abs(scale-appliedScale)<0.01f)return;
            appliedScale=scale;
            int minH=Math.Max(28,(int)Math.Round(38*scale));
            if(!ManualHeight&&Height<minH&&Dock==DockStyle.None)Height=minH;
        }
        protected override void OnHandleCreated(EventArgs e){base.OnHandleCreated(e);SyncDpiSize();}
        protected override void OnDpiChangedAfterParent(EventArgs e){base.OnDpiChangedAfterParent(e);SyncDpiSize();PerformLayout();}
        protected override void OnMouseDown(MouseEventArgs e) {
            base.OnMouseDown(e);
            var box = Input as SoftComboBox;
            if (box != null && box.Enabled && box.DropDownStyle == ComboBoxStyle.DropDownList &&
                e.Button == MouseButtons.Left && box.Focus()) box.DroppedDown = !box.DroppedDown;
        }
        protected override void OnLayout(LayoutEventArgs e){
            base.OnLayout(e);if(Input==null)return;
            var combo = Input as SoftComboBox;
            if (combo != null) {
                // PreferredSize may reflect an unscaled font, but the native edit field
                // always reports its actual fixed height after the handle is created.
                int inset = UI.Px(this, 5);
                combo.FitField(Height);
                Input.SetBounds(inset, (Height - Input.Height) / 2, Math.Max(12, Width - inset * 2), Input.Height);
                return;
            }
            float scale=UI.ScaleFor(this);
            int padX=Math.Max(8,(int)Math.Round(11*scale)),padY=Math.Max(2,(int)Math.Round(2*scale));
            int height=Input is ComboBox?Input.PreferredSize.Height:Math.Max((int)Math.Round(22*scale),Input.Font.Height+4);
            Input.SetBounds(padX,Math.Max(padY,(Height-height)/2),Math.Max(12,Width-padX*2),Math.Min(Math.Max(4,Height-padY*2),height));
        }
        protected override void OnPaint(PaintEventArgs e){
            var p=Palette??Xiaolu.Desktop.Palette.Find("浅樱粉");e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;e.Graphics.Clear(Parent==null?p.Background:Parent.BackColor);
            int radius=Math.Max(4,(int)Math.Round(9*(UI.ScaleFor(this))));
            var combo = Input as SoftComboBox;
            if (combo != null && Width > 2 && Height > 2) {
                bool active = combo.Highlighted;
                float thickness = UI.ScaleFor(this) * (active ? 1.5f : 1f);
                int inset = (int)Math.Floor(thickness / 2);
                var bounds = new Rectangle(inset, inset, Width - 2 * inset - 1, Height - 2 * inset - 1);
                var edge = active ? p.Accent : ModernUI.ColorLerp(p.Line, p.Accent, combo.Enabled ? hoverRatio * .60f : 0f);
                int corner = Height < UI.Px(this, 34) ? UI.Px(this, 6) : radius;
                using (var shape = RoundedTrayMenu.Shape(bounds, corner))
                using (var brush = new SolidBrush(combo.FieldColor))
                using (var pen = new Pen(edge, thickness)) {
                    e.Graphics.FillPath(brush, shape);
                    e.Graphics.DrawPath(pen, shape);
                }
                return;
            }
            Color border=ContainsFocus?p.Accent:ModernUI.ColorLerp(p.Line,p.Accent,hoverRatio*0.55f);
            using(var shape=RoundedTrayMenu.Shape(new Rectangle(0,0,Width-1,Height-1),radius))using(var brush=new SolidBrush(p.Surface))using(var pen=new Pen(border,ContainsFocus?1.5f:1f)){
                e.Graphics.FillPath(brush,shape);e.Graphics.DrawPath(pen,shape);
            }
        }
    }
    internal sealed class SoftComboBox : ComboBox {
        [StructLayout(LayoutKind.Sequential)]
        struct PaintStruct {
            internal IntPtr dc;
            internal bool erase;
            internal RoundedComboPopup.Rect area;
            internal bool restore, update;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] internal byte[] reserved;
        }
        [DllImport("user32.dll")] static extern IntPtr BeginPaint(IntPtr hWnd, out PaintStruct ps);
        [DllImport("user32.dll")] static extern bool EndPaint(IntPtr hWnd, ref PaintStruct ps);
        [DllImport("user32.dll")] static extern IntPtr SendMessageW(IntPtr window, int msg, IntPtr param, IntPtr data);

        readonly RoundedComboPopup popup;
        Palette palette;
        bool hovered;
        internal SoftComboBox() { popup = new RoundedComboPopup(this); }
        internal bool PopupRounded { get { return popup.Rounded; } }
        internal bool PopupBorderless { get { return popup.Borderless; } }
        internal Palette Palette {
            get { return palette ?? Tag as Palette ?? Xiaolu.Desktop.Palette.Find("浅樱粉"); }
            set { palette = value; popup.RefreshTheme(); Invalidate(); }
        }
        internal Color FieldColor {
            get { return Enabled ? Palette.Surface : ModernUI.ColorLerp(Palette.Surface, Palette.Background, .56f); }
        }
        internal bool Highlighted { get { return Enabled && (Focused || popup.Open); } }

        internal void FitField(int height) {
            // Compact script toolbars are only 28 logical pixels tall. Fit just
            // the native selection field so it never obscures the frame.
            if (!IsHandleCreated || popup.Open || height < UI.Px(this, 20)) return;
            const int GetItemHeight = 0x0154, SetItemHeight = 0x0153;
            int original = (int)SendMessageW(Handle, GetItemHeight, (IntPtr)(-1), IntPtr.Zero);
            if (original < 1) return;
            int available = height - 2 * UI.Px(this, 2) - (Height - original);
            int desired = Math.Min(ItemHeight, available);
            if (desired > 0 && desired != original)
                SendMessageW(Handle, SetItemHeight, (IntPtr)(-1), (IntPtr)desired);
        }

        internal string ItemLabel(int index) {
            return index >= 0 && index < Items.Count ? GetItemText(Items[index]) : "";
        }
        protected override void OnDropDown(EventArgs e) {
            // Recording and folder pickers may populate their choices in this event.
            base.OnDropDown(e);
            if (IsDisposed || !IsHandleCreated || DropDownStyle != ComboBoxStyle.DropDownList) return;
            popup.ShowList();
            InvalidateFrame();
        }
        protected override void OnDropDownClosed(EventArgs e) {
            popup.CloseList();
            InvalidateFrame();
            base.OnDropDownClosed(e);
        }
        protected override void OnSelectedIndexChanged(EventArgs e) {
            if (popup != null) popup.SetSelection(SelectedIndex);
            base.OnSelectedIndexChanged(e);
            Invalidate();
        }
        protected override void OnDrawItem(DrawItemEventArgs e) {
            if (DropDownStyle == ComboBoxStyle.DropDownList && e.Bounds.Width > 0 &&
                (e.State & DrawItemState.ComboBoxEdit) == 0) popup.DrawItem(e);
            base.OnDrawItem(e);
        }
        protected override void OnHandleDestroyed(EventArgs e) {
            popup.Detach();
            base.OnHandleDestroyed(e);
        }
        protected override void Dispose(bool disposing) {
            if (disposing) popup.Detach();
            base.Dispose(disposing);
        }
        protected override void OnMouseEnter(EventArgs e) { hovered = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hovered = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); InvalidateFrame(); }
        protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); InvalidateFrame(); }
        protected override void OnEnabledChanged(EventArgs e) {
            base.OnEnabledChanged(e);
            if (!Enabled) hovered = false;
            InvalidateFrame();
        }
        void InvalidateFrame() {
            Invalidate();
            if (Parent is RoundedInputFrame) Parent.Invalidate();
        }
        protected override void WndProc(ref Message m) {
            if (DropDownStyle == ComboBoxStyle.DropDownList && IsHandleCreated) {
                if (m.Msg == 0x0014) { m.Result = (IntPtr)1; return; } // WM_ERASEBKGND
                if (m.Msg == 0x000f) {
                    PaintStruct ps;
                    IntPtr dc = BeginPaint(Handle, out ps);
                    if (dc != IntPtr.Zero) {
                        try { using (var g = Graphics.FromHdc(dc)) PaintClosed(g); }
                        finally { EndPaint(Handle, ref ps); }
                    }
                    m.Result = IntPtr.Zero;
                    return;
                }
                if ((m.Msg == 0x0317 || m.Msg == 0x0318) && m.WParam != IntPtr.Zero) {
                    using (var g = Graphics.FromHdc(m.WParam)) PaintClosed(g);
                    m.Result = IntPtr.Zero;
                    return;
                }
            }
            base.WndProc(ref m);
        }
        void PaintClosed(Graphics g) {
            var p = Palette;
            using (var brush = new SolidBrush(FieldColor)) g.FillRectangle(brush, ClientRectangle);
            int start = UI.Px(this, 6), end = UI.Px(this, 22);
            var text = new Rectangle(start, 0, Math.Max(1, Width - start - end), Height);
            string value = ItemLabel(popup.Open ? popup.Selection : SelectedIndex);
            TextRenderer.DrawText(g, value, Font, text, Enabled ? p.Text : p.Muted,
                TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix |
                TextFormatFlags.SingleLine | TextFormatFlags.NoPadding);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            int x = Width - UI.Px(this, 12), y = Height / 2;
            float scale = UI.ScaleFor(this), dx = 4.5f * scale, dy = (popup.Open ? -2.25f : 2.25f) * scale;
            Color arrow = Highlighted || (Enabled && hovered) ? p.AccentText : p.Muted;
            using (var pen = new Pen(arrow, 1.65f * scale) {
                StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round
            }) g.DrawLines(pen, new[] { new PointF(x - dx, y - dy), new PointF(x, y + dy), new PointF(x + dx, y - dy) });
        }
    }
    internal sealed class RoundedGrid:DataGridView {
        readonly GridScrollThumb thumb;bool repaintQueued;float appliedScale=1f;int hoveredRow=-1;
        string emptyMessage = "";
        internal string EmptyMessage {
            get { return emptyMessage; }
            set {
                value = value ?? "";
                if (value == emptyMessage) return;
                emptyMessage = value;
                if (RowCount == 0) Invalidate();
            }
        }
        void DrawEmptyState(Graphics graphics, Palette palette, int right) {
            if (RowCount != 0 || emptyMessage.Length == 0) return;
            int inset = UI.Px(this, 12);
            int top = ColumnHeadersVisible ? ColumnHeadersHeight : 0;
            var area = new Rectangle(inset, top, right - 2 * inset, Height - top);
            if (area.Width < 1 || area.Height < Font.Height) return;
            var flags = TextFormatFlags.HorizontalCenter | TextFormatFlags.WordBreak
                | TextFormatFlags.NoPrefix | TextFormatFlags.EndEllipsis | TextFormatFlags.TextBoxControl;
            int height = TextRenderer.MeasureText(graphics, emptyMessage, Font, area.Size, flags).Height;
            area.Y += Math.Max(0, (area.Height - height) / 2);
            area.Height = Math.Min(area.Height, height);
            TextRenderer.DrawText(graphics, emptyMessage, Font, area,
                ModernUI.ColorLerp(palette.Muted, palette.Text, .35f), flags);
        }

        internal RoundedGrid(){DoubleBuffered=true;SetStyle(ControlStyles.ResizeRedraw,true);thumb=new GridScrollThumb(this);Controls.Add(thumb);}
        void SyncDpiMetrics(){
            float scale=UI.ScaleFor(this);if(Math.Abs(scale-appliedScale)<0.01f)return;
            float factor=scale/appliedScale;appliedScale=scale;
            RowTemplate.Height=Math.Max(24,(int)Math.Round(RowTemplate.Height*factor));
            ColumnHeadersHeight=Math.Max(28,(int)Math.Round(ColumnHeadersHeight*factor));
            foreach (DataGridViewColumn col in Columns)
                if (col.AutoSizeMode == DataGridViewAutoSizeColumnMode.None)
                    col.Width = Math.Max(col.MinimumWidth, (int)Math.Round(col.Width * factor));
            // Some dialogs populate the grid before a native handle exists.
            for (int i = 0; i < RowCount; i++) {
                var row = Rows.SharedRow(i);
                if (row.Index >= 0) row.Height = Math.Max(row.MinimumHeight, (int)Math.Round(row.Height * factor));
            }
        }
        protected override void OnVisibleChanged(EventArgs e) {
            base.OnVisibleChanged(e);
            if (Visible && Parent != null) SyncDpiMetrics();
        }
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
            int radius=Math.Max(4,(int)Math.Round(10*(UI.ScaleFor(this))));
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
                    DrawFlatCell(g,rect,fill,p.Text,imageColumn||actionColumn?"":Convert.ToString(cell.FormattedValue),column is DataGridViewCheckBoxColumn,Convert.ToString(cell.Value)=="True",p,rowIndex==hoveredRow,
                        column.DefaultCellStyle.WrapMode==DataGridViewTriState.True,cell.HasStyle?cell.Style.Font:null);
                    if(imageColumn&&cell.Value is Image){
                        int size=Math.Max(1,Math.Min(Math.Min(rect.Width,rect.Height)-4,(int)Math.Round(20*UI.ScaleFor(this))));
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
            DrawEmptyState(g,p,right);
            if(ColumnHeadersVisible&&ColumnHeadersHeight>1&&right>2)using(var pen=new Pen(Color.FromArgb(140,p.Line),1f))g.DrawLine(pen,0,ColumnHeadersHeight-1,right,ColumnHeadersHeight-1);
            g.Restore(saved);
        }
        void DrawFlatCell(Graphics g,Rectangle rect,Color fill,Color text,string value,bool check,bool on,Palette p,bool hover,bool multiline=false,Font cellFont=null){
            if(rect.Width<=0||rect.Height<=0)return;var background=rect;background.Inflate(1,1);using(var brush=new SolidBrush(fill))g.FillRectangle(brush,background);
            if(check){
                int boxSize=Math.Max(14,(int)Math.Round(16*(UI.ScaleFor(this))));
                var box=new Rectangle(rect.Left+(rect.Width-boxSize)/2,rect.Top+(rect.Height-boxSize)/2,boxSize,boxSize);g.SmoothingMode=SmoothingMode.AntiAlias;
                Color border=on?p.Accent:hover?ModernUI.ColorLerp(p.Line,p.Accent,0.65f):p.Line;
                using(var path=RoundedTrayMenu.Shape(box,4))using(var brush=new SolidBrush(on?p.Accent:p.Surface))using(var pen=new Pen(border)){g.FillPath(brush,path);g.DrawPath(pen,path);}
                if(on)using(var pen=new Pen(p.OnAccent,Math.Max(1.7f,boxSize/8f))){pen.StartCap=pen.EndCap=LineCap.Round;pen.LineJoin=LineJoin.Round;g.DrawLines(pen,new[]{new PointF(box.Left+boxSize*0.23f,box.Top+boxSize*0.5f),new PointF(box.Left+boxSize*0.43f,box.Top+boxSize*0.7f),new PointF(box.Left+boxSize*0.79f,box.Top+boxSize*0.3f)});}
            }else{
                int pad=Math.Max(4,(int)Math.Round(5*(UI.ScaleFor(this))));
                cellFont = cellFont ?? Font;
                rect.Inflate(-pad,0);
                if(rect.Width<=0)return;
                bool path = !multiline && value != null && value.Length > 2 &&
                    ((value[1] == ':' && (value[2] == '\\' || value[2] == '/')) || value.StartsWith(@"\\", StringComparison.Ordinal));
                var flags = TextFormatFlags.NoPrefix | (path ? TextFormatFlags.PathEllipsis : TextFormatFlags.EndEllipsis);
                if(multiline){
                    flags|=TextFormatFlags.WordBreak|TextFormatFlags.TextBoxControl;
                    int h=TextRenderer.MeasureText(g,value,cellFont,new Size(rect.Width,Int32.MaxValue),flags).Height;
                    rect.Y+=Math.Max(0,(rect.Height-h)/2);
                    rect.Height=Math.Min(h,rect.Height);
                }else flags|=TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine;
                TextRenderer.DrawText(g,value,cellFont,rect,text,flags);
            }
        }
        protected override void OnPaint(PaintEventArgs e){
            base.OnPaint(e);PaintFlatCells(e.Graphics);UpdateThumb();if(Width<24||Height<24)return;var palette=Tag as Palette??Palette.Find("浅樱粉");e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
            int radius=Math.Max(4,(int)Math.Round(10*(UI.ScaleFor(this))));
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
        int ThumbWidth {get{return Math.Max(6,(int)Math.Round(6*UI.ScaleFor(this)));}}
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
