using System;using System.IO;using System.Text;using System.Linq;using System.Collections.Generic;using System.Drawing;using System.Windows.Forms;namespace Xiaolu.Desktop {
    sealed class RoundedTrayMenu:ContextMenuStrip {
        internal const int MenuWidth=280,ItemHeight=46;
        Palette palette;
        public RoundedTrayMenu(){
            Font=new Font("Microsoft YaHei UI",11.5f,FontStyle.Regular);
            ShowImageMargin=false;ShowCheckMargin=false;BackColor=Color.White;
            Padding=new Padding(8,8,8,8);MinimumSize=new Size(MenuWidth,0);Renderer=new RoundedTrayRenderer();
        }
        internal void FitToToolbarButton(Control button){
            float scale=button.DeviceDpi/96f;
            int inset=(int)Math.Round(7*scale), width=(int)Math.Round(208*scale);
            int height=Math.Max((int)Math.Round(36*scale),button.Font.Height+inset*2);
            SuspendLayout();
            try{
                Font=button.Font;
                Padding=new Padding(inset);
                MinimumSize=new Size(width,0);
                foreach(ToolStripItem item in Items)
                    item.Size=new Size(width-Padding.Horizontal,item is ToolStripSeparator?inset+2:height);
            }finally{ResumeLayout(true);}
        }
        internal void ApplyTheme(Palette value){
            palette=value??Palette.Find("浅樱粉");
            BackColor=palette.Surface;
            Renderer=new RoundedTrayRenderer(palette);
            foreach(ToolStripItem item in Items){
                item.ForeColor=Convert.ToString(item.Tag)=="exit"?Color.FromArgb(222,66,87):palette.Text;
                var parent=item as ToolStripMenuItem;
                if(parent!=null&&parent.HasDropDownItems&&parent.DropDown is RoundedTrayMenu)((RoundedTrayMenu)parent.DropDown).ApplyTheme(palette);
            }
        }
        internal static System.Drawing.Drawing2D.GraphicsPath Shape(Rectangle rect,int radius){
            var p=new System.Drawing.Drawing2D.GraphicsPath();int d=Math.Max(2,Math.Min(radius*2,Math.Min(rect.Width,rect.Height)));
            p.AddArc(rect.Left,rect.Top,d,d,180,90);p.AddArc(rect.Right-d,rect.Top,d,d,270,90);
            p.AddArc(rect.Right-d,rect.Bottom-d,d,d,0,90);p.AddArc(rect.Left,rect.Bottom-d,d,d,90,90);p.CloseFigure();return p;
        }
        protected override void OnItemAdded(ToolStripItemEventArgs e){
            base.OnItemAdded(e);e.Item.AutoSize=false;e.Item.Size=new Size(MenuWidth-16,e.Item is ToolStripSeparator?17:ItemHeight);
            e.Item.Margin=Padding.Empty;
            e.Item.ForeColor=Convert.ToString(e.Item.Tag)=="exit"?Color.FromArgb(222,66,87):(palette!=null?palette.Text:Color.FromArgb(42,46,53));
        }
        protected override void OnSizeChanged(EventArgs e){
            base.OnSizeChanged(e);if(Width<24||Height<24)return;
            using(var shape=Shape(new Rectangle(0,0,Width,Height),12)){
                var old=Region;Region=new Region(shape);if(old!=null)old.Dispose();
            }
        }
    }
    sealed class RoundedTrayRenderer:ToolStripProfessionalRenderer {
        readonly Palette palette;
        public RoundedTrayRenderer(Palette value=null){palette=value;RoundedEdges=false;}
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e){e.Graphics.Clear(palette!=null?palette.Surface:Color.White);}
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e){
            e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using(var p=RoundedTrayMenu.Shape(new Rectangle(0,0,e.ToolStrip.Width-1,e.ToolStrip.Height-1),12))
            using(var pen=new Pen(palette!=null?palette.Line:Color.FromArgb(222,226,232)))e.Graphics.DrawPath(pen,p);
        }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e){
            if(!e.Item.Selected)return;e.Graphics.SmoothingMode=System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            using(var p=RoundedTrayMenu.Shape(new Rectangle(0,2,e.Item.Width-1,e.Item.Height-4),8))
            using(var b=new SolidBrush(palette!=null?palette.Selection:Color.FromArgb(241,243,247)))e.Graphics.FillPath(b,p);
        }
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e){if(palette!=null)e.ArrowColor=palette.Text;base.OnRenderArrow(e);}
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e){
            using(var p=new Pen(palette!=null?palette.Line:Color.FromArgb(234,237,242)))e.Graphics.DrawLine(p,8,e.Item.Height/2,e.Item.Width-8,e.Item.Height/2);
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e){
            TextRenderer.DrawText(e.Graphics,e.Text,e.TextFont,new Rectangle(16,0,e.Item.Width-30,e.Item.Height),e.Item.Enabled?e.Item.ForeColor:(palette!=null?palette.Muted:Color.Gray),
                TextFormatFlags.Left|TextFormatFlags.VerticalCenter|TextFormatFlags.NoPrefix|TextFormatFlags.SingleLine);
        }
    }
    static class LogStore {
        internal const long FileLimit=2*1024*1024,TotalLimit=20*1024*1024;
        internal const int KeepDays=14,KeepCount=100;
        internal static void Cleanup(IEnumerable<string> directories,string active,DateTime now){
            var files=new List<FileInfo>();
            string ownStem=active==null?null:System.Text.RegularExpressions.Regex.Replace(active,@"(?:-part\d+)?\.txt$","");
            foreach(string directory in directories){
                try{if(Directory.Exists(directory))files.AddRange(new DirectoryInfo(directory).GetFiles("run-*.txt",SearchOption.TopDirectoryOnly));}catch(IOException){}catch(UnauthorizedAccessException){}
            }
            long total=0;int count=0;
            foreach(var file in files.OrderByDescending(f=>f.LastWriteTimeUtc)){
                try{
                    // Keep the current file and logs recently written by another live version.
                    bool ownPart=ownStem!=null&&(String.Equals(file.FullName,ownStem+".txt",StringComparison.OrdinalIgnoreCase)||file.FullName.StartsWith(ownStem+"-part",StringComparison.OrdinalIgnoreCase));
                    bool protectedFile=String.Equals(file.FullName,active,StringComparison.OrdinalIgnoreCase)||(!ownPart&&file.LastWriteTimeUtc>now.ToUniversalTime().AddMinutes(-10));
                    count++;total+=file.Length;
                    if(!protectedFile&&(file.LastWriteTimeUtc<now.ToUniversalTime().AddDays(-KeepDays)||count>KeepCount||total>TotalLimit)){
                        long size=file.Length;file.Delete();count--;total-=size;
                    }
                }catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }
        internal static string Append(string current,string stem,string line){
            byte[] bytes=new UTF8Encoding(false).GetBytes(line+Environment.NewLine);
            if(File.Exists(current)&&new FileInfo(current).Length+bytes.Length>FileLimit){
                int part=1;do{current=stem+"-part"+(part++).ToString("D3")+".txt";}while(File.Exists(current)&&new FileInfo(current).Length+bytes.Length>FileLimit);
            }
            using(var stream=new FileStream(current,FileMode.Append,FileAccess.Write,FileShare.ReadWrite))stream.Write(bytes,0,bytes.Length);
            return current;
        }
    }

}
