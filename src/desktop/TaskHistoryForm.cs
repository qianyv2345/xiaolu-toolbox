using System;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        void OpenTaskHistory(){
            if(CurrentId==""){SetStatus("请先打开要查看任务记录的项目。");return;}
            using(var form=CreateTaskHistoryDialog())form.ShowDialog(this);
        }
        internal Form CreateTaskHistoryDialog(){
            string project=CurrentId;
            var form=UI.Dialog(this,"项目任务记录",980,660);form.MinimumSize=new Size(760,530);
            var layout=UI.Stack(form,48,0,106,48);
            var status=UI.Label(CurrentName,450);var read=UI.Button("刷新记录",null,115);
            layout.Controls.Add(UI.FlexRow(new Control[]{status,read},100,0),0,0);
            var grid=UI.Grid();grid.Name="TaskHistoryRows";grid.MultiSelect=false;
            UI.Column(grid,"time","开始时间",150);UI.Column(grid,"title","任务",100);UI.Column(grid,"state","状态",100);UI.Column(grid,"summary","结果",275);
            layout.Controls.Add(grid,0,1);
            var detail=new RoundedTextArea();detail.Dock=DockStyle.Fill;detail.Editor.ReadOnly=true;layout.Controls.Add(detail,0,2);
            var rerun=UI.Button("按原范围复查",null,145);var close=UI.Button("关闭",(s,e)=>form.Close(),90);
            layout.Controls.Add(UI.Row(rerun,close),0,3);
            Action selection=()=>{
                var row=grid.CurrentRow==null?null:grid.CurrentRow.Tag;
                rerun.Enabled=Data.Text(row,"action")=="timeline_qc"&&Data.Items(Data.Get(row,"ids")).Length>0;
                string rows=Data.Text(row,"detail");
                detail.Editor.Text=Data.Text(row,"message")+(rows==""?"":Environment.NewLine+rows)+
                    (Data.Number(row,"resultCount")>30?Environment.NewLine+"此处保留前 30 条明细。":"");
            };
            Func<Task> reload=async()=>{
                try{
                    CheckContext(project);read.Enabled=false;grid.Rows.Clear();
                    var entries=await Task.Run(()=>taskHistory.Read(project));CheckContext(project);
                    foreach(var row in entries){
                        DateTime stamp;string started=Data.Text(row,"started");
                        if(DateTime.TryParse(started,out stamp))started=stamp.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss");
                        int ix=grid.Rows.Add(started,Data.Text(row,"title"),Data.Text(row,"state"),Data.Text(row,"message"));grid.Rows[ix].Tag=row;
                    }
                    status.Text=CurrentName+" · "+entries.Length+" 条，保留最近 100 条跨项目任务记录";selection();
                }catch(Exception ex){status.Text=ex.Message;}
                finally{read.Enabled=true;}
            };
            grid.SelectionChanged+=(s,e)=>selection();
            rerun.Click+=(s,e)=>{
                try{CheckContext(project);var row=grid.CurrentRow.Tag;
                    using(var qc=CreateTimelineQualityDialog(null,row))qc.ShowDialog(form);
                }catch(Exception ex){status.Text=ex.Message;}
            };
            form.Shown+=async(s,e)=>await reload();read.Click+=async(s,e)=>await reload();
            form.FormClosing+=(s,e)=>{if(!read.Enabled)e.Cancel=true;};selection();StyleDialog(form);return form;
        }
    }
}
