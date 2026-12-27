using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
namespace Xiaolu.Desktop {
    internal static class SyncSources {
        internal static string[] Read(object data,string multiple,string legacy){
            var paths=Data.Items(Data.Get(data,multiple)).Select(Convert.ToString).Where(s=>!String.IsNullOrWhiteSpace(s)).ToArray();
            string old=Data.Text(data,legacy);return paths.Length>0?paths:String.IsNullOrWhiteSpace(old)?new string[0]:new[]{old};
        }
        internal static string Key(string path){return Path.GetFullPath(path.Trim().Replace('/','\\')).TrimEnd('\\');}
        internal static Dictionary<string,string> ReadTargets(object data,string name){
            var result=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            foreach(var item in Data.Items(Data.Get(data,name))){string source=Data.Text(item,"source"),target=Data.Text(item,"targetId");if(!String.IsNullOrWhiteSpace(source)&&!String.IsNullOrEmpty(target))result[Key(source)]=target;}
            return result;
        }
        internal static object[] Mappings(IEnumerable<string> sources,IDictionary<string,string> targets){
            var result=new List<object>();foreach(string source in sources){string target;if(targets.TryGetValue(Key(source),out target)&&!String.IsNullOrEmpty(target))result.Add(Data.Map("source",source,"targetId",target));}return result.ToArray();
        }
        internal static string[] Validated(IEnumerable<string> paths,bool checkExists,IDictionary<string,string> targets=null,string defaultTarget=""){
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
                string a=defaultTarget,b=defaultTarget,value;
                if(targets!=null&&targets.TryGetValue(Key(result[i]),out value)&&!String.IsNullOrEmpty(value))a=value;
                if(targets!=null&&targets.TryGetValue(Key(result[j]),out value)&&!String.IsNullOrEmpty(value))b=value;
                if(a==b&&String.Equals(RootName(result[i]),RootName(result[j]),StringComparison.OrdinalIgnoreCase))throw new InvalidOperationException("同名源文件夹请指定不同的媒体池父目录："+RootName(result[i]));
            }
            return result.ToArray();
        }
        static string RootName(string path){string name=Path.GetFileName(path.TrimEnd('\\'));return String.IsNullOrEmpty(name)?path.Substring(0,1)+"盘":name;}
    }
    internal sealed partial class MainForm {
        readonly List<string> syncSources=new List<string>();
        Dictionary<string,string> syncSourceTargets=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
        struct SyncGridItem {
            internal string Kind,Path,Target,Status;
            internal string Value(int column){return column==0?Kind:column==1?Path:column==2?Target:Status;}
            internal bool Update(object item){
                string kind=Data.Text(item,"kind"),path=Data.Text(item,"path"),target=Data.Text(item,"target"),status=Data.Text(item,"status");
                if(Kind==kind&&Path==path&&Target==target&&Status==status)return false;
                Kind=kind;Path=path;Target=target;Status=status;
                return true;
            }
        }
        SyncGridItem[] syncGridItems=new SyncGridItem[0];
        bool SyncGridVisible {get{return syncGrid.Visible&&WindowState!=FormWindowState.Minimized;}}
        void InitializeSyncGrid(){
            syncGrid.VirtualMode=true;
            syncGrid.CellValueNeeded+=(sender,args)=>{
                if(args.RowIndex>=0&&args.RowIndex<syncGridItems.Length)args.Value=syncGridItems[args.RowIndex].Value(args.ColumnIndex);
            };
            bool wasVisible=SyncGridVisible;
            EventHandler checkVisibility=(sender,args)=>{
                bool visible=SyncGridVisible;
                if(visible&&!wasVisible)nextPollUtc=DateTime.MinValue;
                wasVisible=visible;
            };
            syncGrid.VisibleChanged+=checkVisibility;
            SizeChanged+=checkVisibility;
        }
        void UpdateSyncRows(object[] rows){
            bool resized=rows.Length!=syncGridItems.Length;
            if(resized)Array.Resize(ref syncGridItems,rows.Length);
            int first=-1,last=-1;
            for(int index=0;index<rows.Length;index++){
                if(!syncGridItems[index].Update(rows[index]))continue;
                if(first<0)first=index;
                last=index;
            }
            if(resized)syncGrid.RowCount=rows.Length;
            if(first<0||!SyncGridVisible)return;
            if(first==last)syncGrid.InvalidateRow(first);
            else syncGrid.Invalidate();
        }
        void SetSyncSources(IEnumerable<string> paths) {
            if (syncSources.SequenceEqual(paths)) return;
            syncSources.Clear();
            syncSources.AddRange(paths);
            syncSource.Text = syncSources.Count > 1
                ? "已选择 " + syncSources.Count + " 个文件夹：" + String.Join("；", syncSources)
                : syncSources.FirstOrDefault() ?? "";
        }

        void EditSyncSources() {
            if (syncState == "running" || busy || checkingSources != null || CurrentId == "") return;
            string project = CurrentId;
            using (var dialog = new SyncSourcesDialog(this, CurrentPalette, syncSources, Folders, syncSourceTargets, syncTargetId)) {
                if (dialog.ShowDialog(this) != DialogResult.OK) return;
                if (CurrentId != project || syncState == "running" || busy || checkingSources != null) {
                    SetStatus("达芬奇项目或同步状态已变化，请重新选择同步源文件夹。");
                    return;
                }
                try {
                    var request = new SyncRequest(project, syncTargetId, (int)syncInterval.Value, dialog.Sources, dialog.Targets);
                    request.CheckTargets(Folders, false);
                    request.Save(Preferences);
                    syncConfigurationError = "";
                    syncSourceTargets = dialog.Targets;
                    SetSyncSources(dialog.Sources);
                    UpdateSyncControls();
                } catch (Exception error) {
                    SetStatus("未保存新的源文件夹设置。" + error.Message);
                }
            }
        }
    }
    internal sealed class SyncSourcesDialog:ThemedForm {
        readonly DataGridView grid;readonly Label message;readonly List<MediaFolder> folders;readonly string defaultTarget;internal string[] Sources;
        internal Dictionary<string,string> Targets;
        internal SyncSourcesDialog(Form owner,Palette palette,IEnumerable<string> current,IEnumerable<MediaFolder> available=null,IDictionary<string,string> targets=null,string commonTarget=""){
            folders=(available??new MediaFolder[0]).ToList();defaultTarget=commonTarget;Targets=new Dictionary<string,string>(targets??new Dictionary<string,string>(),StringComparer.OrdinalIgnoreCase);
            Icon=owner.Icon;Text="源文件夹与同步目录";Font=new Font("Microsoft YaHei UI",10);Size=new Size(1000,620);MinimumSize=new Size(800,500);StartPosition=FormStartPosition.CenterParent;ShowInTaskbar=false;
            var layout=UI.Stack(this,62,0,56,52,58);layout.Controls.Add(new Label{Text="每个源文件夹可单独指定媒体池父目录；未指定时使用主界面目标。\n同步到目标下的同名文件夹，保留子目录层级；不会移动原有素材。",Dock=DockStyle.Fill},0,0);
            grid=UI.Grid();grid.Name="SyncSourcesGrid";((RoundedGrid)grid).EmptyMessage="点击「添加文件夹」选择同步源，可一次选择多个文件夹。";UI.Column(grid,"path","源文件夹",58);UI.Column(grid,"target","达芬奇媒体池父目录",42);foreach(string path in current)AddSource(path);layout.Controls.Add(grid,0,1);
            var destination=UI.Combo(460);destination.Name="SyncSourceDestination";
            destination.Items.Add(new MediaFolder{Id="",Path="使用主界面目标目录"});destination.Items.AddRange(folders.ToArray());destination.SelectedIndex=0;
            Action showSelection=()=>{if(grid.SelectedRows.Count==1){string id;Targets.TryGetValue(SyncSources.Key(Convert.ToString(grid.SelectedRows[0].Cells[0].Value)),out id);int found=folders.FindIndex(f=>f.Id==id);destination.SelectedIndex=String.IsNullOrEmpty(id)?0:found<0?-1:found+1;}};
            grid.SelectionChanged+=(s,e)=>showSelection();Shown+=(s,e)=>showSelection();
            var apply=UI.Button("应用到选中",(s,e)=>{
                var chosen=destination.SelectedItem as MediaFolder;if(chosen==null||grid.SelectedRows.Count==0){message.Text="请先选择源文件夹和目标目录。";return;}
                foreach(DataGridViewRow row in grid.SelectedRows){string path=Convert.ToString(row.Cells[0].Value),key=SyncSources.Key(path);if(chosen.Id=="")Targets.Remove(key);else Targets[key]=chosen.Id;row.Cells[1].Value=DestinationLabel(path);}
                message.Text="已设置 "+grid.SelectedRows.Count+" 个源文件夹；点击确定保存。";
            },140);apply.Name="ApplySyncDestination";
            var mappingRow=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=3,RowCount=1,Margin=Padding.Empty};mappingRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,110));mappingRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));mappingRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute,150));
            mappingRow.Controls.Add(UI.Label("选中项的目标",105),0,0);mappingRow.Controls.Add(new RoundedInputFrame(destination){Dock=DockStyle.Top},1,0);mappingRow.Controls.Add(apply,2,0);layout.Controls.Add(mappingRow,0,2);
            var add=UI.Button("添加文件夹",async(s,e)=>{
                try{
                    string initial=grid.Rows.Count==0?Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments,Environment.SpecialFolderOption.DoNotVerify):Convert.ToString(grid.Rows[0].Cells[0].Value);
                    string[] paths=await PathPicker.ChooseFoldersAsync(this,"选择同步源文件夹（Ctrl / Shift 可多选）",initial);if(paths==null||IsDisposed||!Visible)return;
                    var selected=new HashSet<string>(Rows().Select(SyncSources.Key),StringComparer.OrdinalIgnoreCase);foreach(string path in paths)if(selected.Add(SyncSources.Key(path)))AddSource(path);message.Text="已选择 "+grid.Rows.Count+" 个文件夹。";
                }catch(Exception error){if(!IsDisposed)message.Text=error.Message;}
            },140);
            var remove=UI.Button("移除选中",(s,e)=>{foreach(int index in grid.SelectedRows.Cast<DataGridViewRow>().Select(row=>row.Index).OrderByDescending(i=>i))grid.Rows.RemoveAt(index);},120);
            var clear=UI.Button("清空",(s,e)=>grid.Rows.Clear(),90);
            var confirm=UI.Button("确定",null,110,true);
            confirm.Click+=async(s,e)=>{
                var paths=Rows().ToArray();
                grid.Enabled=destination.Enabled=apply.Enabled=add.Enabled=remove.Enabled=clear.Enabled=confirm.Enabled=false;
                try{
                    message.Text="正在检查所选源文件夹…";
                    Sources=paths.Length==0?paths:await Task.Run(()=>SyncSources.Validated(paths,true,Targets,defaultTarget));
                    if(IsDisposed||!Visible)return;
                    var retained=new HashSet<string>(Sources.Select(SyncSources.Key),StringComparer.OrdinalIgnoreCase);foreach(string key in Targets.Keys.ToArray())if(!retained.Contains(key))Targets.Remove(key);
                    foreach(var pair in Targets)if(!folders.Any(f=>f.Id==pair.Value))throw new InvalidOperationException("已指定的媒体池目录不可用，请重新选择："+pair.Key);
                    DialogResult=DialogResult.OK;Close();
                }catch(Exception error){if(!IsDisposed)message.Text=error.Message;}
                finally{if(!IsDisposed)grid.Enabled=destination.Enabled=apply.Enabled=add.Enabled=remove.Enabled=clear.Enabled=confirm.Enabled=true;}
            };
            var cancel=UI.Button("取消",(s,e)=>{DialogResult=DialogResult.Cancel;Close();},100);
            AcceptButton=confirm;CancelButton=cancel;
            layout.Controls.Add(UI.Row(add,remove,clear,confirm,cancel),0,3);message=new Label{Dock=DockStyle.Fill,AutoEllipsis=false};layout.Controls.Add(message,0,4);palette.Apply(this);ApplyWindowTheme(palette);
        }
        void AddSource(string path){grid.Rows.Add(path,DestinationLabel(path));}
        string DestinationLabel(string path){string target;if(!Targets.TryGetValue(SyncSources.Key(path),out target)||String.IsNullOrEmpty(target))return "使用主界面目标目录";var folder=folders.FirstOrDefault(f=>f.Id==target);return folder==null?"目录不可用，请重新选择":folder.Path;}
        IEnumerable<string> Rows(){return grid.Rows.Cast<DataGridViewRow>().Select(row=>Convert.ToString(row.Cells[0].Value));}
    }
}
