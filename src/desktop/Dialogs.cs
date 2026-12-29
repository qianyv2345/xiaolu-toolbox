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
        static string NumberName(string prefix,string suffix,int number,int digits){return prefix+number.ToString("D"+Math.Max(1,digits),System.Globalization.CultureInfo.InvariantCulture)+suffix;}
        internal Form CreateManagementDialog(Func<string,object,Task<object>> submit=null){
            var initial=Chosen();string projectId=CurrentId;var dialog=UI.Dialog(this,"小鹿的妙妙工具箱 · 时间线管理",1180,760);dialog.MinimumSize=new Size(900,500);
            var layout=UI.Stack(dialog,48,48,48,48,48,0,52,50);
            var operation=UI.Combo(148,"批量改名","批量复制");var scope=UI.Combo(162,"已勾选时间线","当前显示列表","全部时间线");var mode=UI.Combo(172,"直接改名","前缀 / 后缀","查找替换","顺序连续编号");mode.SelectedIndex=3;var sorting=UI.Combo(224,"原名称升序（数字顺序）","原名称降序（数字顺序）","按编号","手动顺序");
            operation.Name="ManagementOperation";
            operation.SelectedIndex=1;
            var episodes=new TimelineEpisodeBox{Name="CopyEpisodes",AccessibleName="指定集数",MaxLength=0};
            const string example="可填 1-10 20-30 或 1-2.4-5，留空连续编号";
            episodes.AccessibleDescription=example;
            dialog.Shown+=(s,e)=>{if(operation.SelectedIndex==1)episodes.Focus();};
            var hint=UI.Label(example,306);
            var clear=UI.Button("清空",(s,e)=>{episodes.Clear();episodes.Focus();},72);
            clear.Name="ClearCopyEpisodes";clear.AccessibleName="清空指定集数，恢复连续编号";
            var episodeRow=UI.FlexRow(new Control[]{UI.Label("指定集数",72),episodes,clear,hint},0,100,0,0);
            var renameRow=UI.FlexRow(new Control[]{UI.Label("范围",44),scope,UI.Label("方式",44),mode,sorting},0,23,0,24,34);
            var choices=new Panel{Dock=DockStyle.Fill,Margin=Padding.Empty};
            choices.Controls.Add(episodeRow);choices.Controls.Add(renameRow);
            var header=UI.FlexRow(new Control[]{UI.Label("操作",44),operation,choices},0,0,100);
            header.Padding=Padding.Empty;
            layout.Controls.Add(header,0,0);
            var prefix=UI.Text(180);var suffix=UI.Text(180);var start=UI.Number(1,0,TimelineCopyEpisodes.MaxNumber);
            var digits=UI.Number(0,0,10,85);var count=UI.Number(10,1,TimelineCopyEpisodes.Limit,85);
            prefix.Name="RenamePrefix";suffix.Name="RenameSuffix";start.Name="RenameStart";digits.Name="RenameDigits";count.Name="CopyCount";
            var numberingRow=UI.FlexRow(new Control[] {
                UI.Label("前缀", 44), prefix, UI.Label("后缀", 44), suffix,
                UI.Label("起始编号", 78), start, UI.Label("编号位数", 78), digits
            }, 0, 50, 0, 50, 0, 0, 0, 0);
            layout.Controls.Add(numberingRow,0,1);
            var name=UI.Text(200);var find=UI.Text(180);var replacement=UI.Text(180);
            var textRow=UI.FlexRow(new Control[]{UI.Label("新名称",70),name,UI.Label("查找",44),find,UI.Label("替换为",70),replacement},0,36,0,32,0,32);
            layout.Controls.Add(textRow,0,2);
            var source=UI.Combo(260);source.Items.AddRange(Timelines.OrderBy(t=>t.Name,new NaturalComparer()).ToArray());source.SelectedItem=initial[0];var target=UI.Combo(240);target.Items.Add(new MediaFolder{Id="",Path="源时间线所在文件夹"});target.Items.AddRange(Folders.ToArray());target.SelectedIndex=0;
            source.Name="CopySource";target.Name="CopyTarget";
            var copyRow=UI.FlexRow(new Control[]{UI.Label("源时间线",78),source,UI.Label("复制数量",78),count,UI.Label("存放位置",78),target},0,52,0,0,0,48);layout.Controls.Add(copyRow,0,3);
            var insert=UI.Combo(300);insert.Items.AddRange(Timelines.OrderBy(t=>t.Name,new NaturalComparer()).ToArray());if(insert.Items.Count>0)insert.SelectedIndex=0;
            var add=UI.Button("插入到选中行后",null,170);var up=UI.Button("上移",null,80);var down=UI.Button("下移",null,80);var remove=UI.Button("移出列表",null,110);var manualRow=UI.WrapRow(48,insert,add,up,down,remove);layout.Controls.Add(manualRow,0,4);
            var grid=UI.Grid();grid.Name="RenamePreview";UI.Column(grid,"index","编号",45);UI.Column(grid,"folder","所在文件夹",180);UI.Column(grid,"old","原名称",120);UI.Column(grid,"new","新名称",120);layout.Controls.Add(grid,0,5);
            var message=new Label{Name="ManagementMessage",Dock=DockStyle.Fill,UseMnemonic=false,Padding=new Padding(0,8,0,0)};layout.Controls.Add(message,0,6);
            var apply=UI.Button("应用改名",null,200,true);var split=UI.Button("按拆集表处理",null,170);var close=UI.Button("关闭",(s,e)=>dialog.Close(),120);var bar=new SoftProgressBar{Width=190,Height=28,Visible=false,Margin=new Padding(8,6,8,0)};layout.Controls.Add(UI.Row(apply,split,bar,close),0,7);BindOperation(dialog,message,bar);
            apply.Name="ManagementApply";
            var ordered=initial.ToList();
            bool updating=false,working=false,usingEpisodes=false;
            decimal savedStart=start.Value,savedCount=count.Value;
            int[] numbers=null;
            Action preview=()=>{
                if(updating||working)return;updating=true;
                try{
                    bool copy=operation.SelectedIndex==1;
                    episodeRow.Visible=copyRow.Visible=copy;
                    renameRow.Visible=manualRow.Visible=!copy;
                    textRow.Visible=!copy&&(mode.SelectedIndex==0||mode.SelectedIndex==2);
                    apply.Text=copy?"复制并命名":"应用改名";
                    int visibleRow=UI.RowHeight(dialog,46);
                    layout.RowStyles[2].Height=!copy&&(mode.SelectedIndex==0||mode.SelectedIndex==2)?visibleRow:0;layout.RowStyles[3].Height=copy?visibleRow:0;layout.RowStyles[4].Height=copy?0:visibleRow;
                    bool specified=copy&&!String.IsNullOrWhiteSpace(episodes.Text);
                    int duplicates=0;
                    string error=null;
                    numbers=null;
                    if(specified){
                        if(!usingEpisodes){savedStart=start.Value;savedCount=count.Value;}
                        try{numbers=TimelineCopyEpisodes.Parse(episodes.Text,out duplicates);}
                        catch(FormatException invalid){error=invalid.Message;}
                        count.Minimum=0;
                        count.Value=numbers==null?0:numbers.Length;
                        start.Value=numbers==null?0:numbers[0];
                    }else if(usingEpisodes){
                        count.Minimum=1;count.Value=savedCount;start.Value=savedStart;
                    }
                    usingEpisodes=specified;
                    clear.Enabled=episodes.TextLength>0;
                    hint.Text=error==null?example:"指定集数有误，请检查下方提示。";
                    hint.ForeColor=error==null?CurrentPalette.SecondaryText:CurrentPalette.AccentText;
                    count.Enabled=!specified;
                    prefix.Enabled=suffix.Enabled=copy||mode.SelectedIndex==1||mode.SelectedIndex==3;
                    digits.Enabled=copy||mode.SelectedIndex==3;
                    start.Enabled=digits.Enabled&&!specified;
                    name.Enabled=!copy&&mode.SelectedIndex==0;find.Enabled=replacement.Enabled=!copy&&mode.SelectedIndex==2;
                    if(!copy){if(sorting.SelectedIndex==0)ordered=ordered.OrderBy(t=>t.Name,new NaturalComparer()).ToList();else if(sorting.SelectedIndex==1)ordered=ordered.OrderByDescending(t=>t.Name,new NaturalComparer()).ToList();else if(sorting.SelectedIndex==2)ordered=ordered.OrderBy(t=>t.Index).ToList();}
                    var sourceTimeline=source.SelectedItem as Timeline;
                    var folder=target.SelectedItem as MediaFolder;
                    if(copy&&(sourceTimeline==null||folder==null))error="请选择源时间线和存放位置。";
                    int total=copy?(int)count.Value:ordered.Count;
                    string focused=grid.CurrentRow==null?"":Convert.ToString(grid.CurrentRow.Tag);
                    int focusRow=-1;
                    grid.Rows.Clear();
                    grid.Columns[0].HeaderText=copy?"集数":"编号";
                    grid.Columns[1].HeaderText=copy?"存放位置":"所在文件夹";
                    if(error!=null){
                        ((RoundedGrid)grid).EmptyMessage=error;
                        message.Text="请修正后再复制。"+example;
                        apply.Enabled=false;
                        return;
                    }
                    ((RoundedGrid)grid).EmptyMessage="请添加需要改名的时间线。";
                    var rows=new DataGridViewRow[total];
                    for(int i=0;i<total;i++){
                        var t=copy?sourceTimeline:ordered[i];string next;
                        int number=numbers==null?(int)start.Value+i:numbers[i];
                        if(copy||mode.SelectedIndex==3)next=NumberName(prefix.Text,suffix.Text,number,(int)digits.Value);
                        else if(mode.SelectedIndex==0)next=name.Text;else if(mode.SelectedIndex==1)next=prefix.Text+t.Name+suffix.Text;else next=find.Text==""?t.Name:t.Name.Replace(find.Text,replacement.Text);
                        var row=(DataGridViewRow)grid.RowTemplate.Clone();
                        row.CreateCells(grid,copy?number:t.Index,copy&&folder.Id!=""?folder.Path:t.Folder,t.Name,next);
                        rows[i]=row;row.Tag=t.Id;
                        if(!copy&&t.Id==focused)focusRow=i;
                    }
                    if(total>0)grid.Rows.AddRange(rows);
                    if(focusRow>=0)grid.CurrentCell=grid.Rows[focusRow].Cells[0];
                    message.Text="预览 "+total+" "+(copy?"个副本":"条时间线");
                    if(specified)message.Text+="　按输入顺序复制"+(duplicates==0?"":"，已跳过 "+duplicates+" 个重复集数");
                    apply.Enabled=total>0&&(copy||mode.SelectedIndex!=0||total==1);
                }finally{updating=false;}
            };
            foreach(var control in new Control[]{operation,mode,sorting,source,target})((ComboBox)control).SelectedIndexChanged+=(s,e)=>preview();
            scope.SelectedIndexChanged+=(s,e)=>{ordered=scope.SelectedIndex==0?Timelines.Where(t=>t.Checked).ToList():scope.SelectedIndex==1?VisibleTimelines().ToList():Timelines.ToList();preview();};
            foreach(var box in new[]{prefix,suffix,name,find,replacement,episodes})box.TextChanged+=(s,e)=>preview();foreach(var number in new[]{start,digits,count})number.ValueChanged+=(s,e)=>preview();
            add.Click+=(s,e)=>{var t=insert.SelectedItem as Timeline;if(t==null||ordered.Any(value=>value.Id==t.Id)){message.Text="该时间线已在列表中。";return;}int after=grid.CurrentRow==null?ordered.Count:grid.CurrentRow.Index+1;ordered.Insert(after,t);sorting.SelectedIndex=3;preview();};
            Action<int> move=offset=>{int index=grid.CurrentRow==null?-1:grid.CurrentRow.Index;int next=index+offset;if(index<0||next<0||next>=ordered.Count)return;var t=ordered[index];ordered.RemoveAt(index);ordered.Insert(next,t);sorting.SelectedIndex=3;preview();grid.CurrentCell=grid.Rows[next].Cells[0];};up.Click+=(s,e)=>move(-1);down.Click+=(s,e)=>move(1);
            remove.Click+=(s,e)=>{int index=grid.CurrentRow==null?-1:grid.CurrentRow.Index;if(index>=0&&index<ordered.Count){ordered.RemoveAt(index);preview();}};
            var editors=new Control[]{header,numberingRow,textRow,copyRow,manualRow,split,close,apply};
            split.Click+=(s,e)=>{if(working)return;using(var child=CreateEpisodeSplitDialog())child.ShowDialog(dialog);dialog.Close();};
            apply.Click+=async(s,e)=>{
                if(working)return;
                try{
                    CheckContext(projectId);preview();
                    if(!apply.Enabled)return;
                    bool copy=operation.SelectedIndex==1;
                    object args;
                    if(copy){
                        var t=(Timeline)source.SelectedItem;var folder=(MediaFolder)target.SelectedItem;
                        var options=Data.Obj(Data.Map("count",(int)count.Value,"digits",(int)digits.Value,"prefix",prefix.Text,"suffix",suffix.Text));
                        if(numbers==null)options["start"]=(int)start.Value;
                        else options["numbers"]=numbers;
                        args=Data.Map("ids",new[]{t.Id},"targetId",folder.Id,"options",options);
                    }else{
                        if(mode.SelectedIndex==2&&find.Text=="")throw new InvalidOperationException("请输入查找文字。");
                        args=Data.Map("ids",ordered.Select(t=>t.Id).ToArray(),"oldNames",ordered.Select(t=>t.Name).ToArray(),"newNames",grid.Rows.Cast<DataGridViewRow>().Select(r=>Convert.ToString(r.Cells[3].Value)).ToArray(),"options",Data.Map("mode",mode.SelectedIndex,"sort",3,"name",name.Text,"prefix",prefix.Text,"suffix",suffix.Text,"find",find.Text,"replacement",replacement.Text,"start",(int)start.Value,"digits",(int)digits.Value));
                    }
                    working=true;
                    foreach(var editor in editors)editor.Enabled=false;
                    bar.Visible=false;
                    message.Text=copy?"正在复制时间线…":"正在应用改名…";
                    string action=copy?"copy":"rename";
                    object result=submit==null?await RunCommand(action,args):await submit(action,args);
                    if(result!=null){if(Data.Number(result,"failed")==0){working=false;dialog.Close();}else message.Text=Data.Text(result,"message");}
                }catch(Exception error){message.Text=error.Message;}
                finally{
                    if(working&&!dialog.IsDisposed){foreach(var editor in editors)editor.Enabled=true;bar.Visible=false;}
                    working=false;
                }
            };
            dialog.FormClosing+=(s,e)=>{if(working)e.Cancel=true;};StyleDialog(dialog);preview();return dialog;
        }
        internal Form CreateTrackDialog(Func<string,object,Task<object>> submit=null){
            var selected=Chosen();string projectId=CurrentId;var dialog=UI.Dialog(this,"小鹿的妙妙工具箱 · 轨道管理",1120,740);var layout=UI.Stack(dialog,48,48,48,36,48,0,64,50);
            var kind=UI.Combo(130,"视频轨道","音频轨道","字幕轨道");kind.Name="TrackKind";var indices=UI.Text(140);indices.Text="1";var count=UI.Number(1,1,99,65);var format=UI.Combo(110,"立体声","单声道","5.1");var placement=UI.Combo(150,"末尾添加","指定轨道上面","指定轨道下面");var anchor=UI.Number(1,1,999,65);
            var stateButton=UI.Button("刷新状态",null,110);var enable=UI.Button("批量开启",null,110);var disable=UI.Button("批量关闭",null,110);var add=UI.Button("添加轨道",null,110);
            layout.Controls.Add(UI.Row(UI.Label("轨道类型",80),kind,UI.Label("轨道编号",76),indices,stateButton),0,0);
            layout.Controls.Add(UI.Row(enable,disable,UI.Label("对上方“轨道编号”执行单独开启或关闭",420)),0,1);
            var enableRange=UI.Text(160);enableRange.Name="TrackEnableRange";var disableRange=UI.Text(160);disableRange.Name="TrackDisableRange";var mixed=UI.Button("应用开关分组",null,150,true);mixed.Name="TrackApplyMixed";
            layout.Controls.Add(UI.Row(UI.Label("开启轨道",76),enableRange,UI.Label("关闭轨道",76),disableRange,mixed),0,2);
            layout.Controls.Add(new Label{Dock=DockStyle.Fill,Text="范围示例：开启 1-5，关闭 6-17；未填写的保持原状，两组不能重叠。",Padding=new Padding(0,4,0,0)},0,3);
            layout.Controls.Add(UI.Row(UI.Label("新增数量",80),count,format,placement,UI.Label("参考轨道",80),anchor,add),0,4);
            var grid=UI.Grid();UI.Column(grid,"index","编号",45);UI.Column(grid,"name","时间线",100);UI.Column(grid,"folder","所在文件夹",190);UI.Column(grid,"state","状态 / 结果",290);foreach(var t in selected){int index=grid.Rows.Add(t.Index,t.Name,t.Folder,"");grid.Rows[index].Tag=t.Id;}layout.Controls.Add(grid,0,5);
            var message=new Label{Name="TrackMessage",Dock=DockStyle.Fill,Text="已选择 "+selected.Count+" 条时间线",Padding=new Padding(0,12,0,0)};layout.Controls.Add(message,0,6);var bar=new SoftProgressBar{Width=300,Visible=false};layout.Controls.Add(UI.Row(bar,UI.Button("关闭",(s,e)=>dialog.Close())),0,7);BindOperation(dialog,message,bar);
            string[] types={"video","audio","subtitle"};var rules=Data.Obj(Data.Get(Preferences.Project(projectId),"trackSwitchRules"));int loadedKind=Math.Max(0,Math.Min(2,Data.Number(Preferences.Project(projectId),"trackSwitchKind")));
            Action loadRule=()=>{var rule=Data.Get(rules,types[loadedKind]);enableRange.Text=Data.Text(rule,"enable");disableRange.Text=Data.Text(rule,"disable");};
            Action storeRule=()=>{rules[types[loadedKind]]=Data.Map("enable",enableRange.Text,"disable",disableRange.Text);var saved=Data.Obj(Preferences.Project(projectId));saved["trackSwitchRules"]=rules;saved["trackSwitchKind"]=kind.SelectedIndex;Preferences.Projects[projectId]=saved;Preferences.Save();};
            kind.SelectedIndex=loadedKind;loadRule();kind.SelectedIndexChanged+=(s,e)=>{string errorText=null;try{storeRule();}catch(Exception error){errorText=error.Message;}loadedKind=kind.SelectedIndex;loadRule();message.Text=errorText??"已切换轨道类型；分组设置按项目及类型分别保存。";};
            var buttons=new[]{stateButton,enable,disable,add,mixed};var inputs=new Control[]{kind,indices,count,format,placement,anchor,enableRange,disableRange};
            bool working=false;Func<string,bool,Task> run=async(action,on)=>{
                if(working)return;try{CheckContext(projectId);if(action=="track_set_mixed"){TrackSwitchRule.Validate(enableRange.Text,disableRange.Text);storeRule();}working=true;foreach(var button in buttons)button.Enabled=false;foreach(var input in inputs)input.Enabled=false;message.Text="正在处理所选时间线…";
                    string type=types[kind.SelectedIndex];object args=Data.Map("ids",selected.Select(t=>t.Id).ToArray(),"kind",type,"indices",indices.Text,"enabled",on,"enableIndices",enableRange.Text,"disableIndices",disableRange.Text,"count",(int)count.Value,"audioType",new[]{"stereo","mono","5.1"}[format.SelectedIndex],"placement",placement.SelectedIndex,"anchor",(int)anchor.Value);
                    var result=submit==null?await RunCommand(action,args,action=="track_add"):await submit(action,args);if(result!=null){message.Text=Data.Text(result,"message");foreach(var item in Data.Items(Data.Get(result,"results")))foreach(DataGridViewRow row in grid.Rows)if(Convert.ToString(row.Tag)==Data.Text(item,"id"))row.Cells[3].Value=Data.Text(item,"message");}
                }catch(Exception error){message.Text=error.Message;}finally{working=false;if(!dialog.IsDisposed){foreach(var button in buttons)button.Enabled=true;foreach(var input in inputs)input.Enabled=true;}}
            };
            stateButton.Click+=async(s,e)=>await run("track_state",true);enable.Click+=async(s,e)=>await run("track_set",true);disable.Click+=async(s,e)=>await run("track_set",false);mixed.Click+=async(s,e)=>await run("track_set_mixed",true);add.Click+=async(s,e)=>await run("track_add",true);dialog.FormClosing+=(s,e)=>{if(working)e.Cancel=true;else try{storeRule();}catch(Exception error){e.Cancel=true;message.Text=error.Message;}};StyleDialog(dialog);return dialog;
        }
        internal Form CreateRenderDialog(Func<object,Task<object>> submit=null,Func<Form,string,string,string> directoryPicker=null){
            var selected=Chosen();string projectId=CurrentId;var dialog=UI.Dialog(this,"小鹿的妙妙工具箱 · 渲染预设与目录",1100,720);var layout=UI.Stack(dialog,48,0,66,50);
            var choose=UI.Button("选择渲染目录",null,160);var clone=UI.Button("复制配置",null,110);var remove=UI.Button("删除配置",null,110);var refresh=UI.Button("刷新预设",null,110);
            var stems=UI.Button("分轨 WAV",(s,e)=>{using(var child=CreateAudioStemsDialog())child.ShowDialog(dialog);},130);stems.Name="AudioStemsOpen";
            var preflight=new SoftCheckBox{Text="入队前质检",AutoSize=true,Checked=Data.Bool(Preferences.Project(projectId),"renderQualityCheck"),Name="RenderQualityCheck"};
            preflight.CheckedChanged+=(s,e)=>{var p=Data.Obj(Preferences.Project(projectId));p["renderQualityCheck"]=preflight.Checked;Preferences.Projects[projectId]=p;Preferences.Save();};
            layout.Controls.Add(UI.WrapRow(48,choose,clone,remove,refresh,stems,preflight),0,0);
            var grid=UI.Grid();grid.Name="RenderConfigGrid";grid.ReadOnly=false;UI.CheckColumn(grid);UI.Column(grid,"preset","渲染预设",130);UI.Column(grid,"directory","渲染目录",300);grid.Columns[1].ReadOnly=true;grid.Columns[2].ReadOnly=true;grid.Columns[0].ReadOnly=false;
            var stored=Data.Items(Data.Get(Preferences.Project(projectId),"renderConfigs"));foreach(var config in stored)if(Presets.Contains(Data.Text(config,"preset")))grid.Rows.Add(Data.Bool(config,"checked"),Data.Text(config,"preset"),Data.Text(config,"target"));
            foreach(string preset in Presets)if(!grid.Rows.Cast<DataGridViewRow>().Any(row=>Convert.ToString(row.Cells[1].Value)==preset))grid.Rows.Add(false,preset,"");layout.Controls.Add(grid,0,1);
            var message=new Label{Dock=DockStyle.Fill,Text="双击“渲染目录”可直接设置或修改位置。",Padding=new Padding(0,12,0,0),UseMnemonic=false};layout.Controls.Add(message,0,2);var queue=UI.Button("添加任务",null,270,true);var close=UI.Button("关闭",(s,e)=>dialog.Close(),120);var bar=new SoftProgressBar{Width=260,Visible=false,Margin=new Padding(8,6,8,0)};layout.Controls.Add(UI.Row(queue,bar,close),0,3);BindOperation(dialog,message,bar);
            Func<DataGridViewRow[]> chosenRows=()=>grid.Rows.Cast<DataGridViewRow>().Where(r=>Convert.ToBoolean(r.Cells[0].Value??false)).ToArray();
            bool saving=false;Action save=()=>{if(saving)return;saving=true;try{grid.EndEdit();var saved=Data.Obj(Preferences.Project(projectId));saved["renderConfigs"]=grid.Rows.Cast<DataGridViewRow>().Select(row=>Data.Map("preset",Convert.ToString(row.Cells[1].Value),"target",Convert.ToString(row.Cells[2].Value),"checked",Convert.ToBoolean(row.Cells[0].Value??false))).ToArray();Preferences.Projects[projectId]=saved;Preferences.Save();queue.Text="添加任务（"+(chosenRows().Length*selected.Count)+" 个）";}finally{saving=false;}};
            grid.CurrentCellDirtyStateChanged+=(s,e)=>{if(grid.IsCurrentCellDirty)grid.CommitEdit(DataGridViewDataErrorContexts.Commit);};grid.CellValueChanged+=(s,e)=>save();grid.ColumnHeaderMouseClick+=(s,e)=>{if(e.ColumnIndex==0){bool all=grid.Rows.Cast<DataGridViewRow>().All(r=>Convert.ToBoolean(r.Cells[0].Value??false));foreach(DataGridViewRow row in grid.Rows)row.Cells[0].Value=!all;save();}};
            Func<DataGridViewRow,string,Task<bool>> pickForRow=async(row,title)=>{
                string old=Convert.ToString(row.Cells[2].Value).Trim();
                string path=directoryPicker==null?await PathPicker.ChooseFolderAsync(dialog,title,old,Preferences.LastDirectory):
                    directoryPicker(dialog,title,await PathPicker.StartFolderAsync(old,Preferences.LastDirectory));
                if(path==null)return false;
                path=Path.GetFullPath(path);
                message.Text="正在检查渲染目录…";
                bool exists=await Task.Run(()=>Directory.Exists(path));
                if(dialog.IsDisposed)return false;
                if(!exists)throw new InvalidOperationException("渲染目录不存在："+path);
                row.Cells[2].Value=path;Preferences.LastDirectory=path;return true;
            };
            bool working=false,queuedAny=false;
            Action<bool> setWorking=value=>{working=value;queue.Enabled=grid.Enabled=choose.Enabled=clone.Enabled=remove.Enabled=refresh.Enabled=stems.Enabled=!value&&!queuedAny;};
            grid.CellDoubleClick+=async(s,e)=>{
                if(working||queuedAny||e.RowIndex<0||e.ColumnIndex!=2)return;
                setWorking(true);
                try{var row=grid.Rows[e.RowIndex];if(await pickForRow(row,"为【"+row.Cells[1].Value+"】选择渲染目录")){save();message.Text="已设置【"+row.Cells[1].Value+"】渲染目录："+row.Cells[2].Value;}}
                catch(Exception error){if(!dialog.IsDisposed)message.Text=error.Message;}
                finally{if(!dialog.IsDisposed)setWorking(false);}
            };
            choose.Click+=async(s,e)=>{
                if(working||queuedAny)return;
                var rows=grid.SelectedRows.Cast<DataGridViewRow>().OrderBy(r=>r.Index).ToArray();
                if(rows.Length==0)rows=chosenRows();
                if(rows.Length==0){message.Text="请先选中或勾选渲染预设，或直接双击“渲染目录”设置位置。";return;}
                setWorking(true);
                try{
                    int updated=0;
                    for(int i=0;i<rows.Length;i++){if(!await pickForRow(rows[i],"为【"+rows[i].Cells[1].Value+"】选择渲染目录（"+(i+1)+" / "+rows.Length+"）"))break;updated++;}
                    if(dialog.IsDisposed)return;
                    save();if(updated>0)message.Text="已更新 "+updated+" 项渲染目录。";
                }catch(Exception error){if(!dialog.IsDisposed)message.Text=error.Message;}
                finally{if(!dialog.IsDisposed)setWorking(false);}
            };
            clone.Click+=(s,e)=>{if(working||queuedAny)return;var row=grid.CurrentRow;if(row!=null){grid.Rows.Add(false,row.Cells[1].Value,"");save();}};remove.Click+=(s,e)=>{if(working||queuedAny)return;foreach(var row in grid.SelectedRows.Cast<DataGridViewRow>().ToArray())grid.Rows.Remove(row);save();};refresh.Click+=async(s,e)=>{if(working||queuedAny)return;await RefreshCatalog(true);foreach(string preset in Presets)if(!grid.Rows.Cast<DataGridViewRow>().Any(row=>Convert.ToString(row.Cells[1].Value)==preset))grid.Rows.Add(false,preset,"");save();};
            queue.Name="RenderQueue";message.Name="RenderMessage";close.Name="RenderClose";
            string cancelFile=null;Action requestStop=()=>{try{if(cancelFile==null)return;File.WriteAllText(cancelFile,"stop");close.Enabled=false;close.Text="正在停止";message.Text="已请求停止添加，等待当前任务结束；已加入队列的任务保留。";}catch(Exception error){message.Text="停止请求失败："+error.Message;}};
            // FormClosing turns the button and title-bar close into a stop request.
            queue.Click+=async(s,e)=>{
                if(working||queuedAny)return;
                setWorking(true);
                try{CheckContext(projectId);if(submit==null&&busy)throw new InvalidOperationException("后台正在处理其他任务，请稍候再试。");save();var rows=chosenRows();if(rows.Length==0)throw new InvalidOperationException("请勾选渲染预设。");
                    foreach(var row in rows){
                        string raw=Convert.ToString(row.Cells[2].Value).Trim();
                        bool empty=String.IsNullOrWhiteSpace(raw),missing=false;string full=null;
                        if(!empty){
                            try{full=Path.GetFullPath(raw);}catch{missing=true;}
                            if(!missing){message.Text="正在检查渲染目录…";missing=!await Task.Run(()=>Directory.Exists(full));}
                            if(dialog.IsDisposed)return;
                        }
                        if(empty||missing){
                            if(missing)message.Text="原渲染目录不存在，请重新选择："+raw;
                            string title=missing?"原目录已不存在，请为【"+row.Cells[1].Value+"】重新选择渲染目录":"为【"+row.Cells[1].Value+"】选择渲染目录";
                            if(!await pickForRow(row,title)){if(!dialog.IsDisposed)message.Text=missing?"原渲染目录不存在，已取消添加；可双击“渲染目录”重新设置："+raw:"已取消，尚未添加渲染任务。";return;}
                        }else row.Cells[2].Value=full;
                    }
                    save();
                    var configs=rows.Select(row=>Data.Map("preset",Convert.ToString(row.Cells[1].Value),"target",Convert.ToString(row.Cells[2].Value))).ToArray();bool autoStart;
                    using(var confirmation=CreateRenderConfirmation(dialog,CurrentName,selected.Select(t=>t.Name).ToArray(),configs,Data.Bool(Preferences.Project(projectId),"renderAutoStart"),(index,path)=>{rows[index].Cells[2].Value=path;Preferences.LastDirectory=path;save();},directoryPicker)){
                        if(confirmation.ShowDialog(dialog)!=DialogResult.OK){message.Text="已取消，尚未添加渲染任务。";return;}
                        autoStart=((CheckBox)confirmation.Controls.Find("RenderAutoStart",true)[0]).Checked;
                    }
                    message.Text="正在核对确认后的渲染目录…";
                    var targets=configs.Select(config=>Data.Text(config,"target")).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
                    string missingTarget=await Task.Run(()=>targets.FirstOrDefault(target=>!Directory.Exists(target)));
                    if(dialog.IsDisposed)return;
                    if(missingTarget!=null)throw new InvalidOperationException("渲染目录不存在："+missingTarget);
                    CheckContext(projectId);if(submit==null&&busy)throw new InvalidOperationException("后台正在处理其他任务，请稍候再试。");var prefs=Data.Obj(Preferences.Project(projectId));prefs["renderAutoStart"]=autoStart;Preferences.Projects[projectId]=prefs;Preferences.Save();
                    cancelFile=Path.Combine(Path.GetTempPath(),"xiaolu-render-"+Guid.NewGuid().ToString("N")+".stop");close.Enabled=true;close.Text="停止添加";
                    var args=Data.Obj(Data.Map("ids",selected.Select(t=>t.Id).ToArray(),"configs",configs,"autoStart",autoStart,"cancelFile",cancelFile,"tempDir",Path.GetDirectoryName(cancelFile)));
                    if(preflight.Checked){args["qualityRules"]=QualityRules(projectId);args["audioRoles"]=Data.Get(Preferences.Project(projectId),"audioRoles");}
                    object result;
                    while(true){
                        CheckContext(projectId);
                        result=submit==null?await RunCommand("render",args,false):await submit(args);
                        if(dialog.IsDisposed)return;
                        string gate=Data.Text(result,"gateStatus");
                        if(gate=="")break;
                        if(File.Exists(cancelFile)){message.Text="已停止，尚未添加渲染任务。";return;}
                        if(gate=="warnings"&&ReviewRenderFindings(dialog,result,true)){
                            args["acceptedWarnings"]=Data.Text(result,"warningKey");continue;
                        }
                        if(gate=="existingFiles"){
                            var files=Data.Items(Data.Get(result,"conflicts"));
                            if(files.Length==0)throw new InvalidOperationException("未取得同名文件列表，请重新检查。");
                            using(var review=CreateRenderOverwriteDialog(dialog,files,autoStart)){
                                if(review.ShowDialog(dialog)!=DialogResult.OK){message.Text="已取消覆盖，尚未添加渲染任务。";return;}
                            }
                            args["acceptedOverwrites"]=files;continue;
                        }
                        if(gate=="blocked")ReviewRenderFindings(dialog,result,false);
                        message.Text="此次没有加入渲染任务。"+Data.Text(result,"message");return;
                    }
                    if(result!=null){queuedAny=Data.Number(result,"added")>0;if(queuedAny&&submit==null)NotifyRenderQueued(projectId,configs);message.Text=Data.Text(result,"message");if(!Data.Bool(result,"stopped")&&Data.Number(result,"failed")==0&&String.IsNullOrEmpty(Data.Text(result,"restoreWarning"))&&(!autoStart||Data.Bool(result,"renderStarted"))){working=false;dialog.Close();}else if(queuedAny){queue.Text="已有任务加入队列";message.Text+="\r\n请到达芬奇渲染队列检查；本窗口已禁止重复添加。";}}
                    else{queuedAny=true;queue.Text="请先核对队列";message.Text+="\r\n添加结果未确认，请核对达芬奇队列后再重新打开，避免重复添加。";}
                }catch(Exception error){if(!dialog.IsDisposed)message.Text=error.Message;}finally{if(cancelFile!=null){try{File.Delete(cancelFile);}catch{}cancelFile=null;}if(!dialog.IsDisposed){setWorking(false);close.Enabled=true;close.Text="关闭";}}
            };
            dialog.FormClosing+=(s,e)=>{if(working&&cancelFile!=null){e.Cancel=true;requestStop();}else save();};StyleDialog(dialog);save();return dialog;
        }
        internal Form CreateExportDialog(Func<string,object,Task<object>> submit=null,Func<Form,string,string,string> directoryPicker=null,Func<string,ExportDirectoryMatchResult> matchDirectories=null){
            var selected=Chosen();string projectId=CurrentId;var dialog=UI.Dialog(this,"小鹿的妙妙工具箱 · 批量导出",1050,520);var layout=UI.Stack(dialog,48,52,52,52,52,0,52);
            var autoMatch=UI.Button("选择父文件夹自动匹配",null,224);autoMatch.Name="ExportAutoMatch";autoMatch.Icon=Icons.Folder;
            var saved=Preferences.Project(projectId);
            var mergeMode=new SoftCheckBox{Name="ExportMergeMode",Text="合并模式（按时间线建文件夹）",Checked=Data.Bool(saved,"exportMerge"),AutoSize=true};
            layout.Controls.Add(UI.FlexRow(new Control[]{UI.Label("已勾选 "+selected.Count+" 条时间线",200),mergeMode,autoMatch},100,0,0),0,0);
            var checks=new List<CheckBox>();var paths=new List<TextBox>();var pickButtons=new List<Button>();
            string[] keys={"drt","srt","media"},titles={"时间线 DRT","字幕 SRT","素材文件"};
            Func<string,string,bool,Task<string>> pickDirectory=async(title,preferred,useParent)=>directoryPicker==null?
                await PathPicker.ChooseFolderAsync(dialog,title,preferred,Preferences.LastDirectory,useParent):
                directoryPicker(dialog,title,await PathPicker.StartFolderAsync(preferred,Preferences.LastDirectory,useParent));
            for(int i=0;i<3;i++){
                var check=new SoftCheckBox{Name="ExportCheck_"+keys[i],Text=titles[i],Checked=true,Width=130,Height=36};var path=UI.Text(300);path.Name="ExportDir_"+keys[i];path.Text=Data.Text(saved,keys[i]+"Dir");checks.Add(check);paths.Add(path);
                TextBox field=path;string title=titles[i];
                var pickButton=UI.Button("选择目录",async(s,e)=>{try{string chosen=await pickDirectory("选择"+title+"输出目录",field.Text,false);if(chosen!=null){field.Text=chosen;Preferences.LastDirectory=chosen;Preferences.Save();}}catch(Exception error){SetStatus("无法打开文件夹选择器："+error.Message);}},120);
                pickButton.Name="ExportPick_"+keys[i];
                pickButtons.Add(pickButton);
                layout.Controls.Add(UI.FlexRow(new Control[]{check,path,pickButton},0,100,0),0,i+1);
            }
            var track=UI.Number(1,1,Math.Max(1,Timelines.Max(t=>t.Tracks)),90);var blank=UI.Combo(220,"去除空字幕占位","保留空字幕占位");layout.Controls.Add(UI.Row(UI.Label("字幕轨道",90),track,UI.Label("空字幕处理",110),blank),0,4);
            var message=new Label{Name="ExportMessage",Dock=DockStyle.Fill,Text="可点击右上角“选择父文件夹自动匹配”，一次匹配时间线、字幕与素材目录。",Padding=new Padding(0,12,0,0),UseMnemonic=false};layout.Controls.Add(message,0,5);
            var apply=UI.Button("导出勾选内容",null,240,true);apply.Name="ExportApply";var close=UI.Button("关闭",(s,e)=>dialog.Close());close.Name="ExportClose";var bar=new SoftProgressBar{Width=250,Visible=false,Margin=new Padding(8,5,8,0)};layout.Controls.Add(UI.Row(apply,bar,close),0,6);BindOperation(dialog,message,bar);
            bool working=false,exporting=false,syncingMerge=false;
            Action<string> updateMergeHint=custom=>{
                if(!String.IsNullOrEmpty(custom)){message.Text=custom;return;}
                if(!mergeMode.Checked){message.Text="可点击右上角“选择父文件夹自动匹配”，一次匹配时间线、字幕与素材目录。";return;}
                var active=Enumerable.Range(0,3).Where(i=>checks[i].Checked).Select(i=>titles[i]).ToArray();
                message.Text=active.Length==0?"合并模式：请勾选要合并到同时间线文件夹的项目。":"合并模式：勾选的 "+String.Join(" + ",active)+" 将放入同一目录的「时间线名」子文件夹，修改任一目录自动同步。";
            };
            Action<int> syncMergedPaths=sourceIndex=>{
                if(!mergeMode.Checked||syncingMerge)return;
                syncingMerge=true;
                try{
                    string chosenPath=sourceIndex>=0?paths[sourceIndex].Text:null;
                    if(chosenPath==null){
                        foreach(int idx in new[]{2,0,1})if(checks[idx].Checked&&!String.IsNullOrWhiteSpace(paths[idx].Text)){chosenPath=paths[idx].Text;break;}
                        if(chosenPath==null)chosenPath="";
                    }
                    for(int i=0;i<3;i++)if(checks[i].Checked&&paths[i].Text!=chosenPath)paths[i].Text=chosenPath;
                }finally{syncingMerge=false;}
            };
            for(int i=0;i<3;i++){
                int rowIndex=i;
                checks[i].CheckedChanged+=(s,e)=>{if(checks[rowIndex].Checked&&mergeMode.Checked)syncMergedPaths(-1);updateMergeHint(null);};
                paths[i].TextChanged+=(s,e)=>{if(mergeMode.Checked&&checks[rowIndex].Checked)syncMergedPaths(rowIndex);};
            }
            mergeMode.CheckedChanged+=(s,e)=>{if(mergeMode.Checked)syncMergedPaths(-1);updateMergeHint(null);};
            if(mergeMode.Checked)syncMergedPaths(-1);
            updateMergeHint(null);
            Action<bool> setWorking=value=>{
                working=value;
                apply.Enabled=autoMatch.Enabled=mergeMode.Enabled=track.Enabled=blank.Enabled=!value;
                foreach(var check in checks)check.Enabled=!value;
                foreach(var path in paths)path.Enabled=!value;
                foreach(var button in pickButtons)button.Enabled=!value;
            };
            autoMatch.Click+=async(s,e)=>{
                if(working)return;
                try{
                    string preferred=paths.Select(p=>p.Text).FirstOrDefault(t=>!String.IsNullOrWhiteSpace(t));
                    string root=await pickDirectory("选择父文件夹（自动匹配时间线 / 字幕 / 素材目录）",preferred,true);
                    if(root==null)return;
                    root=Path.GetFullPath(root);
                    setWorking(true);
                    message.Text="正在读取所选文件夹并匹配输出目录…";
                    var matched=await Task.Run(()=>{
                        if(!Directory.Exists(root))throw new InvalidOperationException("无法访问所选文件夹："+root);
                        return matchDirectories==null?ExportDirectoryMatcher.Match(root):matchDirectories(root);
                    });
                    if(dialog.IsDisposed)return;
                    string folderLabel=Path.GetFileName(root.TrimEnd('\\','/'));if(String.IsNullOrEmpty(folderLabel))folderLabel=root;
                    if(matched.MatchedCount==0){message.Text="未在“"+folderLabel+"”下找到匹配的“时间线 / 字幕 / 素材”子目录，原目录保留。";return;}
                    var hitNames=new List<string>();var missNames=new List<string>();
                    for(int i=0;i<3;i++){
                        string found=matched.Get(keys[i]);
                        if(found!=""){paths[i].Text=found;hitNames.Add(titles[i]);}
                        else{
                            if(!String.IsNullOrWhiteSpace(paths[i].Text)&&!ExportDirectoryMatcher.IsSubPathOf(paths[i].Text,root))paths[i].Text="";
                            missNames.Add(titles[i]);
                        }
                    }
                    if(mergeMode.Checked)syncMergedPaths(-1);
                    Preferences.LastDirectory=root;Preferences.Save();
                    if(missNames.Count==0)message.Text="已从“"+folderLabel+"”自动匹配全部 3 个输出目录。";
                    else message.Text="已匹配："+String.Join("、",hitNames)+"；未在“"+folderLabel+"”下找到"+String.Join("、",missNames)+"目录（非本目录旧路径已清空），请手动选择或取消勾选。";
                }catch(Exception error){if(!dialog.IsDisposed)message.Text=error.Message;}
                finally{if(!dialog.IsDisposed)setWorking(false);}
            };
            apply.Click+=async(s,e)=>{if(working)return;try{CheckContext(projectId);
                var checkedDirs=new List<string>();
                var options=Data.Obj(Data.Map("track",(int)track.Value,"keepBlank",blank.SelectedIndex==1,"drtInFolder",mergeMode.Checked,"srtInFolder",mergeMode.Checked));
                for(int i=0;i<3;i++){
                    bool isChecked=checks[i].Checked;string raw=paths[i].Text.Trim();
                    if(isChecked){
                        if(String.IsNullOrWhiteSpace(raw))throw new InvalidOperationException("请为 "+titles[i]+" 选择输出目录");
                        string full=Path.GetFullPath(raw);
                        raw=full;checkedDirs.Add(full);
                    }
                    options[keys[i]]=isChecked;options[keys[i]+"Dir"]=raw;
                }
                if(checkedDirs.Count==0)throw new InvalidOperationException("请至少勾选一项导出内容");
                setWorking(true);
                message.Text="正在检查勾选的输出目录…";
                string inaccessible=await Task.Run(()=>checkedDirs.Distinct(StringComparer.OrdinalIgnoreCase).FirstOrDefault(path=>!Directory.Exists(path)));
                if(dialog.IsDisposed)return;
                if(inaccessible!=null)throw new InvalidOperationException("无法访问输出目录："+inaccessible);
                CheckContext(projectId);
                for(int i=0;i<3;i++)if(checks[i].Checked)paths[i].Text=Data.Text(options,keys[i]+"Dir");
                if(!ConfirmDeliveryIfNeeded(dialog,checkedDirs,"好哒，继续导出")){message.Text="已取消导出，先检查一下视频超清和 AI 水印再来哦~";return;}
                CheckContext(projectId);
                exporting=true;close.Enabled=false;
                message.Text="正在导出勾选内容…";
                var preferences=Data.Obj(Preferences.Project(projectId));
                foreach(string key in keys)preferences[key+"Dir"]=options[key+"Dir"];
                preferences["exportMerge"]=mergeMode.Checked;
                Preferences.Projects[projectId]=preferences;Preferences.Save();
                var args=Data.Map("ids",selected.Select(t=>t.Id).ToArray(),"options",options);
                var result=submit==null?await RunCommand("export",args,false):await submit(projectId,args);if(result!=null){exporting=false;dialog.Close();}
            }catch(Exception error){if(!dialog.IsDisposed)message.Text=error.Message;}
            finally{exporting=false;if(!dialog.IsDisposed){setWorking(false);close.Enabled=true;}}};
            dialog.FormClosing+=(s,e)=>{if(exporting)e.Cancel=true;};StyleDialog(dialog);return dialog;
        }
    }
}
