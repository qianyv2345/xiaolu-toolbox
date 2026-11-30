using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        bool ReviewRenderFindings(Form owner,object result,bool mayContinue){
            using(var dialog=UI.Dialog(owner,"渲染前质检",840,540)){
                var layout=UI.Stack(dialog,46,0,50);layout.Controls.Add(UI.Label(Data.Text(result,"message"),740),0,0);
                var detail=new RoundedTextArea{Dock=DockStyle.Fill};detail.Editor.ReadOnly=true;
                detail.Editor.Text=String.Join(Environment.NewLine,Data.Items(Data.Get(result,"findings")).Select(x=>
                    Data.Text(x,"level")+" · "+Data.Text(x,"name")+" "+Data.Text(x,"track")+" "+Data.Text(x,"frame")+"　"+Data.Text(x,"description")+" "+Data.Text(x,"advice")));
                layout.Controls.Add(detail,0,1);
                var back=UI.Button("返回检查",(s,e)=>dialog.Close(),112,true);
                var proceed=UI.Button("接受警告并添加",(s,e)=>dialog.DialogResult=DialogResult.OK,166);
                layout.Controls.Add(mayContinue?UI.Row(back,proceed):UI.Row(back),0,2);dialog.CancelButton=back;
                StyleDialog(dialog);return dialog.ShowDialog(owner)==DialogResult.OK;
            }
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
                    string path=directoryPicker==null?PathPicker.ChooseFolder(dialog,title,old,Preferences.LastDirectory):directoryPicker(dialog,title,old);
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
