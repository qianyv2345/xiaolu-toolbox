using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed class WorkspaceColors {
        internal readonly Color TopLeft,TopRight,BottomLeft,BottomRight,ButtonStart;
        internal WorkspaceColors(string topLeft,string topRight,string bottomLeft,string bottomRight,string buttonStart){
            TopLeft=ColorTranslator.FromHtml(topLeft);TopRight=ColorTranslator.FromHtml(topRight);
            BottomLeft=ColorTranslator.FromHtml(bottomLeft);BottomRight=ColorTranslator.FromHtml(bottomRight);
            ButtonStart=ColorTranslator.FromHtml(buttonStart);
        }
    }

    internal sealed class WorkspaceCanvas:TableLayoutPanel {
        enum Layer { Canvas, Rail, Card, Table }
        WorkspaceColors colors;
        readonly Bitmap[] textures=new Bitmap[4];
        readonly Bitmap[] scaled=new Bitmap[4];
        internal WorkspaceCanvas(){DoubleBuffered=true;ResizeRedraw=true;}

        internal void SetPalette(Palette palette){
            if(colors==palette.Mesh)return;
            ReleaseTextures();
            colors=palette.Mesh;
            if(colors==null)return;
            const int width=144,height=96;
            for(int i=0;i<textures.Length;i++)textures[i]=new Bitmap(width,height);
            var field=new Color[height,width];
            for(int y=0;y<height;y++){
                float v=(float)y/(height-1);
                Color left=ModernUI.ColorLerp(colors.TopLeft,colors.BottomLeft,v);
                Color right=ModernUI.ColorLerp(colors.TopRight,colors.BottomRight,v);
                for(int x=0;x<width;x++){
                    float u=(float)x/(width-1);
                    float glow=16*u*(1-u)*v*(1-v);
                    field[y,x]=ModernUI.ColorLerp(ModernUI.ColorLerp(left,right,u),palette.Background,0.64f*glow);
                    textures[(int)Layer.Canvas].SetPixel(x,y,field[y,x]);
                }
            }
            // Only the backdrop is filtered. All labels and icons are painted afterwards.
            for(int y=0;y<height;y++)for(int x=0;x<width;x++){
                Color frost=BlurAt(field,x,y);
                float sheen=1f-(float)y/(height-1);
                textures[(int)Layer.Rail].SetPixel(x,y,ModernUI.ColorLerp(frost,Color.White,0.30f+0.16f*sheen));
                textures[(int)Layer.Card].SetPixel(x,y,ModernUI.ColorLerp(frost,Color.White,0.34f+0.18f*sheen));
                textures[(int)Layer.Table].SetPixel(x,y,ModernUI.ColorLerp(frost,Color.White,0.16f+0.14f*sheen));
            }
            Invalidate(true);
        }
        static Color BlurAt(Color[,] field,int x,int y){
            int r=0,g=0,b=0;
            for(int j=-1;j<=1;j++)for(int i=-1;i<=1;i++){
                int weight=(i==0?2:1)*(j==0?2:1);
                Color c=field[Math.Min(field.GetLength(0)-1,Math.Max(0,y+5*j)),Math.Min(field.GetLength(1)-1,Math.Max(0,x+5*i))];
                r+=weight*c.R;g+=weight*c.G;b+=weight*c.B;
            }
            return Color.FromArgb(r/16,g/16,b/16);
        }
        internal static bool IsLayout(Control c){
            return c.GetType()==typeof(Panel)||c is TableLayoutPanel||c is FlowLayoutPanel||
                c is BufferedPanel||c is PageHost||c is SplitToolbarPanel||c is ChromePanel||c is RoundCardPanel;
        }
        internal static void BindLayout(Control c,bool enabled){
            c.Paint-=PaintLayout;
            if(enabled)c.Paint+=PaintLayout;
        }
        static void PaintLayout(object sender,PaintEventArgs e){
            var c=(Control)sender;
            Draw(c,e.Graphics,e.ClipRectangle,c,Layer.Canvas);
        }
        protected override void OnPaintBackground(PaintEventArgs e){
            base.OnPaintBackground(e);
            if(colors!=null)Draw(this,e.Graphics,e.ClipRectangle,this,Layer.Canvas);
        }
        static bool Draw(Control target,Graphics g,Rectangle area,Control ancestor,Layer layer){
            if(area.Width<=0||area.Height<=0)return false;
            for(Control c=ancestor;c!=null;c=c.Parent){
                var shell=c as WorkspaceCanvas;
                if(shell!=null){
                    var image=shell.textures[(int)layer];
                    if(image==null||shell.ClientSize.Width<=0||shell.ClientSize.Height<=0)return false;
                    Point offset=Point.Empty;
                    for(Control item=target;item!=shell;item=item.Parent)offset.Offset(item.Left,item.Top);
                    area.Intersect(new Rectangle(-offset.X,-offset.Y,shell.ClientSize.Width,shell.ClientSize.Height));
                    area.Intersect(Rectangle.Ceiling(g.VisibleClipBounds));
                    if(area.Width>0&&area.Height>0){
                        var cached=shell.ScaledLayer(layer);
                        float sx=(float)cached.Width/shell.ClientSize.Width,sy=(float)cached.Height/shell.ClientSize.Height;
                        g.DrawImage(cached,area,(area.X+offset.X)*sx,(area.Y+offset.Y)*sy,area.Width*sx,area.Height*sy,GraphicsUnit.Pixel);
                    }
                    return true;
                }
                if(!IsLayout(c))return false;
                if(layer==Layer.Canvas){
                    if(c is RoundCardPanel)layer=Layer.Card;
                    else if(c is ChromePanel)layer=Layer.Rail;
                }
            }
            return false;
        }
        internal static bool PaintTable(Control c,Graphics g,Rectangle area){
            return Draw(c,g,area,c.Parent,Layer.Table);
        }
        internal static bool PaintCard(Control c,Graphics g,GraphicsPath outline){
            var state=g.Save();
            g.SetClip(outline,CombineMode.Intersect);
            bool drawn=Draw(c,g,c.ClientRectangle,c,Layer.Card);
            g.Restore(state);
            return drawn;
        }
        internal static bool ClearBehind(Control c,Graphics g,Palette p){
            if(p.Mesh!=null&&Draw(c,g,c.ClientRectangle,c.Parent,Layer.Canvas))return true;
            g.Clear(c.Parent==null?p.Background:c.Parent.BackColor);
            return false;
        }
        Bitmap ScaledLayer(Layer layer){
            // Keep ordinary paints to a pixel-aligned copy and bound the cache on large displays.
            float scale=Math.Min(1f,Math.Min(1920f/ClientSize.Width,1200f/ClientSize.Height));
            var size=new Size(Math.Max(1,(int)(ClientSize.Width*scale)),Math.Max(1,(int)(ClientSize.Height*scale)));
            int i=(int)layer;
            if(scaled[i]!=null&&scaled[i].Size==size)return scaled[i];
            if(scaled[i]!=null)scaled[i].Dispose();
            var bitmap=new Bitmap(size.Width,size.Height,System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using(var graphics=Graphics.FromImage(bitmap)){
                var src=textures[i];
                graphics.DrawImage(src,new Rectangle(Point.Empty,size),0,0,src.Width-1,src.Height-1,GraphicsUnit.Pixel);
            }
            return scaled[i]=bitmap;
        }
        void ReleaseTextures(){
            for(int i=0;i<textures.Length;i++)if(textures[i]!=null){textures[i].Dispose();textures[i]=null;}
            for(int i=0;i<scaled.Length;i++)if(scaled[i]!=null){scaled[i].Dispose();scaled[i]=null;}
        }
        protected override void Dispose(bool disposing){
            if(disposing)ReleaseTextures();
            base.Dispose(disposing);
        }
    }
}
