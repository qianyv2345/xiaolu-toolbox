using System;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        void ShowHeliosReferences(Action<ThemedForm> onShown=null){
            using(var dialog=new ThemedForm()){
                dialog.Icon=Icon;dialog.Text="Helios · 顺场表管理";dialog.Font=Font;dialog.Size=new Size(1000,650);dialog.MinimumSize=new Size(900,580);dialog.StartPosition=FormStartPosition.CenterParent;
                var layout=UI.Stack(dialog,54,46,46,52,0,64);
                layout.Controls.Add(new Label{Text="顺场表与匹配记录",Dock=DockStyle.Fill,Font=new Font(Font.FontFamily,17,FontStyle.Bold)},0,0);
                var project=UI.Text(420);project.Text=heliosDownloads.Project;
                var name=UI.Text(420);
                layout.Controls.Add(UI.Row(UI.Label("项目 ID",90),project),0,1);
                layout.Controls.Add(UI.Row(UI.Label("项目名称",90),name),0,2);
                var grid=UI.Grid();UI.Column(grid,"name","项目名称",210);UI.Column(grid,"file","表格文件",240);UI.Column(grid,"updated","更新时间",160);UI.Column(grid,"project","项目 ID",300);
                grid.ReadOnly=true;grid.MultiSelect=false;grid.SelectionMode=DataGridViewSelectionMode.FullRowSelect;
                bool loading=false;
                Action refresh=()=>{loading=true;try{grid.Rows.Clear();foreach(var item in heliosDownloads.References.Rows()){
                    var table=Data.Get(Data.Get(item,"state"),"table");string file=Data.Text(table,"file");if(file=="")file=Data.Text(Data.Get(item,"source"),"file");
                    grid.Rows.Add(Data.Text(item,"name"),file,Data.Text(item,"updated"),Data.Text(item,"project"));
                }grid.ClearSelection();}finally{loading=false;}};
                grid.SelectionChanged+=(s,e)=>{if(loading||grid.SelectedRows.Count==0)return;var row=grid.SelectedRows[0];project.Text=Convert.ToString(row.Cells["project"].Value);name.Text=Convert.ToString(row.Cells["name"].Value);};
                var note=new Label{Dock=DockStyle.Fill,AutoEllipsis=true,Text="项目 ID 可从网页地址 /projects/ 后复制。首次在插件连接工具箱；按项目自动读取，已有插件表格及选择会自动备份。\n数据独立保存在用户文档目录，升级不用重导。替换后在网页点击“同步工具箱”；解析有疑问时可在插件调整列对应。"};
                var import=UI.Button("导入 / 替换表格",async(s,e)=>{
                    using(var picker=new OpenFileDialog{Title="为指定 Helios 项目导入顺场表",Filter="顺场表 (*.xlsx;*.csv;*.tsv)|*.xlsx;*.csv;*.tsv",CheckFileExists=true}){
                        if(picker.ShowDialog(dialog)!=DialogResult.OK)return;
                        string id=project.Text.Trim(),title=name.Text.Trim(),path=picker.FileName;
                        layout.Enabled=false;
                        try{await Task.Run(()=>heliosDownloads.References.Import(id,title,path));refresh();note.Text="已保存："+Path.GetFileName(path)+"。请在对应项目网页点击“同步工具箱”读取；原始表格已复制，移动源文件不影响使用。";}
                        catch(Exception error){note.Text="导入失败："+error.Message;}
                        finally{layout.Enabled=true;}
                    }
                },155,true);
                layout.Controls.Add(UI.Row(import,UI.Button("刷新列表",(s,e)=>{try{refresh();}catch(Exception error){note.Text=error.Message;}},110),UI.Button("打开备份目录",(s,e)=>{Directory.CreateDirectory(heliosDownloads.References.Folder);OpenFolder(heliosDownloads.References.Folder);},145),UI.Button("更新插件固定目录",(s,e)=>{
                    try{
                        string bundled=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"Helios功能扩展"),target=Path.Combine(Settings.Folder,"Helios功能扩展");
                        if(!File.Exists(Path.Combine(bundled,"manifest.json")))throw new IOException("未找到随包 Helios功能扩展 文件夹，请保留完整安装包。");
                        Directory.CreateDirectory(target);
                        foreach(string file in Directory.GetFiles(bundled,"*",SearchOption.AllDirectories)){
                            string destination=Path.Combine(target,file.Substring(bundled.Length+1));Directory.CreateDirectory(Path.GetDirectoryName(destination));File.Copy(file,destination,true);
                        }
                        OpenFolder(target);note.Text="已更新固定目录："+target+"。首次加载此目录；以后只在扩展管理页重新加载，再刷新 Helios 网页。切换旧扩展前请先完成顺场表备份。";
                    }catch(Exception error){note.Text="更新失败："+error.Message;}
                },155)),0,3);
                layout.Controls.Add(grid,0,4);layout.Controls.Add(note,0,5);
                refresh();CurrentPalette.Apply(dialog);dialog.ApplyWindowTheme(CurrentPalette);if(onShown!=null)dialog.Shown+=(s,e)=>onShown(dialog);dialog.ShowDialog(this);
            }
        }
    }
}
