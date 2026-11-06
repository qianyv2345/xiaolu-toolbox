using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using Xiaolu.Jianying;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        JianyingShortcuts confirmedJianyingShortcuts;
        bool ReadJianyingShortcuts(){
            try{
                string root=JianyingShortcuts.DefaultRoot;var names=JianyingShortcuts.Profiles(root);if(names.Length==0)throw new InvalidOperationException("找不到本机剪映快捷键配置，请先在剪映中保存快捷键方案。");
                using(var dialog=UI.Dialog(this,"剪映 · 读取本机快捷键",860,610)){
                    dialog.MinimumSize=new Size(760,520);var layout=UI.Stack(dialog,36,46,0,54);
                    var hint=new Label{Dock=DockStyle.Fill,UseMnemonic=false,Text="请选择剪映当前使用的已保存方案。"};layout.Controls.Add(hint,0,0);
                    var choice=UI.Combo(320,names);if(names.Contains(jianyingProfile.Text))choice.SelectedItem=jianyingProfile.Text;
                    layout.Controls.Add(UI.Row(UI.Label("本机方案",100),choice),0,1);
                    var grid=UI.Grid();UI.Column(grid,"action","操作",140);UI.Column(grid,"key","读取到的快捷键",220);layout.Controls.Add(grid,0,2);
                    var use=UI.Button("已核对，使用此方案",null,220,true);var close=UI.Button("取消",(s,e)=>dialog.Close(),100);layout.Controls.Add(UI.Row(use,close),0,3);
                    JianyingShortcuts result=null;bool accepted=false;Action refresh=()=>{try{result=JianyingShortcuts.Read(root,choice.Text);grid.Rows.Clear();string[] labels={"新建草稿","导入素材","导出","全选","删除"};for(int i=0;i<labels.Length;i++)grid.Rows.Add(labels[i],result.Bindings[JianyingShortcuts.Actions[i]]);use.Enabled=true;}catch(Exception error){result=null;grid.Rows.Clear();grid.Rows.Add("无法读取",error.Message);use.Enabled=false;}};
                    choice.SelectedIndexChanged+=(s,e)=>refresh();use.Click+=(s,e)=>{try{result.CheckUnchanged();confirmedJianyingShortcuts=result;string selected=result.Name;jianyingProfile.Items.Clear();jianyingProfile.Items.AddRange(names);jianyingProfile.SelectedItem=selected;accepted=true;dialog.Close();}catch(Exception error){hint.Text=error.Message;use.Enabled=false;}};StyleDialog(dialog);refresh();dialog.ShowDialog(this);return accepted;
                }
            }catch(Exception error){jianyingMessage.Text=error.Message;return false;}
        }
    }
}
