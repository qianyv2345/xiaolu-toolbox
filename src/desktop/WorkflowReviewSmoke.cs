using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xiaolu.Jianying;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        internal async Task RunWorkflowReviewSmoke(string folder,bool screen){
            PrepareMediaFixture();
            var shown=new List<string>();
            var issue=Data.Map("id","timeline-61","name","61","episode","61","frame",120,"kind","全轨画面空隙","track","全视频轨","level","警告",
                "description","所有视频轨在此均无片段，共 1 帧。","advice","核对是否保留这段留白。","autoFix",false);
            Func<Form,string,Task> capture=async(dialog,name)=>{
                if(!screen)return;
                dialog.Activate();dialog.Refresh();await Task.Delay(260);
                if(NativeDesktop.GetForegroundWindow()!=dialog.Handle)throw new InvalidOperationException("测试窗口未处于前台，无法确认实窗截图。");
                using(var bitmap=new Bitmap(dialog.ClientSize.Width,dialog.ClientSize.Height)){
                    using(var g=Graphics.FromImage(bitmap))g.CopyFromScreen(dialog.PointToScreen(Point.Empty),Point.Empty,bitmap.Size);
                    bitmap.Save(Path.Combine(folder,name+".png"));
                }
                shown.Add(name);
            };
            foreach(var palette in Palette.All){
                CurrentPalette=palette;ApplyTheme();
                using(var cut=CreateCutHandlesDialog()){
                    cut.Size=cut.MinimumSize;cut.Show(this);
                    var video=(ComboBox)cut.Controls.Find("CutTrack",true).Single();
                    Check(video.SelectedIndex==0&&video.Text=="自动识别","automatic cut detection is the default");
                    var apply=Descendants(cut).OfType<SoftButton>().Single(b=>b.Text=="应用到试剪副本");
                    Check(!apply.Enabled,"cut requires a verified preview");
                    if(palette.Name=="浅樱粉")await capture(cut,"cut-tracks");
                    cut.Close();
                }
                bool located=false;
                using(var dialog=CreateTimelineQualityDialog((action,args)=>{
                    if(action=="timeline_qc_profile")return Task.FromResult(Data.Map("name","规格样本","profile",
                        Data.Map("width",1920,"height",1080,"fps","24","startTC","01:00:00:00","videoTracks",3,"audioTracks",2)));
                    if(action=="timeline_qc_locate"){
                        located=Data.Text(args,"id")=="timeline-61"&&Data.Number(args,"frame")==120;
                        return Task.FromResult(Data.Map("message","已定位"));
                    }
                    Check(Data.Items(Data.Get(args,"ids")).Length==2,"checked scope sent to QC");
                    return Task.FromResult(Data.Map("findings",new[]{issue},"message","已检查 2 条时间线，1 条记录。"));
                },null,()=>Path.Combine(folder,"report.json"))){
                    dialog.Size=palette.Name=="浅樱粉"?dialog.Size:dialog.MinimumSize;dialog.Show(this);
                    var buttons=Descendants(dialog).OfType<SoftButton>().ToArray();
                    if(palette.Name=="浅樱粉"){
                        Exception failure=null;
                        dialog.BeginInvoke(new Action(async()=>{
                            var rulesForm=Application.OpenForms.Cast<Form>().Single(f=>f.Text=="项目质检规则");
                            try{
                                rulesForm.Size=rulesForm.MinimumSize;
                                var controls=Descendants(rulesForm).OfType<SoftButton>().ToArray();
                                controls.Single(b=>b.Name=="QualitySample").PerformClick();
                                Check(Descendants(rulesForm).OfType<TextBox>().Any(t=>t.Text=="01:00:00:00"),"sample timecode entered into editable fields");
                                var handles=Descendants(rulesForm).OfType<SoftCheckBox>().Single(c=>c.Text=="各视频轨直切余帧");handles.Checked=true;
                                await capture(rulesForm,"quality-rules");controls.Single(b=>b.Text=="保存规则").PerformClick();
                            }catch(Exception ex){failure=ex;rulesForm.Close();}
                        }));
                        buttons.Single(b=>b.Text=="检查规则").PerformClick();if(failure!=null)throw failure;
                        var saved=Data.Get(Preferences.Project(CurrentId),"qualityRules");
                        Check(Data.Bool(saved,"handles")&&Data.Number(saved,"width")==1920,"sample rules and handles persisted only after Save");
                    }
                    buttons.Single(b=>b.Name=="QualityRun").PerformClick();Application.DoEvents();
                    var grid=(DataGridView)dialog.Controls.Find("QualityResults",true)[0];
                    Check(grid.Rows.Count==1&&Convert.ToString(grid.Rows[0].Cells["track"].Value)=="全视频轨","QC row and track");
                    buttons.Single(b=>b.Text=="定位选中问题").PerformClick();Check(located,"normal issue navigation");
                    var levels=Descendants(dialog).OfType<ComboBox>().Single(c=>c.Items.Contains("未核实"));
                    levels.SelectedItem="错误";Check(grid.Rows.Count==0,"severity filter");
                    if(palette.Name=="浅樱粉"){
                        var save=buttons.Single(b=>b.Text=="保存完整报告");save.PerformClick();
                        for(int i=0;i<100&&!save.Enabled;i++)await Task.Delay(20);
                        var saved=Data.Parse(File.ReadAllText(Path.Combine(folder,"report.json")));
                        Check(Data.Text(saved,"projectId")==CurrentId&&Data.Items(Data.Get(Data.Get(saved,"result"),"findings")).Length==1,"saved report includes filtered-out findings");
                    }
                    levels.SelectedIndex=0;
                    var search=Descendants(dialog).OfType<TextBox>().First(t=>!t.Multiline);
                    search.Text="62";Check(grid.Rows.Count==0,"episode filter");search.Text="";
                    Check(buttons.All(b=>dialog.ClientRectangle.Contains(dialog.PointToClient(b.PointToScreen(new Point(b.Width/2,b.Height/2))))),"QC controls reachable");
                    await capture(dialog,"qc-"+palette.Name);dialog.Close();
                }
            }
            using(var roles=CreateAudioRolesDialog(args=>{
                string saved=Data.Text(Data.Get(args,"overrides"),"2");
                return Task.FromResult(Data.Map("name","61","tracks",new[]{Data.Map("index",2,"name","配音",
                    "role",saved==""?"对白":saved,"roleSource",saved==""?"轨道名称":"项目指定","enabled",true,"locked",false)}));
            })){
                roles.Show(this);Application.DoEvents();var grid=(DataGridView)roles.Controls.Find("AudioRoleTracks",true)[0];
                Check(grid.Rows.Count==1&&Convert.ToString(grid.Rows[0].Cells["role"].Value)=="对白","audio role row");
                Descendants(roles).OfType<ComboBox>().Single().SelectedItem="环境音";
                Descendants(roles).OfType<SoftButton>().Single(b=>b.Text=="保存所选轨道").PerformClick();
                Check(Data.Text(Data.Get(Preferences.Project(CurrentId),"audioRoles"),"2")=="环境音","role override saved");
                Check(Convert.ToString(grid.Rows[0].Cells["role"].Value)=="环境音","saved role refreshes the grid");
                await capture(roles,"audio-roles");roles.Close();
            }
            using(var media=CreateMediaBinDialog((action,args)=>Task.FromResult(Data.Map("folderId","root","folder","录屏","rows",new[]{
                Data.Map("id","old","name","录屏2","added","2026-11-23 10:00"),Data.Map("id","new","name","录屏10","added","2026-11-28 10:00"),
                Data.Map("id","unknown","name","旧素材","added","")})))){
                media.Show(this);Descendants(media).OfType<SoftButton>().Single(b=>b.Text=="读取素材").PerformClick();
                var grid=(DataGridView)media.Controls.Find("MediaBinClips",true)[0];
                Check(grid.Rows.Count==3&&Convert.ToString(grid.Rows[0].Cells[0].Value)=="录屏10","recent first and unknown last");
                var search=Descendants(media).OfType<TextBox>().Single();search.Text="录屏2";Check(grid.Rows.Count==1,"media search stays in memory");
                search.Text="";await capture(media,"media-bin");media.Close();
            }
            var argsForHistory=Data.Map("ids",new[]{"timeline-61"},"rules",Data.Map("names",true));
            var resultForHistory=Data.Map("timelines",new[]{Data.Map("id","timeline-61")},"findings",new[]{issue},"message","1 条时间线，1 项需要复核。");
            await RunCommand("timeline_qc",argsForHistory,false,()=>Task.FromResult(resultForHistory));
            using(var history=CreateTaskHistoryDialog()){
                history.Show(this);
                var grid=(DataGridView)history.Controls.Find("TaskHistoryRows",true)[0];
                for(int i=0;i<100&&grid.Rows.Count==0;i++)await Task.Delay(20);
                Check(grid.Rows.Count>=1&&Convert.ToString(grid.Rows[0].Cells["state"].Value)=="有复核记录","normal command persisted to project history");
                Check(Descendants(history).OfType<SoftButton>().Single(b=>b.Text=="按原范围复查").Enabled,"QC retry available for exact scope");
                using(var repeat=CreateTimelineQualityDialog(null,grid.Rows[0].Tag)){
                    Check(Descendants(repeat).OfType<ComboBox>().Any(c=>c.Text.Contains("记录中的时间线（1）")),"recheck retains exact previous scope");
                }
                await capture(history,"task-history");history.Close();
            }
            File.WriteAllText(Path.Combine(folder,"result.txt"),"PASS "+Palette.All.Length+" themes, QC rules and filters, navigation, role settings, media search and project history; foreground screen captures "+shown.Count);
        }
    }
}
