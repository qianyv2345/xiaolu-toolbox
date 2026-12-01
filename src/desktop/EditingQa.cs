using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    // Side-by-side trial uses the normal controls and connector, with a separate configuration.
    internal static class EditingQa {
        internal static readonly bool Requested=Array.IndexOf(Environment.GetCommandLineArgs(),"--editing-qa")==1;
        internal static string Project;
        internal static string Storage {get{return Path.Combine(Path.GetTempPath(),"XiaoluEditingQA",Project??"session");}}
        internal static bool Allows(string action){
            return action=="freeze_context"||action=="editing_qa_bins"||action=="media_bin_view"||action=="timeline_qc"||
                action=="timeline_qc_profile"||action=="timeline_qc_locate"||action=="exit"||action.StartsWith("cut_",StringComparison.Ordinal)||action.StartsWith("sort_",StringComparison.Ordinal);
        }
        internal static int Run(string root,string id){
            Guid parsed;if(!Guid.TryParseExact(id,"D",out parsed)||!Path.IsPathRooted(root))return 2;
            Project=id;Settings.Folder=Path.Combine(Path.GetFullPath(root),"settings");Settings.FilePath=Path.Combine(Settings.Folder,"设置.json");
            using(var form=new MainForm(null,true)){
                form.StartEditingQa();Application.Run(form);
            }
            return 0;
        }
    }
    internal sealed partial class MainForm {
        internal void StartEditingQa(){
            Text+=" · 隔离试用";Navigate("达芬奇");
            FormClosing+=(s,e)=>{exiting=true;e.Cancel=false;};
            bool checking=false;string bound=EditingQa.Project;
            var watch=new System.Windows.Forms.Timer{Interval=1000};
            Func<Task> check=async()=>{
                if(checking||exiting||busy)return;checking=true;
                try{
                    var ctx=await Backend.Call("freeze_context","");
                    if(Data.Text(ctx,"projectId")!=bound)throw new InvalidOperationException("请在达芬奇打开本次绑定的 QA 工程");
                    if(CurrentId!=bound){
                        var bins=await Backend.Call("editing_qa_bins",bound);Folders.Clear();
                        foreach(var b in Data.Items(Data.Get(bins,"folders")))Folders.Add(new MediaFolder{Id=Data.Text(b,"id"),Path=Data.Text(b,"path")});
                        Timelines.Clear();
                        foreach(var t in Data.Items(Data.Get(bins,"timelines")))Timelines.Add(new Timeline{Id=Data.Text(t,"id"),Index=Data.Number(t,"index"),
                            Name=Data.Text(t,"name"),Folder=Data.Text(t,"folder"),Output=Data.Text(t,"outputName"),Tracks=Data.Number(t,"tracks")});
                        BuildTimelineRows();
                        CurrentId=bound;CurrentName=Data.Text(ctx,"projectName");projectLabel.Text="隔离试用 · "+CurrentName;SetStatus("已连接独立 QA 工程");SetConnectionState("QA 已连接",BadgeTone.Success);
                    }
                    await PollSort(bound);
                }catch(Exception e){PauseSort("连接变化，轮询已暂停");CurrentId="";SetStatus(e.Message);}
                finally{checking=false;}
            };
            Shown+=async(s,e)=>{await check();if(!IsDisposed)watch.Start();};
            watch.Tick+=async(s,e)=>await check();FormClosed+=(s,e)=>watch.Dispose();
        }
    }
}
