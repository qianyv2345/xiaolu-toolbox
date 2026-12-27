using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        // A posted continuation may run before a lower-priority WM_TIMER.
        // Observe actual UI state and fail on a stalled transition.
        static async Task WaitForNavigation(Func<bool> reached, string step) {
            var clock = System.Diagnostics.Stopwatch.StartNew();
            while (!reached() && clock.ElapsedMilliseconds < 1000)
                await Task.Delay(NavigationEffects.FrameInterval);
            Check(reached(), step);
        }

        internal async Task RunNavigationSmoke(string folder){
            var original=CurrentPalette;
            var preparing = System.Diagnostics.Stopwatch.StartNew();
            for (int attempt = 0; attempt < 100 && !content.Prepared; ++attempt) await Task.Delay(30);
            File.WriteAllText(Path.Combine(folder, "warmup-ms.txt"), preparing.ElapsedMilliseconds.ToString());
            Check(content.Prepared && !content.Preparing, "hidden page handles warmed and timer stopped");
            Check(pages.Values.All(page => page.IsHandleCreated && page.Size == content.ClientSize),
                "pages prepared at the workspace size before first use");
            Check(pages["首页"].Visible && pages.Values.Count(page => page.Visible) == 1, "warmup keeps other pages hidden");
            var timings=new System.Text.StringBuilder();
            var frames = new System.Text.StringBuilder();
            for(int round=0;round<3;round++)foreach(var name in navigation.Keys){
                var clock=System.Diagnostics.Stopwatch.StartNew();Navigate(name);Update();
                timings.AppendLine(round+" "+name+" "+clock.Elapsed.TotalMilliseconds.ToString("F2"));
            }
            File.WriteAllText(Path.Combine(folder,"switch-timings.txt"),timings.ToString());
            try{
                Navigate("首页");navigationRail.Finish();
                Check(Descendants(pages["首页"]).OfType<ModernHomeCard>().Count()==(RecordingBuild?5:4),"home cards follow compiled modules");
                var first=navigation["首页"];var last=navigation["设置"];
                int changes=0;pages["首页"].VisibleChanged+=(s,e)=>changes++;
                Navigate("首页");Check(changes==0,"same page avoids visibility churn");
                Navigate("不存在的页面");Check(pages["首页"].Visible,"unknown page preserves selection");
                foreach(var palette in Palette.All){
                    CurrentPalette=palette;ApplyTheme();Navigate("首页");
                    // Drive only the navigation animation: all backend polling stays in test mode.
                    float start=navigationRail.IndicatorTop;
                    navigationRail.Select(last,true);
                    Check(navigationRail.Animating,"sidebar motion starts");
                    await WaitForNavigation(() => navigationRail.IndicatorTop > start, "indicator starts moving");
                    Check(navigationRail.Animating && navigationRail.IndicatorTop < last.Top, "indicator moves between items");
                    navigationRail.Select(navigation["剪映"],true);
                    await WaitForNavigation(() => !navigationRail.Animating, "retargeted sidebar timer stops");
                    Check(navigation["剪映"].SelectionProgress==1,"rapid retarget settles on latest item");
                    Check(navigation.Values.Count(b=>b.SelectionProgress==1)==1,"one selected background");
                    Navigate("剪映");Check(pages["剪映"].Visible&&pages.Where(p=>p.Key!="剪映").All(p=>!p.Value.Visible),"page visibility changes immediately");
                    CaptureWindow(this,Path.Combine(folder,"navigation-"+palette.Name+".png"));
                    Navigate("首页");CaptureWindow(this,Path.Combine(folder,"home-"+palette.Name+".png"));
                    navigationMotionForTest=true;
                    Navigate("达芬奇");
                    Check(content.Animating&&pages["达芬奇"].Left>0,"content slides in");
                    int layouts = 0, firstLeft = 0, positions = 0;
                    var page = pages["达芬奇"];
                    int before = page.Left;
                    var movement = System.Diagnostics.Stopwatch.StartNew();
                    LayoutEventHandler countLayout = (s, e) => ++layouts;
                    EventHandler recordPosition = (s, e) => {
                        if (++positions == 1) firstLeft = page.Left;
                        frames.AppendLine(palette.Name + " " + movement.ElapsedMilliseconds + "ms " + page.Left + "px");
                    };
                    page.Layout += countLayout;
                    page.LocationChanged += recordPosition;
                    try {
                        await WaitForNavigation(() => !content.Animating, "page transition finishes");
                    } finally {
                        page.Layout -= countLayout;
                        page.LocationChanged -= recordPosition;
                    }
                    Check(firstLeft > before / 2 && firstLeft < before && positions >= 2 && page.Left == 0,
                        "first content frame is intermediate and finishes flush");
                    Check(layouts == 0, "motion does not relayout page children");
                    Navigate("设置");
                    Navigate("剪映");
                    await WaitForNavigation(() => !content.Animating, "rapid page switch settles");
                    Check(pages["剪映"].Bounds == content.ClientRectangle, "rapid switches settle on latest page");
                    Check(pages.Where(p=>p.Key!="剪映").All(p=>!p.Value.Visible),"only selected content is visible");
                    Navigate("达芬奇");content.Finish();
                    SelectResolveView("文件夹同步");Check(resolveContent.Animating,"resolve subpage slides in");
                    await WaitForNavigation(() => !resolveContent.Animating, "resolve subpage stops when idle");
                    SelectResolveView("时间线");resolveContent.Finish();
                    navigationMotionForTest=false;
                }
                File.WriteAllText(Path.Combine(folder, "page-motion.txt"), frames.ToString());
                // Repeated same-size icon drawing used to reuse a disposed shared Font.
                for(int i=0;i<40;i++)using(var bitmap=new Bitmap(first.Width,first.Height))first.DrawToBitmap(bitmap,first.ClientRectangle);
                using(var fonts=new OwnedIconFont()){
                    var a=fonts.Get(11);Check(Object.ReferenceEquals(a,fonts.Get(11)),"control reuses its owned icon font");
                    var b=fonts.Get(19);Check(!Object.ReferenceEquals(a,b)&&b.GetHeight()>0,"font size replacement stays usable");
                }
                Navigate("首页");navigationRail.Select(last,true);Hide();
                Check(!navigationRail.Animating,"hidden window stops sidebar timer");Show();
                navigationRail.Select(first,true);WindowState=FormWindowState.Minimized;Application.DoEvents();
                Check(!navigationRail.Animating,"minimized window stops sidebar timer");WindowState=FormWindowState.Normal;
                navigationRail.Select(last,true);Size=MinimumSize;Application.DoEvents();
                Check(!navigationRail.Animating,"resize snaps indicator to final item");
                Navigate("首页");navigationRail.Select(first,false);CaptureWindow(this,Path.Combine(folder,"home-minimum-size.png"));Size=new Size(UI.Px(this,1360),UI.Px(this,880));
                CurrentPalette=Palette.Find("浅樱粉");ApplyTheme();Navigate("首页");
                // Frame sequence is DrawToBitmap output, not a real-desktop video.
                navigationRail.Select(last,true);
                for(int frame=0;frame<12;frame++){
                    using(var bitmap=new Bitmap(navigationRail.Width,navigationRail.Height)){
                        navigationRail.DrawToBitmap(bitmap,navigationRail.ClientRectangle);
                        bitmap.Save(Path.Combine(folder,"motion-"+frame.ToString("00")+".png"));
                    }
                    await Task.Delay(20);
                }
                await WaitForNavigation(() => !navigationRail.Animating, "animation timer stops when idle");
                navigationMotionForTest=true;Navigate("设置");Hide();
                Check(!content.Animating,"hidden content stops motion");Show();
                Navigate("首页");WindowState=FormWindowState.Minimized;Application.DoEvents();
                Check(!content.Animating,"minimized content stops motion");WindowState=FormWindowState.Normal;
                Navigate("剪映");Size=MinimumSize;Application.DoEvents();
                Check(!content.Animating&&pages["剪映"].Bounds==content.ClientRectangle,"resize restores full content bounds");
                navigationMotionForTest=false;
                using(var rail=new NavigationRail())rail.Finish();
                File.WriteAllText(Path.Combine(folder,"result.txt"),"PASS: five themes, hidden handle preparation, switch timings, content/subpage motion without per-frame layout, repeated icon draws, same/invalid page, rapid retarget, selected-page visibility, hidden/minimized/resize cleanup and idle timers; snapshots are DrawToBitmap only");
            }finally{navigationMotionForTest=false;CurrentPalette=original;ApplyTheme();}
        }
    }
}
