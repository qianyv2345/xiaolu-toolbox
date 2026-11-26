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
        sealed class OverlayRow {internal Timeline Timeline;internal string Video="",Image="",VideoResult="",ImageResult="";}
        async void OpenVideoOverlay(){
            if(busy||polling){SetStatus("正在处理其他任务，请稍候。");return;}
            try{Chosen();busy=true;ApplySnapshot(await Backend.Call("snapshot",""));using(var dialog=CreateVideoOverlayDialog())dialog.ShowDialog(this);}
            catch(Exception error){SetStatus(error.Message);Notify("素材上轨",error.Message);}finally{busy=false;}
        }
        internal Form CreateVideoOverlayDialog(){
            var selected=Chosen().OrderBy(t=>t.Name,new NaturalComparer()).ToList();string project=CurrentId;var dialog=UI.Dialog(this,"素材上轨",1240,820);dialog.MinimumSize=new Size(1160,740);
            var layout=UI.Stack(dialog,50,50,50,50,50,0,68,54);
            var directory=UI.Text(600);directory.Name="OverlayDirectory";
            var video=new SoftCheckBox{Text="视频（仅画面）",Checked=true,AutoSize=false,Size=new Size(160,36),Name="OverlayVideo"};
            var image=new SoftCheckBox{Text="图片（铺满）",AutoSize=false,Size=new Size(150,36),Name="OverlayImage"};
            var matching=UI.Combo(210,"同名／集数匹配","按数字顺序匹配");matching.Name="OverlayMatching";
            var mode=UI.Combo(300,"已有内容上方第一条空轨道","最上方空视频轨（否则新建）","始终新建最上方视频轨","指定视频轨");mode.Name="OverlayVideoMode";var track=UI.Number(5,1,128,80);track.Name="OverlayVideoTrack";
            var imageMode=UI.Combo(300,"已有内容上方第一条空轨道","自动放在视频上方的空轨道","始终新建最上方视频轨","指定视频轨");imageMode.Name="OverlayImageMode";var imageTrack=UI.Number(6,1,128,80);imageTrack.Name="OverlayImageTrack";
            var grid=UI.Grid();grid.Name="OverlayGrid";UI.Column(grid,"timeline","时间线",80);UI.Column(grid,"video","视频文件",250);UI.Column(grid,"image","图片文件",250);UI.Column(grid,"target","目标轨道",145);UI.Column(grid,"result","检查 / 结果",355);
            grid.DefaultCellStyle.WrapMode=DataGridViewTriState.True;grid.RowTemplate.Height=54;
            foreach(var t in selected){int i=grid.Rows.Add(t.Name,"未选择","未启用","","请匹配文件");grid.Rows[i].Tag=new OverlayRow{Timeline=t};}
            string token="",sharedImage="";bool running=false;var preview=UI.Button("检查并预览",null,140);var apply=UI.Button("执行素材上轨",null,190,true);apply.Enabled=false;
            var status=new Label{Dock=DockStyle.Fill,Text="可同时添加视频和图片；图片默认放在视频上方，铺满至原结尾。",AutoEllipsis=true};
            Action invalidate=()=>{token="";apply.Enabled=false;foreach(DataGridViewRow r in grid.Rows)r.Cells[3].Value="";};
            Action<DataGridViewRow> refresh=r=>{var item=(OverlayRow)r.Tag;r.Cells[1].Value=video.Checked?(item.Video==""?"未选择":item.Video):"未启用";r.Cells[2].Value=image.Checked?(item.Image==""?"未选择":item.Image):"未启用";r.Cells[1].ToolTipText=item.Video;r.Cells[2].ToolTipText=item.Image;};
            bool readingDirectory=false;
            Action<bool> controls=null;
            Func<Task> match=async()=>{
                if(running||readingDirectory)return;
                invalidate();
                readingDirectory=true;controls(false);
                try{
                if(!video.Checked&&!image.Checked)throw new InvalidOperationException("请至少勾选视频或图片。");
                string root=directory.Text;
                if(String.IsNullOrWhiteSpace(root))throw new IOException("请选择素材所在目录。");
                status.Text="正在读取素材目录…";
                var all=await Task.Run(()=>Directory.GetFiles(root));
                if(dialog.IsDisposed)return;
                foreach(bool isImage in new[]{false,true}){
                    if(isImage?!image.Checked:!video.Checked)continue;
                    var files=all.Where(f=>(isImage?OverlayMatching.ImageExtensions:OverlayMatching.Extensions).Contains(Path.GetExtension(f),StringComparer.OrdinalIgnoreCase)).OrderBy(f=>Path.GetFileName(f),new NaturalComparer()).ToArray();
                    bool shared=isImage&&sharedImage!="";
                    bool countOK=shared||matching.SelectedIndex!=1||(files.Length==selected.Count&&selected.Select(t=>t.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count()==selected.Count);
                    foreach(DataGridViewRow r in grid.Rows){var item=(OverlayRow)r.Tag;var found=shared?new[]{sharedImage}:!countOK?new string[0]:matching.SelectedIndex==1?new[]{files[r.Index]}:OverlayMatching.Candidates(item.Timeline.Name,files,isImage);
                        if(isImage)item.Image=found.Length==1?found[0]:"";else item.Video=found.Length==1?found[0]:"";
                        refresh(r);r.Cells[4].Value=countOK?"已匹配项请核对；未选择项可手动指定":(isImage?"图片":"视频")+"顺序匹配数量不一致，请手动指定";
                    }
                }
                status.Text="图片和视频分别按数字排序匹配；只扫描目录这一层。执行时在素材库主目录新建“目录名_随机码”，两类素材共用。";
            }catch(Exception error){if(!dialog.IsDisposed)status.Text=error.Message;}
            finally{readingDirectory=false;if(!dialog.IsDisposed)controls(true);}};
            var browse=UI.Button("选择目录",async(s,e)=>{try{string path=PathPicker.ChooseFolder(dialog,"选择素材目录",directory.Text,Preferences.LastDirectory);if(path!=null){directory.Text=path;await match();}}catch(Exception error){if(!dialog.IsDisposed)status.Text=error.Message;}},130);
            var rematch=UI.Button("重新匹配",async(s,e)=>await match(),120);
            Action<bool> manual=isImage=>{if(grid.SelectedRows.Count!=1){status.Text="请先选中一行。";return;}var exts=isImage?OverlayMatching.ImageExtensions:OverlayMatching.Extensions;
                try{
                    string path=PathPicker.ChooseFile(dialog,isImage?"指定图片":"指定视频","素材文件|"+String.Join(";",exts.Select(ext=>"*"+ext)),directory.Text);
                    if(path==null)return;
                    invalidate();var r=grid.SelectedRows[0];var item=(OverlayRow)r.Tag;
                    if(isImage){image.Checked=true;sharedImage="";item.Image=path;}else{video.Checked=true;item.Video=path;}
                    refresh(r);r.Cells[4].Value="手动指定，待检查";
                }catch(Exception error){status.Text=error.Message;}};
            var manualVideo=UI.Button("指定视频",(s,e)=>manual(false),120);var manualImage=UI.Button("指定图片",(s,e)=>manual(true),120);
            var commonImage=UI.Button("同一张图用于全部",(s,e)=>{try{
                string path=PathPicker.ChooseFile(dialog,"选择用于全部时间线的图片","图片文件|"+String.Join(";",OverlayMatching.ImageExtensions.Select(ext=>"*"+ext)),directory.Text);
                if(path==null)return;
                invalidate();image.Checked=true;sharedImage=path;
                foreach(DataGridViewRow r in grid.Rows){((OverlayRow)r.Tag).Image=sharedImage;refresh(r);r.Cells[4].Value="共用图片，待检查";}
            }catch(Exception error){status.Text=error.Message;}},190);
            Action updateTypes=()=>{invalidate();mode.Enabled=video.Checked;track.Enabled=video.Checked&&mode.SelectedIndex==3;imageMode.Enabled=image.Checked;imageTrack.Enabled=image.Checked&&imageMode.SelectedIndex==3;foreach(DataGridViewRow r in grid.Rows)refresh(r);};
            video.CheckedChanged+=(s,e)=>updateTypes();image.CheckedChanged+=(s,e)=>updateTypes();
            directory.TextChanged+=(s,e)=>{invalidate();sharedImage="";foreach(DataGridViewRow r in grid.Rows){var item=(OverlayRow)r.Tag;item.Video=item.Image="";refresh(r);r.Cells[4].Value="目录已变化，请重新匹配";}};
            matching.SelectedIndexChanged+=async(s,e)=>{invalidate();if(!String.IsNullOrWhiteSpace(directory.Text))await match();};mode.SelectedIndexChanged+=(s,e)=>updateTypes();imageMode.SelectedIndexChanged+=(s,e)=>updateTypes();track.ValueChanged+=(s,e)=>invalidate();imageTrack.ValueChanged+=(s,e)=>invalidate();
            controls=enabled=>{browse.Enabled=rematch.Enabled=manualVideo.Enabled=manualImage.Enabled=commonImage.Enabled=directory.Enabled=video.Enabled=image.Enabled=matching.Enabled=preview.Enabled=enabled;mode.Enabled=enabled&&video.Checked;track.Enabled=enabled&&video.Checked&&mode.SelectedIndex==3;imageMode.Enabled=enabled&&image.Checked;imageTrack.Enabled=enabled&&image.Checked&&imageMode.SelectedIndex==3;};
            preview.Click+=async(s,e)=>{if(running)return;invalidate();running=true;controls(false);try{CheckContext(project);if(!video.Checked&&!image.Checked)throw new InvalidOperationException("请至少勾选一种素材。");
                var mappings=new List<object>();foreach(DataGridViewRow r in grid.Rows){var item=(OverlayRow)r.Tag;item.VideoResult=item.ImageResult="";
                    if(video.Checked){ExplorerImport.Validate(item.Video);mappings.Add(Data.Map("id",item.Timeline.Id,"path",item.Video,"kind","video","mode",OverlayMatching.TrackMode(mode.SelectedIndex,false,video.Checked),"track",(int)track.Value));}
                    if(image.Checked){ExplorerImport.Validate(item.Image);mappings.Add(Data.Map("id",item.Timeline.Id,"path",item.Image,"kind","image","mode",OverlayMatching.TrackMode(imageMode.SelectedIndex,true,video.Checked),"track",(int)imageTrack.Value));}}
                string first=grid.Rows.Cast<DataGridViewRow>().Select(r=>{var item=(OverlayRow)r.Tag;return video.Checked?item.Video:item.Image;}).First();
                string baseName=new DirectoryInfo(Directory.Exists(directory.Text)?directory.Text:Path.GetDirectoryName(first)).Name;
                var result=await Backend.Call("video_overlay_preview",project,Data.Map("mappings",mappings.ToArray(),"binBaseName",baseName));
                foreach(DataGridViewRow r in grid.Rows){var item=(OverlayRow)r.Tag;var plans=Data.Items(Data.Get(result,"rows")).Where(x=>Data.Text(x,"id")==item.Timeline.Id).ToArray();r.Cells[3].Value=String.Join("\n",plans.Select(x=>(Data.Text(x,"kind")=="image"?"图片":"视频")+" V"+Data.Number(x,"track")+(Data.Bool(x,"newTrack")?"（新建）":"")));r.Cells[4].Value="从起点覆盖 "+Data.Number(plans[0],"duration")+" 帧；原音轨保留";}
                token=Data.Text(result,"token");apply.Enabled=token!="";status.Text="执行时新建素材目录："+Data.Text(result,"folder")+"\n图片铺满至原结尾；视频只取画面，帧率不同时先确认。";
            }catch(Exception error){status.Text=error.Message;}finally{running=false;controls(true);}};
            apply.Click+=async(s,e)=>{if(running||token=="")return;running=true;controls(false);apply.Enabled=false;string confirmed=token;token="";try{CheckContext(project);
                var result=await Backend.Call("video_overlay_apply",project,Data.Map("token",confirmed));
                Action<object> showResults=value=>{foreach(var item in Data.Items(Data.Get(value,"results"))){var r=grid.Rows.Cast<DataGridViewRow>().First(x=>((OverlayRow)x.Tag).Timeline.Id==Data.Text(item,"id"));var row=(OverlayRow)r.Tag;if(Data.Text(item,"kind")=="image")row.ImageResult="图片："+Data.Text(item,"message");else row.VideoResult="视频："+Data.Text(item,"message");string message=String.Join("\n",new[]{row.VideoResult,row.ImageResult}.Where(x=>x!=""));r.Cells[4].Value=message;r.Cells[4].ToolTipText=message;}ApplyResults(grid.Rows.Cast<DataGridViewRow>().Where(r=>((OverlayRow)r.Tag).VideoResult!=""||((OverlayRow)r.Tag).ImageResult!="").Select(r=>Data.Map("id",((OverlayRow)r.Tag).Timeline.Id,"message",Convert.ToString(r.Cells[4].Value))).ToArray());};
                showResults(result);
                if(Data.Bool(result,"needsConfirmation")){bool proceed;using(var confirmation=CreateOverlayRateConfirmation(result))proceed=confirmation.ShowDialog(dialog)==DialogResult.OK;
                    if(!proceed){await Backend.Call("video_overlay_cancel",project,Data.Map("token",confirmed));status.Text="已取消剩余上轨；已完成 "+Data.Number(result,"completed")+" 项，已完成条目保留。";return;}
                    CheckContext(project);status.Text="已确认帧率差异，继续上轨…";result=await Backend.Call("video_overlay_apply",project,Data.Map("token",confirmed,"confirmRateMismatch",true));showResults(result);}
                status.Text=Data.Text(result,"message");Notify("素材上轨",status.Text);
            }catch(Exception error){status.Text="未确认完成，请检查时间线后重新预览："+error.Message;}finally{running=false;controls(true);}};
            layout.Controls.Add(UI.Row(UI.Label("素材目录",88),directory,browse),0,0);
            layout.Controls.Add(UI.Row(video,image,matching,rematch),0,1);
            layout.Controls.Add(UI.Row(UI.Label("视频位置",88),mode,UI.Label("视频轨 V",80),track,manualVideo),0,2);
            layout.Controls.Add(UI.Row(UI.Label("图片位置",88),imageMode,UI.Label("视频轨 V",80),imageTrack,manualImage,commonImage),0,3);
            layout.Controls.Add(new Label{Dock=DockStyle.Fill,Text="可同时勾选视频和图片，分别匹配并放入不同轨道。目标轨道须为空且可用。\n素材统一导入素材库主目录下“所选目录名_随机码”，执行时创建；保留原剪辑和音轨。"},0,4);
            layout.Controls.Add(grid,0,5);layout.Controls.Add(status,0,6);layout.Controls.Add(UI.Row(preview,apply,UI.Button("关闭",(s,e)=>dialog.Close(),100)),0,7);
            updateTypes();dialog.FormClosing+=(s,e)=>{if(running){e.Cancel=true;status.Text="操作进行中，请等待结果后关闭。";}};StyleDialog(dialog);return dialog;
        }
    }
}
