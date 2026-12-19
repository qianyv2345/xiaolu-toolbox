using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        void OpenOverlaySubtitles(Form owner,List<Timeline> selected,string project){
            using(var form=UI.Dialog(owner,"素材上轨 · SRT 字幕",860,460)){
                form.MinimumSize=new Size(700,410);
                var layout=UI.Stack(form,52,52,68,0,54);
                var episode=UI.Combo(280);
                foreach(var timeline in selected)episode.Items.Add(timeline);
                var track=UI.Number(1,1,999,76);
                var filename=UI.Text();filename.ReadOnly=true;
                var pick=UI.Button("选择 SRT",null,124);
                var prepare=UI.Button("导入并定位首帧",null,165,true);
                var inspect=UI.Button("核对字幕上轨",null,145);
                var close=UI.Button("关闭",(s,e)=>form.Close(),90);
                var instructions=new Label{Dock=DockStyle.Fill,Text="在达芬奇准备一条空字幕轨并选中它，锁定其他有内容的轨道。定位后，在媒体池右键已选 SRT，选择「将所选字幕插入到 → 时间线」，再回这里核对。"};
                var status=new Label{Dock=DockStyle.Fill,Text="选择本集的 SRT 文件。"};
                layout.Controls.Add(UI.Row(UI.Label("时间线",74),episode,UI.Label("字幕轨 ST",96),track),0,0);
                layout.Controls.Add(UI.FlexRow(new Control[]{UI.Label("字幕文件",84),filename,pick},0,100,0),0,1);
                layout.Controls.Add(instructions,0,2);
                layout.Controls.Add(status,0,3);
                layout.Controls.Add(UI.Row(prepare,inspect,close),0,4);
                var paths=new Dictionary<string,string>();
                Dictionary<string,object> binding=null;
                bool working=false;
                Action update=()=>{
                    episode.Enabled=track.Enabled=pick.Enabled=close.Enabled=!working;
                    prepare.Enabled=inspect.Enabled=!working&&filename.Text.Length>0;
                };
                Action reset=()=>{binding=null;status.Text="选择本集的 SRT 文件。";update();};
                episode.SelectedIndexChanged+=(s,e)=>{
                    var timeline=(Timeline)episode.SelectedItem;
                    string path;paths.TryGetValue(timeline.Id,out path);
                    filename.Text=path??"";reset();
                };
                track.ValueChanged+=(s,e)=>reset();
                pick.Click+=(s,e)=>{
                    try{
                        var initial=filename.Text.Length>0?Path.GetDirectoryName(filename.Text):Preferences.LastDirectory;
                        var path=PathPicker.ChooseFile(form,"选择本集字幕","SRT 字幕|*.srt",initial);
                        if(path==null)return;
                        paths[((Timeline)episode.SelectedItem).Id]=path;
                        filename.Text=path;reset();
                    }catch(Exception error){status.Text=error.Message;}
                };
                Func<bool,System.Threading.Tasks.Task> run=async verify=>{
                    if(working)return;
                    working=true;update();
                    try{
                        CheckContext(project);
                        var timeline=(Timeline)episode.SelectedItem;
                        var cues=SubtitleDelivery.Cues(File.ReadAllText(filename.Text,new UTF8Encoding(false,true)));
                        if(binding==null){
                            binding=Data.Obj(await Backend.Call("subtitle_job_overlay_bind",project,
                                Data.Map("selected_id",timeline.Id,"track",(int)track.Value)));
                        }
                        binding["path"]=filename.Text;binding["cues"]=cues;
                        status.Text=verify?"正在核对字幕文字和起止帧…":"正在导入字幕并定位播放头…";
                        var result=await Backend.Call(verify?"subtitle_job_inspect":"subtitle_job_import",project,binding);
                        if(Data.Bool(result,"aligned")){
                            status.Text=timeline.Name+" · ST"+track.Value+" 已核对 "+cues.Length+" 条字幕，文字和起止帧一致。";
                        }else if(verify){
                            status.Text="ST"+track.Value+" 仍为空，请在达芬奇完成插入后再核对。";
                        }else{
                            binding["clip_id"]=Data.Text(result,"clip_id");
                            status.Text="SRT 已导入素材箱。";
                            var located=await Backend.Call("subtitle_job_locate",project,binding);
                            status.Text=Data.Text(located,"message");
                        }
                    }catch(Exception error){status.Text=error.Message;}
                    finally{working=false;update();}
                };
                prepare.Click+=async(s,e)=>await run(false);
                inspect.Click+=async(s,e)=>await run(true);
                form.FormClosing+=(s,e)=>{if(working)e.Cancel=true;};
                episode.SelectedIndex=0;
                form.CancelButton=close;
                StyleDialog(form);form.ShowDialog(owner);
            }
        }
    }
}
