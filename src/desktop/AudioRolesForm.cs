using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        void OpenAudioRoles(){
            if(CurrentId==""){SetStatus("请先打开达芬奇项目。");return;}
            using(var form=CreateAudioRolesDialog())form.ShowDialog(this);
        }
        internal Form CreateAudioRolesDialog(Func<object,Task<object>> submit=null){
            string project=CurrentId;
            var prefs=Data.Obj(Preferences.Project(project));
            var overrides=new Dictionary<string,object>(Data.Obj(Data.Get(prefs,"audioRoles")));
            var form=UI.Dialog(this,"项目音轨角色",900,615);form.MinimumSize=new Size(760,500);
            var layout=UI.Stack(form,48,0,48,54);
            var title=UI.Label("读取当前时间线的轨道名称。",480);
            var read=UI.Button("读取当前时间线",null,150);
            layout.Controls.Add(UI.FlexRow(new Control[]{title,read},100,0),0,0);
            var grid=UI.Grid();grid.MultiSelect=false;grid.Name="AudioRoleTracks";
            UI.Column(grid,"track","轨道",50);UI.Column(grid,"name","轨道名称",140);UI.Column(grid,"role","当前角色",90);
            UI.Column(grid,"source","识别依据",100);UI.Column(grid,"state","轨道状态",78);
            layout.Controls.Add(grid,0,1);
            var role=UI.Combo(142,"按名称识别","对白","普通音效","环境音","背景音乐","定帧音效","未知","自定义");
            var custom=UI.Text(125);custom.Enabled=false;
            role.SelectedIndexChanged+=(s,e)=>custom.Enabled=role.Text=="自定义";
            var save=UI.Button("保存所选轨道",null,135,true);
            layout.Controls.Add(UI.FlexRow(new Control[]{UI.Label("项目角色",78),role,custom,save},0,0,100,0),0,2);
            var status=UI.Label("项目指定按音轨编号跨集复用，定帧会避开对白轨。",600);status.Dock=DockStyle.Fill;
            layout.Controls.Add(status,0,3);
            bool working=false;
            Func<Task> reload=async()=>{
                if(working)return;working=true;read.Enabled=save.Enabled=false;
                try{
                    CheckContext(project);grid.Rows.Clear();var args=Data.Map("overrides",overrides);
                    var result=submit==null?await RunCommand("audio_roles",args,false):await submit(args);
                    CheckContext(project);if(result==null)throw new InvalidOperationException(statusLabel.Text);
                    foreach(var track in Data.Items(Data.Get(result,"tracks"))){
                        string state=Data.Get(track,"locked")==null||Data.Get(track,"enabled")==null?"未核实":
                            Data.Bool(track,"locked")?"已锁定":Data.Bool(track,"enabled")?"已启用":"已禁用";
                        int row=grid.Rows.Add("A"+Data.Number(track,"index"),Data.Text(track,"name"),Data.Text(track,"role"),Data.Text(track,"roleSource"),state);
                        grid.Rows[row].Tag=Data.Text(track,"index");
                    }
                    title.Text="当前时间线　"+Data.Text(result,"name");status.Text="项目指定按音轨编号跨集复用，定帧会避开对白轨。";
                }catch(Exception ex){status.Text=ex.Message;}
                finally{working=false;read.Enabled=true;save.Enabled=grid.Rows.Count>0;}
            };
            grid.SelectionChanged+=(s,e)=>{
                if(grid.CurrentRow==null||grid.CurrentRow.Tag==null)return;
                object val;string key=(string)grid.CurrentRow.Tag;
                string value=overrides.TryGetValue(key,out val)?Convert.ToString(val):"按名称识别";
                int hit=role.Items.IndexOf(value);role.SelectedIndex=hit>=0?hit:role.Items.Count-1;
                custom.Text=hit<0?value:"";
            };
            save.Click+=async(s,e)=>{
                if(working||grid.CurrentRow==null||grid.CurrentRow.Tag==null)return;
                try{
                    CheckContext(project);string key=(string)grid.CurrentRow.Tag;
                    string value=role.Text=="自定义"?custom.Text.Trim():role.Text;
                    if(value.Length==0||value.Length>40)throw new InvalidOperationException("请输入 1 至 40 字的角色名称。");
                    var next=new Dictionary<string,object>(overrides);
                    if(role.SelectedIndex==0)next.Remove(key);else next[key]=value;
                    var current=Data.Obj(Preferences.Project(project));current["audioRoles"]=next;Preferences.Projects[project]=current;
                    Preferences.Save();overrides=next;await reload();
                }catch(Exception ex){status.Text=ex.Message;}
            };
            read.Click+=async(s,e)=>await reload();form.Shown+=async(s,e)=>await reload();
            form.FormClosing+=(s,e)=>{if(working)e.Cancel=true;};StyleDialog(form);return form;
        }
    }
}
