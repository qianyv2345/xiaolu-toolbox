using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        sealed class FusionTitleChoice {
            internal string Id, Label;
            public override string ToString(){return Label;}
        }

        static string FusionCarrier(int width,int height){
            if(width<1||width>8192||height<1||height>8192)throw new InvalidOperationException("模板分辨率无效。");
            string folder=Path.Combine(ResolveBackend.Root,"overlay-assets");
            Directory.CreateDirectory(folder);
            string path=Path.Combine(folder,"AI 标记 "+width+"x"+height+".png");
            if(File.Exists(path))return path;
            string temp=path+"."+Guid.NewGuid().ToString("N");
            try{
                using(var image=new Bitmap(width,height,PixelFormat.Format32bppArgb))image.Save(temp,ImageFormat.Png);
                File.Move(temp,path);
            }finally{if(File.Exists(temp))File.Delete(temp);}
            return path;
        }

        void BuildFusionOverlayPage(Form dialog,Panel page,List<Timeline> selected,string project,SoftButton mediaTab,SoftButton close){
            var layout=UI.Stack(page,48,48,54,0,72,50);
            layout.Padding=Padding.Empty;
            var source=UI.Combo(370);
            foreach(var timeline in Timelines.OrderBy(t=>t.Name,new NaturalComparer()))source.Items.Add(timeline);
            var title=UI.Combo(370);
            var grid=UI.Grid();
            UI.Column(grid,"timeline","目标时间线",150);
            UI.Column(grid,"track","目标轨道",134);
            UI.Column(grid,"result","检查 / 结果",470);
            grid.DefaultCellStyle.WrapMode=DataGridViewTriState.True;
            grid.RowTemplate.Height=46;
            var rows=new Dictionary<string,DataGridViewRow>();
            foreach(var timeline in selected){
                int index=grid.Rows.Add(timeline.Name,"","待检查");
                rows.Add(timeline.Id,grid.Rows[index]);
            }
            var preview=UI.Button("检查并预览",null,140);
            var apply=UI.Button("铺满 AI 标记",null,158,true);
            var reload=UI.Button("读取标题",null,120);
            var status=new Label{Dock=DockStyle.Fill,Text="请选择已经放好 Fusion 标题的模板时间线。",AutoEllipsis=true};
            var note=new Label{Dock=DockStyle.Fill,Text="支持静态 Text+ 标题。已铺满的时间线会跳过，有缺口时只补缺少的段落，保留已有标记。"};
            bool running=false;
            int width=0,height=0;
            string token="";
            var targetCanvases=new Dictionary<string,Size>();
            Action update=()=>{
                close.Enabled=mediaTab.Enabled=!running;
                source.Enabled=!running;
                reload.Enabled=!running&&source.SelectedItem!=null;
                title.Enabled=!running&&title.Items.Count>0;
                preview.Enabled=!running&&title.SelectedItem!=null;
                apply.Enabled=!running&&token!="";
            };
            Action reset=()=>{
                token="";
                targetCanvases.Clear();
                foreach(var row in rows.Values){row.Cells[1].Value="";row.Cells[2].Value="待检查";}
                update();
            };
            Func<Task> read=async()=>{
                var timeline=source.SelectedItem as Timeline;
                if(running||timeline==null)return;
                reset();running=true;title.Items.Clear();update();
                try{
                    CheckContext(project);
                    status.Text="正在读取模板时间线里的 Fusion 标题…";
                    var result=await Backend.Call("fusion_overlay_sources",project,Data.Map("timelineId",timeline.Id));
                    width=Data.Number(result,"width");height=Data.Number(result,"height");
                    foreach(var item in Data.Items(Data.Get(result,"items"))){
                        title.Items.Add(new FusionTitleChoice{Id=Data.Text(item,"id"),Label="V"+Data.Number(item,"track")+" · "+Data.Text(item,"name")});
                    }
                    if(title.Items.Count==1)title.SelectedIndex=0;
                    status.Text=title.Items.Count==0?"这条时间线没有可用的静态 Text+ 标题。"
                        :"请选择要复制的标题。混合模板按标题名称中的横屏或竖屏匹配目标。";
                }catch(Exception error){status.Text=error.Message;}
                finally{running=false;update();}
            };
            source.SelectedIndexChanged+=async(s,e)=>await read();
            reload.Click+=async(s,e)=>await read();
            title.SelectedIndexChanged+=(s,e)=>reset();
            preview.Click+=async(s,e)=>{
                var timeline=source.SelectedItem as Timeline;
                var clip=title.SelectedItem as FusionTitleChoice;
                if(running||timeline==null||clip==null)return;
                reset();running=true;update();
                try{
                    CheckContext(project);
                    status.Text="正在检查每集的分辨率、目标轨道和时长…";
                    var result=await Backend.Call("fusion_overlay_preview",project,Data.Map("timelineId",timeline.Id,"clipId",clip.Id,
                        "ids",selected.Select(t=>t.Id).ToArray(),"width",width,"height",height,"carrier",FusionCarrier(width,height)));
                    foreach(var item in Data.Items(Data.Get(result,"rows"))){
                        var row=rows[Data.Text(item,"id")];
                        int track=Data.Number(item,"track");
                        if(track>0){
                            row.Cells[1].Value="V"+track+(Data.Bool(item,"newTrack")?"（新建）":"");
                            int duration=Data.Number(item,"duration"),missing=Data.Number(item,"missingFrames");
                            row.Cells[2].Value=missing==duration?"从起点铺满 "+duration+" 帧"
                                :"补 "+Data.Items(Data.Get(item,"gaps")).Count()+" 处，共 "+missing+" 帧";
                            if(Data.Bool(item,"adjustCanvas")){
                                int w=Data.Number(item,"width"),h=Data.Number(item,"height");
                                targetCanvases[w+"x"+h]=new Size(w,h);
                                row.Cells[2].Value+=" · 使用 "+w+"×"+h+" 画布";
                            }
                        }else row.Cells[2].Value=Data.Text(item,"message");
                    }
                    token=Data.Text(result,"token");
                    int ready=Data.Number(result,"ready"),covered=Data.Number(result,"covered");
                    int blocked=selected.Count-ready-covered;
                    status.Text="可执行 "+ready+" 集，已铺满 "+covered+" 集。";
                    if(blocked>0)status.Text+=" "+blocked+" 集需要核对逐集结果。";
                }catch(Exception error){status.Text=error.Message;}
                finally{running=false;update();}
            };
            apply.Click+=async(s,e)=>{
                if(running||token=="")return;
                string confirmed=token,comp=null;
                token="";running=true;update();
                try{
                    CheckContext(project);
                    string folder=Path.Combine(ResolveBackend.Root,"work");
                    Directory.CreateDirectory(folder);
                    comp=Path.Combine(folder,Guid.NewGuid().ToString("N")+".comp");
                    status.Text="正在铺满 AI 标记…";
                    var carriers=targetCanvases.ToDictionary(pair=>pair.Key,pair=>FusionCarrier(pair.Value.Width,pair.Value.Height));
                    var result=await Backend.Call("fusion_overlay_apply",project,Data.Map("token",confirmed,"compPath",comp,"carriers",carriers));
                    var applied=Data.Items(Data.Get(result,"results")).ToArray();
                    var processed=new HashSet<string>(applied.Select(x=>Data.Text(x,"id")));
                    foreach(var item in applied)rows[Data.Text(item,"id")].Cells[2].Value=Data.Text(item,"message");
                    foreach(var pair in rows)if(!processed.Contains(pair.Key)&&Convert.ToString(pair.Value.Cells[1].Value)!="")pair.Value.Cells[2].Value="未处理";
                    status.Text="已完成 "+Data.Number(result,"completed")+" 集。";
                    if(Data.Number(result,"failed")>0)status.Text+=" 批次已停止，请查看逐集结果。";
                    Notify("AI 标记",status.Text);
                }catch(Exception error){status.Text=error.Message;}
                finally{
                    try{if(comp!=null&&File.Exists(comp))File.Delete(comp);}catch(IOException){}catch(UnauthorizedAccessException){}
                    running=false;update();
                }
            };
            layout.Controls.Add(UI.Row(UI.Label("模板时间线",100),source,reload),0,0);
            layout.Controls.Add(UI.Row(UI.Label("Fusion 标题",100),title),0,1);
            layout.Controls.Add(note,0,2);
            layout.Controls.Add(grid,0,3);
            layout.Controls.Add(status,0,4);
            layout.Controls.Add(UI.Row(preview,apply,close),0,5);
            page.VisibleChanged+=(s,e)=>{
                if(!page.Visible&&token!=""&&!dialog.Disposing){reset();status.Text="请重新预览，核对目标轨道和时长。";}
            };
            dialog.FormClosing+=(s,e)=>{if(running)e.Cancel=true;};
            update();
        }
    }
}
