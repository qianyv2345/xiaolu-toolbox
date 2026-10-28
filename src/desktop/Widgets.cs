using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace Xiaolu.Desktop {
    internal sealed class Palette {
        internal string Name;internal Color Background,Surface,Text,Muted,Line,Accent,Selection;
        internal Palette(string name,string background,string surface,string text,string muted,string line,string accent,string selection){Name=name;Background=C(background);Surface=C(surface);Text=C(text);Muted=C(muted);Line=C(line);Accent=C(accent);Selection=C(selection);}
        static Color C(string hex){return ColorTranslator.FromHtml(hex);}
        internal static readonly Palette[] All={
            new Palette("曜石黑","#17191E","#22252C","#EEEEF3","#A3A9B6","#383D48","#879DF5","#394362"),
            new Palette("纯净白","#F4F5F8","#FFFFFF","#252A35","#778091","#DDE1E9","#5E76D6","#E5EBFF"),
            new Palette("石墨灰","#26282D","#31343B","#F0F1F5","#ADB3C0","#484D58","#5A8DEE","#4A5363"),
            new Palette("雾霭蓝","#EDF3FA","#FCFDFF","#24354E","#72839B","#CCD9EB","#5C87C6","#DEEAFB"),
            new Palette("浅樱粉","#F6EDF2","#FFFFFF","#3E222D","#916575","#E5D3DB","#FC6C85","#FFE6EE"),
            new Palette("浅薄荷","#EFF8F3","#FCFFFD","#2B493B","#7B9587","#CFE4D6","#3DA574","#DCEFE3"),
            new Palette("香草暖咖","#FAF7F4","#FFFFFF","#362C29","#8B7C76","#E7DDD6","#C07A46","#F2EAE4")};
        internal static Palette Find(string name){foreach(var p in All)if(p.Name==name)return p;if(name=="达芬奇经典")return Find("香草暖咖");return All[4];}
        internal void Apply(Control root){
            root.BackColor=root is TextBoxBase||root is ComboBox||root is DataGridView?Surface:Background;root.ForeColor=Text;
            var check=root as SoftCheckBox;if(check!=null){check.Palette=this;check.Invalidate();}
            var progress=root as SoftProgressBar;if(progress!=null){progress.Palette=this;progress.Invalidate();}
            var button=root as SoftButton;if(button!=null){button.Palette=this;button.Invalidate();}
            var card=root as RoundCardPanel;if(card!=null){card.Palette=this;card.Invalidate();}
            var badge=root as StatusBadge;if(badge!=null){badge.Palette=this;badge.Invalidate();}
            var frame=root as RoundedInputFrame;if(frame!=null){frame.Palette=this;frame.Invalidate();}
            var textArea=root as RoundedTextArea;if(textArea!=null)textArea.ApplyPalette(this);
            var combo=root as ComboBox;if(combo!=null){combo.Tag=this;var rounded=combo as SoftComboBox;if(rounded!=null)rounded.Palette=this;combo.Invalidate();}
            var grid=root as DataGridView;if(grid!=null){grid.Tag=this;grid.CellBorderStyle=DataGridViewCellBorderStyle.None;grid.AdvancedCellBorderStyle.All=DataGridViewAdvancedCellBorderStyle.None;grid.AdvancedColumnHeadersBorderStyle.All=DataGridViewAdvancedCellBorderStyle.None;grid.BackgroundColor=Surface;grid.GridColor=Surface;grid.DefaultCellStyle.BackColor=Surface;grid.DefaultCellStyle.ForeColor=Text;grid.DefaultCellStyle.SelectionBackColor=Selection;grid.DefaultCellStyle.SelectionForeColor=Text;grid.AlternatingRowsDefaultCellStyle.BackColor=Background;grid.ColumnHeadersDefaultCellStyle.BackColor=Background;grid.ColumnHeadersDefaultCellStyle.ForeColor=Muted;grid.EnableHeadersVisualStyles=false;}
            foreach(Control child in root.Controls)Apply(child);
        }
    }
    internal sealed class SoftButton:Button {
        internal Palette Palette;internal bool Primary,Navigation,Active,Ghost,Danger,ExternalIndicator;internal string Icon;
        internal float SelectionProgress=-1;readonly OwnedIconFont iconFont=new OwnedIconFont();
        bool pressed;float hoverRatio=0f,targetHover=0f;Timer hoverTimer;
        public SoftButton(){FlatStyle=FlatStyle.Flat;FlatAppearance.BorderSize=0;Height=38;Width=120;Cursor=Cursors.Hand;SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);}
        void UpdateHover(bool enter){
            targetHover=enter?1f:0f;
            if(hoverTimer==null){
                hoverTimer=new Timer{Interval=16};
                hoverTimer.Tick+=(s,e)=>{
                    if(Math.Abs(hoverRatio-targetHover)<0.05f){
                        hoverRatio=targetHover;
                        hoverTimer.Stop();
                    }else{
                        hoverRatio+=(targetHover-hoverRatio)*0.20f;
                    }
                    Invalidate();
                };
            }
            if(!hoverTimer.Enabled)hoverTimer.Start();
        }
        protected override void OnMouseEnter(EventArgs e){base.OnMouseEnter(e);UpdateHover(true);}
        protected override void OnMouseLeave(EventArgs e){base.OnMouseLeave(e);pressed=false;UpdateHover(false);}
        protected override void OnMouseDown(MouseEventArgs e){base.OnMouseDown(e);pressed=true;Invalidate();}
        protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);pressed=false;Invalidate();}
        protected override void OnGotFocus(EventArgs e){base.OnGotFocus(e);Invalidate();}
        protected override void OnLostFocus(EventArgs e){base.OnLostFocus(e);Invalidate();}
        protected override void OnChangeUICues(UICuesEventArgs e){base.OnChangeUICues(e);Invalidate();}
        protected override void Dispose(bool disposing){if(disposing){if(hoverTimer!=null)hoverTimer.Dispose();iconFont.Dispose();}base.Dispose(disposing);}
        protected override void OnVisibleChanged(EventArgs e){base.OnVisibleChanged(e);if(!Visible){if(hoverTimer!=null)hoverTimer.Stop();hoverRatio=targetHover=0;pressed=false;}}
        protected override void OnPaint(PaintEventArgs e){
            float selection=SelectionProgress>=0?SelectionProgress:(Active?1f:0f);
            var p=Palette??Xiaolu.Desktop.Palette.Find("纯净白");e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;e.Graphics.Clear(Parent==null?p.Background:Parent.BackColor);
            Rectangle rect=new Rectangle(0,0,Width-1,Height-1);if(rect.Width<2||rect.Height<2)return;
            using(var path=RoundedTrayMenu.Shape(rect,Navigation?9:8)){
                if(Primary&&!Enabled){
                    using(var brush=new SolidBrush(p.Selection))e.Graphics.FillPath(brush,path);
                }else if(Primary){
                    Color c1=p.Accent,c2=Color.FromArgb(Math.Min(255,p.Accent.R+15),Math.Min(255,p.Accent.G+50),Math.Min(255,p.Accent.B+45));
                    if(pressed){c1=Color.FromArgb(Math.Max(0,c1.R-30),Math.Max(0,c1.G-30),Math.Max(0,c1.B-30));c2=Color.FromArgb(Math.Max(0,c2.R-30),Math.Max(0,c2.G-30),Math.Max(0,c2.B-30));}
                    else if(hoverRatio>0.01f){c1=ModernUI.ColorLerp(c1,Color.FromArgb(Math.Min(255,c1.R+20),Math.Min(255,c1.G+20),Math.Min(255,c1.B+20)),hoverRatio);}
                    using(var brush=new LinearGradientBrush(rect,c1,c2,135f))e.Graphics.FillPath(brush,path);
                }else if(Navigation){
                    Color background=Parent==null?p.Background:Parent.BackColor;
                    Color idle=ModernUI.ColorLerp(background,p.Selection,hoverRatio*0.6f);
                    Color c1=ModernUI.ColorLerp(idle,p.Selection,selection),c2=ModernUI.ColorLerp(idle,Color.FromArgb(Math.Min(255,p.Selection.R+10),Math.Min(255,p.Selection.G+10),Math.Min(255,p.Selection.B+12)),selection);
                    using(var brush=new LinearGradientBrush(rect,c1,c2,90f))e.Graphics.FillPath(brush,path);
                }else{
                    Color baseFill=(Navigation||Ghost)?Color.Transparent:p.Surface;
                    Color targetFill=p.Selection;
                    Color fill=ModernUI.ColorLerp(baseFill,targetFill,hoverRatio);
                    if(pressed&&Enabled&&fill!=Color.Transparent){int r=Math.Max(0,fill.R-20),g=Math.Max(0,fill.G-20),b=Math.Max(0,fill.B-20);fill=Color.FromArgb(fill.A,r,g,b);}
                    using(var brush=new SolidBrush(fill)){
                        e.Graphics.FillPath(brush,path);
                        if(!Navigation&&!Ghost)using(var pen=new Pen(p.Line))e.Graphics.DrawPath(pen,path);
                    }
                }
            }
            if(Navigation&&Active&&!ExternalIndicator){
                Rectangle pillRect=new Rectangle(4,(Height-20)/2,3,20);
                Color pEnd=Color.FromArgb(Math.Min(255,p.Accent.R+22),Math.Min(255,p.Accent.G+16),Math.Min(255,p.Accent.B+18));
                using(var pill=RoundedTrayMenu.Shape(pillRect,2))using(var pillBrush=new LinearGradientBrush(pillRect,p.Accent,pEnd,90f))e.Graphics.FillPath(pillBrush,pill);
            }
            Color fg=!Enabled?p.Muted:Primary?Color.White:Danger?Color.FromArgb(215,55,65):Navigation?ModernUI.ColorLerp(p.Text,p.Accent,selection):p.Text;
            int textLeft=Navigation?18:4;
            if(!String.IsNullOrEmpty(Icon)){
                {
                    var icFont=iconFont.Get(Font.Size+1);
                    int icWidth=20,icLeft=Navigation?14:8;Rectangle icRect=new Rectangle(icLeft,0,icWidth,Height);
                    TextRenderer.DrawText(e.Graphics,Icon,icFont,icRect,fg,TextFormatFlags.NoPadding|TextFormatFlags.VerticalCenter|TextFormatFlags.HorizontalCenter|TextFormatFlags.SingleLine);
                    textLeft=icLeft+icWidth+4;
                }
            }
            TextRenderer.DrawText(e.Graphics,Text,Font,new Rectangle(textLeft,0,Math.Max(1,Width-(textLeft+4)),Height),fg,TextFormatFlags.VerticalCenter|TextFormatFlags.SingleLine|(Navigation?TextFormatFlags.Left:TextFormatFlags.HorizontalCenter));
            if(Focused&&ShowFocusCues)ModernUI.DrawKeyboardFocus(e.Graphics,ClientRectangle,Primary?Color.White:p.Accent,3);
        }
    }
    internal static class UI {
        internal static SoftButton Button(string text,EventHandler action=null,int width=120,bool primary=false){var button=new SoftButton{Text=text,Width=width,Primary=primary,Margin=new Padding(0,0,8,0)};if(action!=null)button.Click+=action;return button;}
        internal static Label Label(string text,int width=100){return new Label{Text=text,AutoSize=false,Width=width,Height=32,TextAlign=ContentAlignment.MiddleLeft,Margin=new Padding(0,2,8,0)};}
        internal static FlowLayoutPanel Row(params Control[] controls){var row=new FlowLayoutPanel{Dock=DockStyle.Fill,WrapContents=false,Padding=new Padding(0,4,0,4),Margin=Padding.Empty};foreach(var control in controls)row.Controls.Add(control is TextBox||control is ComboBox||control is NumericUpDown?(Control)new RoundedInputFrame(control):control);return row;}
        internal static TableLayoutPanel Stack(Control parent,params int[] heights){
            var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=heights.Length,Padding=new Padding(18),Margin=Padding.Empty};layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            foreach(int height in heights)layout.RowStyles.Add(height==0?new RowStyle(SizeType.Percent,100):new RowStyle(SizeType.Absolute,height));parent.Controls.Add(layout);return layout;
        }
        internal static ComboBox Combo(int width,params string[] items){
            var box=new SoftComboBox{DropDownStyle=ComboBoxStyle.DropDownList,FlatStyle=FlatStyle.Flat,DrawMode=DrawMode.OwnerDrawFixed,ItemHeight=25,DropDownHeight=400,Width=width,Margin=new Padding(0,1,8,0)};
            box.DrawItem+=(s,e)=>{if(e.Bounds.Width<=0)return;var p=box.Tag as Palette??Palette.Find("浅樱粉");bool selected=(e.State&DrawItemState.Selected)!=0;using(var brush=new SolidBrush(selected?p.Selection:p.Surface))e.Graphics.FillRectangle(brush,e.Bounds);int index=e.Index>=0?e.Index:box.SelectedIndex;string text=index>=0&&index<box.Items.Count?Convert.ToString(box.Items[index]):"";TextRenderer.DrawText(e.Graphics,text,box.Font,new Rectangle(e.Bounds.Left+7,e.Bounds.Top,e.Bounds.Width-9,e.Bounds.Height),box.Enabled?p.Text:p.Muted,TextFormatFlags.VerticalCenter|TextFormatFlags.EndEllipsis|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine);};
            box.Items.AddRange(items);if(items.Length>0)box.SelectedIndex=0;return box;
        }
        internal static TextBox Text(int width=180){return new TextBox{Width=width,Margin=new Padding(0,5,8,0)};}
        internal static NumericUpDown Number(int value,int min=0,int max=1000000000,int width=110){return new NumericUpDown{Minimum=min,Maximum=max,Value=value,Width=width,Margin=new Padding(0,4,8,0)};}
        internal static DataGridView Grid(){
            var grid=new RoundedGrid{Dock=DockStyle.Fill,AllowUserToAddRows=false,AllowUserToDeleteRows=false,AllowUserToResizeRows=false,AutoGenerateColumns=false,AutoSizeColumnsMode=DataGridViewAutoSizeColumnsMode.Fill,RowHeadersVisible=false,SelectionMode=DataGridViewSelectionMode.FullRowSelect,MultiSelect=true,ReadOnly=true,BorderStyle=BorderStyle.None,CellBorderStyle=DataGridViewCellBorderStyle.None,ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.None,ColumnHeadersHeight=40,ColumnHeadersHeightSizeMode=DataGridViewColumnHeadersHeightSizeMode.DisableResizing,RowTemplate={Height=34},Margin=new Padding(0,8,0,8)};
            grid.CellPainting+=(s,e)=>{
                if(e.RowIndex<0||e.ColumnIndex<0||!(grid.Columns[e.ColumnIndex] is DataGridViewCheckBoxColumn))return;
                using(var background=new SolidBrush((e.State&DataGridViewElementStates.Selected)!=0?e.CellStyle.SelectionBackColor:e.CellStyle.BackColor))e.Graphics.FillRectangle(background,e.CellBounds);var p=grid.Tag as Palette??Palette.Find("浅樱粉");bool on=Convert.ToBoolean(e.Value??false);var rect=new Rectangle(e.CellBounds.Left+(e.CellBounds.Width-16)/2,e.CellBounds.Top+(e.CellBounds.Height-16)/2,16,16);e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;
                using(var shape=RoundedTrayMenu.Shape(rect,4))using(var brush=new SolidBrush(on?p.Accent:p.Surface))using(var pen=new Pen(on?p.Accent:p.Line)){e.Graphics.FillPath(brush,shape);e.Graphics.DrawPath(pen,shape);}
                if(on)using(var pen=new Pen(Color.White,2)){e.Graphics.DrawLines(pen,new[]{new Point(rect.Left+4,rect.Top+8),new Point(rect.Left+7,rect.Top+11),new Point(rect.Left+12,rect.Top+5)});}e.Handled=true;
            };return grid;
        }
        internal static void Column(DataGridView grid,string name,string title,int width=100){grid.Columns.Add(new DataGridViewTextBoxColumn{Name=name,HeaderText=title,FillWeight=width,SortMode=DataGridViewColumnSortMode.NotSortable});}
        internal static void CheckColumn(DataGridView grid){grid.Columns.Add(new DataGridViewCheckBoxColumn{Name="checked",HeaderText="全选",Width=62,AutoSizeMode=DataGridViewAutoSizeColumnMode.None,SortMode=DataGridViewColumnSortMode.NotSortable});}
        internal static Form Dialog(Form owner,string title,int width=1100,int height=700){return new ThemedForm{Text=title,Icon=owner.Icon,Font=owner.Font,StartPosition=FormStartPosition.CenterParent,Size=new Size(width,height),MinimumSize=new Size(800,520)};}
    }
    internal static class FolderPicker {
        [ComImport,Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]class FileOpenDialog{}
        [ComImport,Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]interface IShellItem{
            void BindToHandler(IntPtr a,IntPtr b,ref Guid c,out IntPtr d);void GetParent(out IShellItem item);void GetDisplayName(uint kind,out IntPtr text);void GetAttributes(uint mask,out uint attrs);void Compare(IShellItem item,uint hint,out int order);
        }
        [ComImport,Guid("D57C7288-D4AD-4768-BE02-9D969532D960"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]interface IFileOpenDialog{
            [PreserveSig]int Show(IntPtr owner);void SetFileTypes(uint count,IntPtr specs);void SetFileTypeIndex(uint index);void GetFileTypeIndex(out uint index);void Advise(IntPtr sink,out uint cookie);void Unadvise(uint cookie);
            void SetOptions(uint options);void GetOptions(out uint options);void SetDefaultFolder(IShellItem item);void SetFolder(IShellItem item);void GetFolder(out IShellItem item);void GetCurrentSelection(out IShellItem item);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)]string value);void GetFileName(out IntPtr value);void SetTitle([MarshalAs(UnmanagedType.LPWStr)]string title);void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)]string title);void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)]string title);
            void GetResult(out IShellItem item);void AddPlace(IShellItem item,uint alignment);void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)]string ext);void Close(int result);void SetClientGuid(ref Guid id);void ClearClientData();void SetFilter(IntPtr filter);void GetResults(out IShellItemArray results);void GetSelectedItems(out IntPtr results);
        }
        [DllImport("shell32.dll",CharSet=CharSet.Unicode,PreserveSig=false)]static extern void SHCreateItemFromParsingName(string path,IntPtr context,ref Guid iid,[MarshalAs(UnmanagedType.Interface)]out IShellItem item);
        [ComImport,Guid("B63EA76D-1F85-456F-A19C-48159EFA858B"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]interface IShellItemArray{
            void BindToHandler(IntPtr context,ref Guid handler,ref Guid iid,out IntPtr value);void GetPropertyStore(int flags,ref Guid iid,out IntPtr value);void GetPropertyDescriptionList(IntPtr key,ref Guid iid,out IntPtr value);void GetAttributes(uint flags,uint mask,out uint attributes);void GetCount(out uint count);void GetItemAt(uint index,out IShellItem item);void EnumItems(out IntPtr enumerator);
        }
        internal static string Choose(IWin32Window owner,string title,string initial){var paths=ChooseFolders(owner,title,initial,false);return paths==null||paths.Length==0?null:paths[0];}
        internal static string[] ChooseMany(IWin32Window owner,string title,string initial){return ChooseFolders(owner,title,initial,true);}
        static string ItemPath(IShellItem item){IntPtr path;item.GetDisplayName(0x80058000,out path);try{return Marshal.PtrToStringUni(path);}finally{Marshal.FreeCoTaskMem(path);}}
        static string[] ChooseFolders(IWin32Window owner,string title,string initial,bool multiple){
            object dialog=null;try{
                dialog=new FileOpenDialog();var picker=(IFileOpenDialog)dialog;uint flags;picker.GetOptions(out flags);picker.SetOptions(flags|0x20|0x40|0x800|0x1000|(multiple?0x200u:0u));picker.SetTitle(title);picker.SetOkButtonLabel(multiple?"选择文件夹":"选择此文件夹");
                if(!String.IsNullOrWhiteSpace(initial)&&System.IO.Directory.Exists(initial)){
                    IShellItem start;Guid iid=typeof(IShellItem).GUID;SHCreateItemFromParsingName(initial,IntPtr.Zero,ref iid,out start);try{picker.SetFolder(start);}finally{Marshal.ReleaseComObject(start);}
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
