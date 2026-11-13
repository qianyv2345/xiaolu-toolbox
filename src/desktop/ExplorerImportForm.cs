using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        readonly Queue<Tuple<string,string>> explorerFiles=new Queue<Tuple<string,string>>();
        ExplorerImport explorerImport;
        internal void EnableExplorerImport(string initial,string category=""){
            explorerImport=new ExplorerImport((path,kind)=>QueueImport(path,kind));
            if(initial!=null)QueueImport(initial,category);
            FormClosed+=(s,e)=>explorerImport.Dispose();
        }
        void QueueImport(string path,string category=""){lock(explorerFiles){if(upgradeExitRequested||exiting)throw new InvalidOperationException("工具箱正在切换版本，请稍后重新导入。");explorerFiles.Enqueue(Tuple.Create(path,ExplorerImport.Category(category)));}}
        async Task ProcessExplorerImport(){
            if(busy||polling||exiting||upgradeExitRequested)return;
            Tuple<string,string> request;lock(explorerFiles){if(explorerFiles.Count==0)return;request=explorerFiles.Dequeue();}string path=request.Item1,category=request.Item2;busy=true;
            try{
                ExplorerImport.Validate(path);
                var snapshot=await Backend.Call("snapshot","");ApplySnapshot(snapshot);
                string project=Data.Text(snapshot,"projectId");if(project=="")throw new InvalidOperationException("请先打开达芬奇 Studio 项目，并启用本地外部脚本连接，然后重新右键导入。");
                string target=ResolveImportTarget(category,project);
                var result=await Backend.Call("import_media",project,Data.Map("path",path,"targetId",target,"category",category));
                string message=Data.Text(result,"message");SetStatus(message);
                Notify(category=="music"?"添加到达芬奇音乐":category=="sfx"?"添加到达芬奇音效":"添加到达芬奇",Path.GetFileName(path)+"\n"+message);
            }catch(Exception error){
                string message="单素材导入未完成："+error.Message;SetStatus(message);Restore();
                MessageBox.Show(this,Path.GetFileName(path)+"\n"+message,"添加到达芬奇",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            }finally{busy=false;}
        }
    }
}
