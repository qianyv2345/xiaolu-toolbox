using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    // Keep ToolStrip's native command routing, accessibility and submenu keyboard navigation.
    // Only the geometry and painting are shared by the tray, toolbar and floating menus.
    internal sealed partial class RoundedTrayMenu : ContextMenuStrip {
        readonly Font menuFont = new Font("Microsoft YaHei UI", 10f);
        readonly OwnedIconFont icons = new OwnedIconFont();
        readonly Dictionary<ToolStripItem, string> overflowTips = new Dictionary<ToolStripItem, string>();
        bool toolbar;
        Point? requestedPoint;
        Rectangle openingArea;

        internal Palette Colors { get; private set; }
        internal Font IconFont { get { return icons.Get(Font.SizeInPoints * 1.2f); } }

        public RoundedTrayMenu() {
            Font = menuFont;
            ShowImageMargin = ShowCheckMargin = false;
            ShowItemToolTips = true;
            Renderer = new RoundedTrayRenderer(this);
            ApplyTheme(Palette.Find("浅樱粉"));
        }

        internal void FitToToolbarButton(Control button) {
            toolbar = true;
            Font = button.Font;
        }

        internal void ApplyTheme(Palette value) {
            Colors = value ?? Palette.Find("浅樱粉");
            BackColor = Colors.Surface;
            ForeColor = Colors.Text;
            foreach (ToolStripItem item in Items) {
                item.ForeColor = MenuCaption.Ink(Colors, item);
                var parent = item as ToolStripMenuItem;
                if (parent == null || !parent.HasDropDownItems) continue;
                var child = parent.DropDown as RoundedTrayMenu;
                if (child != null) child.ApplyTheme(Colors);
            }
            Invalidate();
        }

        // ToolStripDropDownMenu reapplies DefaultPadding every time it measures its columns.
        protected override Padding DefaultPadding {
            get { return new Padding(0, UI.Px(this, 6), 0, UI.Px(this, 6)); }
        }

        // WinForms can move a popup across a monitor seam before raising Opening.
        // Capture the original point for mouse/context popups, including negative X.
        public new void Show(Point screenLocation) {
            requestedPoint = screenLocation;
            try { base.Show(screenLocation); }
            finally { requestedPoint = null; }
        }

        Rectangle WorkingArea() {
            if (OwnerItem != null && OwnerItem.Owner != null)
                return Screen.FromControl(OwnerItem.Owner).WorkingArea;
            if (requestedPoint.HasValue) return Screen.FromPoint(requestedPoint.Value).WorkingArea;
            if (SourceControl != null) return Screen.FromControl(SourceControl).WorkingArea;
            // NotifyIcon supplies no SourceControl and positions its own tray menu.
            return Screen.FromPoint(Cursor.Position).WorkingArea;
        }
        protected override void OnOpening(CancelEventArgs e) {
            // Recording, script and subtitle handlers rebuild items in Opening.
            base.OnOpening(e);
            if (e.Cancel) return;
            tracking = dragging = hover = false;
            wheelRemainder = 0;
            var parent = OwnerItem == null ? null : OwnerItem.Owner as RoundedTrayMenu;
            if (parent != null && Colors != parent.Colors) ApplyTheme(parent.Colors);
            openingArea = WorkingArea();
            FitItems(openingArea);
        }

        void FitItems(Rectangle area) {
            var entries = Items.OfType<ToolStripMenuItem>().Where(item => item.Available).ToArray();
            if (entries.Length == 0) return;
            int edge = UI.Px(this, 4);
            int maxHeight = Math.Max(1, area.Height - edge * 2);
            int maxWidth = Math.Max(1, Math.Min(UI.Px(this, 480), area.Width - edge * 2));
            overflow = false;
            int width = UI.Px(this, OwnerItem != null ? 148 : toolbar ? 184 : 212);
            int textHeight = Font.Height;
            foreach (var item in entries) {
                var size = MenuCaption.Measure(item);
                width = Math.Max(width, size.Width + MenuCaption.SideSpace(this, item));
                textHeight = Math.Max(textHeight, size.Height);
            }

            int divider = UI.Px(this, 11);
            int space = maxHeight - DefaultPadding.Vertical - Items.OfType<ToolStripSeparator>().Count(i => i.Available) * divider;
            int desired = Math.Min(UI.Px(this, toolbar ? 36 : 38), space / entries.Length);
            rowHeight = Math.Max(Math.Max(UI.Px(this, 32), textHeight + UI.Px(this, 12)), desired);

            overflow = entries.Length * rowHeight > space;
            width = Math.Min(width + Gutter, maxWidth);
            SuspendLayout();
            try {
                // Keep the menu and its native hit targets exactly as wide as the painted rows.
                MaximumSize = Size.Empty;
                MinimumSize = new Size(width, 0);
                MaximumSize = new Size(width, maxHeight);
                Padding = DefaultPadding;
                foreach (ToolStripItem item in Items) {
                    item.AutoSize = false;
                    item.Margin = Padding.Empty;
                    item.Size = new Size(width, item is ToolStripSeparator ? divider : rowHeight);
                    item.ForeColor = MenuCaption.Ink(Colors, item);
                    if (!item.Available || !(item is ToolStripMenuItem)) continue;
                    if (width == maxWidth && MenuCaption.Measure(item).Width > width - MenuCaption.SideSpace(this, item)
                        && String.IsNullOrEmpty(item.ToolTipText)) {
                        item.ToolTipText = MenuCaption.Text(item);
                        overflowTips[item] = item.ToolTipText;
                    }
                }
            } finally { ResumeLayout(true); }
        }

        protected override void OnOpened(EventArgs e) {
            // NotifyIcon may place its menu in the taskbar, and a submenu can grow
            // in Opening after WinForms has already chosen a side using the old width.
            var area = openingArea;
            int edge = UI.Px(this, 4);
            area.Inflate(-edge, -edge);
            var origin = requestedPoint ?? Location;
            int x = origin.X, y = origin.Y;
            if (OwnerItem != null && OwnerItem.Owner != null) {
                var parent = OwnerItem.Owner;
                var row = parent.RectangleToScreen(OwnerItem.Bounds);
                int right = area.Right - parent.Right, left = parent.Left - area.Left;
                x = right >= Width || right >= left ? parent.Right - 1 : parent.Left - Width + 1;
                y = row.Top - Padding.Top;
            }
            Location = new Point(Math.Max(area.Left, Math.Min(x, area.Right - Width)),
                                 Math.Max(area.Top, Math.Min(y, area.Bottom - Height)));
            base.OnOpened(e);
        }

        protected override void OnClosed(ToolStripDropDownClosedEventArgs e) {
            foreach (var pair in overflowTips)
                if (!pair.Key.IsDisposed && pair.Key.ToolTipText == pair.Value) pair.Key.ToolTipText = "";
            overflowTips.Clear();
            base.OnClosed(e);
        }

        internal static GraphicsPath Shape(Rectangle rect, int radius) {
            var p = new GraphicsPath();
            int d = Math.Max(2, Math.Min(radius * 2, Math.Min(rect.Width, rect.Height)));
            p.AddArc(rect.Left, rect.Top, d, d, 180, 90);
            p.AddArc(rect.Right - d, rect.Top, d, d, 270, 90);
            p.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
            p.AddArc(rect.Left, rect.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        protected override void OnSizeChanged(EventArgs e) {
            base.OnSizeChanged(e);
            if (Width < 24 || Height < 24) return;
            using (var shape = Shape(ClientRectangle, UI.Px(this, 12))) {
                var previous = Region;
                Region = new Region(shape);
                if (previous != null) previous.Dispose();
            }
        }

        protected override void Dispose(bool disposing) {
            base.Dispose(disposing);
            if (disposing) {
                icons.Dispose();
                menuFont.Dispose();
            }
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
