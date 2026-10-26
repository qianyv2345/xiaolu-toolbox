using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        readonly Queue<string> explorerFiles=new Queue<string>();
        ExplorerImport explorerImport;
        internal void EnableExplorerImport(string initial){
            explorerImport=new ExplorerImport(path=>{lock(explorerFiles)explorerFiles.Enqueue(path);});
            if(initial!=null){lock(explorerFiles)explorerFiles.Enqueue(initial);}
            FormClosed+=(s,e)=>explorerImport.Dispose();
        }
        async Task ProcessExplorerImport(){
            if(busy||polling||exiting)return;
            string path;lock(explorerFiles){if(explorerFiles.Count==0)return;path=explorerFiles.Dequeue();}busy=true;
            try{
                ExplorerImport.Validate(path);
                var snapshot=await Backend.Call("snapshot","");ApplySnapshot(snapshot);
                string project=Data.Text(snapshot,"projectId");if(project=="")throw new InvalidOperationException("请先打开达芬奇 Studio 项目，并启用本地外部脚本连接，然后重新右键导入。");
                var result=await Backend.Call("import_media",project,Data.Map("path",path));
                string message=Data.Text(result,"message");SetStatus(message);
                tray.ShowBalloonTip(5000,"添加到达芬奇",Path.GetFileName(path)+"\n"+message,ToolTipIcon.Info);
            }catch(Exception error){
                string message="单素材导入未确认成功，请检查素材库后再重试："+error.Message;SetStatus(message);Restore();
                MessageBox.Show(this,Path.GetFileName(path)+"\n"+message,"添加到达芬奇",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            }finally{busy=false;}
        }
    }
}
