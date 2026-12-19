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
            internal string Video="",Image="",VideoResult="",ImageResult="",VideoIssue="",ImageIssue="";
            internal bool ManualVideo,ManualImage;
        }
        async void OpenVideoOverlay(){
            if(busy||polling){SetStatus("正在处理其他任务，请稍候。");return;}
            try{
                Chosen();busy=true;ApplySnapshot(await Backend.Call("snapshot",""));
                using(var dialog=CreateVideoOverlayDialog())dialog.ShowDialog(this);
            }catch(Exception error){SetStatus(error.Message);Notify("素材上轨",error.Message);}finally{busy=false;}
        }
        internal Form CreateVideoOverlayDialog(){
            var selected=Chosen().OrderBy(t=>t.Name,new NaturalComparer()).ToList();
            string project=CurrentId;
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
            var overlayMarker=BuildFusionOverlayPage(dialog,markerPage,selected,project,mediaTab,markerClose);
            BuildMediaOverlayPage(dialog,mediaPage,selected,project,video,image,markerTab,mediaClose,overlayMarker);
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
        void BuildMediaOverlayPage(Form dialog,Panel page,List<Timeline> selected,string project,SoftCheckBox video,
            SoftCheckBox image,SoftButton markerTab,SoftButton close,Func<bool,Task<object>> overlayMarker){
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
            grid.MultiSelect=false;grid.DefaultCellStyle.WrapMode=DataGridViewTriState.True;grid.RowTemplate.Height=48;
            foreach(var timeline in selected){
                int index=grid.Rows.Add(timeline.Name,"未选择","未启用","","");
                grid.Rows[index].Tag=new OverlayRow{Timeline=timeline};
            }
            string token="",sharedImage="",matchedDirectory="";
            bool running=false,readingDirectory=false,expanded=false;
            var preview=UI.Button("检查并预览",null,140);preview.Name="OverlayPreview";
            var apply=UI.Button("执行素材上轨",null,160,true);
            var status=new Label{Dock=DockStyle.Fill,AutoEllipsis=true};
            var withMarker=new SoftCheckBox{Text="同时铺 AI 标记",AutoSize=true};
            var details=UI.Button("轨道设置 ▸",null,120);
            details.Name="OverlayTrackSettings";details.Ghost=true;
            var videoPosition=UI.Row(UI.Label("视频位置",88),mode,trackLabel,track);
            var imagePosition=UI.Row(UI.Label("图片位置",88),imageMode,imageTrackLabel,imageTrack);
            Func<OverlayRow,bool> matched=item=>(!video.Checked||item.Video!="")&&(!image.Checked||item.Image!="");
            Action<DataGridViewRow> refresh=row=>{
                var item=(OverlayRow)row.Tag;
                row.Cells[1].Value=video.Checked?(item.Video==""?"未选择":Path.GetFileName(item.Video)):"未启用";
                row.Cells[2].Value=image.Checked?(item.Image==""?"未选择":Path.GetFileName(item.Image)):"未启用";
                row.Cells[1].ToolTipText=item.Video;row.Cells[2].ToolTipText=item.Image;
                if(!video.Checked&&!image.Checked)row.Cells[4].Value="请选择素材类型";
                else if(matched(item))row.Cells[4].Value="待预览";
                else row.Cells[4].Value=String.Join("；",new[]{
                    video.Checked&&item.Video==""?(item.VideoIssue==""?"缺视频":item.VideoIssue):"",
                    image.Checked&&item.Image==""?(item.ImageIssue==""?"缺图片":item.ImageIssue):""
                }.Where(message=>message!=""));
                row.Cells[4].ToolTipText=Convert.ToString(row.Cells[4].Value);
            };
            Action invalidate=()=>{
                token="";apply.Enabled=false;
                foreach(DataGridViewRow row in grid.Rows){row.Cells[3].Value="";refresh(row);}
            };
            Action showMatchingStatus=()=>{
                int ready=grid.Rows.Cast<DataGridViewRow>().Count(r=>matched((OverlayRow)r.Tag));
                if(!video.Checked&&!image.Checked)status.Text="请选择视频或图片。";
                else if(ready==selected.Count)status.Text="已匹配 "+ready+" 条时间线。预览后确认目标轨道。";
                else if(ready==0&&String.IsNullOrWhiteSpace(directory.Text))status.Text="选择素材目录后自动匹配，也可以选中一行手动指定。";
                else status.Text="已匹配 "+ready+" / "+selected.Count+" 条。选中缺素材的行，手动指定对应文件。";
            };
            Action update=null;
            Func<Task> match=async()=>{
                string root=directory.Text.Trim();
                if(running||readingDirectory||root==""||(!video.Checked&&!image.Checked))return;
                invalidate();readingDirectory=true;update();
                try{
                    status.Text="正在读取素材目录…";
                    var all=await Task.Run(()=>Directory.GetFiles(root));
                    if(dialog.IsDisposed)return;
                    matchedDirectory=root;
                    foreach(bool isImage in new[]{false,true}){
                        if(isImage?!image.Checked:!video.Checked)continue;
                        var files=all.Where(f=>(isImage?OverlayMatching.ImageExtensions:OverlayMatching.Extensions).Contains(Path.GetExtension(f),StringComparer.OrdinalIgnoreCase))
                            .OrderBy(Path.GetFileName,new NaturalComparer()).ToArray();
                        bool shared=isImage&&sharedImage!="";
                        bool order=matching.SelectedIndex==1;
                        bool countOK=shared||!order||(files.Length==selected.Count&&selected.Select(t=>t.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()==selected.Count);
                        foreach(DataGridViewRow row in grid.Rows){
                            var item=(OverlayRow)row.Tag;
                            if(isImage?item.ManualImage:item.ManualVideo)continue;
                            var found=shared?new[]{sharedImage}:!countOK?new string[0]:order?new[]{files[row.Index]}:OverlayMatching.Candidates(item.Timeline.Name,files,isImage);
                            string type=isImage?"图片":"视频";
                            string issue=!countOK?type+"无法按顺序匹配":found.Length>1?type+"有多个候选":found.Length==0?"未匹配到"+type:"";
                            if(isImage){item.Image=found.Length==1?found[0]:"";item.ImageIssue=issue;}
                            else{item.Video=found.Length==1?found[0]:"";item.VideoIssue=issue;}
                        }
                    }
                    foreach(DataGridViewRow row in grid.Rows)refresh(row);
                    showMatchingStatus();
                }catch(Exception error){if(!dialog.IsDisposed)status.Text=error.Message;}
                finally{readingDirectory=false;if(!dialog.IsDisposed)update();}
            };
            var browse=UI.Button("选择目录",async(s,e)=>{
                try{
                    string path=await PathPicker.ChooseFolderAsync(dialog,"选择素材目录",directory.Text,Preferences.LastDirectory);
                    if(path!=null){directory.Text=path;await match();}
                }catch(Exception error){if(!dialog.IsDisposed)status.Text=error.Message;}
            },122);
            var rematch=UI.Button("匹配目录",async(s,e)=>await match(),116);
            Action<bool> manual=isImage=>{
                if(grid.SelectedRows.Count!=1||running||readingDirectory)return;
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
                bool idle=!running&&!readingDirectory;
                withMarker.Enabled=idle&&video.Checked;
                bool hasType=video.Checked||image.Checked;
                bool hasFolder=!String.IsNullOrWhiteSpace(directory.Text);
                bool hasRow=grid.SelectedRows.Count==1;
                browse.Enabled=directory.Enabled=video.Enabled=image.Enabled=matching.Enabled=details.Enabled=idle;
                rematch.Enabled=idle&&hasFolder&&hasType;
                manualVideo.Enabled=idle&&video.Checked&&hasRow;
                manualImage.Enabled=idle&&image.Checked&&hasRow;
                manualVideo.Visible=video.Checked;manualImage.Visible=commonImage.Visible=image.Checked;
                commonImage.Enabled=idle&&image.Checked;
                preview.Enabled=idle&&hasType&&grid.Rows.Cast<DataGridViewRow>().All(r=>matched((OverlayRow)r.Tag));
                apply.Enabled=idle&&token!="";
                close.Enabled=markerTab.Enabled=idle;
                details.Text=expanded?"轨道设置 ▾":"轨道设置 ▸";
                float trackRowHeight=(float)Math.Round(48*dialog.DeviceDpi/96f);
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
            preview.Click+=async(s,e)=>{
                if(!preview.Enabled)return;
                invalidate();running=true;update();
                try{
                    CheckContext(project);
                    status.Text="正在检查素材和目标轨道…";
                    var mappings=new List<object>();
                    foreach(DataGridViewRow row in grid.Rows){
                        var item=(OverlayRow)row.Tag;item.VideoResult=item.ImageResult="";
                        if(video.Checked){
                            ExplorerImport.Validate(item.Video);
                            mappings.Add(Data.Map("id",item.Timeline.Id,"path",item.Video,"kind","video","mode",OverlayMatching.TrackMode(mode.SelectedIndex,false,video.Checked),"track",(int)track.Value));
                        }
                        if(image.Checked){
                            ExplorerImport.Validate(item.Image);
                            mappings.Add(Data.Map("id",item.Timeline.Id,"path",item.Image,"kind","image","mode",OverlayMatching.TrackMode(imageMode.SelectedIndex,true,video.Checked),"track",(int)imageTrack.Value));
                        }
                    }
                    var first=(OverlayRow)grid.Rows[0].Tag;
                    string baseName=new DirectoryInfo(matchedDirectory!=""?matchedDirectory:Path.GetDirectoryName(video.Checked?first.Video:first.Image)).Name;
                    var result=await Backend.Call("video_overlay_preview",project,Data.Map("mappings",mappings.ToArray(),"binBaseName",baseName));
                    if(video.Checked&&withMarker.Checked)await overlayMarker(true);
                    var plans=Data.Items(Data.Get(result,"rows")).ToLookup(x=>Data.Text(x,"id"));
                    foreach(DataGridViewRow row in grid.Rows){
                        var entries=plans[((OverlayRow)row.Tag).Timeline.Id].ToArray();
                        row.Cells[3].Value=String.Join("\n",entries.Select(x=>(Data.Text(x,"kind")=="image"?"图片":"视频")+" V"+Data.Number(x,"track")+(Data.Bool(x,"newTrack")?"（新建）":"")));
                        if(video.Checked&&withMarker.Checked)row.Cells[3].Value+="\nAI 标记在画面上方";
                        row.Cells[4].Value="覆盖 "+Data.Number(entries[0],"duration")+" 帧，保留原音轨";
                        row.Cells[4].ToolTipText=Convert.ToString(row.Cells[4].Value);
                    }
                    token=Data.Text(result,"token");
                    status.Text="预览完成。执行时新建素材目录："+Data.Text(result,"folder");
                }catch(Exception error){status.Text=error.Message;}
                finally{running=false;update();}
            };
            apply.Click+=async(s,e)=>{
                if(!apply.Enabled)return;
                string confirmed=token;token="";running=true;update();
                try{
                    CheckContext(project);
                    status.Text="正在执行素材上轨…";
                    var result=await Backend.Call("video_overlay_apply",project,Data.Map("token",confirmed));
                    Action<object> showResults=value=>{
                        foreach(var item in Data.Items(Data.Get(value,"results"))){
                            var row=grid.Rows.Cast<DataGridViewRow>().First(x=>((OverlayRow)x.Tag).Timeline.Id==Data.Text(item,"id"));
                            var entry=(OverlayRow)row.Tag;
                            if(Data.Text(item,"kind")=="image")entry.ImageResult="图片："+Data.Text(item,"message");
                            else entry.VideoResult="视频："+Data.Text(item,"message");
                            string message=String.Join("\n",new[]{entry.VideoResult,entry.ImageResult}.Where(x=>x!=""));
                            row.Cells[4].Value=message;row.Cells[4].ToolTipText=message;
                        }
                        ApplyResults(grid.Rows.Cast<DataGridViewRow>()
                            .Where(row=>((OverlayRow)row.Tag).VideoResult!=""||((OverlayRow)row.Tag).ImageResult!="")
                            .Select(row=>Data.Map("id",((OverlayRow)row.Tag).Timeline.Id,"message",Convert.ToString(row.Cells[4].Value))).ToArray());
                    };
                    showResults(result);
                    if(Data.Bool(result,"needsConfirmation")){
                        bool proceed;
                        using(var confirmation=CreateOverlayRateConfirmation(result))proceed=confirmation.ShowDialog(dialog)==DialogResult.OK;
                        if(!proceed){
                            await Backend.Call("video_overlay_cancel",project,Data.Map("token",confirmed));
                            status.Text="已取消剩余上轨，保留已完成的 "+Data.Number(result,"completed")+" 项。";
                            return;
                        }
                        CheckContext(project);status.Text="已确认帧率差异，继续上轨…";
                        result=await Backend.Call("video_overlay_apply",project,Data.Map("token",confirmed,"confirmRateMismatch",true));
                        showResults(result);
                    }
                    status.Text=Data.Text(result,"message");
                    if(video.Checked&&withMarker.Checked&&Data.Number(result,"failed")==0){
                        status.Text="超清视频已上轨，正在铺 AI 标记…";
                        var marks=await overlayMarker(false);
                        var markRows=Data.Items(Data.Get(marks,"results")).Concat(Data.Items(Data.Get(marks,"rows"))).ToDictionary(x=>Data.Text(x,"id"));
                        foreach(DataGridViewRow row in grid.Rows){
                            object mark;var entry=(OverlayRow)row.Tag;
                            row.Cells[4].Value+="；AI 标记："+(markRows.TryGetValue(entry.Timeline.Id,out mark)?Data.Text(mark,"message"):"未处理");
                        }
                        status.Text=Data.Number(marks,"failed")==0?"超清视频和 AI 标记已完成。":"超清视频已上轨，AI 标记未全部完成，请查看逐集结果。";
                    }
                    Notify("素材上轨",status.Text);
                }catch(Exception error){status.Text="未确认完成，请检查时间线后重新预览："+error.Message;}
                finally{running=false;update();}
            };
            layout.Controls.Add(UI.FlexRow(new Control[]{UI.Label("素材目录",88),directory,browse},0,100,0),0,0);
            layout.Controls.Add(UI.Row(UI.Label("匹配方式",88),matching,rematch,details,withMarker),0,1);
            layout.Controls.Add(videoPosition,0,2);
            layout.Controls.Add(imagePosition,0,3);
            layout.Controls.Add(grid,0,4);
            layout.Controls.Add(UI.Row(selectedLabel,manualVideo,manualImage,commonImage),0,5);
            layout.Controls.Add(status,0,6);
            layout.Controls.Add(UI.Row(preview,apply,close),0,7);
            dialog.DpiChanged+=(s,e)=>update();
            page.VisibleChanged+=(s,e)=>{if(!page.Visible&&token!=""&&!dialog.Disposing)refreshOptions();};
            dialog.FormClosing+=(s,e)=>{if(running||readingDirectory)e.Cancel=true;};
            refreshOptions();
        }
    }
}
