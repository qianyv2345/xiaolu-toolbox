using System;
using System.Drawing;
using System.Linq;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        HeliosDownloads heliosDownloads;
        bool configuringHeliosRoot;
        TextBox heliosRoot;Label heliosState;DataGridView heliosGrid;string heliosRowsSnapshot="";
        void BuildHelios(){
            var layout=UI.Stack(Page("Helios"),50,162,0,46);
            layout.Controls.Add(new Label{Text="Helios · 下载与顺场表",Dock=DockStyle.Fill,Font=new Font(Font.FontFamily,18,FontStyle.Bold)},0,0);
            heliosDownloads=new HeliosDownloads(Settings.Folder);
            heliosRoot=UI.Text(300);heliosRoot.ReadOnly=true;heliosRoot.Text=heliosDownloads.Root;
            RoundCardPanel heliosCard;
            var cardTable=UI.CardStack(out heliosCard,16,10,true,12,46,48,48);
            cardTable.Controls.Add(UI.FlexRow(new Control[]{UI.Label("保存目录",86),heliosRoot,UI.Button("选择目录",async(s,e)=>{
                try{
                    string path=PathPicker.ChooseFolder(this,"选择 Helios 视频保存目录",heliosRoot.Text);if(path==null)return;
                    configuringHeliosRoot=true;layout.Enabled=false;SetStatus("正在检查 Helios 保存目录…");
                    await Task.Run(()=>heliosDownloads.Configure(path,heliosDownloads.Enabled));
                    if(!IsDisposed){heliosRoot.Text=path;SetStatus("已更新 Helios 保存目录。");}
                }catch(Exception error){if(!IsDisposed)SetStatus(error.Message);}
                finally{if(configuringHeliosRoot){configuringHeliosRoot=false;if(!IsDisposed){layout.Enabled=true;RefreshHelios();}}}
            },120)},0,100,0),0,0);
            cardTable.Controls.Add(UI.WrapRow(48,UI.Button("启用接收",(s,e)=>ConfigureHelios(true),120,true),UI.Button("暂停接收",(s,e)=>ConfigureHelios(false),120),
                UI.Button("解除项目绑定",(s,e)=>{try{heliosDownloads.Unbind();RefreshHelios();}catch(Exception error){SetStatus(error.Message);}},140),
                UI.Button("刷新状态",(s,e)=>RefreshHelios(),110)),0,1);
            cardTable.Controls.Add(UI.WrapRow(48,UI.Button("设置达芬奇同步",(s,e)=>{
                if(!Directory.Exists(heliosDownloads.Root)||heliosDownloads.Project==""){SetStatus("先选择下载目录，并在扩展中绑定 Helios 项目。");return;}
                string projectFolder=heliosDownloads.Root;
                SetSyncSources(syncSources.Concat(new[]{projectFolder}).Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
                Navigate("达芬奇");SelectResolveView("文件夹同步");SetStatus("已添加当前 Helios 项目目录；选择媒体池父文件夹并开始自动同步，后续成片会自动导入。");
            },170),UI.Button("打开下载目录",(s,e)=>{if(Directory.Exists(heliosRoot.Text))OpenFolder(heliosRoot.Text);},150),UI.Button("顺场表管理",(s,e)=>ShowHeliosReferences(),140),UI.Button("清理已跳过",(s,e)=>ClearHeliosRecords(true),120),UI.Button("清理历史记录",(s,e)=>ClearHeliosRecords(false),130)),0,2);
            layout.Controls.Add(heliosCard,0,1);
            heliosGrid=UI.Grid();UI.Column(heliosGrid,"episode","集数",55);UI.Column(heliosGrid,"clip","分镜 ID",90);UI.Column(heliosGrid,"name","视频文件名",270);UI.Column(heliosGrid,"status","下载状态",100);UI.Column(heliosGrid,"error","说明",300);layout.Controls.Add(heliosGrid,0,2);
            heliosState=new Label{Dock=DockStyle.Fill,Padding=new Padding(0,8,0,0),UseMnemonic=false,AutoEllipsis=true};layout.Controls.Add(heliosState,0,3);
            heliosDownloads.Changed+=()=>Dispatch(RefreshHelios);
            heliosDownloads.PairRequested+=pair=>Dispatch(()=>ConfirmHeliosPair(pair));
            if(!testMode)heliosDownloads.Start();RefreshHelios();
        }
        void ConfirmHeliosPair(HeliosDownloads.PairRequest pair){
            try{
                Restore();Navigate("Helios");
                using(var dialog=new ThemedForm()){
                    dialog.Text="允许 Helios 插件连接？";dialog.Font=Font;dialog.Size=new Size(650,310);dialog.StartPosition=FormStartPosition.CenterParent;dialog.FormBorderStyle=FormBorderStyle.FixedDialog;dialog.MaximizeBox=false;dialog.MinimizeBox=false;
                    var layout=UI.Stack(dialog,48,92,52);
                    layout.Controls.Add(new Label{Text=pair.ReferenceOnly?"允许插件读取和备份本机顺场表":"连接后自动下载当前项目的视频",Dock=DockStyle.Fill,Font=new Font(Font.FontFamily,13,FontStyle.Bold)},0,0);
                    layout.Controls.Add(new Label{Dock=DockStyle.Fill,Text=pair.ReferenceOnly?"项目："+pair.Project+"\n允许此浏览器扩展按网页项目读取和备份本机顺场表、匹配选择。\n此次连接只启用顺场表备份。":"保存目录："+heliosDownloads.Root+"\n项目："+pair.Project+"\n仅连接此浏览器扩展；允许后自动启用下载接收。",AutoEllipsis=true},0,1);
                    var allow=UI.Button("允许连接",(s,e)=>{dialog.DialogResult=DialogResult.OK;dialog.Close();},130,true);
                    var deny=UI.Button("拒绝",(s,e)=>{dialog.DialogResult=DialogResult.Cancel;dialog.Close();},100);
                    layout.Controls.Add(UI.Row(allow,deny),0,2);dialog.AcceptButton=allow;dialog.CancelButton=deny;
                    CurrentPalette.Apply(dialog);dialog.ApplyWindowTheme(CurrentPalette);
                    heliosDownloads.CompletePair(pair,dialog.ShowDialog(this)==DialogResult.OK);
                }
                RefreshHelios();
            }catch(Exception e){heliosDownloads.CompletePair(pair,false);SetStatus("连接未完成："+e.Message);}
        }
        void ClearHeliosRecords(bool skippedOnly){
            try{heliosDownloads.ClearRecords(skippedOnly);RefreshHelios();SetStatus("已清理列表记录，保留视频文件、防重复下载和版本编号；下载中的任务继续显示。");}catch(Exception error){SetStatus(error.Message);}
        }
        void ConfigureHelios(bool enabled){try{heliosDownloads.Configure(heliosRoot.Text,enabled);RefreshHelios();SetStatus(enabled?"Helios 接收已启用；请保持工具箱与 Helios 标签页运行。":"已暂停接收新视频，已接收任务继续完成。");}catch(Exception error){SetStatus(error.Message);}}
        internal void PrepareHeliosPairTest(string folder){string path=Path.Combine(folder,"videos");Directory.CreateDirectory(path);heliosDownloads.Configure(path,false);heliosRoot.Text=path;heliosDownloads.Start(18802);}
        void RefreshHelios(){
            if(heliosGrid==null||IsDisposed||configuringHeliosRoot)return;
            var rows=heliosDownloads.Rows().Take(500).ToArray();string snapshot=Data.Serialize(rows);
            if(snapshot!=heliosRowsSnapshot){heliosRowsSnapshot=snapshot;heliosGrid.Rows.Clear();foreach(var job in rows)heliosGrid.Rows.Add(Data.Number(job,"episode"),Data.Number(job,"clip"),Data.Text(job,"name"),Data.Text(job,"status"),Data.Text(job,"error"));}
            var status=heliosDownloads.Status();
            heliosState.Text="上次检查："+(Data.Text(status,"lastScan")==""?"尚未收到网页检查":Data.Text(status,"lastScan"))+"　排队/下载中："+Data.Number(status,"queued")+"　"+(heliosDownloads.Enabled?"接收已启用":"接收已暂停")+"　绑定项目："+(heliosDownloads.Project==""?"尚未绑定":heliosDownloads.Project)+(heliosDownloads.ListenerError==""?"":"　"+heliosDownloads.ListenerError);
        }
    }
}
