using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;
using System.Windows.Forms;
using Element=System.Windows.Automation.AutomationElement;

internal static class SubtitleInsertMenu {
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd,out int process);
    [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(Point p);
    [DllImport("user32.dll")] static extern bool SetCursorPos(int x,int y);
    [DllImport("user32.dll")] static extern void mouse_event(uint flags,uint x,uint y,uint data,UIntPtr info);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern bool EnumWindows(EnumWindow callback,IntPtr unused);
    [DllImport("user32.dll")] static extern bool IsWindowVisible(IntPtr window);
    delegate bool EnumWindow(IntPtr window,IntPtr unused);
    static int pid;
    static int Owner(IntPtr h){int p;GetWindowThreadProcessId(h,out p);return p;}
    static void Guard(){
        if(Owner(GetForegroundWindow())!=pid || GetAsyncKeyState(27)<0)
            throw new InvalidOperationException("达芬奇已离开前台或操作已取消。");
    }
    static IEnumerable<Element> Roots(){
        var handles=new List<IntPtr>();
        EnumWindows((h,unused)=>{if(IsWindowVisible(h)&&Owner(h)==pid)handles.Add(h);return true;},IntPtr.Zero);
        return handles.Select(h=>Element.FromHandle(h));
    }
    static Element[] Find(Element root,AutomationProperty key,object value){
        return root.FindAll(TreeScope.Descendants,new PropertyCondition(key,value)).Cast<Element>().ToArray();
    }
    static Point Center(Element e){
        var r=e.Current.BoundingRectangle;
        return new Point((int)(r.Left+r.Width/2),(int)(r.Top+r.Height/2));
    }
    static void PointAt(Point p){
        Guard();if(Owner(WindowFromPoint(p))!=pid)throw new InvalidOperationException("媒体池或菜单被其他窗口遮挡。");
        SetCursorPos(p.X,p.Y);
    }
    static string Label(Element e){return (e.Current.Name??"").Replace("&","").Trim().TrimEnd('.','…').Trim();}
    static Element ActionItem(Element menu,params string[] labels){
        return Find(menu,Element.ControlTypeProperty,ControlType.MenuItem).FirstOrDefault(e=>
            e.Current.IsEnabled&&!e.Current.IsOffscreen&&labels.Contains(Label(e),StringComparer.OrdinalIgnoreCase));
    }
    static Element Wait(Func<Element> read,int limit){
        var timer=Stopwatch.StartNew();
        do{Guard();var e=read();if(e!=null)return e;Thread.Sleep(60);}while(timer.ElapsedMilliseconds<limit);
        return null;
    }
    static void CloseMenus(){
        for(int i=0;i<2 && Owner(GetForegroundWindow())==pid;i++){
            if(!Roots().Any(e=>e.Current.ClassName=="UiMpContextMenu"))break;
            SendKeys.SendWait("{ESC}");Thread.Sleep(70);
        }
    }
    // Resolve's thumbnail view is owner-drawn. Only use a complete, selected
    // outline; the bridge checks the media ID again while its menu is open.
    internal static Point? SelectedOutline(Bitmap bitmap){
        var rect=new Rectangle(0,0,bitmap.Width,bitmap.Height);
        var data=bitmap.LockBits(rect,ImageLockMode.ReadOnly,PixelFormat.Format32bppRgb);
        byte[] pixels=new byte[data.Stride*bitmap.Height];int stride=data.Stride;
        try{Marshal.Copy(data.Scan0,pixels,0,pixels.Length);}finally{bitmap.UnlockBits(data);}
        Func<int,int,bool> selected=(x,y)=>{
            if(x<0||x>=rect.Width||y<0||y>=rect.Height)return false;
            int k=y*stride+x*4;return pixels[k+2]>=208&&pixels[k+1]>=58&&pixels[k+1]<=123
                &&pixels[k]>=40&&pixels[k]<=104&&pixels[k+1]>pixels[k];
        };
        for(int y=0;y<rect.Height-10;y++){
            for(int x=0;x<rect.Width;){
                if(!selected(x,y)){x++;continue;}
                int left=x;while(x<rect.Width&&selected(x,y))x++;
                if(x-left<28)continue;
                int mid=(left+x)/2;
                for(int side=left-5;side<=left+2;side++){
                    if(!selected(side,y+6)||!selected(side,y+9))continue;
                    for(int bottom=y+12;bottom<Math.Min(rect.Height,y+360);bottom++){
                        if(selected(mid,bottom)&&selected(side,bottom-5)&&selected(x-7,bottom))
                            return new Point(mid,(y+bottom)/2);
                    }
                }
            }
        }
        return null;
    }
    static Point? SelectedPoint(Element view,string filename){
        var bounds=view.Current.BoundingRectangle;
        foreach(var name in new[]{filename,System.IO.Path.GetFileNameWithoutExtension(filename)}){
            var matches=Find(view,Element.NameProperty,name).Where(e=>!e.Current.IsOffscreen&&e.Current.IsEnabled&&e.Current.BoundingRectangle.Width>1).ToArray();
            if(matches.Length==1)return Center(matches[0]);
        }
        var r=new Rectangle((int)bounds.Left,(int)bounds.Top,(int)bounds.Width,(int)bounds.Height);
        if(r.Width<32||r.Height<16)return null;
        using(var b=new Bitmap(r.Width,r.Height,PixelFormat.Format32bppRgb)){
            using(var g=Graphics.FromImage(b))g.CopyFromScreen(r.Location,Point.Empty,r.Size);
            var local=SelectedOutline(b);if(!local.HasValue)return null;
            return new Point(r.X+local.Value.X,r.Y+local.Value.Y);
        }
    }
    static Element Destination(Element menu,Element branch){
        PointAt(Center(branch));
        object expand;
        if(branch.TryGetCurrentPattern(ExpandCollapsePattern.Pattern,out expand))
            try{((ExpandCollapsePattern)expand).Expand();}catch(InvalidOperationException){}
        return Wait(()=>{
            foreach(var root in Roots()){
                string cls=root.Current.ClassName;
                if(root.Current.NativeWindowHandle==menu.Current.NativeWindowHandle||cls.IndexOf("Menu",StringComparison.OrdinalIgnoreCase)<0)continue;
                var item=ActionItem(root,"时间线","Timeline","Insert Selected Subtitles to Timeline","将所选字幕插入到时间线");
                if(item!=null)return item;
            }
            return ActionItem(branch,"时间线","Timeline","Insert Selected Subtitles to Timeline","将所选字幕插入到时间线");
        },1600);
    }
    static void Run(string filename){
        var panes=Roots().Where(e=>e.Current.ClassName=="UiAuxPanelWindow"||e.Current.ClassName=="UiMainWindowImp")
            .SelectMany(e=>Find(e,Element.ClassNameProperty,"UiMp::UiMediaPoolClipView"))
            .Where(v=>!v.Current.IsOffscreen&&v.Current.BoundingRectangle.Width>30).ToArray();
        foreach(var view in panes){
            Guard();view.SetFocus();Thread.Sleep(110);Guard();
            var point=SelectedPoint(view,filename);if(!point.HasValue)continue;
            PointAt(point.Value);Guard();
            mouse_event(8,0,0,0,UIntPtr.Zero);mouse_event(16,0,0,0,UIntPtr.Zero);
            bool sent=false;
            try{
                var menu=Wait(()=>Roots().FirstOrDefault(e=>e.Current.ClassName=="UiMpContextMenu"),650);
                if(menu==null)continue;
                var branch=ActionItem(menu,"将所选字幕插入到","Insert Selected Subtitles to");
                var item=branch==null?ActionItem(menu,"将所选字幕插入到时间线","Insert Selected Subtitles to Timeline"):Destination(menu,branch);
                if(item==null)continue;
                Console.WriteLine("READY");Console.Out.Flush();
                string reply=Console.ReadLine();
                if(reply=="NEXT")continue;
                if(reply!="INSERT")throw new InvalidOperationException("字幕插入已取消。");
                Guard();Point at=Center(item);PointAt(at);
                var hit=Element.FromPoint(new System.Windows.Point(at.X,at.Y));
                if(!Element.Equals(hit,item)||!item.Current.IsEnabled)throw new InvalidOperationException("字幕插入菜单已变化。");
                ((InvokePattern)item.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
                sent=true;
                Console.WriteLine("SENT");return;
            }finally{if(!sent)CloseMenus();}
        }
        throw new InvalidOperationException("未找到当前 SRT 的插入菜单。请展开媒体池，使已选字幕可见；缩略图视图支持识别选中边框。");
    }
    [STAThread] static int Main(string[] args){
        Console.OutputEncoding=new UTF8Encoding(false);
        try{SetThreadDpiAwarenessContext(new IntPtr(-4));pid=int.Parse(args[0]);Run(Encoding.UTF8.GetString(Convert.FromBase64String(Console.ReadLine())));return 0;}
        catch(Exception e){Console.Error.WriteLine(e.Message);return 1;}
    }
}
