using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        internal Form CreateEpisodeSplitDialog(){
            string projectId=CurrentId;var dialog=UI.Dialog(this,"小鹿的妙妙工具箱 · 按拆集表处理",1120,780);dialog.MinimumSize=new Size(850,690);
            var layout=UI.Stack(dialog,32,132,46,0,90,50);
            var help=new Label{Dock=DockStyle.Fill,Text="原集数 → 拆集集数（如 35 → 36+37），每行一组。",UseMnemonic=false};layout.Controls.Add(help,0,0);
            var input=new RoundedTextArea{Name="EpisodeSplitInput"};input.Editor.AccessibleName="原集数和拆集集数";input.Editor.WordWrap=false;layout.Controls.Add(input,0,1);
            var preview=UI.Button("预览对应关系",null,160,true);var hint=UI.Label("",540);layout.Controls.Add(UI.Row(preview,hint),0,2);
            var grid=UI.Grid();grid.Name="EpisodeSplitPreview";UI.Column(grid,"source","原时间线",150);UI.Column(grid,"action","操作",65);UI.Column(grid,"target","目标名称",160);UI.Column(grid,"folder","存放位置",220);layout.Controls.Add(grid,0,3);
            var details=new RoundedTextArea{Name="EpisodeSplitDetails"};details.Editor.ReadOnly=true;details.Editor.Text="";layout.Controls.Add(details,0,4);
            var apply=UI.Button("执行改名和复制",null,180,true);apply.Enabled=false;var close=UI.Button("关闭",(s,e)=>dialog.Close(),100);var bar=new SoftProgressBar{Width=190,Height=28,Visible=false,Margin=new Padding(8,6,8,0)};
            layout.Controls.Add(UI.Row(apply,bar,close),0,5);
            System.Collections.Generic.List<EpisodeSplitRow> plan=null;bool working=false,attempted=false;
            input.Editor.TextChanged+=(s,e)=>{if(attempted)return;plan=null;apply.Enabled=false;grid.Rows.Clear();details.Editor.Text="输入已变化，请重新预览。";};
            preview.Click+=(s,e)=>{try{CheckContext(projectId);plan=EpisodeSplit.Parse(input.Editor.Text,Timelines);grid.Rows.Clear();foreach(var row in plan)for(int i=0;i<row.Names.Length;i++)grid.Rows.Add(row.Source.Name,i==0?(row.Source.Name==row.Names[i]?"保留":"改名"):"复制",row.Names[i],row.Source.Folder);
                int copies=plan.Sum(r=>r.Names.Length-1),renames=plan.Count(r=>r.Source.Name!=r.Names[0]);details.Editor.Text="预览：涉及 "+plan.Count+" 条原时间线，改名 "+renames+" 条，新增副本 "+copies+" 条。";apply.Enabled=true;
            }catch(Exception error){plan=null;grid.Rows.Clear();apply.Enabled=false;details.Editor.Text=error.Message;}};
            Action<object> progressUpdate=data=>{if(dialog.IsDisposed)return;bar.Visible=true;bar.Value=Math.Min(100,Data.Number(data,"index")*100/Math.Max(1,Data.Number(data,"total",1)));details.Editor.Text=Data.Text(data,"message");};
            Action<string> errorUpdate=message=>{if(!dialog.IsDisposed)details.Editor.Text=message+"\r\n本窗口不会自动重试。请关闭窗口并刷新时间线，核对实际名称后重新预览。";};
            OperationProgress+=progressUpdate;OperationError+=errorUpdate;dialog.FormClosed+=(s,e)=>{OperationProgress-=progressUpdate;OperationError-=errorUpdate;};
            apply.Click+=async(s,e)=>{if(working||attempted||plan==null)return;try{
                CheckContext(projectId);working=true;attempted=true;apply.Enabled=false;preview.Enabled=false;input.Editor.ReadOnly=true;close.Enabled=false;
                var result=await RunCommand("episode_split",Data.Map("ids",plan.Select(r=>r.Source.Id).ToArray(),"rows",plan.Select(r=>r.Payload()).ToArray()));
                if(result!=null){details.Editor.Text=Data.Text(result,"message")+"\r\n"+String.Join("\r\n",Data.Items(Data.Get(result,"results")).Select(r=>Data.Text(r,"message")));details.Editor.SelectionStart=0;details.Editor.ScrollToCaret();}
                else if(details.Editor.Text.IndexOf("重新预览",StringComparison.Ordinal)<0)details.Editor.Text+="\r\n未收到完整结果，请关闭窗口并刷新时间线核对；不要直接重复提交原表。";
            }catch(Exception error){errorUpdate(error.Message);}finally{working=false;if(!dialog.IsDisposed){close.Enabled=true;bar.Visible=false;}}};
            dialog.FormClosing+=(s,e)=>{if(working)e.Cancel=true;};StyleDialog(dialog);return dialog;
        }
    }
}
