using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed class CutHandleOperation {
        readonly Func<string,object,Task<object>> call;
        readonly string dir,token;
        object plan;
        int track;
        internal object ChoiceContext;
        internal CutHandleOperation(string root,Func<string,object,Task<object>> submit){
            token=Guid.NewGuid().ToString("N");dir=Path.Combine(root,token);call=submit;
        }
        internal string BackupName {get{return "余帧_操作前_"+token.Substring(0,10);}}
        internal async Task<object> Preview(int video,int lp,int rp,int ls,int rs){
            Directory.CreateDirectory(dir);plan=null;
            var args=Data.Obj(Data.Map("token",token,"dir",dir,"track",video,"lp",lp,"rp",rp,"ls",ls,"rs",rs));
            if(video>0&&ChoiceContext!=null){args["choiceTimeline"]=Data.Text(ChoiceContext,"timeline");args["choiceCut"]=Data.Get(ChoiceContext,"cut");}
            var result=await call("cut_preview",args);
            if(Data.Bool(result,"chooseTrack"))return result;
            track=Data.Number(result,"track");
            if(track<1||(video>0&&track!=video))throw new InvalidDataException("未能确认目标视频轨，请重新预览。");
            await Task.Run(()=>CutHandleProof.ValidateSource(dir,"preview",result,track));
            plan=result;SettingsFile.Write(Path.Combine(dir,"preview.json"),Data.Serialize(plan));
            return plan;
        }
        internal void Cancel(){File.WriteAllText(Path.Combine(dir,"cancel"),"cancel");}
        internal async Task<object> Recover(){return await call("cut_recover",Data.Map("token",token));}
        internal async Task<object> Apply(Action<string> report){
            if(plan==null)throw new InvalidOperationException("请重新预览");
            var rows=Data.Items(Data.Get(plan,"rows"));var args=Data.Map("token",token);
            for(int i=0;i<2;i++)CutHandleProof.WriteHelper(Path.Combine(dir,"side"+(i+1)+".fcpxml"),rows[i],plan,i==0);
            report("正在创建操作前副本和试剪副本");var copies=await call("cut_copy",args);
            SettingsFile.Write(Path.Combine(dir,"copies.json"),Data.Serialize(copies));
            await Task.Run(()=>CutHandleProof.ValidateSource(dir,"copy",plan,track));
            report("正在生成辅助视频并读取源帧映射");await call("cut_helpers",args);
            await Task.Run(()=>{
                for(int i=0;i<2;i++)CutHandleProof.ValidateHelper(Path.Combine(dir,"read"+(i+1)+".fcpxml"),rows[i],Data.Number(plan,"fps"),i==0);
                CutHandleProof.ValidateSource(dir,"before",plan,track);
            });
            report("正在试剪副本中覆盖目标视频并回读");var result=await call("cut_install",args);
            SettingsFile.Write(Path.Combine(dir,"result.json"),Data.Serialize(result));return result;
        }
    }
    internal sealed partial class MainForm {
        void OpenCutHandles(){
            if(CurrentId==""){SetStatus("请先连接达芬奇并打开项目。");return;}
            using(var f=CreateCutHandlesDialog())f.ShowDialog(this);
        }
        internal Form CreateCutHandlesDialog(){
            string project=CurrentId;
            var f=UI.Dialog(this,"无余帧转场辅助",800,530);f.MinimumSize=new Size(730,470);
            var layout=UI.Stack(f,50,50,50,0,52);
            var track=UI.Combo(195,"自动识别");track.Name="CutTrack";track.SelectedIndex=0;
            object choiceContext=null;object[] choices=new object[0];
            var lp=UI.Number(3,1,999,78);var rp=UI.Number(3,1,999,78);
            var ls=UI.Number(50,1,99,78);var rs=UI.Number(50,1,99,78);
            var link=new SoftCheckBox{Text="联动速度",AutoSize=true,Checked=true};
            layout.Controls.Add(UI.Row(UI.Label("目标视频轨",88),track,UI.Label("将播放头停在直切点，点击预览。",310)),0,0);
            layout.Controls.Add(UI.Row(UI.Label("前片源帧",90),lp,UI.Label("后片源帧",90),rp),0,1);
            layout.Controls.Add(UI.Row(UI.Label("前片速度 %",98),ls,UI.Label("后片速度 %",98),rs,link),0,2);
            var info=new RoundedTextArea{Dock=DockStyle.Fill};info.Editor.ReadOnly=true;
            info.Editor.Text="预览会检查播放头所在的全部视频轨。同帧有多个可用切点时，请选择目标轨。\r\n支持同为 24 或 25 fps 的普通视频，原声保留原位和原速。默认两侧各取 3 个源帧、速度 50%，可各留 3 帧。";layout.Controls.Add(info,0,3);
            var preview=UI.Button("预览切点",null,108,true);var apply=UI.Button("应用到试剪副本",null,158);
            var stop=UI.Button("取消操作",null,102);var recover=UI.Button("回到操作前副本",null,150);
            layout.Controls.Add(UI.Row(preview,apply,stop,recover),0,4);
            CutHandleOperation op=null;bool working=false,ready=false,recoverable=false;
            Action state=()=>{preview.Enabled=!working;apply.Enabled=ready&&!working;stop.Enabled=working&&op!=null;
                recover.Enabled=recoverable&&!working;track.Enabled=lp.Enabled=rp.Enabled=ls.Enabled=link.Enabled=!working;rs.Enabled=!working&&!link.Checked;};
            Action invalidate=()=>{ready=false;state();};
            foreach(var n in new[]{lp,rp,ls,rs})n.ValueChanged+=(s,e)=>invalidate();
            track.SelectedIndexChanged+=(s,e)=>invalidate();
            ls.ValueChanged+=(s,e)=>{if(link.Checked)rs.Value=ls.Value;};
            link.CheckedChanged+=(s,e)=>{if(link.Checked)rs.Value=ls.Value;invalidate();};
            Func<string,object,Task<object>> submit=async(action,args)=>{
                CheckContext(project);var data=await RunCommand(action,args,false);if(data==null)throw new InvalidOperationException(statusLabel.Text);return data;
            };
            preview.Click+=async(s,e)=>{
                if(working)return;working=true;ready=recoverable=false;
                op=new CutHandleOperation(Path.Combine(Settings.Folder,"余帧试剪"),submit);state();info.Editor.Text="正在读取切点和效果…";
                try{
                    int index=track.SelectedIndex,requested=index>0?Data.Number(choices[index-1],"track"):0;
                    op.ChoiceContext=requested>0?choiceContext:null;
                    var p=await op.Preview(requested,(int)lp.Value,(int)rp.Value,(int)ls.Value,(int)rs.Value);
                    if(Data.Bool(p,"chooseTrack")){
                        choiceContext=p;choices=Data.Items(Data.Get(p,"candidates"));track.Items.Clear();track.Items.Add("自动识别");
                        foreach(var c in choices)track.Items.Add("V"+Data.Number(c,"track")+" · "+Data.Text(c,"name"));
                        track.SelectedIndex=0;
                        info.Editor.Text=Data.Text(p,"name")+" · "+Data.Text(p,"tc")+" 在多条视频轨有直切点。请选择目标视频轨，再点预览。\r\n"+
                            String.Join("\r\n",choices.Select(c=>"V"+Data.Number(c,"track")+"　"+Data.Text(c,"left")+" → "+Data.Text(c,"right")));
                        return;
                    }
                    if(requested==0&&choices.Length>0){choices=new object[0];choiceContext=null;track.Items.Clear();track.Items.Add("自动识别");track.SelectedIndex=0;}
                    var rows=Data.Items(Data.Get(p,"rows"));
                    info.Editor.Text=Data.Text(p,"name")+" · V"+Data.Number(p,"track")+" · "+Data.Text(p,"tc")+"\r\n"+
                        String.Join("\r\n",rows.Select((v,i)=>(i==0?"前片尾部  ":"后片头部  ")+Data.Text(v,"name")+"　"+Data.Text(v,"pad")+" 源帧 / "+Data.Text(v,"speed")+"%　可用余帧 "+Data.Text(v,"extra")+
                            (Data.Items(Data.Get(v,"audioIds")).Length>0?"　保留关联音频 "+Data.Items(Data.Get(v,"audioIds")).Length+" 段":"")))+
                        (rows.Any(v=>Data.Items(Data.Get(v,"audioIds")).Length>0)?"\r\n试剪副本会把新画面连回原声。有关联的锁定音轨在调整关联时临时解锁，随即恢复锁定。":"")+
                        "\r\n应用后可在试剪副本中手动添加转场。";ready=true;
                }catch(Exception ex){choices=new object[0];choiceContext=null;track.Items.Clear();track.Items.Add("自动识别");track.SelectedIndex=0;info.Editor.Text=ex.Message;}finally{working=false;state();}
            };
            apply.Click+=async(s,e)=>{
                if(working||!ready||!UI.AskConfirm(f,CurrentPalette,"应用到时间线副本",info.Editor.Text+"\r\n将创建操作前副本、试剪副本和两条辅助视频时间线。","创建副本并应用"))return;
                working=true;ready=false;recoverable=true;state();
                try{var result=await op.Apply(msg=>info.Editor.Text=msg);info.Editor.Text=Data.Text(result,"message")+"\r\n操作前副本："+op.BackupName;}
                catch(Exception ex){info.Editor.Text=ex.Message+"\r\n如已创建副本，可回到「"+op.BackupName+"」。";}finally{working=false;state();}
            };
            stop.Click+=(s,e)=>{if(working){op.Cancel();stop.Enabled=false;info.Editor.Text="已请求取消，正在结束当前达芬奇调用。";}};
            recover.Click+=async(s,e)=>{if(working)return;working=true;state();try{info.Editor.Text=Data.Text(await op.Recover(),"message");}catch(Exception ex){info.Editor.Text=ex.Message;}finally{working=false;state();}};
            f.FormClosing+=(s,e)=>{if(working)e.Cancel=true;};state();StyleDialog(f);return f;
        }
    }
}
