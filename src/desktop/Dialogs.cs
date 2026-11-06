using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        void OpenManagement(){try{using(var dialog=CreateManagementDialog())dialog.ShowDialog(this);}catch(Exception error){SetStatus(error.Message);}}
        void OpenTracks(){try{using(var dialog=CreateTrackDialog())dialog.ShowDialog(this);}catch(Exception error){SetStatus(error.Message);}}
        void OpenRender(){try{using(var dialog=CreateRenderDialog())dialog.ShowDialog(this);}catch(Exception error){SetStatus(error.Message);}}
        void OpenExport(){try{using(var dialog=CreateExportDialog())dialog.ShowDialog(this);}catch(Exception error){SetStatus(error.Message);}}
        void CheckContext(string id){if(id==""||id!=CurrentId)throw new InvalidOperationException("项目已切换，请关闭此窗口后重新打开。");}
        void StyleDialog(Form dialog){CurrentPalette.Apply(dialog);var themed=dialog as ThemedForm;if(themed!=null)themed.ApplyWindowTheme(CurrentPalette);}
        void BindOperation(Form dialog,Label status,SoftProgressBar bar){
            Action<object> onProgress=data=>{if(dialog.IsDisposed)return;status.Text=Data.Number(data,"index")+" / "+Data.Number(data,"total")+"　"+Data.Text(data,"message");bar.Visible=true;bar.Value=Math.Min(100,Data.Number(data,"index")*100/Math.Max(1,Data.Number(data,"total",1)));};
            Action<string> onError=message=>{if(!dialog.IsDisposed)status.Text=message;};OperationProgress+=onProgress;OperationError+=onError;
            dialog.FormClosed+=(s,e)=>{OperationProgress-=onProgress;OperationError-=onError;};
        }
        internal static string NumberName(string prefix,string suffix,int start,int digits,int index){return prefix+(start+index).ToString("D"+Math.Max(1,digits))+suffix;}
        internal Form CreateManagementDialog(){
            var initial=Chosen();string projectId=CurrentId;var dialog=UI.Dialog(this,"小鹿的妙妙工具箱 · 时间线管理",1180,760);
            var layout=UI.Stack(dialog,46,46,46,46,46,0,52,50);
            var operation=UI.Combo(190,"批量改名","批量复制");var scope=UI.Combo(190,"已勾选时间线","当前显示列表","全部时间线");var mode=UI.Combo(190,"直接改名","前缀 / 后缀","查找替换","顺序连续编号");mode.SelectedIndex=3;var sorting=UI.Combo(195,"原名称升序（数字顺序）","原名称降序（数字顺序）","按编号","手动顺序");
            layout.Controls.Add(UI.Row(UI.Label("操作",44),operation,UI.Label("范围",44),scope,UI.Label("方式",44),mode,sorting),0,0);
            var prefix=UI.Text(200);var suffix=UI.Text(200);var start=UI.Number(1);start.Name="RenameStart";var digits=UI.Number(0,0,10,85);var count=UI.Number(10,1,999,85);operation.Name="ManagementOperation";
            layout.Controls.Add(UI.Row(UI.Label("前缀",44),prefix,UI.Label("后缀",44),suffix,UI.Label("起始编号",78),start,UI.Label("编号位数",78),digits),0,1);
            var name=UI.Text(230);var find=UI.Text(200);var replacement=UI.Text(200);
            layout.Controls.Add(UI.Row(UI.Label("新名称",70),name,UI.Label("查找",44),find,UI.Label("替换为",70),replacement),0,2);
            var source=UI.Combo(360);source.Items.AddRange(Timelines.OrderBy(t=>t.Name,new NaturalComparer()).ToArray());source.SelectedItem=initial[0];var target=UI.Combo(330);target.Items.Add(new MediaFolder{Id="",Path="源时间线所在文件夹"});target.Items.AddRange(Folders.ToArray());target.SelectedIndex=0;
            var copyRow=UI.Row(UI.Label("源时间线",78),source,UI.Label("复制数量",78),count,UI.Label("存放位置",78),target);layout.Controls.Add(copyRow,0,3);
            var insert=UI.Combo(330);insert.Items.AddRange(Timelines.OrderBy(t=>t.Name,new NaturalComparer()).ToArray());if(insert.Items.Count>0)insert.SelectedIndex=0;
            var add=UI.Button("插入到选中行后",null,170);var up=UI.Button("上移",null,80);var down=UI.Button("下移",null,80);var remove=UI.Button("移出列表",null,110);var manualRow=UI.Row(insert,add,up,down,remove);layout.Controls.Add(manualRow,0,4);
            var grid=UI.Grid();grid.Name="RenamePreview";UI.Column(grid,"index","编号",45);UI.Column(grid,"folder","所在文件夹",180);UI.Column(grid,"old","原名称",120);UI.Column(grid,"new","新名称",120);layout.Controls.Add(grid,0,5);
            var message=new Label{Dock=DockStyle.Fill,Text="",Padding=new Padding(0,8,0,0)};layout.Controls.Add(message,0,6);
            var apply=UI.Button("应用改名",null,200,true);var split=UI.Button("按拆集表处理",null,170);var close=UI.Button("关闭",(s,e)=>dialog.Close(),120);var bar=new SoftProgressBar{Width=190,Height=28,Visible=false,Margin=new Padding(8,6,8,0)};layout.Controls.Add(UI.Row(apply,split,bar,close),0,7);BindOperation(dialog,message,bar);
            var ordered=initial.ToList();bool updating=false;Action preview=null;
            preview=()=>{
                if(updating)return;updating=true;
                try{
                    bool copy=operation.SelectedIndex==1;copyRow.Visible=copy;manualRow.Visible=!copy;scope.Enabled=!copy;mode.Enabled=!copy;sorting.Enabled=!copy;apply.Text=copy?"复制并命名":"应用改名";
                    layout.RowStyles[2].Height=!copy&&(mode.SelectedIndex==0||mode.SelectedIndex==2)?46:0;layout.RowStyles[3].Height=copy?46:0;layout.RowStyles[4].Height=copy?0:46;
                    prefix.Enabled=copy||mode.SelectedIndex==1||mode.SelectedIndex==3;suffix.Enabled=prefix.Enabled;start.Enabled=copy||mode.SelectedIndex==3;digits.Enabled=start.Enabled;name.Enabled=!copy&&mode.SelectedIndex==0;find.Enabled=!copy&&mode.SelectedIndex==2;replacement.Enabled=find.Enabled;
                    if(!copy){if(sorting.SelectedIndex==0)ordered=ordered.OrderBy(t=>t.Name,new NaturalComparer()).ToList();else if(sorting.SelectedIndex==1)ordered=ordered.OrderByDescending(t=>t.Name,new NaturalComparer()).ToList();else if(sorting.SelectedIndex==2)ordered=ordered.OrderBy(t=>t.Index).ToList();}
                    string focused=grid.CurrentRow==null?"":Convert.ToString(grid.CurrentRow.Tag);grid.Rows.Clear();
                    int total=copy?(int)count.Value:ordered.Count;var sourceTimeline=source.SelectedItem as Timeline;
                    for(int i=0;i<total;i++){
                        var t=copy?sourceTimeline:ordered[i];if(t==null)continue;string next;
                        if(copy||mode.SelectedIndex==3)next=NumberName(prefix.Text,suffix.Text,(int)start.Value,(int)digits.Value,i);
                        else if(mode.SelectedIndex==0)next=name.Text;else if(mode.SelectedIndex==1)next=prefix.Text+t.Name+suffix.Text;else next=find.Text==""?t.Name:t.Name.Replace(find.Text,replacement.Text);
                        int row=grid.Rows.Add(t.Index,t.Folder,t.Name,next);grid.Rows[row].Tag=t.Id;if(t.Id==focused)grid.CurrentCell=grid.Rows[row].Cells[0];
                    }
                    message.Text="预览 "+total+" "+(copy?"个副本":"条时间线");
                    apply.Enabled=total>0&&(copy||mode.SelectedIndex!=0||total==1);
                }finally{updating=false;}
            };
            foreach(var control in new Control[]{operation,mode,sorting,source,target})((ComboBox)control).SelectedIndexChanged+=(s,e)=>preview();
            scope.SelectedIndexChanged+=(s,e)=>{ordered=scope.SelectedIndex==0?Timelines.Where(t=>t.Checked).ToList():scope.SelectedIndex==1?VisibleTimelines().ToList():Timelines.ToList();preview();};
            foreach(var box in new[]{prefix,suffix,name,find,replacement})box.TextChanged+=(s,e)=>preview();foreach(var number in new[]{start,digits,count})number.ValueChanged+=(s,e)=>preview();
            add.Click+=(s,e)=>{var t=insert.SelectedItem as Timeline;if(t==null||ordered.Any(value=>value.Id==t.Id)){message.Text="该时间线已在列表中。";return;}int after=grid.CurrentRow==null?ordered.Count:grid.CurrentRow.Index+1;ordered.Insert(after,t);sorting.SelectedIndex=3;preview();};
            Action<int> move=offset=>{int index=grid.CurrentRow==null?-1:grid.CurrentRow.Index;int next=index+offset;if(index<0||next<0||next>=ordered.Count)return;var t=ordered[index];ordered.RemoveAt(index);ordered.Insert(next,t);sorting.SelectedIndex=3;preview();grid.CurrentCell=grid.Rows[next].Cells[0];};up.Click+=(s,e)=>move(-1);down.Click+=(s,e)=>move(1);
            remove.Click+=(s,e)=>{int index=grid.CurrentRow==null?-1:grid.CurrentRow.Index;if(index>=0&&index<ordered.Count){ordered.RemoveAt(index);preview();}};
            bool working=false;split.Click+=(s,e)=>{if(working)return;using(var child=CreateEpisodeSplitDialog())child.ShowDialog(dialog);dialog.Close();};apply.Click+=async(s,e)=>{
                if(working)return;try{
                    CheckContext(projectId);preview();working=true;apply.Enabled=false;close.Enabled=false;operation.Enabled=false;object result;
                    if(operation.SelectedIndex==1){var t=source.SelectedItem as Timeline;var folder=target.SelectedItem as MediaFolder;if(t==null||folder==null)throw new InvalidOperationException("请选择源时间线和存放位置。");result=await RunCommand("copy",Data.Map("ids",new[]{t.Id},"targetId",folder.Id,"options",Data.Map("count",(int)count.Value,"start",(int)start.Value,"digits",(int)digits.Value,"prefix",prefix.Text,"suffix",suffix.Text)));}
                    else{
                        if(mode.SelectedIndex==2&&find.Text=="")throw new InvalidOperationException("请输入查找文字。");
                        result=await RunCommand("rename",Data.Map("ids",ordered.Select(t=>t.Id).ToArray(),"oldNames",ordered.Select(t=>t.Name).ToArray(),"newNames",grid.Rows.Cast<DataGridViewRow>().Select(r=>Convert.ToString(r.Cells[3].Value)).ToArray(),"options",Data.Map("mode",mode.SelectedIndex,"sort",3,"name",name.Text,"prefix",prefix.Text,"suffix",suffix.Text,"find",find.Text,"replacement",replacement.Text,"start",(int)start.Value,"digits",(int)digits.Value)));
                    }
                    if(result!=null){if(Data.Number(result,"failed")==0){working=false;dialog.Close();}else message.Text=Data.Text(result,"message");}
                }catch(Exception error){message.Text=error.Message;}finally{working=false;if(!dialog.IsDisposed){apply.Enabled=true;close.Enabled=true;operation.Enabled=true;}}
            };
            dialog.FormClosing+=(s,e)=>{if(working)e.Cancel=true;};StyleDialog(dialog);preview();return dialog;
        }
        internal Form CreateTrackDialog(){
            var selected=Chosen();string projectId=CurrentId;var dialog=UI.Dialog(this,"小鹿的妙妙工具箱 · 轨道管理",1120,680);var layout=UI.Stack(dialog,48,48,0,64,50);
            var kind=UI.Combo(150,"视频轨道","音频轨道","字幕轨道");var indices=UI.Text(160);indices.Text="1";var count=UI.Number(1,1,99,75);var format=UI.Combo(110,"立体声","单声道","5.1");var placement=UI.Combo(170,"末尾添加","指定轨道上面","指定轨道下面");var anchor=UI.Number(1,1,999,75);
            var stateButton=UI.Button("刷新状态",null,130);var enable=UI.Button("批量开启",null,130,true);var disable=UI.Button("批量关闭",null,130);var add=UI.Button("添加轨道",null,130);
            layout.Controls.Add(UI.Row(UI.Label("轨道类型",80),kind,UI.Label("轨道编号",80),indices,stateButton,enable,disable),0,0);
            layout.Controls.Add(UI.Row(UI.Label("新增数量",80),count,format,placement,UI.Label("参考轨道",80),anchor,add),0,1);
            var grid=UI.Grid();UI.Column(grid,"index","编号",45);UI.Column(grid,"name","时间线",100);UI.Column(grid,"folder","所在文件夹",190);UI.Column(grid,"state","状态 / 结果",290);foreach(var t in selected){int index=grid.Rows.Add(t.Index,t.Name,t.Folder,"");grid.Rows[index].Tag=t.Id;}layout.Controls.Add(grid,0,2);
            var message=new Label{Dock=DockStyle.Fill,Text="已选择 "+selected.Count+" 条时间线",Padding=new Padding(0,12,0,0)};layout.Controls.Add(message,0,3);var bar=new SoftProgressBar{Width=300,Visible=false};layout.Controls.Add(UI.Row(bar,UI.Button("关闭",(s,e)=>dialog.Close())),0,4);BindOperation(dialog,message,bar);
            bool working=false;Func<string,bool,Task> run=async(action,on)=>{
                if(working)return;try{CheckContext(projectId);working=true;foreach(var button in new[]{stateButton,enable,disable,add})button.Enabled=false;
                    string type=new[]{"video","audio","subtitle"}[kind.SelectedIndex];object args=Data.Map("ids",selected.Select(t=>t.Id).ToArray(),"kind",type,"indices",indices.Text,"enabled",on,"count",(int)count.Value,"audioType",new[]{"stereo","mono","5.1"}[format.SelectedIndex],"placement",placement.SelectedIndex,"anchor",(int)anchor.Value);
                    var result=await RunCommand(action,args,action!="track_state");if(result!=null){message.Text=Data.Text(result,"message");foreach(var item in Data.Items(Data.Get(result,"results")))foreach(DataGridViewRow row in grid.Rows)if(Convert.ToString(row.Tag)==Data.Text(item,"id"))row.Cells[3].Value=Data.Text(item,"message");}
                }catch(Exception error){message.Text=error.Message;}finally{working=false;foreach(var button in new[]{stateButton,enable,disable,add})button.Enabled=true;}
            };
            stateButton.Click+=async(s,e)=>await run("track_state",true);enable.Click+=async(s,e)=>await run("track_set",true);disable.Click+=async(s,e)=>await run("track_set",false);add.Click+=async(s,e)=>await run("track_add",true);dialog.FormClosing+=(s,e)=>{if(working)e.Cancel=true;};StyleDialog(dialog);return dialog;
        }
        internal Form CreateRenderDialog(){
            var selected=Chosen();string projectId=CurrentId;var dialog=UI.Dialog(this,"小鹿的妙妙工具箱 · 渲染预设与目录",1100,720);var layout=UI.Stack(dialog,48,0,66,50);
            var choose=UI.Button("选择渲染目录",null,170);var clone=UI.Button("复制配置",null,130);var remove=UI.Button("删除配置",null,130);var refresh=UI.Button("刷新预设",null,130);layout.Controls.Add(UI.Row(choose,clone,remove,refresh),0,0);
            var grid=UI.Grid();grid.Name="RenderConfigGrid";grid.ReadOnly=false;UI.CheckColumn(grid);UI.Column(grid,"preset","渲染预设",130);UI.Column(grid,"directory","渲染目录",300);grid.Columns[1].ReadOnly=true;grid.Columns[0].ReadOnly=false;
            var stored=Data.Items(Data.Get(Preferences.Project(projectId),"renderConfigs"));foreach(var config in stored)if(Presets.Contains(Data.Text(config,"preset")))grid.Rows.Add(Data.Bool(config,"checked"),Data.Text(config,"preset"),Data.Text(config,"target"));
            foreach(string preset in Presets)if(!grid.Rows.Cast<DataGridViewRow>().Any(row=>Convert.ToString(row.Cells[1].Value)==preset))grid.Rows.Add(false,preset,"");layout.Controls.Add(grid,0,1);
            var message=new Label{Dock=DockStyle.Fill,Text="",Padding=new Padding(0,12,0,0)};layout.Controls.Add(message,0,2);var queue=UI.Button("添加任务",null,270,true);var close=UI.Button("关闭",(s,e)=>dialog.Close(),120);var bar=new SoftProgressBar{Width=260,Visible=false,Margin=new Padding(8,6,8,0)};layout.Controls.Add(UI.Row(queue,bar,close),0,3);BindOperation(dialog,message,bar);
            Func<DataGridViewRow[]> chosenRows=()=>grid.Rows.Cast<DataGridViewRow>().Where(r=>Convert.ToBoolean(r.Cells[0].Value??false)).ToArray();
            bool saving=false;Action save=()=>{if(saving)return;saving=true;try{grid.EndEdit();var saved=Data.Obj(Preferences.Project(projectId));saved["renderConfigs"]=grid.Rows.Cast<DataGridViewRow>().Select(row=>Data.Map("preset",Convert.ToString(row.Cells[1].Value),"target",Convert.ToString(row.Cells[2].Value),"checked",Convert.ToBoolean(row.Cells[0].Value??false))).ToArray();Preferences.Projects[projectId]=saved;Preferences.Save();queue.Text="添加任务（"+(chosenRows().Length*selected.Count)+" 个）";}finally{saving=false;}};
            grid.CurrentCellDirtyStateChanged+=(s,e)=>{if(grid.IsCurrentCellDirty)grid.CommitEdit(DataGridViewDataErrorContexts.Commit);};grid.CellValueChanged+=(s,e)=>save();grid.ColumnHeaderMouseClick+=(s,e)=>{if(e.ColumnIndex==0){bool all=grid.Rows.Cast<DataGridViewRow>().All(r=>Convert.ToBoolean(r.Cells[0].Value??false));foreach(DataGridViewRow row in grid.Rows)row.Cells[0].Value=!all;save();}};
            choose.Click+=(s,e)=>{try{var rows=grid.SelectedRows.Cast<DataGridViewRow>().OrderBy(r=>r.Index).ToArray();if(rows.Length==0)rows=chosenRows();for(int i=0;i<rows.Length;i++){var row=rows[i];string old=Convert.ToString(row.Cells[2].Value);string path=FolderPicker.Choose(dialog,"为【"+row.Cells[1].Value+"】选择渲染目录（"+(i+1)+" / "+rows.Length+"）",Directory.Exists(old)?old:Preferences.LastDirectory);if(path==null)break;row.Cells[2].Value=path;Preferences.LastDirectory=path;}save();}catch(Exception error){message.Text=error.Message;}};
            clone.Click+=(s,e)=>{var row=grid.CurrentRow;if(row!=null){grid.Rows.Add(false,row.Cells[1].Value,"");save();}};remove.Click+=(s,e)=>{foreach(var row in grid.SelectedRows.Cast<DataGridViewRow>().ToArray())grid.Rows.Remove(row);save();};refresh.Click+=async(s,e)=>{await RefreshCatalog(true);foreach(string preset in Presets)if(!grid.Rows.Cast<DataGridViewRow>().Any(row=>Convert.ToString(row.Cells[1].Value)==preset))grid.Rows.Add(false,preset,"");save();};
            queue.Name="RenderQueue";message.Name="RenderMessage";
            bool working=false,queuedAny=false;queue.Click+=async(s,e)=>{
                if(working||queuedAny)return;working=true;queue.Enabled=false;try{CheckContext(projectId);save();var rows=chosenRows();if(rows.Length==0)throw new InvalidOperationException("请勾选渲染预设。");
                    foreach(var row in rows)if(String.IsNullOrWhiteSpace(Convert.ToString(row.Cells[2].Value))){string path=FolderPicker.Choose(dialog,"为【"+row.Cells[1].Value+"】选择渲染目录",Preferences.LastDirectory);if(path==null){message.Text="已取消，尚未添加渲染任务。";return;}row.Cells[2].Value=path;Preferences.LastDirectory=path;}save();
                    foreach(var row in rows){string path=Path.GetFullPath(Convert.ToString(row.Cells[2].Value).Trim());if(!Directory.Exists(path))throw new InvalidOperationException("渲染目录不存在："+path);row.Cells[2].Value=path;}save();
                    var configs=rows.Select(row=>Data.Map("preset",Convert.ToString(row.Cells[1].Value),"target",Convert.ToString(row.Cells[2].Value))).ToArray();bool autoStart;
                    using(var confirmation=CreateRenderConfirmation(dialog,CurrentName,selected.Select(t=>t.Name).ToArray(),configs,Data.Bool(Preferences.Project(projectId),"renderAutoStart"),(index,path)=>{rows[index].Cells[2].Value=path;Preferences.LastDirectory=path;save();})){
                        if(confirmation.ShowDialog(dialog)!=DialogResult.OK){message.Text="已取消，尚未添加渲染任务。";return;}
                        autoStart=((CheckBox)confirmation.Controls.Find("RenderAutoStart",true)[0]).Checked;
                    }
                    CheckContext(projectId);var prefs=Data.Obj(Preferences.Project(projectId));prefs["renderAutoStart"]=autoStart;Preferences.Projects[projectId]=prefs;Preferences.Save();
                    close.Enabled=false;grid.Enabled=false;choose.Enabled=false;clone.Enabled=false;remove.Enabled=false;refresh.Enabled=false;
                    var result=await RunCommand("render",Data.Map("ids",selected.Select(t=>t.Id).ToArray(),"configs",configs,"autoStart",autoStart),false);
                    if(result!=null){queuedAny=Data.Number(result,"added")>0;message.Text=Data.Text(result,"message");if(Data.Number(result,"failed")==0&&String.IsNullOrEmpty(Data.Text(result,"restoreWarning"))&&(!autoStart||Data.Bool(result,"renderStarted"))){working=false;dialog.Close();}else if(queuedAny){queue.Text="已有任务加入队列";message.Text+="\n请到达芬奇渲染队列检查；本窗口已禁止重复添加。";}}
                }catch(Exception error){message.Text=error.Message;}finally{working=false;if(!dialog.IsDisposed){queue.Enabled=!queuedAny;close.Enabled=true;grid.Enabled=!queuedAny;choose.Enabled=!queuedAny;clone.Enabled=!queuedAny;remove.Enabled=!queuedAny;refresh.Enabled=!queuedAny;}}
            };
            dialog.FormClosing+=(s,e)=>{if(working)e.Cancel=true;else save();};StyleDialog(dialog);save();return dialog;
        }
        internal Form CreateExportDialog(){
            var selected=Chosen();string projectId=CurrentId;var dialog=UI.Dialog(this,"小鹿的妙妙工具箱 · 批量导出",1050,520);var layout=UI.Stack(dialog,48,52,52,52,52,0,52);
            layout.Controls.Add(UI.Label("已勾选 "+selected.Count+" 条时间线",800),0,0);
            var checks=new List<CheckBox>();var paths=new List<TextBox>();var saved=Preferences.Project(projectId);
            string[] keys={"drt","srt","media"},titles={"时间线 DRT","字幕 SRT","素材文件"};
            for(int i=0;i<3;i++){var check=new SoftCheckBox{Text=titles[i],Checked=true,Width=130,Height=36};var path=UI.Text(620);path.Text=Data.Text(saved,keys[i]+"Dir");checks.Add(check);paths.Add(path);TextBox field=path;string title=titles[i];layout.Controls.Add(UI.Row(check,path,UI.Button("选择目录",(s,e)=>Pick(field,"选择"+title+"输出目录"),120)),0,i+1);}
            var track=UI.Number(1,1,Math.Max(1,Timelines.Max(t=>t.Tracks)),90);var blank=UI.Combo(220,"去除空字幕占位","保留空字幕占位");layout.Controls.Add(UI.Row(UI.Label("字幕轨道",90),track,UI.Label("空字幕处理",110),blank),0,4);
            var message=new Label{Dock=DockStyle.Fill,Padding=new Padding(0,12,0,0)};layout.Controls.Add(message,0,5);var apply=UI.Button("导出勾选内容",null,240,true);var close=UI.Button("关闭",(s,e)=>dialog.Close());var bar=new SoftProgressBar{Width=250,Visible=false,Margin=new Padding(8,5,8,0)};layout.Controls.Add(UI.Row(apply,bar,close),0,6);BindOperation(dialog,message,bar);
            bool working=false;apply.Click+=async(s,e)=>{if(working)return;try{CheckContext(projectId);working=true;apply.Enabled=false;close.Enabled=false;
                var options=Data.Obj(Data.Map("track",(int)track.Value,"keepBlank",blank.SelectedIndex==1));var preferences=Data.Obj(Preferences.Project(projectId));for(int i=0;i<3;i++){options[keys[i]]=checks[i].Checked;options[keys[i]+"Dir"]=paths[i].Text;preferences[keys[i]+"Dir"]=paths[i].Text;}Preferences.Projects[projectId]=preferences;Preferences.Save();
                var result=await RunCommand("export",Data.Map("ids",selected.Select(t=>t.Id).ToArray(),"options",options),false);if(result!=null){working=false;dialog.Close();}
            }catch(Exception error){message.Text=error.Message;}finally{working=false;if(!dialog.IsDisposed){apply.Enabled=true;close.Enabled=true;}}};dialog.FormClosing+=(s,e)=>{if(working)e.Cancel=true;};StyleDialog(dialog);return dialog;
        }
    }
}
