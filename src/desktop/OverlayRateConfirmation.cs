using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal static class ResultUI {
        internal static Control Metric(string title,string value,Palette palette){
            var panel=new RoundCardPanel{Dock=DockStyle.Fill,Margin=new Padding(0,0,12,0),Padding=new Padding(18,12,18,10),Palette=palette};
            panel.Controls.Add(new Label{Dock=DockStyle.Fill,Text=title+"\n"+value,TextAlign=ContentAlignment.MiddleLeft,Font=new Font("Microsoft YaHei UI",15,FontStyle.Bold),BackColor=Color.Transparent,ForeColor=palette.Text,UseMnemonic=false});return panel;
        }
        internal static void Finish(Form dialog,Palette palette){palette.Apply(dialog);TransparentCards(dialog);var themed=dialog as ThemedForm;if(themed!=null)themed.ApplyWindowTheme(palette);}
        static void TransparentCards(Control parent){foreach(Control child in parent.Controls){if(parent is RoundCardPanel)child.BackColor=Color.Transparent;TransparentCards(child);}}
    }
    internal sealed partial class MainForm {
        internal static string OverlayRateMessage(object result){
            var rate=Data.Get(result,"rateMismatch");
            return "时间线："+Data.Text(rate,"name")+"\r\n文件："+Path.GetFileName(Data.Text(rate,"path"))+"\r\n\r\n源视频："+Data.Text(rate,"sourceFps")+" fps    时间线："+Data.Text(rate,"timelineFps")+" fps\r\n\r\n确认后保持正常播放速度，按实际时长换算后放入，只取画面，不带入源音频。\r\n本次确认对本批次剩余帧率不同的视频生效，不修改源文件或时间线帧率。\r\n\r\n已完成 "+Data.Number(result,"completed")+" 条。取消将停止剩余上轨，已完成的条目保留。\r\n当前这条尚未上轨，素材可能已经进入素材库。";
        }
        internal Form CreateOverlayRateConfirmation(object result){
            var rate=Data.Get(result,"rateMismatch");
            var dialog=new ThemedForm{Text="素材上轨 · 帧率确认",Icon=Icon,Font=Font,Size=new Size(800,520),MinimumSize=new Size(760,520),StartPosition=FormStartPosition.CenterParent,ShowInTaskbar=false};
            var layout=UI.Stack(dialog,50,100,76,0,56);
            layout.Controls.Add(new Label{Text="视频与时间线帧率不同",Font=new Font(Font.FontFamily,15,FontStyle.Bold),Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft},0,0);
            var metrics=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3,RowCount=1,Margin=Padding.Empty};metrics.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));metrics.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,52));metrics.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));metrics.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            metrics.Controls.Add(ResultUI.Metric("源视频",Data.Text(rate,"sourceFps")+" fps",CurrentPalette),0,0);metrics.Controls.Add(new Label{Text="→",Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleCenter,Font=new Font(Font.FontFamily,20)},1,0);metrics.Controls.Add(ResultUI.Metric("目标时间线",Data.Text(rate,"timelineFps")+" fps",CurrentPalette),2,0);layout.Controls.Add(metrics,0,1);
            layout.Controls.Add(new Label{Name="OverlayRateDetails",Dock=DockStyle.Fill,UseMnemonic=false,AutoEllipsis=true,Text="时间线："+Data.Text(rate,"name")+"\n文件："+Path.GetFileName(Data.Text(rate,"path")),Padding=new Padding(0,14,0,0)},0,2);
            layout.Controls.Add(new Label{Dock=DockStyle.Fill,Text="保持正常播放速度，按实际时长换算后上轨，不带入源音频。\n确认适用于本批次剩余不同帧率视频，不修改文件或时间线帧率。\n\n已完成 "+Data.Number(result,"completed")+" 项；当前项尚未上轨。\n取消将停止剩余操作，已完成条目和已导入素材保留。"},0,3);
            var confirm=UI.Button("确认并继续上轨",(s,e)=>{dialog.DialogResult=DialogResult.OK;dialog.Close();},190,true);
            var cancel=UI.Button("取消剩余上轨",(s,e)=>{dialog.DialogResult=DialogResult.Cancel;dialog.Close();},170);cancel.DialogResult=DialogResult.Cancel;dialog.CancelButton=cancel;
            layout.Controls.Add(UI.Row(confirm,cancel),0,4);dialog.Shown+=(s,e)=>cancel.Focus();StyleDialog(dialog);ResultUI.Finish(dialog,CurrentPalette);return dialog;
        }
    }
}
