using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using Xiaolu.Desktop;
internal static class SyncSourcesWorkbench {
    [STAThread]static void Main(string[] args){
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        var palette=Palette.Find(args.Length>0?args[0]:"浅樱粉");
        using(var owner=new Form{Icon=SystemIcons.Application}){
            var paths=new List<string>{@"D:\示例项目\生成",@"D:\示例项目\录屏",@"\\示例服务器\共享素材\音效"};
            for(int i=1;i<=36;i++)paths.Add(@"D:\示例项目\用于验证长路径与滚动的素材目录\第"+i+"集");
            var folders=new[]{new MediaFolder{Id="root",Path="Master"},new MediaFolder{Id="generated",Path="Master / 生成素材"},new MediaFolder{Id="recording",Path="Master / 录屏素材"},new MediaFolder{Id="audio",Path="Master / 音效"}};
            var targets=new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase){{SyncSources.Key(paths[0]),"generated"},{SyncSources.Key(paths[1]),"recording"}};
            using(var dialog=new SyncSourcesDialog(owner,palette,paths,folders,targets,"root")){
                dialog.ShowInTaskbar=true;dialog.StartPosition=FormStartPosition.CenterScreen;
                dialog.Shown+=(s,e)=>{
                    var selection=(ComboBox)dialog.Controls.Find("SyncSourceDestination",true)[0];
                    if(selection.SelectedIndex!=2)throw new Exception("Initial source destination was not restored");
                    WindowChrome.ShowWindow(dialog.Handle,5);
                };
                if(args.Length>1&&args[1]=="--min")dialog.Size=dialog.MinimumSize;
                Application.Run(dialog);
            }
        }
    }
}
