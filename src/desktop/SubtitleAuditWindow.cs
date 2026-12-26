using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class ScriptOverlayForm {
        Form auditWindow;
        string auditEpisode;
        void OpenAudit(string episode) {
            if(subtitleBackend==null)return;
            if(auditWindow!=null&&!auditWindow.IsDisposed) {
                if(auditEpisode==episode){auditWindow.Activate();return;}
                auditWindow.Close();
            }
            auditEpisode=episode;
            var lines=EpisodeLines(episode);
            if(lines.Length==0||lines.Select(l=>l.Ep).Distinct().Count()!=1||timelineId()=="") {
                UI.ShowInfo(this,sourcePalette,"字幕文字核对","请打开时间线、载入剧本并选择单集。");return;
            }
            string project=projectId(),timeline=timelineId(),currentEpisode=SelectedEpisode;
            int track=Track;
            var doc=scriptDoc;
            var form=auditWindow=UI.Dialog(this,"字幕文字核对 · "+lines[0].Ep+"  （仅核对字幕文字，不验证实际配音）");
            form.TopMost=TopMost;
            var layout=UI.Stack(form,48,0,40,112,36);
            var reload=UI.Button("重新核对",null,108,true);
            var filter=UI.Button("仅待复核",null,112);
            var copy=UI.Button("复制待补原文",null,130);
            var seek=UI.Button("定位播放头",null,122);
            var summary=UI.Label("",230);summary.AutoEllipsis=true;
            layout.Controls.Add(UI.FlexRow(new Control[]{reload,filter,copy,seek,summary},0,0,0,0,100),0,0);
            var grid=UI.Grid();grid.MultiSelect=false;
            UI.Column(grid,"time","时间码定位",130);
            UI.Column(grid,"actual","字幕原文",259);
            UI.Column(grid,"counts","行数 / 总字符",145);
            UI.Column(grid,"lengths","每行字符",100);
            UI.Column(grid,"position","剧本位置",132);
            UI.Column(grid,"type","核对结果",138);
            foreach(string column in new[]{"actual","counts","lengths","position","type"})
                grid.Columns[column].DefaultCellStyle.WrapMode=DataGridViewTriState.True;
            grid.AutoSizeRowsMode=DataGridViewAutoSizeRowsMode.AllCellsExceptHeaders;
            grid.RowTemplate.MinimumHeight=grid.RowTemplate.Height+8;
            layout.Controls.Add(grid,0,1);

            var script=new RoundedTextArea{Dock=DockStyle.Fill};script.Editor.ReadOnly=true;
            var detail=new RoundedTextArea{Dock=DockStyle.Fill};detail.Editor.ReadOnly=true;
            var scriptTitle=UI.Label("剧本原文");
            var detailTitle=UI.Label("所选字幕");
            layout.Controls.Add(UI.FlexRow(new Control[]{scriptTitle,detailTitle},52,48),0,2);
            var panels=UI.FlexRow(new Control[]{script,detail},52,48);
            script.Dock=detail.Dock=DockStyle.Fill;
            layout.Controls.Add(panels,0,3);
            var state=UI.Label("");state.Dock=DockStyle.Fill;layout.Controls.Add(state,0,4);
            var rows=new List<SubtitleAuditRow>();
            bool only=false,busy=false;
            Func<bool> current=()=>!form.IsDisposed&&project==projectId()&&timeline==timelineId()&&doc==scriptDoc&&currentEpisode==SelectedEpisode&&track==Track;
            Func<SubtitleAuditRow> selected=()=>grid.CurrentRow==null?null:grid.CurrentRow.Tag as SubtitleAuditRow;
            Action selection=()=>{
                var r=selected();
                copy.Enabled=!busy&&r!=null&&!String.IsNullOrEmpty(r.Missing);
                seek.Enabled=!busy&&r!=null;
                scriptTitle.Text=r==null?"剧本原文":"剧本原文　"+r.Position;
                script.Editor.Text=r==null?"":r.Original.Length==0?"无对应剧本台词":r.Original;
                detailTitle.Text=r==null?"所选字幕":r.MissingLine?"整句缺失 · 邻近 "+r.Cue.Time:
                    "所选字幕　"+r.Cue.Time+" – "+r.Cue.EndTime;
                if(r==null){detail.Editor.Text="";return;}
                string difference=r.Difference;
                if(r.Review && !r.MissingLine)difference="本句差异　"+difference;
                detail.Editor.Text=r.MissingLine?difference:
                    new CaptionLayout(r.Cue.Text).Numbered+(difference.Length==0?"":Environment.NewLine+difference);
            };
            grid.CurrentCellChanged+=(s,e)=>selection();
            Action refresh=()=>{
                grid.Rows.Clear();
                foreach(var r in rows.Where(x=>!only||x.Review)) {
                    var caption=r.MissingLine?null:new CaptionLayout(r.Cue.Text);
                    string value=caption==null?r.Original:String.Join(Environment.NewLine,caption.Lines);
                    string total=caption==null?"—":caption.Lines.Length+" 行 · "+caption.Total+" 字符";
                    string counts=caption==null?"—":String.Join(" / ",caption.Lengths);
                    var row=grid.Rows[grid.Rows.Add((r.MissingLine?"邻近 ":"")+r.Cue.Time,
                        caption==null?"缺失　"+value:value,total,counts,r.Position,r.Result)];
                    row.Tag=r;
                    row.Cells["actual"].ToolTipText=caption==null?r.Original:caption.Numbered;
                    row.Cells["position"].ToolTipText=r.Original;
                    row.Cells["type"].ToolTipText=r.Difference;
                }
                filter.Enabled=!busy && (only||rows.Any(x=>x.Review));
                filter.Text=only?"显示全部":"仅待复核";
                selection();
            };
            Func<Task> run=async()=>{
                if(busy||!current())return;
                busy=true;only=false;reload.Enabled=filter.Enabled=false;rows.Clear();refresh();summary.Text="";
                state.Text="正在读取字幕轨并按全集顺序核对…";
                try {
                    var data=await subtitleBackend.Call("subtitle_snapshot",project,Data.Map("timelineId",timeline,"track",track));
                    if(!current())return;
                    var snapshot=SubtitleCue.Read(data);
                    if(snapshot.Length==0){state.Text="没有可用字幕，请在悬浮窗设置中选择有内容的 ST 轨道。";return;}
                    var result=await Task.Run(()=>SubtitleAudit.Compare(lines,snapshot));
                    if(!current())return;
                    rows=SubtitleAuditRow.Build(result,lines);
                    summary.Text="ST"+Data.Number(data,"track")+" · "+snapshot.Length+" 条字幕 · 待复核 "+rows.Count(x=>x.Review);
                    state.Text="点击时间码定位。分段序号表示当前字幕在该句中的位置。字符数含空格和标点。";
                    refresh();
                } catch(Exception ex){if(current())state.Text=ex.Message;}
                finally {if(!form.IsDisposed){busy=false;reload.Enabled=true;filter.Enabled=only||rows.Any(x=>x.Review);selection();}}
            };
            reload.Click+=async(s,e)=>await run();
            filter.Click+=(s,e)=>{only=!only;refresh();};
            copy.Click+=(s,e)=>{try{if(selected()!=null)Clipboard.SetText(selected().Missing);}catch(Exception ex){state.Text=ex.Message;}};
            seek.Click+=async(s,e)=>{
                var r=selected();if(!current()||r==null||busy)return;
                try {await subtitleBackend.Call("subtitle_seek",project,Data.Map("timelineId",timeline,"frame",r.Cue.First));}
                catch(Exception ex){if(current())state.Text=ex.Message;}
            };
            grid.CellClick+=(s,e)=>{if(e.RowIndex>=0&&e.ColumnIndex==0)seek.PerformClick();};
            var timer=new Timer{Interval=300};
            timer.Tick+=(s,e)=>{if(!current())form.Close();};
            form.FormClosed+=(s,e)=>timer.Dispose();
            form.Shown+=async(s,e)=>{timer.Start();await run();};
            sourcePalette.Apply(form);((ThemedForm)form).ApplyWindowTheme(sourcePalette);
            form.Show(PreviewVisible && !Visible ? (Form)previewForm : this);
        }
    }
}
