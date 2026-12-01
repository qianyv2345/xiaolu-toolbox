using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed class BinClip {
        internal string Id,Name,Added;
        internal DateTime? AddedTime;
        internal static BinClip Read(object data){
            string raw=Data.Text(data,"added");DateTime date;
            var cultures=new[]{CultureInfo.CurrentCulture,CultureInfo.InvariantCulture,CultureInfo.GetCultureInfo("zh-CN")};
            DateTime? time=null;
            foreach(var culture in cultures)if(DateTime.TryParse(raw,culture,DateTimeStyles.AllowWhiteSpaces,out date)){time=date;break;}
            return new BinClip{Id=Data.Text(data,"id"),Name=Data.Text(data,"name"),Added=raw,AddedTime=time};
        }
    }
    internal sealed partial class MainForm {
        void OpenMediaBin(){
            if(CurrentId==""){SetStatus("请先连接达芬奇并打开项目。");return;}
            using(var form=CreateMediaBinDialog())form.ShowDialog(this);
        }
        internal Form CreateMediaBinDialog(Func<string,object,Task<object>> submit=null){
            string project=CurrentId,loadedFolder="";
            var form=UI.Dialog(this,"媒体池素材查找",950,640);form.MinimumSize=new Size(760,500);
            var layout=UI.Stack(form,50,50,0,48);
            var folders=UI.Combo(320);folders.Items.Add(new MediaFolder{Id="",Path="达芬奇当前素材箱"});
            folders.Items.AddRange(Folders.Cast<object>().ToArray());folders.SelectedIndex=0;
            var read=UI.Button("读取素材",null,112,true);
            var smart=UI.Button("智能排序",(s,e)=>{using(var child=CreateMediaSortDialog())child.ShowDialog(form);},116);
            layout.Controls.Add(UI.FlexRow(new Control[]{UI.Label("素材箱",65),folders,read,smart},0,100,0,0),0,0);
            var filter=UI.Text(220);var sort=UI.Combo(160,"最新加入优先","按素材名称");var locate=UI.Button("在媒体池定位",null,140);
            layout.Controls.Add(UI.FlexRow(new Control[]{UI.Label("查找",50),filter,sort,locate},0,100,0,0),0,1);
            var grid=UI.Grid();grid.MultiSelect=false;grid.Name="MediaBinClips";UI.Column(grid,"name","素材名称",240);UI.Column(grid,"added","加入媒体池时间",150);layout.Controls.Add(grid,0,2);
            var status=UI.Label("选择素材箱后读取，只显示该文件夹的直属素材。",720);status.Dock=DockStyle.Fill;layout.Controls.Add(status,0,3);
            List<BinClip> clips=new List<BinClip>();bool working=false;
            Action display=()=>{
                var old=grid.CurrentRow==null?null:grid.CurrentRow.Tag as BinClip;
                var visible=clips.Where(c=>c.Name.IndexOf(filter.Text.Trim(),StringComparison.CurrentCultureIgnoreCase)>=0);
                var comparer=new NaturalComparer();
                visible=sort.SelectedIndex==0?visible.OrderByDescending(c=>c.AddedTime).ThenBy(c=>c.Name,comparer):visible.OrderBy(c=>c.Name,comparer);
                grid.SuspendLayout();try{
                    grid.Rows.Clear();
                    var rows=visible.Select(c=>{var row=new DataGridViewRow{Height=grid.RowTemplate.Height};row.CreateCells(grid,c.Name,c.Added==""?"未提供":c.Added);row.Tag=c;return row;}).ToArray();
                    if(rows.Length>0)grid.Rows.AddRange(rows);
                    if(old!=null){var match=rows.FirstOrDefault(row=>((BinClip)row.Tag).Id==old.Id);if(match!=null)grid.CurrentCell=match.Cells[0];}
                    locate.Enabled=!working&&rows.Length>0;
                }finally{grid.ResumeLayout();}
            };
            Func<string,object,Task<object>> call=submit??((action,args)=>RunCommand(action,args,false));
            read.Click+=async(s,e)=>{
                if(working)return;
                working=true;read.Enabled=folders.Enabled=locate.Enabled=false;status.Text="正在读取素材箱…";
                try{CheckContext(project);var folder=(MediaFolder)folders.SelectedItem;
                    var result=await call("media_bin_view",Data.Map("folderId",folder.Id));CheckContext(project);
                    if(result==null)throw new InvalidOperationException(statusLabel.Text);
                    loadedFolder=Data.Text(result,"folderId");clips=Data.Items(Data.Get(result,"rows")).Select(BinClip.Read).ToList();
                    int unknown=clips.Count(c=>!c.AddedTime.HasValue);
                    status.Text=Data.Text(result,"folder")+" · "+clips.Count+" 个条目"+(unknown>0?"，"+unknown+" 项缺少可识别的加入时间":"");
                }catch(Exception ex){clips.Clear();loadedFolder="";status.Text=ex.Message;}
                finally{working=false;read.Enabled=folders.Enabled=true;display();}
            };
            folders.SelectedIndexChanged+=(s,e)=>{clips.Clear();loadedFolder="";display();status.Text="点击读取素材以查看该素材箱。";};
            filter.TextChanged+=(s,e)=>display();sort.SelectedIndexChanged+=(s,e)=>display();
            locate.Click+=async(s,e)=>{
                if(working||grid.CurrentRow==null)return;
                try{CheckContext(project);var clip=(BinClip)grid.CurrentRow.Tag;
                    if(clip.Id=="")throw new InvalidOperationException("该素材未提供稳定标识，请按名称定位。");
                    working=true;read.Enabled=folders.Enabled=locate.Enabled=false;
                    var result=await call("media_bin_select",Data.Map("folderId",loadedFolder,"clipId",clip.Id));status.Text=result==null?statusLabel.Text:Data.Text(result,"message");
                }catch(Exception ex){status.Text=ex.Message;}finally{working=false;read.Enabled=folders.Enabled=true;display();}
            };
            grid.CellDoubleClick+=(s,e)=>{if(e.RowIndex>=0&&locate.Enabled)locate.PerformClick();};
            form.FormClosing+=(s,e)=>{if(working)e.Cancel=true;};display();StyleDialog(form);return form;
        }
    }
}
