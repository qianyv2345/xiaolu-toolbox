using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        string activeDelivery="",deliveryMessage="";
        Task deliveryFollowTask;
        volatile bool pauseDelivery;
        event Action DeliveryChanged;
        void OpenDelivery(){
            try{using(var dialog=CreateDeliveryDialog())dialog.ShowDialog(this);}
            catch(Exception e){SetStatus(e.Message);}
        }
        void DeliveryUpdate(string message){
            if(IsDisposed||exiting)return;
            deliveryMessage=message;SetStatus(message);
            if(DeliveryChanged!=null)DeliveryChanged();
        }
        Task FollowDelivery(string job,string project,Func<string,object,Task<object>> submit){
            pauseDelivery=false;
            deliveryFollowTask=MonitorDelivery(job,project,submit);
            return deliveryFollowTask;
        }
        async Task MonitorDelivery(string job,string project,Func<string,object,Task<object>> submit){
            activeDelivery=job;DeliveryUpdate("正在核对本次交付文件…");
            string result;
            try{
                result=await DeliveryRun.Continue(job,project,args=>submit==null?Backend.Call("delivery_status",project,args):submit("delivery_status",args),
                    message=>{if(InvokeRequired)Dispatch(()=>{if(activeDelivery==job&&!pauseDelivery)DeliveryUpdate(message);});else if(!pauseDelivery)DeliveryUpdate(message);},()=>pauseDelivery||exiting||IsDisposed);
            }catch(Exception e){result="交付待核对　"+e.Message;}
            activeDelivery="";DeliveryUpdate(result);
        }
        static object DeliveryRowData(DeliveryItem r){
            return Data.Map("key",r.key,"preset",r.preset,"first",r.first,"second",r.second,"enabled",r.enabled);
        }
        Timeline[] PickDeliveryTimelines(Form owner,Timeline[] selected){
            var ids=new HashSet<string>(selected.Select(t=>t.Id));
            using(var picker=UI.Dialog(owner,"选择交付时间线",820,560)){
                var layout=UI.Stack(picker,0,50);
                var list=UI.Grid();list.Name="DeliveryTimelineList";list.ReadOnly=false;
                UI.CheckColumn(list);UI.Column(list,"timeline","时间线",140);UI.Column(list,"folder","所在文件夹",180);
                list.Columns[1].ReadOnly=list.Columns[2].ReadOnly=true;
                foreach(var t in Timelines){int row=list.Rows.Add(ids.Contains(t.Id),t.Name,t.Folder);list.Rows[row].Tag=t;}
                var apply=UI.Button("使用所选时间线",(s,e)=>picker.DialogResult=DialogResult.OK,156,true);
                apply.Name="DeliveryUseTimelines";
                var cancel=UI.Button("取消",(s,e)=>picker.DialogResult=DialogResult.Cancel,96);
                Action update=()=>apply.Enabled=list.Rows.Cast<DataGridViewRow>().Any(r=>Convert.ToBoolean(r.Cells[0].Value));
                list.CurrentCellDirtyStateChanged+=(s,e)=>{if(list.IsCurrentCellDirty)list.CommitEdit(DataGridViewDataErrorContexts.Commit);};
                list.CellValueChanged+=(s,e)=>update();
                list.ColumnHeaderMouseClick+=(s,e)=>{if(e.ColumnIndex!=0)return;bool all=list.Rows.Cast<DataGridViewRow>().All(r=>Convert.ToBoolean(r.Cells[0].Value));foreach(DataGridViewRow row in list.Rows)row.Cells[0].Value=!all;};
                update();layout.Controls.Add(list,0,0);layout.Controls.Add(UI.Row(apply,cancel),0,1);
                picker.AcceptButton=apply;picker.CancelButton=cancel;StyleDialog(picker);
                return picker.ShowDialog(owner)==DialogResult.OK?list.Rows.Cast<DataGridViewRow>().Where(r=>Convert.ToBoolean(r.Cells[0].Value)).Select(r=>(Timeline)r.Tag).ToArray():null;
            }
        }
        DeliveryItem[] LoadDeliveryItems(object prefs){
            var saved=Data.Items(Data.Get(prefs,"deliveryItems"));
            var configs=Data.Items(Data.Get(prefs,"renderConfigs"));
            return DeliveryFolders.Keys.Select(key=>{
                var previous=saved.FirstOrDefault(x=>Data.Text(x,"key")==key);
                var item=previous==null?new DeliveryItem(key):DeliveryItem.Read(previous);
                if(!item.Render){
                    if(previous==null)item.first=Data.Text(prefs,key+"Dir");
                }else if(previous==null){
                    string preset=DeliveryFolders.Best(key,Presets,name=>name);
                    // Older project configurations can bind an opaque preset name to a recognizable destination.
                    var known=configs.Where(c=>Data.Bool(c,"checked")&&Presets.Contains(Data.Text(c,"preset"))&&Data.Text(c,"target")!="").ToArray();
                    string path=DeliveryFolders.Best(key,known.Select(c=>Data.Text(c,"target")).Distinct(StringComparer.OrdinalIgnoreCase),Path.GetFileName);
                    var matching=known.Where(c=>path!=""&&String.Equals(Data.Text(c,"target"),path,StringComparison.OrdinalIgnoreCase)).ToArray();
                    if(matching.Length==1){preset=Data.Text(matching[0],"preset");item.first=path;}
                    item.preset=preset;
                }else if(!Presets.Contains(item.preset))item.preset="";
                return item;
            }).ToArray();
        }
        internal Form CreateDeliveryDialog(Func<string,object,Task<object>> submit=null,Func<Form,string,string,string> picker=null,string reportRoot=null){
            string project=CurrentId;
            if(project=="")throw new InvalidOperationException("请先连接达芬奇并打开项目。");
            var selected=Timelines.Where(t=>t.Checked).ToArray();
            object prefs=Preferences.Project(project);
            string root=reportRoot??DeliveryReports.Root;
            var rows=LoadDeliveryItems(prefs);
            var dialog=UI.Dialog(this,"达芬奇 · 一键交付",1080,780);
            dialog.MinimumSize=new Size(800,650);
            var layout=UI.Stack(dialog,46,0,46,46,46,44,48,64,50);
            var dual=new SoftCheckBox{Name="DeliveryDual",Text="双地址交付",Checked=Data.Bool(prefs,"deliveryDual"),AutoSize=true};
            var matchFirst=UI.Button("匹配第一地址",null,142);matchFirst.Name="DeliveryMatchFirst";
            var matchSecond=UI.Button("匹配第二地址",null,142);matchSecond.Name="DeliveryMatchSecond";
            var targetCount=UI.Label("");var pickTargets=UI.Button("选择时间线",null,116);pickTargets.Name="DeliveryPickTimelines";
            layout.Controls.Add(UI.FlexRow(new Control[]{targetCount,pickTargets,dual,matchFirst,matchSecond},100,0,0,0,0),0,0);
            var grid=UI.Grid();grid.Name="DeliveryGrid";grid.MultiSelect=false;grid.ReadOnly=false;UI.CheckColumn(grid);
            UI.Column(grid,"kind","交付内容",112);UI.Column(grid,"preset","达芬奇预设",135);
            UI.Column(grid,"first","第一地址",230);UI.Column(grid,"second","第二地址",230);
            foreach(DataGridViewColumn col in grid.Columns)col.ReadOnly=col.Index!=0;
            foreach(var r in rows)grid.Rows.Add(r.enabled,r.Title,r.Render?r.preset:"—",r.first,r.second);
            var savedMergeKeys=Data.Get(prefs,"deliveryMergeKeys")!=null?Data.Items(Data.Get(prefs,"deliveryMergeKeys")).Select(x=>Convert.ToString(x)).ToArray():null;
            var initialMergeKeys=new HashSet<string>(DeliveryFolders.NormalizeMergeKeys(savedMergeKeys));
            var mergeMode=new SoftCheckBox{Name="DeliveryMergeMode",Text="合并到同集文件夹",Checked=Data.Bool(prefs,"deliveryMerge"),AutoSize=true};
            var mergeDrt=new SoftCheckBox{Name="DeliveryMergeDrt",Text="时间线 DRT",Checked=initialMergeKeys.Contains("drt"),AutoSize=true};
            var mergeSrt=new SoftCheckBox{Name="DeliveryMergeSrt",Text="字幕 SRT",Checked=initialMergeKeys.Contains("srt"),AutoSize=true};
            var mergeMedia=new SoftCheckBox{Name="DeliveryMergeMedia",Text="已用素材",Checked=initialMergeKeys.Contains("media"),AutoSize=true};
            var mergeBoxes=new Dictionary<string,SoftCheckBox>{{"drt",mergeDrt},{"srt",mergeSrt},{"media",mergeMedia}};
            Func<string,bool> isMerged=key=>mergeMode.Checked&&mergeBoxes.ContainsKey(key)&&mergeBoxes[key].Checked;
            Func<string[]> activeMergeKeys=()=>DeliveryFolders.MergeableKeys.Where(k=>mergeBoxes[k].Checked).ToArray();
            grid.CellFormatting+=(s,e)=>{
                if(e.RowIndex<0||(e.ColumnIndex!=3&&e.ColumnIndex!=4))return;
                string full=Convert.ToString(e.Value);grid.Rows[e.RowIndex].Cells[e.ColumnIndex].ToolTipText=full;
                try{
                    string name=Path.GetFileName(full.TrimEnd('\\','/'));
                    if(!String.IsNullOrEmpty(name)){
                        e.Value=isMerged(rows[e.RowIndex].key)?name+@"\<集名>":name;
                        e.FormattingApplied=true;
                    }
                }catch(ArgumentException){}
            };
            layout.Controls.Add(grid,0,1);
            var focusLabel=UI.Label("",152);var preset=UI.Combo(230,new[]{"选择渲染预设"}.Concat(Presets).ToArray());preset.Name="DeliveryPreset";
            var presetLabel=UI.Label("达芬奇预设",94);
            layout.Controls.Add(UI.FlexRow(new Control[]{focusLabel,presetLabel,preset},0,0,100),0,2);
            var first=UI.Text();var second=UI.Text();first.Name="DeliveryFirst";second.Name="DeliverySecond";
            var pickFirst=UI.Button("选择文件夹",null,130);var pickSecond=UI.Button("选择文件夹",null,130);
            layout.Controls.Add(UI.FlexRow(new Control[]{UI.Label("第一地址",90),first,pickFirst},0,100,0),0,3);
            var secondRow=UI.FlexRow(new Control[]{UI.Label("第二地址",90),second,pickSecond},0,100,0);layout.Controls.Add(secondRow,0,4);
            layout.Controls.Add(UI.Row(mergeMode,mergeDrt,mergeSrt,mergeMedia),0,5);
            var track=UI.Number(Math.Max(1,Math.Min(Data.Number(prefs,"deliveryTrack",1),Math.Max(1,selected.Select(t=>t.Tracks).DefaultIfEmpty(1).Max()))),1,Math.Max(1,selected.Select(t=>t.Tracks).DefaultIfEmpty(1).Max()),72);
            var blank=UI.Combo(164,"去除空字幕占位","保留空字幕占位");blank.SelectedIndex=Data.Bool(prefs,"deliveryKeepBlank")?1:0;
            var quality=new SoftCheckBox{Text="渲染前质检",AutoSize=true,Checked=Data.Bool(prefs,"renderQualityCheck")};
            layout.Controls.Add(UI.Row(UI.Label("字幕轨道",82),track,blank,quality),0,6);
            var message=new RoundedTextArea{Dock=DockStyle.Fill};message.Editor.ReadOnly=true;message.Editor.Name="DeliveryMessage";
            message.Editor.Text="选择父文件夹可匹配各项，选中一行可修改完整路径。开启「合并到同集文件夹」可自由组合时间线、字幕与素材放入同名子文件夹。";layout.Controls.Add(message,0,7);
            var start=UI.Button("开始交付",null,132,true);start.Name="DeliveryStart";
            var resume=UI.Button("继续已有交付",null,150);resume.Name="DeliveryResume";
            var reports=UI.Button("查看本地报告",(s,e)=>OpenFolder(root),142);
            var close=UI.Button("关闭",(s,e)=>dialog.Close(),106);
            layout.Controls.Add(UI.Row(start,resume,reports,close),0,8);
            bool editing=false,working=false,committing=false,submitted=false;
            bool? matchedSecond=null;
            Action selectionHint=()=>{
                var chosen=rows.Where(r=>r.enabled).ToArray();
                if(chosen.Length==0){message.Editor.Text="请勾选至少一项交付内容。";return;}
                string hint=selected.Length==0?"请点「选择时间线」，勾选本次要交付的集数。":"本次交付 "+selected.Length+" 条时间线、"+chosen.Length+" 项内容。";
                if(dual.Checked){
                    var missing=chosen.Where(r=>String.IsNullOrWhiteSpace(r.first)&&String.IsNullOrWhiteSpace(r.second)).Select(r=>r.Title).ToArray();
                    hint+=missing.Length==0?"　各项将导出到已填写的地址。":"　待选择目录："+String.Join("、",missing)+"（每项至少一个地址）。";
                }else if(matchedSecond.HasValue){
                    bool other=matchedSecond.Value;var missing=chosen.Where(r=>String.IsNullOrWhiteSpace(other?r.second:r.first)).Select(r=>r.Title).ToArray();
                    hint+="　"+(other?"第二地址":"第一地址")+(missing.Length==0?"已匹配所选项目。":"待选择目录："+String.Join("、",missing)+"。");
                }
                if(mergeMode.Checked){
                    var mergedNames=chosen.Where(r=>isMerged(r.key)).Select(r=>r.Title).ToArray();
                    if(mergedNames.Length>0)hint+="　合并模式（"+String.Join("+",mergedNames)+" → 同集文件夹）。";
                }
                message.Editor.Text=hint;
            };
            string latest=Data.Text(prefs,"lastDeliveryJob");
            Func<int> index=()=>grid.CurrentRow==null?0:grid.CurrentRow.Index;
            Action refresh=()=>{
                editing=true;
                try{
                    int pos=index();var r=rows[pos];focusLabel.Text=r.Title;
                    first.Text=r.first;second.Text=r.second;int idx=Array.IndexOf(Presets,r.preset);preset.SelectedIndex=idx<0?0:idx+1;
                    bool free=!working&&activeDelivery=="";
                    targetCount.Text="已选 "+selected.Length+" 条时间线";
                    pickTargets.Enabled=free&&!submitted&&Timelines.Count>0;pickTargets.Primary=selected.Length==0;
                    dual.Enabled=matchFirst.Enabled=grid.Enabled=first.Enabled=pickFirst.Enabled=quality.Enabled=mergeMode.Enabled=free;
                    foreach(var box in mergeBoxes.Values)box.Enabled=free&&mergeMode.Checked;
                    matchSecond.Enabled=secondRow.Enabled=free&&dual.Checked;grid.Columns["second"].Visible=dual.Checked;
                    secondRow.Visible=dual.Checked;layout.RowStyles[4].Height=dual.Checked?(int)Math.Round(46*dialog.DeviceDpi/96f):0;
                    preset.Enabled=free&&r.Render;presetLabel.Enabled=r.Render;
                    track.Enabled=blank.Enabled=free&&rows.Any(x=>x.key=="srt"&&x.enabled);
                    start.Enabled=free&&!submitted&&Timelines.Count>0&&rows.Any(x=>x.enabled);
                    resume.Enabled=free||(activeDelivery!=""&&!pauseDelivery);
                    resume.Text=activeDelivery==""?"继续已有交付":"暂停跟进";
                    close.Enabled=!committing;close.Text=activeDelivery!=""?"后台继续":"关闭";
                    grid.Invalidate();
                }finally{editing=false;}
            };
            Action<string,bool,bool> syncMerged=(preferredKey,syncFirst,syncSecond)=>{
                if(!mergeMode.Checked)return;
                var targets=rows.Select((r,i)=>new{Row=r,Index=i}).Where(x=>isMerged(x.Row.key)).ToArray();
                if(targets.Length<=1)return;
                Func<bool,string> pickPath=other=>{
                    if(!String.IsNullOrEmpty(preferredKey)){
                        var hit=targets.FirstOrDefault(x=>x.Row.key==preferredKey);
                        if(hit!=null)return other?hit.Row.second:hit.Row.first;
                    }
                    foreach(string k in new[]{"media","drt","srt"}){
                        var hit=targets.FirstOrDefault(x=>x.Row.key==k);
                        if(hit!=null){string v=other?hit.Row.second:hit.Row.first;if(!String.IsNullOrWhiteSpace(v))return v;}
                    }
                    return "";
                };
                string firstVal=syncFirst?pickPath(false):null;
                string secondVal=syncSecond?pickPath(true):null;
                foreach(var x in targets){
                    if(syncFirst){x.Row.first=firstVal;grid.Rows[x.Index].Cells[3].Value=firstVal;}
                    if(syncSecond){x.Row.second=secondVal;grid.Rows[x.Index].Cells[4].Value=secondVal;}
                }
            };
            Action save=()=>{
                var data=Data.Obj(Preferences.Project(project));
                data["deliveryItems"]=rows.Select(DeliveryRowData).ToArray();data["deliveryDual"]=dual.Checked;
                data["deliveryMerge"]=mergeMode.Checked;data["deliveryMergeKeys"]=activeMergeKeys();
                data["deliveryTrack"]=(int)track.Value;data["deliveryKeepBlank"]=blank.SelectedIndex==1;
                Preferences.Projects[project]=data;Preferences.Save();
            };
            Action<bool> lockForm=on=>{working=on;refresh();};
            Func<bool> selectTargets=()=>{
                var picked=PickDeliveryTimelines(dialog,selected);if(picked==null)return false;
                selected=picked;track.Maximum=Math.Max(1,selected.Select(t=>t.Tracks).DefaultIfEmpty(1).Max());
                refresh();selectionHint();return true;
            };
            pickTargets.Click+=(s,e)=>selectTargets();
            Func<string,string,Task<string>> choose=async(title,old)=>picker==null?await PathPicker.ChooseFolderAsync(dialog,title,old,Preferences.LastDirectory):picker(dialog,title,old);
            grid.CurrentCellDirtyStateChanged+=(s,e)=>{if(grid.IsCurrentCellDirty)grid.CommitEdit(DataGridViewDataErrorContexts.Commit);};
            grid.CellValueChanged+=(s,e)=>{if(e.RowIndex>=0&&e.ColumnIndex==0){rows[e.RowIndex].enabled=Convert.ToBoolean(grid.Rows[e.RowIndex].Cells[0].Value);refresh();selectionHint();}};
            grid.ColumnHeaderMouseClick+=(s,e)=>{if(e.ColumnIndex==0){bool enable=!rows.All(r=>r.enabled);foreach(DataGridViewRow row in grid.Rows)row.Cells[0].Value=enable;}};
            grid.CurrentCellChanged+=(s,e)=>{if(!editing)refresh();};
            dual.CheckedChanged+=(s,e)=>{matchedSecond=null;refresh();selectionHint();};
            mergeMode.CheckedChanged+=(s,e)=>{if(editing)return;if(mergeMode.Checked&&activeMergeKeys().Length==0){mergeDrt.Checked=true;mergeMedia.Checked=true;}syncMerged(null,true,true);refresh();selectionHint();};
            foreach(var kv in mergeBoxes){
                string mKey=kv.Key;SoftCheckBox mBox=kv.Value;
                mBox.CheckedChanged+=(s,e)=>{
                    if(editing)return;
                    if(mBox.Checked){
                        int rIdx=Array.FindIndex(rows,r=>r.key==mKey);
                        if(rIdx>=0&&!rows[rIdx].enabled){rows[rIdx].enabled=true;grid.Rows[rIdx].Cells[0].Value=true;}
                        syncMerged(null,true,true);
                    }
                    refresh();selectionHint();
                };
            }
            preset.SelectedIndexChanged+=(s,e)=>{if(editing)return;var r=rows[index()];r.preset=preset.SelectedIndex<=0?"":preset.Text;grid.CurrentRow.Cells[2].Value=r.preset;};
            first.TextChanged+=(s,e)=>{if(!editing){var r=rows[index()];r.first=first.Text;grid.Rows[index()].Cells[3].Value=first.Text;if(isMerged(r.key))syncMerged(r.key,true,false);selectionHint();}};
            second.TextChanged+=(s,e)=>{if(!editing){var r=rows[index()];r.second=second.Text;grid.Rows[index()].Cells[4].Value=second.Text;if(isMerged(r.key))syncMerged(r.key,false,true);selectionHint();}};
            Func<bool,Task> pick=async other=>{
                try{var field=other?second:first;string dir=await choose("选择"+rows[index()].Title+"的第"+(other?"二":"一")+"地址",field.Text);
                    if(dir!=null){field.Text=dir;Preferences.LastDirectory=dir;}}
                catch(Exception e){message.Editor.Text=e.Message;}
            };
            pickFirst.Click+=async(s,e)=>await pick(false);pickSecond.Click+=async(s,e)=>await pick(true);
            grid.CellDoubleClick+=async(s,e)=>{if(e.RowIndex>=0&&(e.ColumnIndex==3||e.ColumnIndex==4))await pick(e.ColumnIndex==4);};
            Func<bool,Task> match=async other=>{
                if(working)return;
                try{
                    var keys=rows.Where(r=>r.enabled).Select(r=>r.key).ToArray();
                    if(keys.Length==0){selectionHint();return;}
                    string dir=await choose("选择第"+(other?"二":"一")+"地址的交付父文件夹",Preferences.LastDirectory);
                    if(dir==null)return;
                    lockForm(true);message.Editor.Text="正在匹配交付文件夹…";
                    var hits=await Task.Run(()=>DeliveryFolders.Match(dir,keys));
                    if(dialog.IsDisposed)return;
                    for(int i=0;i<rows.Length;i++){
                        var r=rows[i];if(!r.enabled)continue;string path=hits[r.key];if(other)r.second=path;else r.first=path;
                        grid.Rows[i].Cells[other?4:3].Value=path;
                    }
                    if(mergeMode.Checked)syncMerged(null,!other,other);
                    Preferences.LastDirectory=dir;
                    matchedSecond=other;selectionHint();
                }catch(Exception e){if(!dialog.IsDisposed)message.Editor.Text=e.Message;}
                finally{if(!dialog.IsDisposed)lockForm(false);}
            };
            matchFirst.Click+=async(s,e)=>await match(false);matchSecond.Click+=async(s,e)=>await match(true);
            Action notice=()=>{if(!dialog.IsDisposed){message.Editor.Text=deliveryMessage;refresh();}};
            DeliveryChanged+=notice;
            Action<object> nativeProgress=value=>{if(committing&&!dialog.IsDisposed)message.Editor.Text=Data.Text(value,"message")+"　"+Data.Number(value,"index")+" / "+Data.Number(value,"total");};
            OperationProgress+=nativeProgress;
            start.Click+=async(s,e)=>{
                if(working||submitted||activeDelivery!="")return;
                string job=null;
                var pendingDirs=new List<string>();
                try{
                    CheckContext(project);
                    if(submit==null&&busy)throw new IOException("后台正在处理其他达芬奇任务。");
                    if(selected.Length==0&&!selectTargets())return;
                    grid.EndEdit();lockForm(true);message.Editor.Text="正在核对交付目录…";
                    var chosen=rows.Where(r=>r.enabled).ToArray();bool two=dual.Checked;
                    bool merge=mergeMode.Checked;string[] mKeys=activeMergeKeys();
                    await Task.Run(()=>DeliveryFolders.Validate(chosen,two,root,merge,mKeys));
                    if(dialog.IsDisposed)return;
                    var targets=chosen.SelectMany(r=>two?new[]{r.first,r.second}:new[]{r.first});
                    if(!ConfirmDeliveryIfNeeded(dialog,targets,"确认开始交付")){message.Editor.Text="已取消交付。";return;}
                    CheckContext(project);
                    var names=selected.Select(t=>String.IsNullOrEmpty(t.Output)?t.Name:t.Output).ToArray();
                    var conflicts=await Task.Run(()=>DeliveryNames.Conflicts(chosen,two,merge,mKeys,names));
                    if(dialog.IsDisposed)return;
                    string stage="";
                    if(conflicts.Count>0){
                        string prompt="检测到 "+conflicts.Count+" 个已有文件或目录。是否直接覆盖本次同名文件？\r\n新文件完成后逐个替换，不另存旧版。其他文件保留。取消将不提交本批任务。\r\n"+String.Join("\r\n",conflicts.Keys.OrderBy(x=>x));
                        if(!UI.AskConfirm(dialog,CurrentPalette,"确认覆盖交付文件",prompt,"直接覆盖","取消")){
                            message.Editor.Text="已取消，原文件未修改。";return;
                        }
                        CheckContext(project);
                        stage=".xiaolu-stage-"+Guid.NewGuid().ToString("N");
                        await Task.Run(()=>{
                            foreach(string folder in chosen.Select(r=>DeliveryNames.Output(r,two,stage)).Distinct(StringComparer.OrdinalIgnoreCase)){
                                Directory.CreateDirectory(folder);pendingDirs.Add(folder);
                            }
                        });
                    }
                    CheckContext(project);save();
                    string[] ids=selected.Select(t=>t.Id).ToArray();
                    job=DeliveryReports.NewJob(root,Data.Map("project",project,"projectName",CurrentName,"ids",ids,"dual",two,"merge",merge,"mergeKeys",mKeys,"items",chosen.Select(DeliveryRowData).ToArray(),"stage",stage,"approved",conflicts));
                    var localPrefs=Data.Obj(Preferences.Project(project));localPrefs["lastDeliveryJob"]=latest=job;Preferences.Projects[project]=localPrefs;Preferences.Save();
                    var options=Data.Obj(Data.Map("track",(int)track.Value,"keepBlank",blank.SelectedIndex==1,"drtInFolder",merge&&mKeys.Contains("drt"),"srtInFolder",merge&&mKeys.Contains("srt")));
                    foreach(var r in chosen.Where(r=>!r.Render)){options[r.key]=true;options[r.key+"Dir"]=DeliveryNames.Output(r,two,stage);}
                    var configs=chosen.Where(r=>r.Render).Select(r=>Data.Map("target",DeliveryNames.Output(r,two,stage),"preset",r.preset)).ToArray();
                    var args=Data.Obj(Data.Map("job",job,"options",options,"ids",ids,"configs",configs,"autoStart",true,"tempDir",Path.GetTempPath()));
                    if(quality.Checked&&configs.Length>0){args["qualityRules"]=QualityRules(project);args["audioRoles"]=Data.Get(Preferences.Project(project),"audioRoles");}
                    committing=true;refresh();message.Editor.Text="正在提交本次交付…";
                    Func<Task<object>> execute=()=>submit==null?RunCommand("deliver",args,false):submit("deliver",args);
                    var result=await execute();
                    if(Data.Text(result,"gateStatus")=="warnings"&&ReviewRenderFindings(dialog,result,true)){
                        CheckContext(project);args["acceptedWarnings"]=Data.Text(result,"warningKey");result=await execute();
                    }
                    if(Data.Text(result,"gateStatus")!=""){
                        if(Data.Text(result,"gateStatus")=="blocked")ReviewRenderFindings(dialog,result,false);
                        message.Editor.Text="质检未放行。"+Data.Text(result,"message");return;
                    }
                    if(result==null)throw new IOException(statusLabel.Text);
                    submitted=true;
                    if(submit==null&&Data.Number(result,"added")>0)NotifyRenderQueued(project,configs);
                    committing=false;working=false;
                    await FollowDelivery(job,project,submit);
                }catch(Exception ex){if(!dialog.IsDisposed)message.Editor.Text=ex.Message;}
                finally{
                    if(pendingDirs.Count>0&&(job==null||!File.Exists(Path.Combine(job,"提交标记.txt")))){
                        System.Threading.ThreadPool.QueueUserWorkItem(unused=>{foreach(string folder in pendingDirs){
                            try{Directory.Delete(folder,false);}catch(IOException){}catch(UnauthorizedAccessException){}
                        }});
                    }
                    if(job!=null&&!File.Exists(Path.Combine(job,"提交标记.txt"))&&!File.Exists(Path.Combine(job,DeliveryReports.Receipt)))SettingsFile.Write(Path.Combine(job,DeliveryReports.Done),"未提交交付");
                    if(job!=null&&File.Exists(Path.Combine(job,"提交标记.txt")))submitted=true;
                    committing=false;if(!dialog.IsDisposed)lockForm(false);
                }
            };
            resume.Click+=async(s,e)=>{
                if(activeDelivery!=""){pauseDelivery=true;DeliveryUpdate("当前文件处理完后暂停跟进，达芬奇队列继续渲染。");return;}
                if(working)return;
                try{
                    CheckContext(project);
                    string path=PathPicker.ChooseFile(dialog,"选择要继续的交付计划","交付计划|交付计划.json",DeliveryReports.OwnedJob(latest,root)?latest:root);
                    if(path==null)return;
                    string folder=Path.GetDirectoryName(path);
                    if(Path.GetFileName(path)!=DeliveryReports.Plan||!DeliveryReports.OwnedJob(folder,root))throw new IOException("请选择工具箱本地报告目录内的交付计划。");
                    await FollowDelivery(folder,project,submit);
                }catch(Exception ex){if(!dialog.IsDisposed)message.Editor.Text=ex.Message;}
            };
            dialog.FormClosing+=(s,e)=>{if(committing){e.Cancel=true;return;}try{save();}catch(Exception error){message.Editor.Text=error.Message;}};
            dialog.FormClosed+=(s,e)=>{DeliveryChanged-=notice;OperationProgress-=nativeProgress;};
            StyleDialog(dialog);refresh();selectionHint();if(activeDelivery!="")notice();return dialog;
        }
    }
}
