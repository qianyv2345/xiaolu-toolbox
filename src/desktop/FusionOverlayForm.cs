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
            internal string ComboKey;
            internal int[] Tracks;
            public override string ToString(){return Label;}
        }

        sealed class FusionSelection {
            internal string SourceId,Carrier;
            internal FusionTitleChoice Choice;
            internal int Width,Height;
            internal object PreviewArgs(){
                return Data.Map("timelineId",SourceId,"clipId",Choice.Id,"width",Width,"height",Height,
                    "carrier",Carrier);
            }
        }

        string OverlayStorage {get{return testMode?Settings.Folder:ResolveBackend.Root;}}

        string FusionCarrier(int width,int height){
            if(width<1||width>8192||height<1||height>8192)throw new InvalidOperationException("模板分辨率无效。");
            string folder=Path.Combine(OverlayStorage,"overlay-assets");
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

        async Task<object> ReadMarkerSource(OverlayCommand call,string timeline,Action<MarkerArchive> read,bool archiveOnly=false){
            string folder=Path.Combine(OverlayStorage,"work");
            Directory.CreateDirectory(folder);
            string path=Path.Combine(folder,Guid.NewGuid().ToString("N")+".drt");
            try{
                var result=await call("fusion_overlay_sources",Data.Map("timelineId",timeline,"archive",path,"archiveOnly",archiveOnly));
                MarkerArchive archive=null;
                if(Data.Bool(result,"exported")){
                    try{archive=await Task.Run(()=>new MarkerArchive(path));}
                    catch(Exception ex){
                        if(!Data.Items(Data.Get(result,"items")).Any())throw new InvalidDataException("无法解析普通文本，请使用独立模板时间线。"+ex.Message,ex);
                    }
                }
                read(archive);
                return result;
            }finally{if(File.Exists(path))File.Delete(path);}
        }

        // Keep temporary files alive through the optional frame-rate confirmation.
        // The standalone and joint actions consume the same prepared template.
        async Task<object> WithFusionAssets(OverlayCommand call,FusionSelection selection,object plan,Func<object,Task<object>> execute){
            if(selection==null||Data.Number(plan,"ready")==0)return await execute(null);
            var choice=selection.Choice;
            var rows=Data.Items(Data.Get(plan,"rows")).Where(row=>Data.Number(row,"track")>0).ToArray();
            string comp=null;
            var archives=new Dictionary<string,string>();
            try{
                string folder=Path.Combine(OverlayStorage,"work");
                Directory.CreateDirectory(folder);
                comp=Path.Combine(folder,Guid.NewGuid().ToString("N")+".comp");
                if(choice.ComboKey!=null){
                    var sizes=rows
                        .Select(row=>Data.Number(row,"width")+"x"+Data.Number(row,"height")).Distinct().ToArray();
                    string prefix=choice.Id+"_"+Guid.NewGuid().ToString("N").Substring(0,8)+"_";
                    foreach(string size in sizes)archives.Add(size,Path.Combine(folder,prefix+size+".drt"));
                    MarkerArchive snapshot=null;
                    var result=await ReadMarkerSource(call,selection.SourceId,a=>snapshot=a,true);
                    if(snapshot==null)throw new InvalidOperationException("无法导出组合模板，请重新读取。");
                    double fps=Convert.ToDouble(Data.Get(result,"fps"));
                    if(fps<=0)throw new InvalidOperationException("无法读取组合模板帧率，请重新读取。");
                    var seconds=rows
                        .Max(row=>Data.Number(row,"duration")/Convert.ToDouble(Data.Get(row,"fps")));
                    int frames=checked((int)Math.Ceiling(seconds*fps)+2);
                    await Task.Run(()=>{
                        foreach(string size in sizes)snapshot.Build(choice.ComboKey,archives[size],frames);
                    });
                    return await execute(Data.Map("archives",archives,"frames",frames,"tracks",choice.Tracks));
                }
                var carriers=rows.Where(row=>Data.Bool(row,"adjustCanvas"))
                    .Select(row=>new Size(Data.Number(row,"width"),Data.Number(row,"height"))).Distinct()
                    .ToDictionary(size=>size.Width+"x"+size.Height,size=>FusionCarrier(size.Width,size.Height));
                return await execute(Data.Map("compPath",comp,"carriers",carriers));
            }finally{
                try{if(comp!=null)File.Delete(comp);foreach(string path in archives.Values)File.Delete(path);}catch(IOException){}catch(UnauthorizedAccessException){}
            }
        }

        Func<FusionSelection> BuildFusionOverlayPage(Form dialog,Panel page,List<Timeline> selected,OverlayCommand call,SoftButton mediaTab,SoftButton close){
            var layout=UI.Stack(page,48,48,54,0,72,50);
            layout.Padding=Padding.Empty;
            var source=UI.Combo(370);source.Name="OverlayTemplateSource";
            foreach(var timeline in Timelines.OrderBy(t=>t.Name,new NaturalComparer()))source.Items.Add(timeline);
            var title=UI.Combo(370);title.Name="OverlayTemplateTitle";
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
            var status=new Label{Dock=DockStyle.Fill,Text="请选择放有普通文本或静态 Text+ 的模板时间线。",AutoEllipsis=true};
            var note=new Label{Dock=DockStyle.Fill,Text="相邻轨道上首尾对齐的普通文本可组合。按起点帧选模板，组合会在「AI 标记素材」生成可编辑时间线，每集占一轨。"};
            bool running=false;
            int width=0,height=0;
            string token="";
            object currentPlan=null;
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
                currentPlan=null;
                foreach(var row in rows.Values){row.Cells[1].Value="";row.Cells[2].Value="待检查";}
                update();
            };
            Func<Task> read=async()=>{
                var timeline=source.SelectedItem as Timeline;
                if(running||timeline==null)return;
                reset();running=true;title.Items.Clear();update();
                try{
                    status.Text="正在读取普通文本组合和静态 Text+…";
                    MarkerArchive archive=null;
                    string warning="";
                    var result=await ReadMarkerSource(call,timeline.Id,a=>archive=a);
                    if(archive!=null){
                        foreach(var c in archive.Choices)title.Items.Add(new FusionTitleChoice{Id="XL_AI_"+c.Key,Label=c.Label,ComboKey=c.Key,Tracks=c.Tracks});
                    }else warning="未能读取普通文本模板，仅列出静态 Text+。";
                    width=Data.Number(result,"width");height=Data.Number(result,"height");
                    foreach(var item in Data.Items(Data.Get(result,"items"))){
                        title.Items.Add(new FusionTitleChoice{Id=Data.Text(item,"id"),Label="V"+Data.Number(item,"track")+" · "+Data.Text(item,"name")});
                    }
                    if(title.Items.Count==1)title.SelectedIndex=0;
                    status.Text=warning!=""?warning:title.Items.Count==0?"没有可用的普通文本或静态 Text+。请检查标题类型和启用状态。"
                        :"请选择标记模板。普通文本可自动适配横竖互换的画布，跨画幅请先核对一集的位置。";
                }catch(Exception error){status.Text=error.Message;}
                finally{running=false;update();}
            };
            source.SelectedIndexChanged+=async(s,e)=>await read();
            reload.Click+=async(s,e)=>await read();
            title.SelectedIndexChanged+=(s,e)=>reset();
            Func<FusionSelection> selection=()=>{
                var timeline=source.SelectedItem as Timeline;
                var clip=title.SelectedItem as FusionTitleChoice;
                if(timeline==null||clip==null)throw new InvalidOperationException("请先在「AI 标记」选择模板时间线和标题，再返回视频页。");
                return new FusionSelection{SourceId=timeline.Id,Choice=clip,Width=width,Height=height,Carrier=FusionCarrier(width,height)};
            };
            preview.Click+=async(s,e)=>{
                var timeline=source.SelectedItem as Timeline;
                var clip=title.SelectedItem as FusionTitleChoice;
                if(running||timeline==null||clip==null)return;
                reset();running=true;update();
                try{
                    status.Text="正在检查每集的分辨率、目标轨道和时长…";
                    var args=selection().PreviewArgs();
                    Data.Obj(args)["ids"]=selected.Select(t=>t.Id).ToArray();
                    var result=await call("fusion_overlay_preview",args);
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
                                row.Cells[2].Value+=" · 转为 "+w+"×"+h+"，请核对位置";
                            }
                        }else row.Cells[2].Value=Data.Text(item,"message");
                    }
                    currentPlan=result;token=Data.Text(result,"token");
                    int ready=Data.Number(result,"ready"),covered=Data.Number(result,"covered");
                    int blocked=selected.Count-ready-covered;
                    status.Text="可执行 "+ready+" 集，已铺满 "+covered+" 集。";
                    if(blocked>0)status.Text+=" "+blocked+" 集需要核对逐集结果。";
                }catch(Exception error){status.Text=error.Message;}
                finally{running=false;update();}
            };
            apply.Click+=async(s,e)=>{
                if(running||token=="")return;
                string confirmed=token;
                token="";running=true;update();
                try{
                    status.Text="正在铺满 AI 标记…";
                    var result=await WithFusionAssets(call,selection(),currentPlan,args=>{
                        Data.Obj(args)["token"]=confirmed;
                        return call("fusion_overlay_apply",args);
                    });
                    var applied=Data.Items(Data.Get(result,"results")).ToArray();
                    var processed=new HashSet<string>(applied.Select(x=>Data.Text(x,"id")));
                    foreach(var item in applied)rows[Data.Text(item,"id")].Cells[2].Value=Data.Text(item,"message");
                    foreach(var pair in rows)if(!processed.Contains(pair.Key)&&Convert.ToString(pair.Value.Cells[1].Value)!="")pair.Value.Cells[2].Value="未处理";
                    status.Text="已完成 "+Data.Number(result,"completed")+" 集。";
                    if(Data.Number(result,"failed")>0)status.Text+=" 批次已停止，请查看逐集结果。";
                    Notify("AI 标记",status.Text);
                }catch(Exception error){status.Text=error.Message;}
                finally{
                    running=false;update();
                }
            };
            layout.Controls.Add(UI.Row(UI.Label("模板时间线",100),source,reload),0,0);
            layout.Controls.Add(UI.Row(UI.Label("标记模板",100),title),0,1);
            layout.Controls.Add(note,0,2);
            layout.Controls.Add(grid,0,3);
            layout.Controls.Add(status,0,4);
            layout.Controls.Add(UI.Row(preview,apply,close),0,5);
            page.VisibleChanged+=(s,e)=>{
                if(!page.Visible&&token!=""&&!dialog.Disposing){reset();status.Text="请重新预览，核对目标轨道和时长。";}
            };
            dialog.FormClosing+=(s,e)=>{if(running)e.Cancel=true;};
            update();
            return selection;
        }
    }
}
