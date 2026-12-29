using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Text.RegularExpressions;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal static class OverlayMatching {
        internal static string TrackMode(int index,bool image,bool video){return index==0?"first":index==1?(image&&video?"above":"top"):index==2?"new":"track";}
        internal static readonly string[] Extensions={".mp4",".mov",".mxf",".avi",".mkv",".m4v",".webm",".mpg",".mpeg",".mts",".m2ts",".braw",".r3d"};
        internal static string Episode(string name){
            var match=Regex.Match(name.Trim(),@"^(?:第\s*)?0*(\d+)(?:\s*集)?(?:[ _-]+(?:超清|高清|增强|upscaled|upscale|4k|2k))?$",RegexOptions.IgnoreCase);
            return match.Success?match.Groups[1].Value.TrimStart('0').PadLeft(1,'0'):"";
        }
        internal static readonly string[] ImageExtensions={".png",".jpg",".jpeg",".bmp",".tif",".tiff",".exr"};
        internal static string[] Candidates(string name,IEnumerable<string> files,bool image=false){
            var supported=files.Where(f=>(image?ImageExtensions:Extensions).Contains(Path.GetExtension(f),StringComparer.OrdinalIgnoreCase)).ToArray();
            var exact=supported.Where(f=>String.Equals(Path.GetFileNameWithoutExtension(f),name,StringComparison.OrdinalIgnoreCase)).ToArray();
            if(exact.Length>0)return exact;
            string episode=Episode(name);return episode==""?new string[0]:supported.Where(f=>Episode(Path.GetFileNameWithoutExtension(f))==episode).ToArray();
        }
    }
    internal sealed partial class MainForm {
        sealed class OverlayRow {
            internal Timeline Timeline;
            internal string Video="",Image="",VideoResult="",ImageResult="",MarkerResult="",VideoIssue="",ImageIssue="";
            internal bool ManualVideo,ManualImage;
        }
        async void OpenVideoOverlay(){
            if(busy||polling){SetStatus("正在处理其他任务，请稍候。");return;}
            try{
                Chosen();busy=true;ApplySnapshot(await Backend.Call("snapshot",""));
                using(var dialog=CreateVideoOverlayDialog())dialog.ShowDialog(this);
            }catch(Exception error){SetStatus(error.Message);Notify("素材上轨",error.Message);}finally{busy=false;}
        }
        delegate Task<object> OverlayCommand(string action,object args);

        internal Form CreateVideoOverlayDialog(Func<string,string,object,Task<object>> submit=null,int refreshInterval=5000){
            var selected=Chosen().OrderBy(t=>t.Name,new NaturalComparer()).ToList();
            string project=CurrentId;
            if(submit==null)submit=Backend.Call;
            OverlayCommand call=(action,args)=>{
                CheckContext(project);
                return submit(action,project,args);
            };
            var dialog=UI.Dialog(this,"素材上轨",1120,740);
            dialog.MinimumSize=new Size(900,620);
            var shell=UI.Stack(dialog,54,0);
            var tabs=new SplitToolbarPanel();
            var mediaTab=UI.Button("视频／图片",null,134);mediaTab.Navigation=true;
            var markerTab=UI.Button("AI 标记",null,112);markerTab.Navigation=true;
            var subtitles=UI.Button("SRT 字幕",(s,e)=>OpenBatchOverlaySubtitles(dialog,selected,project),112);
            tabs.LeftBar.Controls.AddRange(new Control[]{mediaTab,markerTab,subtitles});
            EventHandler syncTabs=(s,e)=>subtitles.Enabled=mediaTab.Enabled&&markerTab.Enabled;
            mediaTab.EnabledChanged+=syncTabs;
            markerTab.EnabledChanged+=syncTabs;
            var video=new SoftCheckBox{Text="超清视频（仅画面）",Checked=true,AutoSize=false,Size=new Size(178,36),Name="OverlayVideo"};
            var image=new SoftCheckBox{Text="图片（铺满）",AutoSize=false,Size=new Size(145,36),Name="OverlayImage"};
            tabs.RightBar.Controls.AddRange(new Control[]{video,image});
            shell.Controls.Add(tabs,0,0);
            var content=new Panel{Dock=DockStyle.Fill,Margin=Padding.Empty};
            var mediaPage=new Panel{Dock=DockStyle.Fill,Name="OverlayMediaPage"};
            var markerPage=new Panel{Dock=DockStyle.Fill,Visible=false,Name="OverlayMarkerPage"};
            content.Controls.AddRange(new Control[]{mediaPage,markerPage});
            shell.Controls.Add(content,0,1);
            var mediaClose=UI.Button("关闭",(s,e)=>dialog.Close(),100);
            var markerClose=UI.Button("关闭",(s,e)=>dialog.Close(),100);
            var overlayMarker=BuildFusionOverlayPage(dialog,markerPage,selected,call,mediaTab,markerClose);
            BuildMediaOverlayPage(dialog,mediaPage,selected,call,video,image,markerTab,mediaClose,overlayMarker,refreshInterval);
            Action<bool> selectMarker=marker=>{
                mediaTab.Active=!marker;markerTab.Active=marker;
                mediaPage.Visible=!marker;markerPage.Visible=marker;
                tabs.RightBar.Visible=!marker;
                dialog.CancelButton=marker?markerClose:mediaClose;
                tabs.PerformLayout();
            };
            mediaTab.Click+=(s,e)=>selectMarker(false);
            markerTab.Click+=(s,e)=>selectMarker(true);
            selectMarker(false);StyleDialog(dialog);return dialog;
        }
        void BuildMediaOverlayPage(Form dialog,Panel page,List<Timeline> selected,OverlayCommand call,SoftCheckBox video,
            SoftCheckBox image,SoftButton markerTab,SoftButton close,Func<FusionSelection> overlayMarker,int refreshInterval){
            var layout=UI.Stack(page,48,48,48,48,0,48,55,54);
            layout.Padding=Padding.Empty;
            var directory=UI.Text();directory.Name="OverlayDirectory";
            var matching=UI.Combo(210,"同名／集数匹配","按数字顺序匹配");matching.Name="OverlayMatching";
            var mode=UI.Combo(300,"已有内容上方第一条空轨道","最上方空视频轨（否则新建）","始终新建最上方视频轨","指定视频轨");mode.Name="OverlayVideoMode";
            var imageMode=UI.Combo(300,"已有内容上方第一条空轨道","自动放在视频上方的空轨道","始终新建最上方视频轨","指定视频轨");imageMode.Name="OverlayImageMode";
            var track=UI.Number(5,1,128,80);track.Name="OverlayVideoTrack";
            var imageTrack=UI.Number(6,1,128,80);imageTrack.Name="OverlayImageTrack";
            var trackLabel=UI.Label("轨道 V",65);
            var imageTrackLabel=UI.Label("轨道 V",65);
            var grid=UI.Grid();grid.Name="OverlayGrid";
            UI.Column(grid,"timeline","时间线",100);UI.Column(grid,"video","视频文件",240);UI.Column(grid,"image","图片文件",240);
            UI.Column(grid,"target","目标轨道",140);UI.Column(grid,"result","匹配 / 结果",275);
            grid.MultiSelect=false;grid.RowTemplate.Height=48;
            grid.Columns["target"].DefaultCellStyle.WrapMode=DataGridViewTriState.True;
            grid.Columns["result"].DefaultCellStyle.WrapMode=DataGridViewTriState.True;
            foreach(var timeline in selected){
                int index=grid.Rows.Add(timeline.Name,"未选择","未启用","","");
                grid.Rows[index].Tag=new OverlayRow{Timeline=timeline};
            }
            var byId=grid.Rows.Cast<DataGridViewRow>().ToDictionary(r=>((OverlayRow)r.Tag).Timeline.Id);
            string token="",sharedImage="",matchedDirectory="";
            FusionSelection markerSelection=null;
            object markerPlan=null;
            bool running=false,readingDirectory=false,expanded=false;
            var preview=UI.Button("检查并预览",null,140);preview.Name="OverlayPreview";
            var apply=UI.Button("执行素材上轨",null,160,true);apply.Name="OverlayApply";
            var refreshButton=UI.Button("刷新",null,94);refreshButton.Name="OverlayRefresh";refreshButton.Icon=Icons.Refresh;
            var automatic=new SoftCheckBox{Name="OverlayAutoRefresh",Text="自动刷新，全部匹配后上轨",AutoSize=true};
            var timer=new Timer{Interval=refreshInterval};
            var stableFor=new System.Diagnostics.Stopwatch();
            OverlayDownloadBatch previous=null;
            bool autoChecking=false,closing=false;
            int scanVersion=0;
            var tips=new ToolTip();
            tips.SetToolTip(refreshButton,"重新扫描目录，保留手动指定的文件，重新检查下载状态");
            tips.SetToolTip(automatic,"每 5 秒刷新，文件稳定且通过检查后执行一次。不同帧率按时长换算。取消勾选可停止等待。");
            var status=new Label{Name="OverlayStatus",Dock=DockStyle.Fill,AutoEllipsis=true};
            var withMarker=new SoftCheckBox{Name="OverlayWithMarker",Text="同时铺 AI 标记",AutoSize=true};
            var details=UI.Button("轨道设置 ▸",null,120);
            details.Name="OverlayTrackSettings";details.Ghost=true;
            var videoPosition=UI.Row(UI.Label("视频位置",88),mode,trackLabel,track);
            var imagePosition=UI.Row(UI.Label("图片位置",88),imageMode,imageTrackLabel,imageTrack);
            Func<OverlayRow,bool> matched=item=>(!video.Checked||(item.Video!=""&&item.VideoIssue==""))&&
                (!image.Checked||(item.Image!=""&&item.ImageIssue==""));
            Action<DataGridViewRow> refresh=row=>{
                var item=(OverlayRow)row.Tag;
                row.Cells[1].Value=video.Checked?(item.Video==""?"未选择":Path.GetFileName(item.Video)):"未启用";
                row.Cells[2].Value=image.Checked?(item.Image==""?"未选择":Path.GetFileName(item.Image)):"未启用";
                row.Cells[1].ToolTipText=item.Video;row.Cells[2].ToolTipText=item.Image;
                if(!video.Checked&&!image.Checked)row.Cells[4].Value="请选择素材类型";
                else if(matched(item))row.Cells[4].Value=automatic.Checked?"已匹配":"待预览";
                else row.Cells[4].Value=String.Join("；",new[]{
                    video.Checked?(item.VideoIssue!=""?item.VideoIssue:item.Video==""?"缺视频":""):"",
                    image.Checked?(item.ImageIssue!=""?item.ImageIssue:item.Image==""?"缺图片":""):""
                }.Where(message=>message!=""));
                row.Cells[4].ToolTipText=Convert.ToString(row.Cells[4].Value);
            };
            Action invalidate=()=>{
                token="";markerSelection=null;markerPlan=null;apply.Enabled=false;
                foreach(DataGridViewRow row in grid.Rows){
                    row.Cells[3].Value=row.Cells[3].ToolTipText="";
                    row.Height=UI.RowHeight(dialog,48);
                    refresh(row);
                }
            };
            Action showMatchingStatus=()=>{
                int ready=grid.Rows.Cast<DataGridViewRow>().Count(r=>matched((OverlayRow)r.Tag));
                if(!video.Checked&&!image.Checked)status.Text="请选择视频或图片。";
                else if(ready==selected.Count)status.Text="已匹配 "+ready+" 条时间线。预览后确认目标轨道。";
                else if(ready==0&&String.IsNullOrWhiteSpace(directory.Text))status.Text="选择素材目录后自动匹配，也可以选中一行手动指定。";
                else status.Text="已匹配 "+ready+" / "+selected.Count+" 条。选中缺素材的行，手动指定对应文件。";
            };
            Action update=null;
            Func<int,OverlayDownloadBatch,Task> autoSubmit=null;
            Func<Task<OverlayDownloadBatch>> scan=()=>{
                string root=directory.Text.Trim();
                bool useVideo=video.Checked,useImage=image.Checked,ordered=matching.SelectedIndex==1,checkMovie=automatic.Checked;
                var choices=grid.Rows.Cast<DataGridViewRow>().Select(row=>{
                    var item=(OverlayRow)row.Tag;
                    return new OverlayDownloadBatch.Choice{Name=item.Timeline.Name,
                        Video=item.ManualVideo?item.Video:"",Image=item.ManualImage?item.Image:sharedImage};
                }).ToArray();
                return Task.Run(()=>new OverlayDownloadBatch(root,choices,useVideo,useImage,ordered,checkMovie));
            };
            Func<int,bool> current=version=>!closing&&!dialog.IsDisposed&&!dialog.Disposing&&version==scanVersion;
            Action<OverlayDownloadBatch> display=batch=>{
                foreach(DataGridViewRow row in grid.Rows){
                    var item=(OverlayRow)row.Tag;
                    var found=batch.Rows[row.Index];
                    if(video.Checked){item.Video=found.Video;item.VideoIssue=found.VideoIssue;}
                    if(image.Checked){item.Image=found.Image;item.ImageIssue=found.ImageIssue;}
                    refresh(row);
                }
            };
            Func<Task> match=async()=>{
                string root=directory.Text.Trim();
                if(running||readingDirectory||closing||root==""||(!video.Checked&&!image.Checked))return;
                timer.Stop();
                int version=++scanVersion;
                OverlayDownloadBatch ready=null;
                if(!automatic.Checked)invalidate();
                readingDirectory=true;update();
                try{
                    if(!automatic.Checked||previous==null)status.Text="正在读取素材目录…";
                    var batch=await scan();
                    if(!current(version))return;
                    matchedDirectory=root;
                    display(batch);
                    if(!automatic.Checked)showMatchingStatus();
                    else{
                        bool same=batch.SameFiles(previous);
                        if(!same)stableFor.Restart();
                        previous=batch;
                        if(same&&stableFor.ElapsedMilliseconds>=refreshInterval)ready=batch;
                        else status.Text="自动刷新中 · 已匹配 "+batch.Rows.Count(r=>r.Ready)+" / "+selected.Count+
                            (batch.Ready?" 条，正在确认下载完成。":" 条，每 5 秒检查一次。")+
                            "文件稳定后自动上轨，取消勾选可停止。";
                    }
                }catch(Exception error){
                    if(!current(version))return;
                    previous=null;
                    foreach(DataGridViewRow row in grid.Rows){
                        var item=(OverlayRow)row.Tag;
                        if(video.Checked)item.VideoIssue="目录读取失败";
                        if(image.Checked)item.ImageIssue="目录读取失败";
                        refresh(row);
                    }
                    status.Text=(automatic.Checked?"目录暂不可用，5 秒后重试。":"")+error.Message;
                }finally{readingDirectory=false;if(!closing&&!dialog.IsDisposed)update();}
                if(!current(version)||!automatic.Checked)return;
                if(ready==null){
                    // A Windows timer may fire slightly early. Do not repeat the
                    // full wait or let repeated manual refreshes bypass it.
                    int remaining=previous!=null&&previous.Ready
                        ?refreshInterval-(int)Math.Min(refreshInterval,stableFor.ElapsedMilliseconds):refreshInterval;
                    timer.Interval=Math.Max(50,remaining);
                    timer.Start();
                }
                else await autoSubmit(version,ready);
            };
            var browse=UI.Button("选择目录",async(s,e)=>{
                try{
                    string path=await PathPicker.ChooseFolderAsync(dialog,"选择素材目录",directory.Text,Preferences.LastDirectory);
                    if(path!=null){directory.Text=path;await match();}
                }catch(Exception error){if(!dialog.IsDisposed)status.Text=error.Message;}
            },122);
            var rematch=UI.Button("匹配目录",async(s,e)=>await match(),116);
            Action<bool> manual=isImage=>{
                if(grid.SelectedRows.Count!=1||running||readingDirectory||automatic.Checked)return;
                var extensions=isImage?OverlayMatching.ImageExtensions:OverlayMatching.Extensions;
                try{
                    string type=isImage?"图片":"视频";
                    string path=PathPicker.ChooseFile(dialog,"指定"+type,"素材文件|"+String.Join(";",extensions.Select(ext=>"*"+ext)),directory.Text);
                    if(path==null)return;
                    var item=(OverlayRow)grid.SelectedRows[0].Tag;
                    if(isImage){item.ManualImage=true;item.Image=path;item.ImageIssue="";}
                    else{item.ManualVideo=true;item.Video=path;item.VideoIssue="";}
                    invalidate();showMatchingStatus();update();
                }catch(Exception error){status.Text=error.Message;}
            };
            var manualVideo=UI.Button("指定视频",(s,e)=>manual(false),104);
            var manualImage=UI.Button("指定图片",(s,e)=>manual(true),104);
            var commonImage=UI.Button("所有集共用图片",(s,e)=>{
                try{
                    string path=PathPicker.ChooseFile(dialog,"选择用于全部时间线的图片","图片文件|"+String.Join(";",OverlayMatching.ImageExtensions.Select(ext=>"*"+ext)),directory.Text);
                    if(path==null)return;
                    sharedImage=path;
                    foreach(DataGridViewRow row in grid.Rows){
                        var item=(OverlayRow)row.Tag;item.Image=sharedImage;item.ManualImage=false;item.ImageIssue="";
                    }
                    invalidate();showMatchingStatus();update();
                }catch(Exception error){status.Text=error.Message;}
            },150);
            var selectedLabel=UI.Label("选中行",165);
            selectedLabel.AutoEllipsis=true;
            update=()=>{
                bool idle=!running&&!readingDirectory&&!automatic.Checked;
                withMarker.Enabled=idle&&video.Checked;
                bool hasType=video.Checked||image.Checked;
                bool hasFolder=!String.IsNullOrWhiteSpace(directory.Text);
                bool hasRow=grid.SelectedRows.Count==1;
                browse.Enabled=directory.Enabled=video.Enabled=image.Enabled=matching.Enabled=details.Enabled=idle;
                rematch.Enabled=idle&&hasFolder&&hasType;
                refreshButton.Enabled=!running&&!readingDirectory&&hasFolder&&hasType;
                automatic.Enabled=automatic.Checked?(!running||autoChecking):idle&&hasFolder&&video.Checked;
                manualVideo.Enabled=idle&&video.Checked&&hasRow;
                manualImage.Enabled=idle&&image.Checked&&hasRow;
                manualVideo.Visible=video.Checked;manualImage.Visible=commonImage.Visible=image.Checked;
                commonImage.Enabled=idle&&image.Checked;
                preview.Enabled=idle&&hasType&&grid.Rows.Cast<DataGridViewRow>().All(r=>matched((OverlayRow)r.Tag));
                apply.Enabled=idle&&token!="";
                close.Enabled=!running;
                markerTab.Enabled=idle;
                details.Text=expanded?"轨道设置 ▾":"轨道设置 ▸";
                float trackRowHeight=UI.RowHeight(dialog,48);
                layout.RowStyles[2].Height=expanded&&video.Checked?trackRowHeight:0;
                layout.RowStyles[3].Height=expanded&&image.Checked?trackRowHeight:0;
                videoPosition.Visible=expanded&&video.Checked;
                imagePosition.Visible=expanded&&image.Checked;
                mode.Enabled=idle&&video.Checked;imageMode.Enabled=idle&&image.Checked;
                track.Enabled=idle&&video.Checked&&mode.SelectedIndex==3;
                imageTrack.Enabled=idle&&image.Checked&&imageMode.SelectedIndex==3;
                trackLabel.Visible=track.Parent.Visible=mode.SelectedIndex==3;
                imageTrackLabel.Visible=imageTrack.Parent.Visible=imageMode.SelectedIndex==3;
                grid.Columns[1].Visible=video.Checked;grid.Columns[2].Visible=image.Checked;
                selectedLabel.Text=hasRow?"选中："+((OverlayRow)grid.SelectedRows[0].Tag).Timeline.Name:"选中一行更换文件";
            };
            Action refreshOptions=()=>{invalidate();showMatchingStatus();update();};
            withMarker.CheckedChanged+=(s,e)=>{refreshOptions();if(withMarker.Checked)status.Text="在「AI 标记」选一次模板，再回本页预览并执行。";};
            video.CheckedChanged+=async(s,e)=>{refreshOptions();if(video.Checked)await match();};
            image.CheckedChanged+=async(s,e)=>{refreshOptions();if(image.Checked)await match();};
            directory.TextChanged+=(s,e)=>{
                if(automatic.Checked)automatic.Checked=false;
                scanVersion++;
                sharedImage=matchedDirectory="";
                foreach(DataGridViewRow row in grid.Rows){
                    var item=(OverlayRow)row.Tag;
                    item.Video=item.Image=item.VideoIssue=item.ImageIssue="";
                    item.ManualVideo=item.ManualImage=false;
                }
                refreshOptions();
            };
            directory.KeyDown+=async(s,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;await match();}};
            matching.SelectedIndexChanged+=async(s,e)=>{refreshOptions();await match();};
            mode.SelectedIndexChanged+=(s,e)=>refreshOptions();imageMode.SelectedIndexChanged+=(s,e)=>refreshOptions();
            track.ValueChanged+=(s,e)=>refreshOptions();imageTrack.ValueChanged+=(s,e)=>refreshOptions();
            details.Click+=(s,e)=>{expanded=!expanded;update();};
            grid.SelectionChanged+=(s,e)=>update();
            grid.CellDoubleClick+=(s,e)=>{if(e.RowIndex>=0&&(e.ColumnIndex==1||e.ColumnIndex==2))manual(e.ColumnIndex==2);};
            Func<Task> checkPlan=async()=>{
                invalidate();running=true;update();
                try{
                    bool joint=video.Checked&&withMarker.Checked;
                    markerSelection=joint?overlayMarker():null;
                    status.Text=joint?"正在一起检查素材、AI 标记和目标轨道…":"正在检查素材和目标轨道…";
                    var mappings=new List<object>();
                    // The bridge checks paths as part of the read-only plan and
                    // rechecks before import. Avoid probing network shares on the UI thread.
                    foreach(DataGridViewRow row in grid.Rows){
                        var item=(OverlayRow)row.Tag;item.VideoResult=item.ImageResult=item.MarkerResult="";
                        if(video.Checked){
                            mappings.Add(Data.Map("id",item.Timeline.Id,"path",item.Video,"kind","video","mode",OverlayMatching.TrackMode(mode.SelectedIndex,false,video.Checked),"track",(int)track.Value));
                        }
                        if(image.Checked){
                            mappings.Add(Data.Map("id",item.Timeline.Id,"path",item.Image,"kind","image","mode",OverlayMatching.TrackMode(imageMode.SelectedIndex,true,video.Checked),"track",(int)imageTrack.Value));
                        }
                    }
                    var first=(OverlayRow)grid.Rows[0].Tag;
                    string baseName=new DirectoryInfo(matchedDirectory!=""?matchedDirectory:Path.GetDirectoryName(video.Checked?first.Video:first.Image)).Name;
                    var args=Data.Map("mappings",mappings.ToArray(),"binBaseName",baseName);
                    if(joint)Data.Obj(args)["marker"]=markerSelection.PreviewArgs();
                    var result=await call("video_overlay_preview",args);
                    if(closing||dialog.IsDisposed)return;
                    markerPlan=Data.Get(result,"marker");
                    var markers=Data.Items(Data.Get(markerPlan,"rows")).ToDictionary(x=>Data.Text(x,"id"));
                    var plans=Data.Items(Data.Get(result,"rows")).ToLookup(x=>Data.Text(x,"id"));
                    foreach(var pair in byId){
                        var row=pair.Value;
                        var entries=plans[pair.Key].ToArray();
                        if(entries.Length!=(video.Checked?1:0)+(image.Checked?1:0)||
                            entries.Count(x=>Data.Text(x,"kind")=="video")!=(video.Checked?1:0)||
                            entries.Count(x=>Data.Text(x,"kind")=="image")!=(image.Checked?1:0)||
                            entries.Any(x=>Data.Number(x,"track")<1||Data.Number(x,"duration")<1))
                            throw new InvalidOperationException("未收到完整的素材上轨计划，请重新预览。");
                        var tracks=entries.Select(x=>(Data.Text(x,"kind")=="image"?"图片":"视频")+" V"+Data.Number(x,"track")+(Data.Bool(x,"newTrack")?"（新建）":"")).ToList();
                        string info="覆盖 "+Data.Number(entries[0],"duration")+" 帧，保留原音轨";
                        if(joint){
                            object mark;
                            if(!markers.TryGetValue(pair.Key,out mark)||(!Data.Bool(mark,"covered")&&Data.Number(mark,"track")<1))
                                throw new InvalidOperationException("未收到有效的 AI 标记目标轨道，请重新预览。");
                            bool skip=Data.Bool(mark,"covered");
                            tracks.Add(skip?"AI 标记已铺满":"AI 标记 V"+Data.Number(mark,"track")+(Data.Bool(mark,"newTrack")?"（新建）":""));
                            info+=skip?"\n已有标记保留":"\nAI 标记补 "+Data.Number(mark,"missingFrames")+" 帧";
                            if(Data.Bool(mark,"adjustCanvas"))info+=" · 转为 "+Data.Number(mark,"width")+"×"+Data.Number(mark,"height");
                        }
                        row.Height=UI.RowHeight(dialog,tracks.Count>2?72:48);
                        row.Cells[3].Value=row.Cells[3].ToolTipText=String.Join("\n",tracks);
                        row.Cells[4].Value=row.Cells[4].ToolTipText=info;
                    }
                    token=Data.Text(result,"token");
                    if(String.IsNullOrWhiteSpace(token))throw new InvalidOperationException("没有收到预览凭据，请重新预览。");
                    status.Text=(joint?"预览完成。每集上轨后立即补标，再处理下一集。":"预览完成。")+"执行时新建素材目录："+Data.Text(result,"folder");
                }catch(Exception error){token="";if(!closing&&!dialog.IsDisposed)status.Text=error.Message;}
                finally{running=false;if(!closing&&!dialog.IsDisposed)update();}
            };
            preview.Click+=async(s,e)=>{if(preview.Enabled)await checkPlan();};
            Action markPending=()=>{
                foreach(var row in byId.Values){
                    var entry=(OverlayRow)row.Tag;
                    if(entry.VideoResult==""&&entry.ImageResult==""&&entry.MarkerResult=="")
                        row.Cells[4].Value=row.Cells[4].ToolTipText="未处理";
                }
            };
            Action<object> showResults=value=>{
                foreach(var item in Data.Items(Data.Get(value,"results"))){
                    var row=byId[Data.Text(item,"id")];
                    var entry=(OverlayRow)row.Tag;
                    string message=Data.Text(item,"message");
                    switch(Data.Text(item,"kind")){
                        case "image":entry.ImageResult="图片："+message;break;
                        case "fusion":entry.MarkerResult="AI 标记："+message;break;
                        default:entry.VideoResult="视频："+message;break;
                    }
                    row.Cells[4].Value=row.Cells[4].ToolTipText=String.Join("\n",
                        new[]{entry.VideoResult,entry.ImageResult,entry.MarkerResult}.Where(x=>x!=""));
                }
                if(Data.Number(value,"failed")>0)markPending();
                ApplyResults(byId.Values.Where(row=>{
                    var entry=(OverlayRow)row.Tag;
                    return entry.VideoResult!=""||entry.ImageResult!=""||entry.MarkerResult!="";
                }).Select(row=>Data.Map("id",((OverlayRow)row.Tag).Timeline.Id,"message",Convert.ToString(row.Cells[4].Value))).ToArray());
            };
            Action<object> report=value=>{
                if(!running||dialog.IsDisposed)return;
                DataGridViewRow row;
                if(!byId.TryGetValue(Data.Text(value,"timelineId"),out row))return;
                status.Text=Data.Number(value,"index")+" / "+Data.Number(value,"total")+"　"+((OverlayRow)row.Tag).Timeline.Name+" · "+Data.Text(value,"message");
            };
            Func<bool,Task> execute=async auto=>{
                if(running||readingDirectory||token==""||closing||dialog.IsDisposed)return;
                string confirmed=token;token="";running=true;update();
                OperationProgress+=report;
                try{
                    status.Text=markerSelection==null?"正在执行素材上轨…":"正在准备 AI 标记模板…";
                    var result=await WithFusionAssets(call,markerSelection,markerPlan,async assets=>{
                        status.Text=markerSelection==null?"正在执行素材上轨…":"正在逐集上轨并铺 AI 标记…";
                        var args=Data.Map("token",confirmed);
                        if(assets!=null)Data.Obj(args)["marker"]=assets;
                        var batch=await call("video_overlay_apply",args);
                        if(!Data.Bool(batch,"needsConfirmation"))return batch;
                        showResults(batch);
                        if(Data.Get(batch,"rateMismatch")==null)throw new InvalidOperationException("上轨请求需要核对，请检查达芬奇。");
                        bool proceed=auto;
                        if(!auto)using(var confirmation=CreateOverlayRateConfirmation(batch))proceed=confirmation.ShowDialog(dialog)==DialogResult.OK;
                        if(!proceed){
                            await call("video_overlay_cancel",Data.Map("token",confirmed));
                            markPending();
                            status.Text="已取消剩余上轨，保留已完成的 "+Data.Number(batch,"completed")+" 项素材。";
                            return null;
                        }
                        status.Text="已确认帧率差异，继续上轨…";
                        // The bridge revalidates and re-exports a static title on resume.
                        string comp=Data.Text(assets,"compPath");
                        if(comp!="")File.Delete(comp);
                        Data.Obj(args)["confirmRateMismatch"]=true;
                        return await call("video_overlay_apply",args);
                    });
                    if(result==null)return;
                    showResults(result);
                    status.Text=Data.Text(result,"message");
                    Notify("素材上轨",status.Text);
                }catch(Exception error){status.Text="未确认完成，请检查时间线后重新预览："+error.Message;}
                finally{OperationProgress-=report;running=false;if(!closing&&!dialog.IsDisposed)update();}
            };
            apply.Click+=async(s,e)=>{if(apply.Enabled)await execute(false);};
            bool finishing=false;
            autoSubmit=async(version,batch)=>{
                // No timer is armed during preview or apply. A preview can still be
                // cancelled, but a write is never abandoned or retried automatically.
                autoChecking=true;
                try{
                    await checkPlan();
                    if(closing||dialog.IsDisposed)return;
                    if(token==""){
                        if(current(version))status.Text="自动上轨已停止。"+status.Text;
                        return;
                    }
                    running=true;update();
                    string errorMessage="";
                    if(current(version)){
                        status.Text="预检通过，正在复查下载文件…";
                        OverlayDownloadBatch latest=null;
                        try{latest=await scan();}catch(Exception error){errorMessage=error.Message;}
                        if(current(version)&&latest!=null&&latest.SameFiles(batch)){
                            autoChecking=false;
                            running=false;
                            await execute(true);
                            return;
                        }
                        if(current(version)&&latest!=null){invalidate();display(latest);}
                    }
                    string unused=token;token="";
                    try{await call("video_overlay_cancel",Data.Map("token",unused));}catch{ /* No apply was sent. */ }
                    if(!closing&&!dialog.IsDisposed)
                        status.Text=current(version)?"预检期间文件发生变化或不可读，未上轨，请刷新后重试。"+errorMessage:"已取消自动上轨，未写入素材。";
                }catch(Exception error){
                    token="";
                    if(!closing&&!dialog.IsDisposed)status.Text="自动上轨已停止。"+error.Message;
                }finally{
                    autoChecking=running=false;
                    if(!closing&&!dialog.IsDisposed){
                        finishing=true;
                        automatic.Checked=false;
                        finishing=false;
                        update();
                    }
                }
            };
            refreshButton.Click+=async(s,e)=>await match();
            timer.Tick+=async(s,e)=>{
                timer.Stop();
                if(!closing&&automatic.Checked&&page.Visible)await match();
            };
            automatic.CheckedChanged+=async(s,e)=>{
                timer.Stop();previous=null;stableFor.Reset();scanVersion++;
                if(closing||finishing)return;
                if(automatic.Checked){
                    if(withMarker.Checked){
                        try{overlayMarker();}
                        catch(Exception error){automatic.Checked=false;status.Text=error.Message;return;}
                    }
                    invalidate();update();
                    await match();
                }else{
                    if(!autoChecking)invalidate();
                    status.Text=autoChecking?"已取消自动上轨，等待本次检查结束。":"已停止自动刷新，未自动上轨。";
                    update();
                }
            };
            layout.Controls.Add(UI.FlexRow(new Control[]{UI.Label("素材目录",88),directory,browse},0,100,0),0,0);
            layout.Controls.Add(UI.Row(UI.Label("匹配方式",88),matching,rematch,details,withMarker),0,1);
            layout.Controls.Add(videoPosition,0,2);
            layout.Controls.Add(imagePosition,0,3);
            layout.Controls.Add(grid,0,4);
            layout.Controls.Add(UI.Row(selectedLabel,manualVideo,manualImage,commonImage),0,5);
            layout.Controls.Add(status,0,6);
            layout.Controls.Add(UI.FlexRow(new Control[]{preview,apply,close,new Panel(),refreshButton,automatic},0,0,0,100,0,0),0,7);
            dialog.DpiChanged+=(s,e)=>update();
            page.VisibleChanged+=(s,e)=>{
                if(page.Visible||closing||dialog.Disposing)return;
                if(automatic.Checked&&!running)automatic.Checked=false;
                if(token!="")refreshOptions();
            };
            dialog.FormClosing+=(s,e)=>{
                if(running){e.Cancel=true;return;}
                closing=true;scanVersion++;timer.Stop();
            };
            dialog.Disposed+=(s,e)=>{closing=true;scanVersion++;timer.Dispose();tips.Dispose();};
            refreshOptions();
        }
    }
}
