using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Reflection;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    // Draw the original PNG ourselves. No shell icon conversion or notification identity.
    internal sealed class ToolboxNotification:Form {
        readonly Image logo;readonly Timer lifetime=new Timer{Interval=100};
        readonly string heading,body;readonly Palette palette;int remaining;Rectangle closeBox;
        RoundedTextArea overflow;
        readonly SoftButton actionButton;
        internal ToolboxNotification(Palette colors,string title,string message,int milliseconds,string actionText=null,Action action=null){
            palette=colors;heading=title;body=message;remaining=Math.Max(2500,milliseconds);
            using(var stream=Assembly.GetExecutingAssembly().GetManifestResourceStream("Payload.toolbox-logo.png"))
            using(var source=Image.FromStream(stream))logo=new Bitmap(source);
            Text="小鹿的妙妙工具箱通知";FormBorderStyle=FormBorderStyle.None;ShowInTaskbar=false;TopMost=true;StartPosition=FormStartPosition.Manual;
            AutoScaleMode=AutoScaleMode.Dpi;Font=new Font("Microsoft YaHei UI",9.5f);ClientSize=new Size(410,148);
            SetStyle(ControlStyles.UserPaint|ControlStyles.AllPaintingInWmPaint|ControlStyles.OptimizedDoubleBuffer,true);
            AccessibleName="小鹿的妙妙工具箱通知";AccessibleDescription=title+"；"+message;
            if(action!=null){
                actionButton=new SoftButton{Text=actionText,Name="NotificationAction",Palette=colors,Font=Font,Primary=true};
                actionButton.Click+=(s,e)=>{actionButton.Enabled=false;Close();action();};Controls.Add(actionButton);
            }
            lifetime.Tick+=(s,e)=>{if(ClientRectangle.Contains(PointToClient(Cursor.Position)))return;remaining-=100;if(remaining<=0)Close();};
        }
        protected override bool ShowWithoutActivation{get{return true;}}
        protected override CreateParams CreateParams{get{var value=base.CreateParams;value.ExStyle|=0x08000000;if(!ShowInTaskbar)value.ExStyle|=0x80;else value.ExStyle&=~0x80;return value;}}
        protected override void OnShown(EventArgs e){
            var area=Screen.FromPoint(Cursor.Position).WorkingArea;
            float scale=DeviceDpi/96f;int pad=(int)(16*scale),top=(int)(88*scale);
            int width=Math.Min((int)(410*scale),Math.Max(1,area.Width-2*pad));
            int measured=TextRenderer.MeasureText(body,Font,new Size(Math.Max(1,width-2*pad),Int32.MaxValue),TextFormatFlags.NoPrefix|TextFormatFlags.WordBreak).Height;
            int actionHeight=actionButton==null?0:(int)(46*scale);
            int wanted=top+measured+pad+actionHeight,available=Math.Max(1,area.Height-2*pad);
            ClientSize=new Size(width,Math.Min(available,Math.Max((int)(148*scale),wanted)));
            if(wanted>available){
                overflow=new RoundedTextArea{Dock=DockStyle.None,Bounds=new Rectangle(pad,top,Math.Max(1,width-2*pad),Math.Max(1,Height-top-pad-actionHeight))};
                overflow.Editor.Font=Font;overflow.Editor.ReadOnly=true;overflow.Editor.Text=body;overflow.ApplyPalette(palette);Controls.Add(overflow);
            }
            if(actionButton!=null)actionButton.SetBounds(pad,Height-pad-(int)(38*scale),width-2*pad,(int)(38*scale));
            Location=new Point(area.Right-Width-pad,area.Bottom-Height-pad);
            base.OnShown(e);lifetime.Start();
        }
        protected override void OnResize(EventArgs e){base.OnResize(e);if(Width<2||Height<2)return;
            using(var path=Round(ClientRectangle,14)){var old=Region;Region=new Region(path);if(old!=null)old.Dispose();}}
        static GraphicsPath Round(Rectangle rect,int radius){var path=new GraphicsPath();int d=radius*2;rect.Width--;rect.Height--;path.AddArc(rect.Left,rect.Top,d,d,180,90);path.AddArc(rect.Right-d,rect.Top,d,d,270,90);path.AddArc(rect.Right-d,rect.Bottom-d,d,d,0,90);path.AddArc(rect.Left,rect.Bottom-d,d,d,90,90);path.CloseFigure();return path;}
        protected override void OnPaint(PaintEventArgs e){base.OnPaint(e);e.Graphics.SmoothingMode=SmoothingMode.AntiAlias;e.Graphics.Clear(palette.Surface);
            using(var border=new Pen(palette.Line))using(var outline=Round(ClientRectangle,14))e.Graphics.DrawPath(border,outline);
            float scale=DeviceDpi/96f;int pad=(int)(16*scale),icon=(int)(38*scale);e.Graphics.DrawImage(logo,new Rectangle(pad,pad,icon,icon));
            closeBox=new Rectangle(Width-(int)(34*scale),(int)(8*scale),(int)(26*scale),(int)(26*scale));
            TextRenderer.DrawText(e.Graphics,"×",Font,closeBox,palette.Muted,TextFormatFlags.HorizontalCenter|TextFormatFlags.VerticalCenter);
            int left=pad+icon+(int)(12*scale);var flags=TextFormatFlags.NoPrefix|TextFormatFlags.EndEllipsis;
            TextRenderer.DrawText(e.Graphics,"小鹿的妙妙工具箱",Font,new Rectangle(left,pad,Width-left-(int)(38*scale),(int)(24*scale)),palette.Muted,flags);
            using(var bold=new Font(Font,FontStyle.Bold))TextRenderer.DrawText(e.Graphics,heading,bold,new Rectangle(pad,pad+icon+(int)(8*scale),Width-2*pad,(int)(24*scale)),palette.Text,flags);
            if(overflow==null)TextRenderer.DrawText(e.Graphics,body,Font,new Rectangle(pad,pad+icon+(int)(34*scale),Width-2*pad,Height-pad-icon-(int)(34*scale)-pad-(actionButton==null?0:(int)(46*scale))),palette.Text,TextFormatFlags.NoPrefix|TextFormatFlags.WordBreak);
        }
        protected override void OnMouseUp(MouseEventArgs e){base.OnMouseUp(e);if(closeBox.Contains(e.Location))Close();}
        protected override void Dispose(bool disposing){if(disposing){lifetime.Dispose();logo.Dispose();}base.Dispose(disposing);}
    }
    internal sealed partial class MainForm {
        ToolboxNotification notification;
        void Notify(string title,string message,int milliseconds=6500,string actionText=null,Action action=null){
            if(notification!=null&&!notification.IsDisposed)notification.Close();
            notification=new ToolboxNotification(CurrentPalette,title,message,milliseconds,actionText,action);notification.Show();
        }
        internal void PreviewNotification(bool inspectable=false){Notify("添加到达芬奇音乐","浪漫15（柔和）.MP3\n已添加：示例项目 / 音乐",30000);if(inspectable)notification.ShowInTaskbar=true;}
    }
}
