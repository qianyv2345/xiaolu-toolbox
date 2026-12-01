using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        MediaSort watchedBin;
        HashSet<string> seenMedia;
        DateTime nextSortPoll;
        int sortSeconds=5;
        bool sortPolling;
        string sortNotice="";
        MediaSort SortBinding(string project,MediaFolder folder){
            return new MediaSort(Path.Combine(Settings.Folder,"媒体池改名日志"),project,folder.Id,folder.Path,async(action,args)=>{
                CheckContext(project);
                var data=await Backend.Call(action,project,args);
                CheckContext(project);return data;
            });
        }
        void PauseSort(string reason){if(watchedBin!=null)sortNotice=reason;watchedBin=null;seenMedia=null;}
        async Task PollSort(string project){
            var bound=watchedBin;
            if(bound==null||sortPolling||busy||exiting||upgradeExitRequested)return;
            if(bound.Project!=project){PauseSort("项目已切换，轮询已暂停");return;}
            if(DateTime.UtcNow<nextSortPoll)return;
            sortPolling=true;nextSortPoll=DateTime.UtcNow.AddSeconds(sortSeconds);
            Func<bool> active=()=>watchedBin==bound&&CurrentId==bound.Project&&!exiting&&!upgradeExitRequested;
            try{
                var current=await bound.Ids();if(!active())return;
                var fresh=new HashSet<string>(current);fresh.ExceptWith(seenMedia);
                if(fresh.Count>0){
                    var rows=await bound.Scan();if(!active())return;
                    int changed=await bound.Write(rows.Where(r=>fresh.Contains(r.Id)&&r.Ready),false,s=>{},active);
                    sortNotice="新素材 "+fresh.Count+" 项，已回读 "+changed+" 项";
                }
                if(active())seenMedia.UnionWith(current);
            }catch(Exception ex){if(active()){PauseSort("轮询已暂停 · "+ex.Message);SetStatus(sortNotice);}}
            finally{sortPolling=false;}
        }
        internal Form CreateMediaSortDialog(){
            var f=UI.Dialog(this,"媒体池智能排序",1000,650);f.MinimumSize=new Size(850,530);
            var layout=UI.Stack(f,50,50,0,54,52);
            var folders=UI.Combo(450);folders.Items.AddRange(Folders.Cast<object>().ToArray());
            var defaultBin=Folders.Where(b=>b.Path=="Master / 录屏").ToArray();
            if(defaultBin.Length==1)folders.SelectedItem=defaultBin[0];else folders.SelectedIndex=-1;
            var preview=UI.Button("预览直属素材",null,140,true);
            layout.Controls.Add(UI.FlexRow(new Control[]{UI.Label("绑定素材箱",92),folders,preview},0,100,0),0,0);
            layout.Controls.Add(UI.Label("请在媒体池手动选择 Clip Name 升序。同一秒按原名排列，秒内无法判定加入先后。",830),0,1);
            var grid=UI.Grid();grid.MultiSelect=false;
            UI.Column(grid,"old","当前名称",170);UI.Column(grid,"new","预计名称 / 恢复原名",284);UI.Column(grid,"date","加入时间",180);UI.Column(grid,"state","状态",170);
            layout.Controls.Add(grid,0,2);
            var apply=UI.Button("确认批量改名",null,138);var one=UI.Button("恢复选中项",null,118);
            var all=UI.Button("批量恢复",null,108);var watch=UI.Button("开启新素材轮询",null,156);var seconds=UI.Number(sortSeconds,2,3600,72);
            layout.Controls.Add(UI.Row(apply,one,all,watch,seconds,UI.Label("秒",32)),0,3);
            var status=UI.Label("选择一个素材箱后预览。",800);status.Dock=DockStyle.Fill;layout.Controls.Add(status,0,4);
            MediaSort selected=null;List<MediaSortRow> rows=new List<MediaSortRow>();bool working=false;string last=sortNotice;
            Action controls=()=>{bool ready=!working&&selected!=null;
                preview.Enabled=!working;folders.Enabled=!working;apply.Enabled=ready&&rows.Any(r=>r.Ready);
                one.Enabled=ready&&grid.CurrentRow!=null&&((MediaSortRow)grid.CurrentRow.Tag).Receipt!=null;
                all.Enabled=ready&&rows.Any(r=>r.Receipt!=null);
                watch.Text=watchedBin==null?"开启新素材轮询":"暂停新素材轮询";watch.Enabled=!working&&(ready||watchedBin!=null);seconds.Enabled=!working;};
            Func<Task> refresh=async()=>{
                var data=await selected.Scan();string old=grid.CurrentRow==null?"":((MediaSortRow)grid.CurrentRow.Tag).Id;
                rows=data;grid.Rows.Clear();
                foreach(var row in rows){var line=new DataGridViewRow();line.CreateCells(grid,row.Name,row.NewName,row.Date,row.Ready?"可改名":row.Reason);line.Tag=row;grid.Rows.Add(line);if(row.Id==old)grid.CurrentCell=line.Cells[0];}
                status.Text=selected.BinPath+"　可改 "+rows.Count(r=>r.Ready)+" 项，可恢复 "+rows.Count(r=>r.Receipt!=null)+" 项";
            };
            folders.SelectedIndexChanged+=(s,e)=>{selected=null;rows.Clear();grid.Rows.Clear();status.Text="请重新预览此素材箱。";controls();};
            grid.SelectionChanged+=(s,e)=>{if(!working)controls();};
            preview.Click+=async(s,e)=>{
                var b=folders.SelectedItem as MediaFolder;if(working||b==null)return;
                working=true;controls();status.Text="正在读取直属素材和改名记录…";
                try{selected=SortBinding(CurrentId,b);await refresh();}
                catch(Exception ex){selected=null;rows.Clear();grid.Rows.Clear();status.Text=ex.Message;}
                finally{working=false;controls();}
            };
            Func<List<MediaSortRow>,bool,Task> write=async(items,restore)=>{
                if(working||items.Count==0)return;
                string verb=restore?"恢复原名":"写入 Clip Name";
                if(!UI.AskConfirm(f,CurrentPalette,verb,selected.BinPath+"\r\n"+items.Count+" 个未引用素材 · "+verb+"。",verb))return;
                working=true;controls();PauseSort("手动操作后可重新开启轮询");last=sortNotice;
                try{await selected.Confirm();int n=await selected.Write(items,restore,msg=>status.Text=msg);await refresh();status.Text=n+" 个名称已写入并回读。";}
                catch(Exception ex){selected=null;rows.Clear();grid.Rows.Clear();status.Text="已停止 · "+ex.Message+"；请重新预览核对已回读的结果。";}
                finally{working=false;controls();}
            };
            apply.Click+=async(s,e)=>await write(rows.Where(r=>r.Ready).ToList(),false);
            one.Click+=async(s,e)=>{if(grid.CurrentRow!=null)await write(new List<MediaSortRow>{(MediaSortRow)grid.CurrentRow.Tag},true);};
            all.Click+=async(s,e)=>await write(rows.Where(r=>r.Receipt!=null).ToList(),true);
            watch.Click+=async(s,e)=>{
                if(working)return;
                if(watchedBin!=null){PauseSort("轮询已暂停");status.Text=sortNotice;controls();return;}
                if(selected==null||!UI.AskConfirm(f,CurrentPalette,"开启新素材轮询",selected.BinPath+"\r\n每 "+seconds.Value+" 秒检查一次，仅改名开启后首次出现的未引用直属素材。","开启轮询"))return;
                working=true;controls();
                try{await selected.Confirm();var ids=await selected.Ids();seenMedia=ids;sortSeconds=(int)seconds.Value;
                    watchedBin=selected;nextSortPoll=DateTime.UtcNow.AddSeconds(sortSeconds);sortNotice="已开启 · "+selected.BinPath+" · 已有 "+ids.Count+" 项作为基线";last=sortNotice;status.Text=sortNotice;}
                catch(Exception ex){PauseSort(ex.Message);status.Text=ex.Message;}finally{working=false;controls();}
            };
            var monitor=new System.Windows.Forms.Timer{Interval=1000};
            monitor.Tick+=(s,e)=>{if(!working&&last!=sortNotice){last=sortNotice;status.Text=last;controls();}};
            f.Shown+=(s,e)=>monitor.Start();f.FormClosed+=(s,e)=>monitor.Dispose();f.FormClosing+=(s,e)=>{if(working)e.Cancel=true;};
            controls();StyleDialog(f);return f;
        }
    }
}
