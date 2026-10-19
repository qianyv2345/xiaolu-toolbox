using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Windows.Forms;
namespace Xiaolu.Desktop {
    internal static class SyncSources {
        internal static string[] Read(object data,string multiple,string legacy){
            var paths=Data.Items(Data.Get(data,multiple)).Select(Convert.ToString).Where(s=>!String.IsNullOrWhiteSpace(s)).ToArray();
            string old=Data.Text(data,legacy);return paths.Length>0?paths:String.IsNullOrWhiteSpace(old)?new string[0]:new[]{old};
        }
        internal static string[] Validated(IEnumerable<string> paths,bool checkExists){
            var result=new List<string>();
            foreach(string item in paths){
                if(String.IsNullOrWhiteSpace(item))continue;
                if(!Path.IsPathRooted(item))throw new InvalidOperationException("请选择绝对路径的源文件夹。");
                string path=Path.GetFullPath(item.Trim().Replace('/','\\'));if(path.Length>Path.GetPathRoot(path).Length)path=path.TrimEnd('\\');
                if(checkExists&&!Directory.Exists(path))throw new InvalidOperationException("源文件夹不存在："+path);
                if(!result.Contains(path,StringComparer.OrdinalIgnoreCase))result.Add(path);
            }
            if(result.Count==0)throw new InvalidOperationException("请至少选择一个源文件夹。");
            for(int i=0;i<result.Count;i++)for(int j=0;j<i;j++){
                string left=result[i].TrimEnd('\\')+"\\",right=result[j].TrimEnd('\\')+"\\";
                if(left.StartsWith(right,StringComparison.OrdinalIgnoreCase)||right.StartsWith(left,StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("源文件夹互相包含，请只选择父文件夹："+result[i]+" 和 "+result[j]);
                if(String.Equals(RootName(result[i]),RootName(result[j]),StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("源文件夹同名，会混入同一个媒体池目录，请先区分名称："+RootName(result[i]));
            }
            return result.ToArray();
        }
        static string RootName(string path){string name=Path.GetFileName(path.TrimEnd('\\'));return String.IsNullOrEmpty(name)?path.Substring(0,1)+"盘":name;}
    }
    internal sealed partial class MainForm {
        readonly List<string> syncSources=new List<string>();
        void SetSyncSources(IEnumerable<string> paths){syncSources.Clear();syncSources.AddRange(paths);syncSource.Text=syncSources.Count>1?"已选择 "+syncSources.Count+" 个文件夹："+String.Join("；",syncSources):syncSources.FirstOrDefault()??"";}
        void EditSyncSources(){
            if(syncState=="running"||busy)return;
            using(var dialog=new SyncSourcesDialog(this,CurrentPalette,syncSources)){
                if(dialog.ShowDialog(this)!=DialogResult.OK)return;SetSyncSources(dialog.Sources);if(!String.IsNullOrEmpty(CurrentId))SaveProjectSync();
            }
        }
    }
    internal sealed class SyncSourcesDialog:ThemedForm {
        readonly DataGridView grid;readonly Label message;internal string[] Sources;
        internal SyncSourcesDialog(Form owner,Palette palette,IEnumerable<string> current){
            Icon=owner.Icon;Text="选择同步源文件夹";Font=new Font("Microsoft YaHei UI",10);Size=new Size(900,510);MinimumSize=new Size(700,400);StartPosition=FormStartPosition.CenterParent;ShowInTaskbar=false;
            var layout=UI.Stack(this,48,0,52,48);layout.Controls.Add(UI.Label("可一次多选，也可以分批添加；每个源目录保留自己的名称和层级。",820),0,0);
            grid=UI.Grid();grid.Name="SyncSourcesGrid";UI.Column(grid,"path","源文件夹",800);foreach(string path in current)grid.Rows.Add(path);layout.Controls.Add(grid,0,1);
            var add=UI.Button("添加文件夹",(s,e)=>{
                try{
                    string initial=grid.Rows.Count==0?Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments):Convert.ToString(grid.Rows[0].Cells[0].Value);
                    string[] paths=FolderPicker.ChooseMany(this,"选择同步源文件夹（Ctrl / Shift 可多选）",initial);if(paths==null)return;
                    var selected=Rows().Concat(paths).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();grid.Rows.Clear();foreach(string path in selected)grid.Rows.Add(path);message.Text="已选择 "+grid.Rows.Count+" 个文件夹。";
                }catch(Exception error){message.Text=error.Message;}
            },140);
            var remove=UI.Button("移除选中",(s,e)=>{foreach(int index in grid.SelectedRows.Cast<DataGridViewRow>().Select(row=>row.Index).OrderByDescending(i=>i))grid.Rows.RemoveAt(index);},120);
            var clear=UI.Button("清空",(s,e)=>grid.Rows.Clear(),90);
            var confirm=UI.Button("确定",(s,e)=>{try{Sources=grid.Rows.Count==0?new string[0]:SyncSources.Validated(Rows(),true);DialogResult=DialogResult.OK;Close();}catch(Exception error){message.Text=error.Message;}},110,true);
            var cancel=UI.Button("取消",(s,e)=>{DialogResult=DialogResult.Cancel;Close();},100);
            layout.Controls.Add(UI.Row(add,remove,clear,confirm,cancel),0,2);message=new Label{Dock=DockStyle.Fill,AutoEllipsis=true};layout.Controls.Add(message,0,3);palette.Apply(this);ApplyWindowTheme(palette);
        }
        IEnumerable<string> Rows(){return grid.Rows.Cast<DataGridViewRow>().Select(row=>Convert.ToString(row.Cells[0].Value));}
    }
}
