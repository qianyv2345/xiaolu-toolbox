using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal static class DeliveryGuard {
        internal static bool IsDeliveryPath(string path){
            if(String.IsNullOrWhiteSpace(path))return false;
            string normalized=path.Trim().Replace('/','\\');
            string tail=normalized;
            try{
                string root=Path.GetPathRoot(normalized);
                if(!String.IsNullOrEmpty(root)&&normalized.Length>=root.Length)tail=normalized.Substring(root.Length);
            }catch{}
            foreach(string segment in tail.Split(new[]{'\\'},StringSplitOptions.RemoveEmptyEntries)){
                if(segment.IndexOf("交付",StringComparison.OrdinalIgnoreCase)>=0)return true;
            }
            return false;
        }
        internal static string[] CollectDeliveryPaths(IEnumerable<string> paths){
            if(paths==null)return new string[0];
            return paths
                .Where(p=>!String.IsNullOrWhiteSpace(p))
                .Select(p=>p.Trim())
                .Where(IsDeliveryPath)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
        }
    }
    internal sealed partial class MainForm {
        static Control DeliveryCheckCard(string titleText,string bodyText,Palette palette,Font titleFont){
            var card=new RoundCardPanel{Dock=DockStyle.Fill,Padding=new Padding(16),Palette=palette};
            var body=new Label{Dock=DockStyle.Fill,Text=bodyText,BackColor=Color.Transparent,ForeColor=palette.Text,UseMnemonic=false,Padding=new Padding(0,6,0,0),TextAlign=ContentAlignment.TopLeft};
            var title=new Label{Dock=DockStyle.Top,Height=30,Text=titleText,Font=titleFont,BackColor=Color.Transparent,ForeColor=palette.Text,UseMnemonic=false,TextAlign=ContentAlignment.MiddleLeft};
            // Dock Fill must be added before Dock Top so WinForms docks Top first.
            card.Controls.Add(body);
            card.Controls.Add(title);
            return card;
        }
        internal Form CreateDeliveryConfirmation(Form owner,string[] deliveryPaths,string confirmButtonText){
            var dialog=new ThemedForm{
                Text="交付前检查提醒",
                Icon=Icon,
                Font=Font,
                Size=new Size(780,500),
                MinimumSize=new Size(680,460),
                StartPosition=FormStartPosition.CenterParent,
                ShowInTaskbar=false
            };
            var headingFont=new Font(Font.FontFamily,14.5f,FontStyle.Bold);
            var cardTitleFont=new Font(Font.FontFamily,11.5f,FontStyle.Bold);
            dialog.FormClosed+=(s,e)=>{headingFont.Dispose();cardTitleFont.Dispose();};
            dialog.KeyPreview=true;
            dialog.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Escape){e.Handled=true;dialog.DialogResult=DialogResult.Cancel;dialog.Close();}};

            var layout=UI.Stack(dialog,46,172,34,0,54);
            var heading=new Label{
                Dock=DockStyle.Fill,
                Text="等一下下！检测到“交付”目录，再看一眼这两项再放行哦~",
                Font=headingFont,
                TextAlign=ContentAlignment.MiddleLeft,
                UseMnemonic=false,
                AutoEllipsis=true
            };
            layout.Controls.Add(heading,0,0);

            var cards=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3,RowCount=1,Margin=new Padding(0,4,0,6)};
            cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
            cards.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,12));
            cards.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,50));
            cards.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            cards.Controls.Add(DeliveryCheckCard("1. 超清千万别漏掉！","确认一下视频是不是已经做过超清、换回最终成片啦，可不能把糊糊的素材或代理交上去呢。",CurrentPalette,cardTitleFont),0,0);
            cards.Controls.Add(DeliveryCheckCard("2. AI 水印到位了吗？","对照交付规范检查一下 AI 生成提示水印吧，位置对不对、够不够清晰、显示够不够久都要确认好呀。",CurrentPalette,cardTitleFont),2,0);
            layout.Controls.Add(cards,0,1);

            var scopeLabel=new Label{Dock=DockStyle.Fill,Text="马上要写入的交付目录：",TextAlign=ContentAlignment.BottomLeft,UseMnemonic=false,Padding=new Padding(0,0,0,4)};
            layout.Controls.Add(scopeLabel,0,2);

            var pathsArea=new RoundedTextArea();
            pathsArea.Editor.Name="DeliveryPathsPreview";
            pathsArea.Editor.ReadOnly=true;
            pathsArea.Editor.Text=String.Join("\r\n",deliveryPaths??new string[0]);
            layout.Controls.Add(pathsArea,0,3);

            var confirm=UI.Button(String.IsNullOrEmpty(confirmButtonText)?"好哒，确认继续":confirmButtonText,(s,e)=>{dialog.DialogResult=DialogResult.OK;dialog.Close();},186,true);
            confirm.Name="DeliveryConfirm";
            var cancel=UI.Button("差点忘了，回去查",(s,e)=>{dialog.DialogResult=DialogResult.Cancel;dialog.Close();},178);
            cancel.Name="DeliveryCancel";
            cancel.DialogResult=DialogResult.Cancel;
            dialog.CancelButton=cancel;
            layout.Controls.Add(UI.Row(confirm,cancel),0,4);

            dialog.Shown+=(s,e)=>{pathsArea.Editor.SelectionLength=0;dialog.ActiveControl=cancel;cancel.Focus();};
            StyleDialog(dialog);
            ResultUI.Finish(dialog,CurrentPalette);
            return dialog;
        }
        internal bool ConfirmDeliveryIfNeeded(Form owner,IEnumerable<string> targetPaths,string confirmButtonText){
            string[] deliveryPaths=DeliveryGuard.CollectDeliveryPaths(targetPaths);
            if(deliveryPaths.Length==0)return true;
            using(var reminder=CreateDeliveryConfirmation(owner,deliveryPaths,confirmButtonText)){
                return reminder.ShowDialog(owner)==DialogResult.OK;
            }
        }
    }
}
