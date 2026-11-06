using System;
using System.IO;
using System.Drawing;
using System.Diagnostics;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal static class ExportResultForm {
        internal static Form Create(object data,Palette palette){
            string report=Data.Text(data,"reportPath");int total=Data.Number(data,"total"),complete=Data.Number(data,"complete"),review=Data.Number(data,"review");bool classified=Data.Number(data,"schema")>=2;int failed=classified?Data.Number(data,"failed"):Math.Max(0,total-complete);bool warning=failed>0||review>0||Data.Text(data,"error")!="";
            var dialog=new ThemedForm{Text="批量导出 · 处理结果",Font=new Font("Microsoft YaHei UI",10),Icon=Icon.ExtractAssociatedIcon(Application.ExecutablePath),Size=new Size(850,450),MinimumSize=new Size(800,450),StartPosition=FormStartPosition.CenterScreen};
            var layout=UI.Stack(dialog,52,96,64,0,58);
            layout.Controls.Add(new Label{Dock=DockStyle.Fill,Text=failed>0||Data.Text(data,"error")!=""?"处理结束，请检查失败或未处理项目":review>0?"文件处理无失败，部分依赖待核对":"所选导出项目已处理完成",Font=new Font(dialog.Font.FontFamily,15,FontStyle.Bold),TextAlign=ContentAlignment.MiddleLeft},0,0);
            var metrics=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=4,RowCount=1,Margin=Padding.Empty};for(int i=0;i<4;i++)metrics.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,25));metrics.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            metrics.Controls.Add(ResultUI.Metric("时间线总数",total.ToString(),palette),0,0);metrics.Controls.Add(ResultUI.Metric("所选项目完成",complete.ToString(),palette),1,0);metrics.Controls.Add(ResultUI.Metric("依赖待核对",review.ToString(),palette),2,0);metrics.Controls.Add(ResultUI.Metric(classified?"失败 / 未处理":"旧报告待检查",failed.ToString(),palette),3,0);layout.Controls.Add(metrics,0,1);
            layout.Controls.Add(new Label{Dock=DockStyle.Fill,Text=review>0?"部分依赖需手动核对，请查看报告。":warning?"请查看报告中的失败或待检查项目。":"",Padding=new Padding(0,12,0,0)},0,2);
            var detailsArea=new RoundedTextArea();var details=detailsArea.Editor;details.Name="ExportReportDetails";details.ReadOnly=true;details.Text=Data.Text(data,"summary")+"\r\n\r\n报告位置\r\n"+report+(Data.Text(data,"error")==""?"":"\r\n\r\n错误："+Data.Text(data,"error"));layout.Controls.Add(detailsArea,0,3);
            var feedback=new ToolTip();dialog.FormClosed+=(s,e)=>feedback.Dispose();
            bool valid=Path.IsPathRooted(report)&&String.Equals(Path.GetExtension(report),".txt",StringComparison.OrdinalIgnoreCase)&&File.Exists(report);
            Action<bool> open=folder=>{try{if(folder)FolderLauncher.Open(Path.GetDirectoryName(report));else Process.Start(new ProcessStartInfo(report){UseShellExecute=true});}catch(Exception error){details.AppendText("\r\n无法打开："+error.Message);}};
            var openReport=UI.Button("打开报告",(s,e)=>open(false),140,true);var openFolder=UI.Button("打开文件夹",(s,e)=>open(true),140);openReport.Enabled=openFolder.Enabled=valid;
            var copy=UI.Button("复制报告路径",(s,e)=>{try{Clipboard.SetText(report);feedback.Show("已复制",details,1500);}catch(Exception error){details.AppendText("\r\n"+error.Message);}},150);copy.Enabled=report!="";
            var close=UI.Button("关闭",(s,e)=>dialog.Close(),100);close.DialogResult=DialogResult.Cancel;dialog.CancelButton=close;layout.Controls.Add(UI.Row(openReport,openFolder,copy,close),0,4);
            dialog.Shown+=(s,e)=>{details.SelectionLength=0;close.Focus();WindowChrome.ShowWindow(dialog.Handle,5);};ResultUI.Finish(dialog,palette);return dialog;
        }
    }
}
