using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        static readonly string[][] QualitySwitches={
            new[]{"names","集数命名与重复"},new[]{"subtitle","字幕轨存在"},new[]{"gaps","全轨画面空隙"},
            new[]{"overlaps","视频同轨重叠（仅手动）"},new[]{"subtitleTiming","字幕时长与重叠"},new[]{"dialogue","对白轨角色"}
        };
        static readonly string[][] QualityFields={
            new[]{"width","画面宽度"},new[]{"height","画面高度"},new[]{"fps","帧率"},
            new[]{"startTC","起始时间码"},new[]{"videoTracks","视频轨数"},new[]{"audioTracks","音频轨数"}
        };
        Dictionary<string,object> QualityRules(string projectId){
            var saved=Data.Obj(Data.Get(Preferences.Project(projectId),"qualityRules"));
            var rules=new Dictionary<string,object>(saved);
            foreach(var field in QualitySwitches)if(!rules.ContainsKey(field[0]))rules[field[0]]=field[0]!="dialogue"&&field[0]!="overlaps";
            return rules;
        }
        bool EditQualityRules(Form owner,string projectId,Dictionary<string,object> rules,Func<string,object,Task<object>> call){
            using(var form=UI.Dialog(owner,"项目质检规则",740,620)){
                form.MinimumSize=new Size(700,560);
                var layout=UI.Stack(form,46,46,48,48,46,46,46,0,48);
                var checks=QualitySwitches.Select(f=>new SoftCheckBox{Text=f[1],Checked=Data.Bool(rules,f[0]),AutoSize=true}).ToArray();
                layout.Controls.Add(UI.WrapRow(46,checks.Take(3).Cast<Control>().ToArray()),0,0);
                layout.Controls.Add(UI.WrapRow(46,checks.Skip(3).Cast<Control>().ToArray()),0,1);
                var sources=new SoftCheckBox{Text="音视频源文件",Checked=Data.Bool(rules,"sourceFiles"),AutoSize=true};
                var handles=new SoftCheckBox{Text="各视频轨直切余帧",Checked=Data.Bool(rules,"handles"),AutoSize=true};
                var tail=UI.Number(rules.ContainsKey("tailHandleFrames")?Math.Max(0,Math.Min(999,Data.Number(rules,"tailHandleFrames"))):3,0,999,70);
                var head=UI.Number(rules.ContainsKey("headHandleFrames")?Math.Max(0,Math.Min(999,Data.Number(rules,"headHandleFrames"))):3,0,999,70);
                handles.CheckedChanged+=(s,e)=>tail.Enabled=head.Enabled=handles.Checked;tail.Enabled=head.Enabled=handles.Checked;
                layout.Controls.Add(UI.Row(sources,handles,UI.Label("前片尾部",76),tail,UI.Label("后片头部",76),head,UI.Label("帧",28)),0,2);
                var sample=UI.Button("读取当前时间线规格",null,166);sample.Name="QualitySample";
                layout.Controls.Add(UI.FlexRow(new Control[]{UI.Label("空隙按全部视频轨的片段占位合并计算。交付规格可留空。",400),sample},100,0),0,3);
                var fields=QualityFields.Select(f=>{var box=UI.Text(120);box.Text=Data.Text(rules,f[0]);return box;}).ToArray();
                for(int i=0;i<3;i++)layout.Controls.Add(UI.FlexRow(new Control[]{
                    UI.Label(QualityFields[2*i][1],90),fields[2*i],UI.Label(QualityFields[2*i+1][1],96),fields[2*i+1]},0,50,0,50),0,i+4);
                var feedback=UI.Label("",520);feedback.Dock=DockStyle.Fill;layout.Controls.Add(feedback,0,7);
                var save=UI.Button("保存规则",(s,e)=>{
                    try{
                        CheckContext(projectId);
                        var next=new Dictionary<string,object>(rules);
                        for(int i=0;i<checks.Length;i++)next[QualitySwitches[i][0]]=checks[i].Checked;
                        next["handles"]=handles.Checked;next["tailHandleFrames"]=(int)tail.Value;next["headHandleFrames"]=(int)head.Value;
                        next["sourceFiles"]=sources.Checked;
                        for(int i=0;i<fields.Length;i++){
                            string key=QualityFields[i][0],value=fields[i].Text.Trim();
                            next.Remove(key);if(value.Length==0)continue;
                            if(key=="startTC"){
                                if(!Regex.IsMatch(value,@"^\d{2}:[0-5]\d:[0-5]\d[:;]\d{2}$"))throw new FormatException("起始时间码请使用 01:00:00:00 或 01:00:00;00。");
                                next[key]=value;
                            }else if(key=="fps"){
                                decimal fps;if(!Decimal.TryParse(value,NumberStyles.AllowDecimalPoint,CultureInfo.InvariantCulture,out fps)||fps<1||fps>=1000)throw new FormatException("帧率须为 1 至 999 之间的数值，例如 23.976。");
                                next[key]=value;
                            }else{
                                int n;if(!Int32.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out n)||n<0||((key=="width"||key=="height")&&n==0))throw new FormatException(QualityFields[i][1]+" 需要有效的整数。");
                                next[key]=n;
                            }
                        }
                        if(!handles.Checked&&!sources.Checked&&!QualitySwitches.Any(f=>Data.Bool(next,f[0]))&&!QualityFields.Any(f=>next.ContainsKey(f[0])))throw new InvalidOperationException("请启用至少一项检查。");
                        var p=Data.Obj(Preferences.Project(projectId));p["qualityRules"]=next;Preferences.Projects[projectId]=p;Preferences.Save();
                        form.DialogResult=DialogResult.OK;
                    }catch(Exception ex){feedback.Text=ex.Message;}
                },120,true);
                sample.Click+=async(s,e)=>{
                    try{
                        CheckContext(projectId);sample.Enabled=save.Enabled=false;
                        var result=await call("timeline_qc_profile",Data.Map());CheckContext(projectId);
                        if(result==null)throw new InvalidOperationException(statusLabel.Text);
                        var profile=Data.Get(result,"profile");
                        for(int i=0;i<fields.Length;i++)fields[i].Text=Data.Text(profile,QualityFields[i][0]);
                        feedback.Text="已载入「"+Data.Text(result,"name")+"」的规格，核对后可保存。";
                    }catch(Exception ex){feedback.Text=ex.Message;}finally{sample.Enabled=save.Enabled=true;}
                };
                form.FormClosing+=(s,e)=>{if(!sample.Enabled)e.Cancel=true;};
                layout.Controls.Add(UI.Row(save,UI.Button("取消",(s,e)=>form.Close(),90)),0,8);
                StyleDialog(form);return form.ShowDialog(owner)==DialogResult.OK;
            }
        }
        void OpenTimelineQuality(){
            if(CurrentId==""){SetStatus("请先连接达芬奇并打开项目。");return;}
            using(var form=CreateTimelineQualityDialog())form.ShowDialog(this);
        }
        internal Form CreateTimelineQualityDialog(Func<string,object,Task<object>> submit=null,object previous=null,Func<string> reportFile=null){
            string project=CurrentId,projectName=CurrentName;
            string[] ids=previous==null?Timelines.Where(t=>t.Checked).Select(t=>t.Id).ToArray():Data.Items(Data.Get(previous,"ids")).OfType<string>().ToArray();
            var rules=previous==null?QualityRules(project):Data.Obj(Data.Get(previous,"rules"));
            var form=UI.Dialog(this,"时间线质检",1100,710);form.MinimumSize=new Size(840,520);
            var layout=UI.Stack(form,50,50,0,50,50);
            var scope=UI.Combo(155,"当前时间线",(previous==null?"已勾选":"记录中的时间线")+"（"+ids.Length+"）","全项目");scope.SelectedIndex=ids.Length>0?1:0;
            var run=UI.Button("开始检查",null,112,true);run.Name="QualityRun";
            var configure=UI.Button("检查规则",null,104);
            layout.Controls.Add(UI.FlexRow(new Control[]{UI.Label("时间线范围",88),scope,configure,run}),0,0);
            var levels=UI.Combo(112,"全部等级","错误","警告","未核实");
            var kinds=UI.Combo(150,"全部类型");var filter=UI.Text(90);
            layout.Controls.Add(UI.FlexRow(new Control[]{UI.Label("严重程度",80),levels,UI.Label("类型",45),kinds,UI.Label("集数",42),filter},0,0,0,0,0,100),0,1);
            var grid=UI.Grid();grid.Name="QualityResults";grid.MultiSelect=false;
            foreach(var col in new[]{new[]{"ep","集数","45"},new[]{"tl","时间线","85"},new[]{"frame","绝对帧","78"},new[]{"track","轨道","49"},new[]{"level","等级","57"},new[]{"kind","类型","85"},new[]{"description","问题","165"},new[]{"advice","处理建议","190"}})
                UI.Column(grid,col[0],col[1],Int32.Parse(col[2]));
            grid.Columns["ep"].MinimumWidth=58;
            layout.Controls.Add(grid,0,2);
            var status=UI.Label("选择范围后开始检查。",700);status.Dock=DockStyle.Fill;status.AutoEllipsis=true;layout.Controls.Add(status,0,3);
            var locate=UI.Button("定位选中问题",null,142);var save=UI.Button("保存完整报告",null,142);
            layout.Controls.Add(UI.Row(locate,save,UI.Button("关闭",(s,e)=>form.Close(),90)),0,4);
            object report=null;object[] issues=new object[0];bool working=false;
            Action refresh=()=>{
                string episode=filter.Text.Trim();
                var visible=issues.Where(issue=>(levels.SelectedIndex<=0||Data.Text(issue,"level")==levels.Text)
                    &&(kinds.SelectedIndex<=0||Data.Text(issue,"kind")==kinds.Text)&&(episode==""||Data.Text(issue,"episode")==episode));
                var rows=visible.Select(issue=>{
                    var row=new DataGridViewRow{Height=grid.RowTemplate.Height,Tag=issue};
                    row.CreateCells(grid,new[]{"episode","name","frame","track","level","kind","description","advice"}.Select(k=>Data.Text(issue,k)).ToArray());
                    return row;
                }).ToArray();
                grid.SuspendLayout();try{grid.Rows.Clear();if(rows.Length>0)grid.Rows.AddRange(rows);}finally{grid.ResumeLayout();}
                locate.Enabled=!working&&grid.Rows.Count>0;save.Enabled=!working&&report!=null;
            };
            levels.SelectedIndexChanged+=(s,e)=>refresh();kinds.SelectedIndexChanged+=(s,e)=>refresh();filter.TextChanged+=(s,e)=>refresh();
            Func<string,object,Task<object>> call=submit??((action,args)=>RunCommand(action,args,false));
            configure.Click+=(s,e)=>{if(EditQualityRules(form,project,rules,call)){rules=QualityRules(project);status.Text="项目规则已保存，重新检查后生效。";}};
            run.Click+=async(s,e)=>{
                if(working)return;
                try{
                    CheckContext(project);if(scope.SelectedIndex==1&&ids.Length==0)throw new InvalidOperationException("请先勾选要检查的时间线，或切换检查范围。");
                    working=true;run.Enabled=configure.Enabled=scope.Enabled=locate.Enabled=save.Enabled=false;
                    report=null;issues=new object[0];refresh();status.Text="正在读取时间线…";
                    var args=Data.Map("all",scope.SelectedIndex==2,"current",scope.SelectedIndex==0,"ids",ids,"rules",rules,"audioRoles",Data.Get(Preferences.Project(project),"audioRoles"));
                    var value=await call("timeline_qc",args);CheckContext(project);
                    if(value==null)throw new InvalidOperationException(statusLabel.Text);
                    issues=Data.Items(Data.Get(value,"findings"));
                    report=Data.Map("schema",1,"createdUtc",DateTime.UtcNow.ToString("o"),"projectId",project,"projectName",projectName,
                        "scope",scope.Text,"rules",rules,"result",value);
                    kinds.Items.Clear();kinds.Items.Add("全部类型");kinds.Items.AddRange(issues.Select(x=>Data.Text(x,"kind")).Distinct().OrderBy(x=>x).ToArray());kinds.SelectedIndex=0;
                    status.Text=Data.Text(value,"message");
                }catch(Exception ex){status.Text=ex.Message;}
                finally{working=false;run.Enabled=configure.Enabled=scope.Enabled=true;refresh();}
            };
            locate.Click+=async(s,e)=>{
                if(working||grid.CurrentRow==null)return;var issue=grid.CurrentRow.Tag;
                try{CheckContext(project);working=true;run.Enabled=configure.Enabled=locate.Enabled=false;
                    var value=await call("timeline_qc_locate",Data.Map("id",Data.Text(issue,"id"),"name",Data.Text(issue,"name"),"frame",Data.Get(issue,"frame")));
                    status.Text=value==null?statusLabel.Text:Data.Text(value,"message");
                }catch(Exception ex){status.Text=ex.Message;}finally{working=false;run.Enabled=configure.Enabled=true;refresh();}
            };
            grid.CellDoubleClick+=(s,e)=>{if(e.RowIndex>=0&&locate.Enabled)locate.PerformClick();};
            save.Click+=async(s,e)=>{
                if(working||report==null)return;
                try{
                    string path;
                    if(reportFile!=null)path=reportFile();
                    else using(var picker=new SaveFileDialog{Filter="质检报告 (*.json)|*.json",FileName="时间线质检-"+DateTime.Now.ToString("yyyyMMdd-HHmmss")+".json",DefaultExt="json",OverwritePrompt=true}){
                        if(picker.ShowDialog(form)!=DialogResult.OK)return;path=picker.FileName;
                    }
                    working=true;run.Enabled=configure.Enabled=save.Enabled=locate.Enabled=false;
                    await Task.Run(()=>SettingsFile.Write(path,Data.Serialize(report)));status.Text="质检报告已保存到 "+path;
                }catch(Exception ex){status.Text=ex.Message;}finally{working=false;run.Enabled=configure.Enabled=true;refresh();}
            };
            Action<object> progressInfo=value=>{if(working)status.Text=Data.Number(value,"index")+" / "+Data.Number(value,"total")+"　"+Data.Text(value,"message");};
            OperationProgress+=progressInfo;form.FormClosed+=(s,e)=>OperationProgress-=progressInfo;
            form.FormClosing+=(s,e)=>{if(working)e.Cancel=true;};refresh();StyleDialog(form);return form;
        }
    }
}
