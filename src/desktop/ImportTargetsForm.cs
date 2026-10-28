using System;
using System.Linq;
using System.Collections.Generic;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        internal static string AutoImportTarget(string category,IEnumerable<MediaFolder> folders){
            string[] names=category=="music"?new[]{"音乐","配乐","背景音乐","BGM","Music"}:new[]{"音效","SFX","Sound Effects"};
            var matches=folders.Where(f=>names.Contains(f.Path.Split(new[]{" / "},StringSplitOptions.None).Last(),StringComparer.OrdinalIgnoreCase)).ToArray();
            if(matches.Length!=1)throw new InvalidOperationException(matches.Length==0?"没有找到音乐／音效目录，请在达芬奇 → 音乐／音效目录中选择。":"找到多个音乐／音效目录，请在工具箱中明确选择，避免添加到错误目录。");
            return matches[0].Id;
        }
        string ResolveImportTarget(string category,string project){
            if(category=="")return "";
            string id=Data.Text(Preferences.Project(project),category=="music"?"musicFolderId":"sfxFolderId");
            if(id=="")return AutoImportTarget(category,Folders);
            if(!Folders.Any(f=>f.Id==id))throw new InvalidOperationException("保存的目标目录已不存在，请重新选择音乐／音效目录。");
            return id;
        }
        async void OpenImportTargets(){
            if(busy||polling){SetStatus("正在处理其他任务，请稍候。");return;}busy=true;
            try{ApplySnapshot(await Backend.Call("snapshot",""));if(CurrentId=="")throw new InvalidOperationException("请先打开达芬奇项目。");
                using(var dialog=CreateImportTargetsDialog())dialog.ShowDialog(this);
            }catch(Exception error){SetStatus(error.Message);Notify("音乐／音效目录",error.Message);}finally{busy=false;}
        }
        internal Form CreateImportTargetsDialog(){
            string project=CurrentId;var dialog=UI.Dialog(this,"音乐／音效目录 · "+CurrentName,930,440);dialog.MinimumSize=dialog.Size;
            var layout=UI.Stack(dialog,48,56,56,80,52,0);
            layout.Controls.Add(UI.Label("选择达芬奇素材库目录；设置按当前项目保存。",820),0,0);
            var music=UI.Combo(650);var sfx=UI.Combo(650);
            foreach(var box in new[]{music,sfx}){box.Items.Add("自动判断（必须唯一）");box.Items.AddRange(Folders.ToArray());box.SelectedIndex=0;}
            Action<ComboBox,string> select=(box,key)=>{string id=Data.Text(Preferences.Project(project),key);int index=Folders.FindIndex(f=>f.Id==id);if(index>=0)box.SelectedIndex=index+1;else if(id!=""){box.Items.Add("原目录已失效，请重新选择");box.SelectedIndex=box.Items.Count-1;}};select(music,"musicFolderId");select(sfx,"sfxFolderId");
            layout.Controls.Add(UI.Row(UI.Label("音乐目录",100),music),0,1);layout.Controls.Add(UI.Row(UI.Label("音效目录",100),sfx),0,2);
            layout.Controls.Add(new Label{Dock=DockStyle.Fill,Text="自动判断只使用唯一的“音乐 / 配乐 / 背景音乐 / BGM / Music”或“音效 / SFX / Sound Effects”目录。\n同名目录超过一个时请手动选择；不会自行创建目录。",AutoSize=false},0,3);
            layout.Controls.Add(UI.Row(UI.Button("保存",(s,e)=>{try{CheckContext(project);if(new[]{music,sfx}.Any(box=>box.SelectedIndex>0&&!(box.SelectedItem is MediaFolder)))throw new InvalidOperationException("原目录已失效，请重新选择或改为自动判断。");var saved=Data.Obj(Preferences.Project(project));var updated=new Dictionary<string,object>(saved);updated["musicFolderId"]=(music.SelectedItem as MediaFolder)==null?"":((MediaFolder)music.SelectedItem).Id;updated["sfxFolderId"]=(sfx.SelectedItem as MediaFolder)==null?"":((MediaFolder)sfx.SelectedItem).Id;Preferences.Projects[project]=updated;try{Preferences.Save();}catch{Preferences.Projects[project]=saved;throw;}SetStatus("已保存当前项目的音乐／音效目录");dialog.Close();}catch(Exception error){MessageBox.Show(dialog,error.Message,"保存目录");}},110,true),UI.Button("关闭",(s,e)=>dialog.Close(),110)),0,4);
            StyleDialog(dialog);return dialog;
        }
    }
}
