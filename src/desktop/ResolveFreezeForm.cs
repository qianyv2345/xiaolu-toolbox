using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        sealed class FreezeOption {
            internal readonly string Value,Label,RawName;
            internal FreezeOption(string value,string label,string rawName=null){Value=value;Label=label;RawName=rawName??label;}
            public override string ToString(){return Label;}
        }
        void OpenFreezeFrame(){
            if(busy||jianyingRunning){SetStatus("请等待当前任务结束。");return;}
            editingFreezeKey=true;if(freezeHotkey!=null)freezeHotkey.Clear();if(importHotkey!=null)importHotkey.Clear();
#if RECORDING
            captureEditingHotkeys=true;UnregisterCaptureKeys();
#endif
            try{using(var form=CreateFreezeFrameDialog())form.ShowDialog(this);}finally{editingFreezeKey=false;if(freezeHotkey!=null)freezeHotkey.Set((Keys)Preferences.FreezeShortcut);if(importHotkey!=null)importHotkey.Set((Keys)Preferences.ImportShortcut);
#if RECORDING
                captureEditingHotkeys=false;RegisterCaptureKeys();
#endif
            }
        }
        internal Form CreateFreezeFrameDialog(){
            string projectId=CurrentId;
            var config=FreezeTemplateConfig.FromProject(Preferences,projectId);
            var form=UI.Dialog(this,"达芬奇 · 当前帧接片尾",1060,760);
            form.MinimumSize=new Size(920,680);

            var root=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Padding=new Padding(18,14,18,14),Margin=Padding.Empty};
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            root.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute,48));
            form.Controls.Add(root);

            var body=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=Padding.Empty,Padding=Padding.Empty};
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,446));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            body.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            root.Controls.Add(body,0,0);

            var left=new Panel{Dock=DockStyle.Fill,AutoScroll=true,Padding=new Padding(0,0,12,0),Margin=Padding.Empty};
            body.Controls.Add(left,0,0);

            var leftStack=new TableLayoutPanel{Dock=DockStyle.Top,AutoSize=true,ColumnCount=1,Margin=Padding.Empty,Padding=Padding.Empty};
            leftStack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            left.Controls.Add(leftStack);

            Func<string,Label> section=title=>new Label{Text=title,AutoSize=false,Dock=DockStyle.Fill,Height=26,Font=new Font(form.Font.FontFamily,11.5f,FontStyle.Bold),TextAlign=ContentAlignment.BottomLeft,Margin=new Padding(0,6,0,2),UseMnemonic=false};
            Action<Control,int> addLeft=(control,height)=>{
                int row=leftStack.RowCount;leftStack.RowCount=row+1;
                leftStack.RowStyles.Add(new RowStyle(SizeType.Absolute,height));
                leftStack.Controls.Add(control,0,row);
            };

            // Section 1: 基础定帧
            var projectLabel=new Label{Text="项目："+(CurrentName==""?"未连接达芬奇":CurrentName),AutoSize=false,Dock=DockStyle.Fill,Height=26,Font=new Font(form.Font.FontFamily,9.5f),TextAlign=ContentAlignment.BottomRight,AutoEllipsis=true,UseMnemonic=false};
            var headerRow=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=Padding.Empty,Padding=Padding.Empty};
            headerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,100));headerRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            headerRow.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            headerRow.Controls.Add(section("基础定帧"),0,0);headerRow.Controls.Add(projectLabel,1,0);
            addLeft(headerRow,28);

            var durationMode=UI.Combo(200,"自动匹配片尾模板","使用手动时长");durationMode.Name="FreezeDurationMode";
            durationMode.SelectedIndex=config.DurationMode=="manual"?1:0;
            var durationHint=new Label{Text="开启模板后自动匹配",AutoSize=false,Dock=DockStyle.Fill,Height=32,Font=new Font(form.Font.FontFamily,9f),TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true,UseMnemonic=false};
            addLeft(UI.FlexRow(new Control[]{UI.Label("定格时长",88),durationMode,durationHint},0,0,1),44);

            var seconds=UI.Number(2,0,3600,104);seconds.DecimalPlaces=2;seconds.Minimum=.1m;seconds.Increment=.1m;seconds.Value=FreezeSeconds(Preferences.Project(projectId));seconds.Name="FreezeSeconds";
            var manualHint=new Label{Text="秒（模板关闭或手动模式生效）",AutoSize=false,Dock=DockStyle.Fill,Height=32,Font=new Font(form.Font.FontFamily,9f),TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true,UseMnemonic=false};
            addLeft(UI.FlexRow(new Control[]{UI.Label("本项目时长",88),seconds,manualHint},0,0,1),44);

            Keys trigger=(Keys)Preferences.FreezeShortcut;
            var keyBox=new ImportKeyBox{Width=150,Text=ImportHotkey.Describe(trigger),Margin=new Padding(0,5,8,0)};keyBox.Name="FreezeTrigger";
            keyBox.Captured=value=>{trigger=value;keyBox.Text=ImportHotkey.Describe(value);};
            var suggest=UI.Button("建议Ctrl+Alt+F",(s,e)=>{trigger=Keys.Control|Keys.Alt|Keys.F;keyBox.Text=ImportHotkey.Describe(trigger);},126);
            var clear=UI.Button("不设置",(s,e)=>{trigger=Keys.None;keyBox.Text="未设置";},66);
            addLeft(UI.FlexRow(new Control[]{UI.Label("一键触发",88),keyBox,suggest,clear},0,1,0,0),44);

            // Section 2: 片尾模板
            addLeft(section("片尾模板"),30);
            var templateEnabled=new SoftCheckBox{Text="启用自动套用片尾模板",Checked=config.Enabled,Dock=DockStyle.Fill,Name="FreezeTemplateEnabled"};
            addLeft(templateEnabled,32);

            var templateTimeline=UI.Combo(210);templateTimeline.Name="FreezeTemplateTimeline";
            var readTemplate=UI.Button("读取模板",null,96);readTemplate.Name="FreezeReadTemplate";
            addLeft(UI.FlexRow(new Control[]{UI.Label("模板时间线",88),templateTimeline,readTemplate},0,1,0),44);

            var templateAnchor=UI.Combo(210);templateAnchor.Name="FreezeTemplateAnchor";
            templateAnchor.Items.Add(new FreezeOption("auto","自动（首个视频起点）"));
            templateAnchor.SelectedIndex=0;
            addLeft(UI.FlexRow(new Control[]{UI.Label("参考基准点",88),templateAnchor},0,1),44);

            var videoTrack=UI.Number(config.VideoTrack,1,32,74);videoTrack.Name="FreezeVideoTrack";
            var templateSummary=new Label{Text="未读取模板，请选择后点“读取模板”",AutoSize=false,Dock=DockStyle.Fill,Height=32,Font=new Font(form.Font.FontFamily,9f),TextAlign=ContentAlignment.MiddleLeft,AutoEllipsis=true,UseMnemonic=false};
            addLeft(UI.FlexRow(new Control[]{UI.Label("冻结轨 V",88),videoTrack,templateSummary},0,0,1),44);

            // Section 3: 片尾音效
            addLeft(section("片尾音效"),30);
            var audioMode=UI.Combo(210);audioMode.Name="FreezeAudioMode";
            audioMode.Items.Add(new FreezeOption("auto","自动专用音轨（END_SFX）"));
            audioMode.Items.Add(new FreezeOption("first_free","顺位识别空闲音轨（从 A1 起）"));
            audioMode.Items.Add(new FreezeOption("index","指定音轨编号"));
            audioMode.Items.Add(new FreezeOption("name","按轨道名称匹配"));
            audioMode.SelectedIndex=config.AudioMode=="first_free"?1:config.AudioMode=="index"?2:config.AudioMode=="name"?3:0;
            Func<string> selectedAudioMode=()=>{var opt=audioMode.SelectedItem as FreezeOption;return opt!=null?opt.Value:FreezeTemplateConfig.DefaultAudioMode;};
            var refreshTracks=UI.Button("刷新音轨",null,96);refreshTracks.Name="FreezeRefreshTracks";
            addLeft(UI.FlexRow(new Control[]{UI.Label("音效轨模式",88),audioMode,refreshTracks},0,1,0),44);

            var audioTrackIndex=UI.Combo(210);audioTrackIndex.Name="FreezeAudioTrackIndex";
            var audioTrackName=UI.Text(210);audioTrackName.Name="FreezeAudioTrackName";audioTrackName.Text=config.AudioTrackName;
            var audioTargetHost=new Panel{Dock=DockStyle.Fill,Margin=Padding.Empty,Padding=Padding.Empty};
            var wrappedAudioIndex=UI.Wrap(audioTrackIndex);wrappedAudioIndex.Dock=DockStyle.Fill;wrappedAudioIndex.Margin=Padding.Empty;
            var wrappedAudioName=UI.Wrap(audioTrackName);wrappedAudioName.Dock=DockStyle.Fill;wrappedAudioName.Margin=Padding.Empty;
            audioTargetHost.Controls.Add(wrappedAudioIndex);audioTargetHost.Controls.Add(wrappedAudioName);
            var audioTargetLabel=UI.Label("专用轨名称",88);
            addLeft(UI.FlexRow(new Control[]{audioTargetLabel,audioTargetHost},0,1),44);
            var shift=UI.Number(config.AudioShiftFrames,-9999,9999,86);shift.Name="FreezeAudioShift";
            addLeft(UI.FlexRow(new Control[]{UI.Label("音效微调",88),shift,UI.Label("帧，相对模板，负数提前",180)},0,0,1),44);

            var audioAllowCreate=new SoftCheckBox{Text="轨道不存在或占用时允许自动补建专用音轨",Checked=config.AudioAllowCreate,Dock=DockStyle.Fill,Name="FreezeAudioAllowCreate"};
            addLeft(audioAllowCreate,30);
            var saveDefaults=new SoftCheckBox{Text="保存时同步设为新项目全局默认配置",Checked=false,Dock=DockStyle.Fill,Name="FreezeSaveGlobalDefaults"};
            addLeft(saveDefaults,30);

            // Right column: shortcuts + preview/status details
            var right=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=3,Margin=Padding.Empty,Padding=new Padding(6,0,0,0)};
            right.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            right.RowStyles.Add(new RowStyle(SizeType.Absolute,46));
            right.RowStyles.Add(new RowStyle(SizeType.Absolute,214));
            right.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            body.Controls.Add(right,1,0);

            var read=UI.Button("读取快捷键",null,126);
            var select=UI.Button("配置目录",null,104);
            var preview=UI.Button("读取当前帧并预览",null,154);
            right.Controls.Add(UI.WrapRow(46,read,select,preview),0,0);

            var grid=UI.Grid();UI.Column(grid,"action","达芬奇操作",190);UI.Column(grid,"binding","当前绑定",170);
            right.Controls.Add(grid,0,1);

            var details=new RoundedTextArea();details.Editor.ReadOnly=true;details.Editor.Name="FreezeDetails";details.Editor.Text="";
            right.Controls.Add(details,0,2);

            // Bottom action bar
            var save=UI.Button("保存设置",null,112);
            var apply=UI.Button("立即执行",null,140,true);apply.Enabled=false;
            var stop=UI.Button("停止",null,86);stop.Enabled=false;
            var review=UI.Button("已核对，解除暂停",null,164);review.Enabled=Data.Bool(Preferences.Project(projectId),"freezePending");
            var close=UI.Button("关闭",(s,e)=>form.Close(),86);
            root.Controls.Add(UI.WrapRow(48,save,apply,stop,review,close),0,1);

            string directory=FreezeConfigPath,session=null;
            ResolveShortcuts keys=null;object plan=null;CancellationTokenSource cancellation=null;
            bool working=false,attempted=false,suppressEvents=false;

            Action<object[]> populateTimelines=liveTimelines=>{
                suppressEvents=true;
                try{
                    string selectedId=templateTimeline.SelectedItem is FreezeOption?((FreezeOption)templateTimeline.SelectedItem).Value:config.TimelineId;
                    templateTimeline.Items.Clear();
                    var source=liveTimelines!=null
                        ?liveTimelines.Select(x=>new FreezeOption(Data.Text(x,"id"),Data.Text(x,"name")+" ("+Data.Text(x,"fps")+"fps)",Data.Text(x,"name"))).ToList()
                        :Timelines.Select(t=>new FreezeOption(t.Id,t.Name,t.Name)).ToList();
                    foreach(var opt in source)templateTimeline.Items.Add(opt);
                    int match=-1;
                    for(int i=0;i<templateTimeline.Items.Count;i++){
                        var opt=(FreezeOption)templateTimeline.Items[i];
                        if(!String.IsNullOrEmpty(selectedId)&&String.Equals(opt.Value.Replace("unique:",""),selectedId.Replace("unique:",""),StringComparison.OrdinalIgnoreCase)){match=i;break;}
                    }
                    if(match<0&&!String.IsNullOrEmpty(config.TimelineName)){
                        for(int i=0;i<templateTimeline.Items.Count;i++){
                            if(((FreezeOption)templateTimeline.Items[i]).Label.StartsWith(config.TimelineName,StringComparison.Ordinal)){match=i;break;}
                        }
                    }
                    if(match<0&&!String.IsNullOrEmpty(selectedId)){
                        templateTimeline.Items.Add(new FreezeOption(selectedId,(String.IsNullOrEmpty(config.TimelineName)?selectedId:config.TimelineName)+"（未在当前列表找到）"));
                        match=templateTimeline.Items.Count-1;
                    }
                    if(match>=0)templateTimeline.SelectedIndex=match;
                    else if(templateTimeline.Items.Count>0)templateTimeline.SelectedIndex=0;
                }finally{suppressEvents=false;}
            };
            Action<object[]> populateAudioTracks=liveTracks=>{
                suppressEvents=true;
                try{
                    int targetIndex=audioTrackIndex.SelectedItem is FreezeOption?Int32.Parse(((FreezeOption)audioTrackIndex.SelectedItem).Value):config.AudioTrackIndex;
                    audioTrackIndex.Items.Clear();
                    if(liveTracks!=null&&liveTracks.Length>0){
                        foreach(var tr in liveTracks)audioTrackIndex.Items.Add(new FreezeOption(Data.Text(tr,"index"),Data.Text(tr,"label")));
                    }else{
                        for(int i=1;i<=17;i++)audioTrackIndex.Items.Add(new FreezeOption(i.ToString(),"A"+i));
                    }
                    int match=-1;
                    for(int i=0;i<audioTrackIndex.Items.Count;i++){
                        if(((FreezeOption)audioTrackIndex.Items[i]).Value==targetIndex.ToString()){match=i;break;}
                    }
                    if(match<0){
                        audioTrackIndex.Items.Add(new FreezeOption(targetIndex.ToString(),"A"+targetIndex+"（执行时补建）"));
                        match=audioTrackIndex.Items.Count-1;
                    }
                    audioTrackIndex.SelectedIndex=match;
                }finally{suppressEvents=false;}
            };

            Func<FreezeTemplateConfig> readConfig=()=>{
                int aIdx=config.AudioTrackIndex;
                if(audioTrackIndex.SelectedItem is FreezeOption)Int32.TryParse(((FreezeOption)audioTrackIndex.SelectedItem).Value,out aIdx);
                var tplOpt=templateTimeline.SelectedItem as FreezeOption;
                var anchorOpt=templateAnchor.SelectedItem as FreezeOption;
                return new FreezeTemplateConfig{
                    Enabled=templateEnabled.Checked,
                    TimelineId=tplOpt!=null?tplOpt.Value:"",
                    TimelineName=tplOpt!=null?tplOpt.RawName:"",
                    AnchorKey=anchorOpt!=null?anchorOpt.Value:"auto",
                    VideoTrack=(int)videoTrack.Value,
                    AudioMode=selectedAudioMode(),
                    AudioTrackIndex=Math.Max(1,aIdx),
                    AudioTrackName=audioTrackName.Text.Trim(),
                    AudioRoles=config.AudioRoles,
                    AudioShiftFrames=(int)shift.Value,
                    AudioAllowCreate=audioAllowCreate.Checked,
                    DurationMode=durationMode.SelectedIndex==1?"manual":"template"
                };
            };

            Action syncUiState=()=>{
                bool tplOn=templateEnabled.Checked;
                durationMode.Enabled=!working&&tplOn;
                seconds.Enabled=!working&&(!tplOn||durationMode.SelectedIndex==1);
                templateTimeline.Enabled=!working&&tplOn;
                readTemplate.Enabled=!working&&tplOn;
                templateAnchor.Enabled=!working&&tplOn;
                videoTrack.Enabled=!working&&tplOn;
                audioMode.Enabled=!working&&tplOn;
                shift.Enabled=!working&&tplOn;
                refreshTracks.Enabled=!working&&tplOn;
                audioAllowCreate.Enabled=!working&&tplOn;
                string am=selectedAudioMode();
                bool indexMode=am=="index";
                wrappedAudioIndex.Visible=indexMode;
                wrappedAudioName.Visible=!indexMode;
                audioTrackIndex.Enabled=!working&&tplOn&&indexMode;
                audioTrackName.Enabled=!working&&tplOn&&!indexMode&&(am!="first_free"||audioAllowCreate.Checked);
                audioTargetLabel.Text=am=="auto"?"专用轨名称":am=="first_free"?"兜底新建名":am=="index"?"指定音轨":"匹配轨名称";
            };

            Action invalidate=()=>{if(suppressEvents)return;plan=null;apply.Enabled=false;};
            populateTimelines(null);
            populateAudioTracks(null);
            if(!String.IsNullOrEmpty(config.AnchorKey)&&config.AnchorKey!="auto"){
                templateAnchor.Items.Add(new FreezeOption(config.AnchorKey,"已保存参考点（"+config.AnchorKey+"）"));
                templateAnchor.SelectedIndex=1;
            }
            syncUiState();

            var inputs=new Control[]{keyBox,clear,suggest,save,read,select,preview,templateEnabled,saveDefaults};
            Action<bool> enable=value=>{working=!value;foreach(var control in inputs)control.Enabled=value;syncUiState();};

            seconds.ValueChanged+=(s,e)=>invalidate();
            shift.ValueChanged+=(s,e)=>invalidate();
            durationMode.SelectedIndexChanged+=(s,e)=>{invalidate();syncUiState();};
            templateEnabled.CheckedChanged+=(s,e)=>{invalidate();syncUiState();};
            templateTimeline.SelectedIndexChanged+=(s,e)=>invalidate();
            templateAnchor.SelectedIndexChanged+=(s,e)=>invalidate();
            videoTrack.ValueChanged+=(s,e)=>invalidate();
            audioMode.SelectedIndexChanged+=(s,e)=>{
                if(!suppressEvents){
                    string am=selectedAudioMode();
                    if((am=="auto"||am=="first_free")&&String.IsNullOrWhiteSpace(audioTrackName.Text))audioTrackName.Text="END_SFX";
                    invalidate();syncUiState();
                }
            };
            audioTrackIndex.SelectedIndexChanged+=(s,e)=>invalidate();
            audioTrackName.TextChanged+=(s,e)=>invalidate();
            audioAllowCreate.CheckedChanged+=(s,e)=>{invalidate();syncUiState();};

            bool readingKeys=false;
            Func<Task> load=async()=>{
                plan=null;apply.Enabled=false;
                readingKeys=true;enable(false);
                details.Editor.Text="正在读取达芬奇快捷键配置…";
                try{
                    string source=directory;
                    var loaded=await Task.Run(()=>ResolveShortcuts.Read(source));
                    if(form.IsDisposed)return;
                    keys=loaded;
                    grid.Rows.Clear();
                    for(int i=0;i<ResolveShortcuts.Actions.Length;i++)grid.Rows.Add(ResolveShortcuts.Labels[i],keys.Describe(ResolveShortcuts.Actions[i]));
                    for(int i=0;i<ResolveShortcuts.TemplateActions.Length;i++)grid.Rows.Add(ResolveShortcuts.TemplateLabels[i],keys.Describe(ResolveShortcuts.TemplateActions[i]));
                    foreach(var action in ResolveShortcuts.Actions)keys.Need(action);
                    details.Editor.Text="当前方案："+keys.Name+(keys.HasBinding("editSelectAll")?"":"（提示：未绑定全选 editSelectAll，套用模板前请在达芬奇绑定）");
                }catch(Exception error){if(!form.IsDisposed){keys=null;details.Editor.Text=error.Message;}}
                finally{readingKeys=false;if(!form.IsDisposed)enable(true);}
            };
            read.Click+=async(s,e)=>await load();
            select.Click+=async(s,e)=>{try{string path=await PathPicker.ChooseFolderAsync(form,"选择达芬奇 Preferences 配置目录",directory);if(path!=null){directory=path;await load();}}catch(Exception error){if(!form.IsDisposed)details.Editor.Text=error.Message;}};

            Func<System.Threading.Tasks.Task> refreshCatalog=async()=>{
                var cat=await Backend.Call("freeze_template_catalog",projectId);
                populateTimelines(Data.Items(Data.Get(cat,"timelines")));
                populateAudioTracks(Data.Items(Data.Get(cat,"audioTracks")));
            };

            refreshTracks.Click+=async(s,e)=>{
                if(working||busy||attempted)return;
                try{
                    CheckContext(projectId);enable(false);busy=true;
                    details.Editor.Text="正在读取当前项目的模板列表与音轨列表…";
                    await refreshCatalog();
                    details.Editor.Text="已刷新当前时间线音轨与项目时间线列表。";
                }catch(Exception error){details.Editor.Text=error.Message;}
                finally{busy=false;enable(true);}
            };

            readTemplate.Click+=async(s,e)=>{
                if(working||busy||attempted)return;
                try{
                    CheckContext(projectId);enable(false);busy=true;
                    details.Editor.Text="正在只读解析片尾模板时间线，请稍候…";
                    await refreshCatalog();
                    var curCfg=readConfig();
                    if(String.IsNullOrEmpty(curCfg.TimelineId))throw new InvalidOperationException("请先在下拉框中选择一条片尾模板时间线。");
                    var info=await Backend.Call("freeze_template_inspect",projectId,Data.Map("timelineId",curCfg.TimelineId,"anchorKey",curCfg.AnchorKey));
                    suppressEvents=true;
                    try{
                        string wantedAnchor=Data.Text(info,"anchorKey");
                        templateAnchor.Items.Clear();
                        templateAnchor.Items.Add(new FreezeOption("auto","自动（首个视频起点）"));
                        foreach(var item in Data.Items(Data.Get(info,"items"))){
                            string k=Data.Text(item,"key");
                            string kind=Data.Text(item,"kind")=="video"?"V":"A";
                            templateAnchor.Items.Add(new FreezeOption(k,kind+Data.Text(item,"track")+" · "+Data.Text(item,"name")));
                        }
                        int idx=0;
                        for(int i=0;i<templateAnchor.Items.Count;i++){
                            if(((FreezeOption)templateAnchor.Items[i]).Value==wantedAnchor){idx=i;break;}
                        }
                        templateAnchor.SelectedIndex=idx;
                    }finally{suppressEvents=false;}
                    templateSummary.Text="模板 "+Data.Text(info,"videoDurationFrames")+" 帧 · 音效提前 "+Data.Text(info,"audioLeadFrames")+" 帧";
                    details.Editor.Text=FreezeTemplateConfig.FormatTemplateSummary(info);
                }catch(Exception error){details.Editor.Text=error.Message;}
                finally{busy=false;enable(true);}
            };

            save.Click+=(s,e)=>{
                try{
                    var curCfg=readConfig();
                    SaveFreezeConfiguration(projectId,seconds.Value,trigger,directory,curCfg,saveDefaults.Checked);
                    details.Editor.Text="已保存当前项目设置："+seconds.Value+" 秒；触发键："+ImportHotkey.Describe(trigger)+"。\r\n模板套用："+(curCfg.Enabled?"已开启（"+(String.IsNullOrEmpty(curCfg.TimelineName)?"未选模板":curCfg.TimelineName)+"）":"未开启")+(saveDefaults.Checked?"\r\n已同步更新全局默认配置。":"");
                }catch(Exception error){details.Editor.Text=error.Message;}
            };

            review.Click+=(s,e)=>{
                try{
                    CheckContext(projectId);FreezePending(projectId,false);review.Enabled=false;attempted=false;plan=null;apply.Enabled=false;enable(true);
                    details.Editor.Text="暂停已解除。请重新选中源视频并定位播放头，再按触发键或重新预览。";
                }catch(Exception error){details.Editor.Text=error.Message;}
            };

            preview.Click+=async(s,e)=>{
                if(working||busy||attempted)return;
                bool acquired=false;
                try{
                    CheckContext(projectId);if(keys==null)await load();if(form.IsDisposed||keys==null)return;CheckContext(projectId);keys.CheckUnchanged();
                    var curCfg=readConfig();
                    if(curCfg.Enabled)keys.Need("editSelectAll");
                    if(busy)throw new InvalidOperationException("后台正在处理其他任务，请稍候再试。");
                    enable(false);acquired=busy=true;apply.Enabled=false;
                    string freezeRoot=Path.Combine(Settings.Folder,"resolve-freeze");
                    session=Path.Combine(freezeRoot,DateTime.Now.ToString("yyyyMMdd-HHmmss")+"-"+Guid.NewGuid().ToString("N").Substring(0,8));Directory.CreateDirectory(session);
                    PruneOldFreezeSessions(freezeRoot,session);
                    details.Editor.Text="正在只读读取当前时间线、播放头、模板及轨道状态，请稍候…";
                    await refreshCatalog();
                    var args=Data.Map("path",Path.Combine(session,"核对.otio"),"seconds",seconds.Value);
                    if(curCfg.Enabled)((Dictionary<string,object>)args)["template"]=curCfg.ToBackendMap();
                    plan=await Backend.Call("freeze_preview",projectId,args);
                    if(curCfg.Enabled){
                        templateSummary.Text="模板 "+Data.Text(plan,"templateDurationFrames")+" 帧 · 音效提前 "+Data.Text(plan,"templateAudioLeadFrames")+" 帧";
                    }
                    details.Editor.Text=FreezeTemplateConfig.FormatPreview(plan,CurrentName);
                    apply.Enabled=!Data.Bool(Preferences.Project(projectId),"freezePending");
                }catch(Exception error){if(!form.IsDisposed){plan=null;details.Editor.Text=error.Message;}}
                finally{if(acquired)busy=false;if(!form.IsDisposed)enable(true);}
            };

            stop.Click+=(s,e)=>{if(cancellation!=null)cancellation.Cancel();};
            apply.Click+=async(s,e)=>{
                if(working||busy||attempted||plan==null)return;
                ResolveFreezeWorkflow flow=null;
                Xiaolu.Jianying.LocalOcr prepared=null;
                try{
                    CheckContext(projectId);keys.CheckUnchanged();
                    if(Data.Bool(Preferences.Project(projectId),"freezePending"))throw new InvalidOperationException("请先核对上次片尾结果并解除暂停。");
                    attempted=true;enable(false);busy=true;apply.Enabled=false;review.Enabled=false;close.Enabled=false;stop.Enabled=true;cancellation=new CancellationTokenSource();
                    string token=Data.Text(plan,"token");
                    string mode=Data.Text(plan,"mode");
                    bool hasAudio=Data.Number(plan,"targetAudioTrack",0)>0;
                    flow=new ResolveFreezeWorkflow(keys,stage=>Backend.Call("freeze_step",projectId,Data.Map("token",token,"step",stage)),message=>{details.Editor.Text=message;SetStatus(message);},session,cancellation.Token,Data.Text(plan,"durationTimecode"),true,()=>FreezePending(projectId,true),mode,hasAudio);
                    prepared=TakeFreezeOcr(session);
                    await flow.Run(prepared);
                    KeepFreezeOcr(prepared);prepared=null;
                    FreezePending(projectId,false);attempted=false;plan=null;
                }catch(Exception error){
                    string message=error.Message;
                    if(flow!=null&&!flow.NeedsReview){message+=ClearFreezePendingAfterFailure(projectId);attempted=false;plan=null;}
                    details.Editor.Text=message;SetStatus(message);
                }finally{
                    if(prepared!=null)prepared.Dispose();
                    working=false;busy=false;close.Enabled=true;stop.Enabled=false;
                    if(!attempted)enable(true);
                    review.Enabled=Data.Bool(Preferences.Project(projectId),"freezePending");
                    if(cancellation!=null)cancellation.Dispose();
                }
                await RefreshCatalog(false);
            };
            form.FormClosing+=(s,e)=>{if(working&&!readingKeys){e.Cancel=true;if(cancellation!=null)cancellation.Cancel();}};
            StyleDialog(form);
            return form;
        }
        static void PruneOldFreezeSessions(string freezeRoot,string currentSession){
            try{
                if(!Directory.Exists(freezeRoot))return;
                var dirs=new DirectoryInfo(freezeRoot).GetDirectories().OrderByDescending(d=>d.CreationTimeUtc).ToArray();
                DateTime cutoff=DateTime.UtcNow.AddDays(-7);
                for(int i=0;i<dirs.Length;i++){
                    var dir=dirs[i];
                    if(String.Equals(dir.FullName,currentSession,StringComparison.OrdinalIgnoreCase))continue;
                    if(i>=20||dir.LastWriteTimeUtc<cutoff){try{dir.Delete(true);}catch{}}
                }
            }catch{}
        }
    }
}
