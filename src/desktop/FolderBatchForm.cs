using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        TextBox batchParent,batchInput,batchPrefix,batchSuffix;
        ComboBox batchMode;NumericUpDown batchDigits;
        DataGridView batchGrid;Label batchHint,batchMessage;
        SoftButton batchCreate;
        System.Windows.Forms.Timer batchPreviewTimer;
        int batchRevision;
        bool batchPreviewing;
        readonly List<Control> batchInputs=new List<Control>();
        bool batchRunning;

        void BuildFileTools(){
            var layout=UI.Stack(Page("文件工具"),50,260,0,38);
            batchMode=UI.Combo(260,"编号范围","自定义名称（每行一个）");
            var header=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,Margin=Padding.Empty};
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));header.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,280));
            header.Controls.Add(new Label{Text="文件工具 · 批量新建文件夹",Dock=DockStyle.Fill,Font=new Font(Font.FontFamily,18,FontStyle.Bold)},0,0);
            header.Controls.Add(UI.Row(batchMode),1,0);layout.Controls.Add(header,0,0);
            RoundCardPanel batchCard;
            var cardTable=UI.CardStack(out batchCard,16,10,true,12,46,74,46,26,48);
            batchParent=UI.Text(300);
            var browse=UI.Button("选择目录",async(s,e)=>{try{string path=await PathPicker.ChooseFolderAsync(this,"选择新文件夹的存放目录",batchParent.Text);if(path!=null)batchParent.Text=path;}catch(Exception error){SetStatus(error.Message);}},120);
            browse.Icon=Icons.Folder;
            cardTable.Controls.Add(UI.FlexRow(new Control[]{UI.Label("目标目录",100),batchParent,browse},0,100,0),0,0);
            // A multiline field needs its own tall frame; ordinary input rows are single-line.
            var inputCard=new RoundedTextArea{Margin=new Padding(0,4,8,4)};batchInput=inputCard.Editor;batchInput.Text="1-3,6-8";
            var inputRow=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=2,RowCount=1,Margin=Padding.Empty};
            inputRow.RowStyles.Add(new RowStyle(SizeType.Percent,100));
            inputRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,108));inputRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
            inputRow.Controls.Add(UI.Label("编号 / 名称",100),0,0);
            inputRow.Controls.Add(inputCard,1,0);cardTable.Controls.Add(inputRow,0,1);
            batchPrefix=UI.Text(160);batchSuffix=UI.Text(160);batchDigits=UI.Number(1,1,9,76);
            cardTable.Controls.Add(UI.Row(UI.Label("名称前缀",100),batchPrefix,UI.Label("后缀",48),batchSuffix,UI.Label("编号位数",86),batchDigits),0,2);
            batchHint=new Label{Dock=DockStyle.Fill,Text="编号示例：1-3,6-8 或 1.2.3",Padding=new Padding(0,4,0,0)};
            cardTable.Controls.Add(batchHint,0,3);
            batchCreate=UI.Button("创建勾选文件夹",async(s,e)=>await CreateFolderBatchAsync(),160,true);batchCreate.Enabled=false;
            var select=UI.Button("勾选可创建",(s,e)=>SelectFolderBatch(true),120);
            var clear=UI.Button("取消勾选",(s,e)=>SelectFolderBatch(false),100);
            cardTable.Controls.Add(UI.WrapRow(48,batchCreate,select,clear,UI.Button("打开目标目录",(s,e)=>{if(Directory.Exists(batchParent.Text))OpenFolder(batchParent.Text);else batchMessage.Text="目标目录不存在，请先选择已有文件夹。";},140)),0,4);
            layout.Controls.Add(batchCard,0,1);
            batchGrid=UI.Grid();UI.CheckColumn(batchGrid);UI.Column(batchGrid,"name","文件夹名称",180);UI.Column(batchGrid,"path","完整路径",420);UI.Column(batchGrid,"state","状态",180);
            batchGrid.CellMouseDown+=(s,e)=>{if(!batchRunning&&e.RowIndex>=0&&e.ColumnIndex==0){var row=batchGrid.Rows[e.RowIndex];if(((FolderBatchItem)row.Tag).Ready)row.Cells[0].Value=!Convert.ToBoolean(row.Cells[0].Value);}};
            batchGrid.ColumnHeaderMouseClick+=(s,e)=>{if(!batchRunning&&e.ColumnIndex==0)SelectFolderBatch(batchGrid.Rows.Cast<DataGridViewRow>().Any(r=>((FolderBatchItem)r.Tag).Ready&&!Convert.ToBoolean(r.Cells[0].Value)));};
            layout.Controls.Add(batchGrid,0,2);
            batchMessage=new Label{Text="",Dock=DockStyle.Fill,Padding=new Padding(0,8,0,0),UseMnemonic=false,AutoEllipsis=true};
            layout.Controls.Add(batchMessage,0,3);
            batchInputs.AddRange(new Control[]{batchParent,batchMode,batchInput,batchPrefix,batchSuffix,batchDigits,browse,select,clear});
            batchPreviewTimer=new System.Windows.Forms.Timer{Interval=300};
            batchPreviewTimer.Tick+=async(s,e)=>{batchPreviewTimer.Stop();await PreviewFolderBatchAsync();};
            Disposed+=(s,e)=>{batchRevision++;batchPreviewTimer.Stop();batchPreviewTimer.Dispose();};
            foreach(var input in new[]{batchParent,batchInput,batchPrefix,batchSuffix})input.TextChanged+=(s,e)=>ScheduleFolderBatchPreview();
            batchDigits.ValueChanged+=(s,e)=>ScheduleFolderBatchPreview();
            batchMode.SelectedIndexChanged+=(s,e)=>{
                bool numbered=batchMode.SelectedIndex==0;
                batchPrefix.Enabled=batchSuffix.Enabled=batchDigits.Enabled=numbered;
                batchHint.Text=numbered?"编号示例：1-3,6-8 或 1.2.3":"每行一个文件夹名称。";
                ScheduleFolderBatchPreview();
            };
        }
        void ScheduleFolderBatchPreview(){
            if(batchRunning||batchGrid==null)return;
            batchRevision++;batchPreviewTimer.Stop();
            batchGrid.Rows.Clear();batchCreate.Enabled=false;
            if(String.IsNullOrWhiteSpace(batchParent.Text)){batchMessage.Text="请选择目标目录，名称列表会自动刷新。";return;}
            if(String.IsNullOrWhiteSpace(batchInput.Text)){batchMessage.Text="请输入编号范围或文件夹名称，列表会自动刷新。";return;}
            batchMessage.Text="正在更新预览…";batchPreviewTimer.Start();
        }
        void SelectFolderBatch(bool value){foreach(DataGridViewRow row in batchGrid.Rows)row.Cells[0].Value=value&&((FolderBatchItem)row.Tag).Ready;}
        async Task PreviewFolderBatchAsync(){
            if(batchRunning||IsDisposed||Disposing)return;
            batchPreviewTimer.Stop();
            if(batchPreviewing)return;
            int revision=batchRevision;batchPreviewing=true;
            batchGrid.Rows.Clear();batchCreate.Enabled=false;
            string input=batchInput.Text,parent=batchParent.Text,prefix=batchPrefix.Text,suffix=batchSuffix.Text;
            bool custom=batchMode.SelectedIndex==1;int digits=(int)batchDigits.Value;
            batchMessage.Text="正在检查名称和目标目录…";
            try{
                var plan=await Task.Run(()=>FolderBatch.Plan(parent,FolderBatch.Names(input,custom,prefix,suffix,digits)));
                if(IsDisposed||Disposing||revision!=batchRevision)return;
                foreach(var item in plan){int i=batchGrid.Rows.Add(item.Ready,item.Name,item.Path,item.State);batchGrid.Rows[i].Tag=item;}
                int ready=plan.Count(p=>p.Ready);batchCreate.Enabled=ready>0;
                batchMessage.Text="共 "+plan.Count+" 个名称，可创建 "+ready+" 个，已存在或同名冲突 "+(plan.Count-ready)+" 个。勾选后点击创建。";
            }catch(Exception error){if(!IsDisposed&&!Disposing&&revision==batchRevision)batchMessage.Text=error.Message;}
            finally{
                batchPreviewing=false;
                // Coalesce edits during a slow disk check; only one check runs at a time.
                if(!IsDisposed&&!Disposing&&revision!=batchRevision&&!batchRunning&&
                    !String.IsNullOrWhiteSpace(batchParent.Text)&&!String.IsNullOrWhiteSpace(batchInput.Text)){
                    batchPreviewTimer.Stop();batchPreviewTimer.Start();
                }
            }
        }
        async Task CreateFolderBatchAsync(){
            if(batchRunning||batchPreviewing||batchPreviewTimer.Enabled)return;
            var selected=batchGrid.Rows.Cast<DataGridViewRow>().Where(r=>Convert.ToBoolean(r.Cells[0].Value)&&((FolderBatchItem)r.Tag).Ready).ToArray();
            if(selected.Length==0){batchMessage.Text="请先勾选要创建的文件夹。";return;}
            batchRunning=true;batchCreate.Enabled=false;
            foreach(var input in batchInputs)input.Enabled=false;
            try{
                int created=0,skipped=0,failed=0;
                foreach(var row in selected){
                    var item=(FolderBatchItem)row.Tag;
                    string state=await Task.Run(()=>FolderBatch.Create(item));
                    if(IsDisposed)return;
                    item.State=state;row.Cells[0].Value=false;row.Cells[3].Value=state;
                    if(state=="已创建")created++;else if(state.StartsWith("失败"))failed++;else skipped++;
                    batchMessage.Text="已处理 "+(created+skipped+failed)+" / "+selected.Length+"；创建 "+created+"，跳过 "+skipped+"，失败 "+failed+"。";
                }
            }finally{
                batchRunning=false;
                if(!IsDisposed){
                    foreach(var input in batchInputs)input.Enabled=true;
                    batchPrefix.Enabled=batchSuffix.Enabled=batchDigits.Enabled=batchMode.SelectedIndex==0;
                    batchCreate.Enabled=batchGrid.Rows.Cast<DataGridViewRow>().Any(r=>((FolderBatchItem)r.Tag).Ready);
                }
            }
        }
    }
}
