using System;
using System.IO;
using System.Media;
using System.Windows.Forms;

// Separate executables give the isolation test two independent process trees.
internal static class AudioFixture {
    [STAThread]static void Main(string[] args){
        Application.EnableVisualStyles();
        using(var player=new SoundPlayer(args[0]))using(var form=new Form{Text=args[1],Width=320,Height=140}){
            form.Controls.Add(new Label{Dock=DockStyle.Fill,Text="应用声音隔离测试 · "+args[1],TextAlign=System.Drawing.ContentAlignment.MiddleCenter});
            var timer=new Timer{Interval=100};
            timer.Tick+=(s,e)=>{if(File.Exists(args[0]+".stop")){player.Stop();}if(File.Exists(args[0]+".min"))form.WindowState=FormWindowState.Minimized;if(File.Exists(args[0]+".rename"))form.Text=args[1]+" · 新标题";};
            form.Shown+=(s,e)=>{player.Load();player.PlayLooping();timer.Start();};
            Application.Run(form);timer.Dispose();
        }
    }
}
