using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        static string FormatRenderFinding(object finding){
            string track=Data.Text(finding,"track"),frame=Data.Text(finding,"frame"),timecode=Data.Text(finding,"timecode");
            string header=Data.Text(finding,"level")+" · 时间线 "+Data.Text(finding,"name");
            if(track.Length>0)header+=" · "+track;
            long elapsedMs;
            if(long.TryParse(Data.Text(finding,"elapsedMs"),out elapsedMs)&&elapsedMs>=0){
                header+=" · 距开头 "+(elapsedMs/60000)+"分"+((elapsedMs/1000)%60).ToString("00")+"."+(elapsedMs%1000).ToString("000")+"秒";
            }
            if(timecode.Length>0)header+=" · 达芬奇时间码 "+timecode;
            else if(frame.Length>0)header+=" · 绝对帧 "+frame;
            else header+=" · 整条时间线";
            return header+Environment.NewLine+Data.Text(finding,"description")+" "+Data.Text(finding,"advice");
        }
        bool ReviewRenderFindings(Form owner,object result,bool mayContinue){
            using(var dialog=CreateRenderFindingsDialog(owner,result,mayContinue))return dialog.ShowDialog(owner)==DialogResult.OK;
        }
        internal Form CreateRenderOverwriteDialog(Form owner,object[] conflicts,bool autoStart){
            var dialog=UI.Dialog(owner,"确认覆盖同名渲染文件",920,560);
            var layout=UI.Stack(dialog,56,0,68,50);
            var hint=new Label{Dock=DockStyle.Fill,TextAlign=ContentAlignment.MiddleLeft,UseMnemonic=false,
                Text="渲染目录有 "+conflicts.Length+" 个同名文件。"+(autoStart?"本批入队后自动渲染。":"可在达芬奇队列中手动开始。")+"渲染完成后，工具箱会用新成片替换原文件。工具箱可留在托盘。"};
            layout.Controls.Add(hint,0,0);
            var grid=UI.Grid();grid.Name="RenderOverwriteGrid";grid.MultiSelect=false;
            UI.Column(grid,"timeline","时间线",120);UI.Column(grid,"preset","渲染预设",150);UI.Column(grid,"path","已有文件",420);
            foreach(var file in conflicts){
                string path=Data.Text(file,"path");
                var row=grid.Rows[grid.Rows.Add(Data.Text(file,"name"),Data.Text(file,"preset"),path)];
                row.Cells[2].ToolTipText=path;
            }
            layout.Controls.Add(grid,0,1);
            var detail=new RoundedTextArea();detail.Editor.ReadOnly=true;detail.Editor.AccessibleName="所选文件的完整路径";
            Action showPath=()=>detail.Editor.Text=grid.CurrentRow==null?"":Convert.ToString(grid.CurrentRow.Cells[2].Value);
            grid.CurrentCellChanged+=(s,e)=>showPath();dialog.Shown+=(s,e)=>showPath();
            layout.Controls.Add(detail,0,2);
            var back=UI.Button("返回修改",(s,e)=>dialog.DialogResult=DialogResult.Cancel,118);
            var allow=UI.Button("确认覆盖并添加",(s,e)=>dialog.DialogResult=DialogResult.OK,162);
            back.Name="RenderOverwriteBack";allow.Name="RenderOverwriteAccept";allow.Danger=true;
            layout.Controls.Add(UI.Row(back,allow),0,3);
            dialog.CancelButton=back;dialog.AcceptButton=back;dialog.ActiveControl=back;
            StyleDialog(dialog);return dialog;
        }
        Form CreateRenderFindingsDialog(Form owner,object result,bool mayContinue){
            var dialog=UI.Dialog(owner,"渲染前质检",840,540);
            var layout=UI.Stack(dialog,46,0,50);layout.Controls.Add(UI.Label(Data.Text(result,"message"),740),0,0);
            var detail=new RoundedTextArea{Dock=DockStyle.Fill,Name="RenderFindingsDetail"};detail.Editor.ReadOnly=true;
            detail.Editor.Text=String.Join(Environment.NewLine+Environment.NewLine,Data.Items(Data.Get(result,"findings")).Select(FormatRenderFinding));
            layout.Controls.Add(detail,0,1);
            var back=UI.Button("返回检查",(s,e)=>dialog.Close(),112,true);
            var actions=UI.Row(back);
            if(mayContinue)actions.Controls.Add(UI.Button("接受警告并添加",(s,e)=>dialog.DialogResult=DialogResult.OK,166));
            layout.Controls.Add(actions,0,2);dialog.CancelButton=back;
            StyleDialog(dialog);dialog.ActiveControl=back;return dialog;
        }
        internal Form CreateRenderConfirmation(Form owner,string projectName,string[] timelines,object[] configs,bool autoStart,Action<int,string> directoryChanged=null,Func<Form,string,string,string> directoryPicker=null,Func<Form,string[],bool> deliveryConfirm=null){
            var dialog=UI.Dialog(owner,"确认添加渲染任务",1000,660);
            dialog.KeyPreview=true;dialog.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Escape){e.Handled=true;dialog.DialogResult=DialogResult.Cancel;dialog.Close();}};
            var layout=UI.Stack(dialog,36,70,0,48,42,50);
            layout.Controls.Add(UI.Label("项目："+projectName,920),0,0);
            var names=new RoundedTextArea();names.Editor.ReadOnly=true;names.Editor.Text="时间线（"+timelines.Length+" 条）："+String.Join("、",timelines);
            layout.Controls.Add(names,0,1);
            var grid=UI.Grid();grid.Name="RenderConfirmationGrid";UI.Column(grid,"preset","渲染预设",240);UI.Column(grid,"directory","渲染目录",540);
            foreach(var config in configs)grid.Rows.Add(Data.Text(config,"preset"),Data.Text(config,"target"));layout.Controls.Add(grid,0,2);
            var start=new SoftCheckBox{Text="添加完成后自动开始渲染（仅本次新增任务）",Name="RenderAutoStart",Checked=autoStart,AutoSize=true,Margin=new Padding(0,12,0,0)};layout.Controls.Add(UI.Row(start),0,3);
            var hint=UI.Label("共 "+(timelines.Length*configs.Length)+" 个任务。双击渲染目录可重新选择；全部添加成功后才会自动开始。",930);layout.Controls.Add(hint,0,4);
            Button confirm=null;
            grid.CellDoubleClick+=async(s,e)=>{
                if(e.RowIndex<0||e.ColumnIndex!=1)return;
                try{
                    string old=Data.Text(configs[e.RowIndex],"target"),title="为【"+Data.Text(configs[e.RowIndex],"preset")+"】重新选择渲染目录";
                    string path=directoryPicker==null?await PathPicker.ChooseFolderAsync(dialog,title,old,Preferences.LastDirectory):directoryPicker(dialog,title,old);
                    if(path==null)return;path=Path.GetFullPath(path);
                    grid.Enabled=confirm.Enabled=false;hint.Text="正在检查渲染目录…";
                    bool exists=await Task.Run(()=>Directory.Exists(path));
                    if(dialog.IsDisposed||!dialog.Visible)return;
                    if(!exists)throw new InvalidOperationException("渲染目录不存在："+path);
                    if(directoryChanged!=null)directoryChanged(e.RowIndex,path);
                    Data.Obj(configs[e.RowIndex])["target"]=path;grid.Rows[e.RowIndex].Cells[1].Value=path;
                    hint.Text="目录已更新并记住；请核对后确认添加。双击其他目录可继续修改。";
                }catch(Exception error){if(!dialog.IsDisposed)hint.Text=error.Message;}
                finally{if(!dialog.IsDisposed)grid.Enabled=confirm.Enabled=true;}
            };
            confirm=UI.Button("确认添加",(s,e)=>{
                string[] deliveryTargets=DeliveryGuard.CollectDeliveryPaths(configs.Select(c=>Data.Text(c,"target")));
                if(deliveryTargets.Length>0){
                    bool accepted=deliveryConfirm==null?ConfirmDeliveryIfNeeded(dialog,deliveryTargets,"好哒，确认添加"):deliveryConfirm(dialog,deliveryTargets);
                    if(!accepted)return;
                }
                dialog.DialogResult=DialogResult.OK;dialog.Close();
            },180,true);confirm.Name="RenderConfirm";
            var cancel=UI.Button("返回修改",(s,e)=>{dialog.DialogResult=DialogResult.Cancel;dialog.Close();},130);cancel.Name="RenderCancel";
            dialog.AcceptButton=confirm;dialog.CancelButton=cancel;
            dialog.Shown+=(s,e)=>{names.Editor.SelectionLength=0;start.Focus();};
            layout.Controls.Add(UI.Row(confirm,cancel),0,5);StyleDialog(dialog);return dialog;
        }
    }
}
