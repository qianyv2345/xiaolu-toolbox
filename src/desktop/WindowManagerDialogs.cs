using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        Form WindowDialog(string title, int width, int height) {
            var d = UI.Dialog(this, "窗口管理 · " + title, width, height);
            d.MinimumSize = new Size(Math.Min(width, 650), Math.Min(height, 450));
            d.ShowInTaskbar = false; d.MinimizeBox = false; return d;
        }
        bool ApplyWindowOptions(WindowOptions next, Label error) {
            try { windowManager.Configure(next, WindowBackground); error.Text = ""; return true; }
            catch (Exception e) { error.Text = e.Message; return false; }
        }
        void WindowKeysDialog() {
            using (var d = WindowDialog("全局快捷键", 760, 630)) {
                d.MinimumSize = new Size(650,570);
                var stack = UI.Stack(d,40,46,46,46,46,46,46,46,48,0);
                stack.Controls.Add(WindowLabel("点击输入框并按下组合键，保存后立即生效。"),0,0);
                var boxes = new WindowKeyBox[WindowOptions.Labels.Length];
                int defaultForeground = windowManager.DefaultForeground();
                for (int i=0;i<boxes.Length;i++) {
                    int index = i; var box = boxes[i] = new WindowKeyBox(); box.ShowKey(windowManager.Options.KeysByAction[i]);
                    box.Name = "WindowKey" + (WindowAction)i;
                    stack.Controls.Add(UI.FlexRow(new Control[] { UI.Label(WindowOptions.Labels[i],190), box,
                        UI.Button("清除", (s,e) => boxes[index].ShowKey(0),70),
                        UI.Button("默认", (s,e) => boxes[index].ShowKey(index == 0 ? defaultForeground : 0),70) },0,100,0,0),0,i+1);
                }
                var error = WindowLabel();
                var save = UI.Button("保存快捷键", (s,e) => {
                    var next = windowManager.Options.Copy();
                    for (int i=0;i<boxes.Length;i++) next.KeysByAction[i] = boxes[i].Value;
                    if (ApplyWindowOptions(next,error)) d.Close();
                },130,true);
                var cancel = UI.Button("取消", (s,e) => d.Close(),90);
                stack.Controls.Add(UI.Row(save,UI.Button("全部恢复默认", (s,e) => { for (int i=0;i<boxes.Length;i++) boxes[i].ShowKey(i==0 ? defaultForeground : 0); },145),cancel),0,8);
                stack.Controls.Add(error,0,9); d.CancelButton = cancel; StyleDialog(d); d.ShowDialog(this);
            }
        }
        void WindowEffectsDialog() {
            using (var d = WindowDialog("提示与后台",680,520)) {
                var opt = windowManager.Options.Copy(); var stack = UI.Stack(d,46,46,50,46,46,54,0);
                var frame = WindowCheck("显示置顶彩色边框", opt.Border);
                var toast = WindowCheck("显示短暂置顶提示", opt.Toast);
                var sound = WindowCheck("播放置顶提示音", opt.Sound);
                var background = WindowCheck("最小化或隐藏到托盘时继续响应快捷键和规则",opt.Background);
                var restore = WindowCheck("退出时还原受管窗口的原始状态",opt.RestoreOnExit);
                var thick = UI.Number(opt.Thickness,1,12,80);
                string color = opt.BorderColor;
                var colorButton = UI.Button(color.Length == 0 ? "跟随主题" : color,null,120);
                colorButton.Click += (s,e) => {
                    using (var picker = new ColorDialog { FullOpen=true, Color=color.Length==0 ? CurrentPalette.Accent : ColorTranslator.FromHtml(color) }) {
                        if (picker.ShowDialog(d)==DialogResult.OK) { color = "#" + picker.Color.R.ToString("X2") + picker.Color.G.ToString("X2") + picker.Color.B.ToString("X2"); colorButton.Text = color; }
                    }
                };
                stack.Controls.Add(UI.Row(frame),0,0);
                stack.Controls.Add(UI.Row(UI.Label("边框颜色",76),colorButton,UI.Button("使用主题色",(s,e)=>{color="";colorButton.Text="跟随主题";},110),UI.Label("粗细",42),thick),0,1);
                stack.Controls.Add(UI.Row(toast,sound),0,2); stack.Controls.Add(UI.Row(background),0,3); stack.Controls.Add(UI.Row(restore),0,4);
                var error = WindowLabel();
                stack.Controls.Add(UI.Row(UI.Button("保存设置",(s,e)=>{
                    var next=windowManager.Options.Copy();next.Border=frame.Checked;next.Toast=toast.Checked;next.Sound=sound.Checked;
                    next.BorderColor=color;next.Thickness=(int)thick.Value;next.Background=background.Checked;next.RestoreOnExit=restore.Checked;
                    if(ApplyWindowOptions(next,error))d.Close();
                },120,true),UI.Button("取消",(s,e)=>d.Close(),90)),0,5);
                stack.Controls.Add(error,0,6); StyleDialog(d); d.ShowDialog(this);
            }
        }
        void WindowRulesDialog() {
            using (var d=WindowDialog("自动规则与位置记忆",910,580)) {
                var stack=UI.Stack(d,46,38,0,50,60);
                var rules=WindowCheck("启用自动置顶与透明度规则",windowManager.Options.RulesOn);
                var positions=WindowCheck("启用位置与大小记忆",windowManager.Options.PositionsOn);
                stack.Controls.Add(UI.Row(rules,positions),0,0);
                var hint=WindowLabel();stack.Controls.Add(hint,0,1);
                var grid=UI.Grid();grid.MultiSelect=false;
                UI.Column(grid,"enabled","启用",46);UI.Column(grid,"match","窗口匹配条件",270);
                UI.Column(grid,"pin","置顶",48);UI.Column(grid,"opacity","透明度",64);UI.Column(grid,"position","位置记忆",100);
                stack.Controls.Add(grid,0,2);var error=WindowLabel();stack.Controls.Add(error,0,4);
                Func<int> selected=()=>grid.CurrentRow==null?-1:grid.CurrentRow.Index;
                Action<int> fill=index=>{
                    grid.Rows.Clear();foreach(var r in windowManager.Options.Rules)
                        grid.Rows.Add(r.Enabled?"开启":"关闭",r.Description,r.Pin?"置顶":"—",r.Opacity==0?"—":r.Opacity+"%",r.Position==null?"—":r.Position.Device.Replace(@"\\.\DISPLAY","显示器 "));
                    if(grid.Rows.Count>0)grid.CurrentCell=grid.Rows[Math.Max(0,Math.Min(index,grid.Rows.Count-1))].Cells[1];
                    hint.Text=grid.Rows.Count==0?"暂无规则。可手动添加，也可在受管窗口列表中选中窗口创建。":"按列表顺序使用首条匹配规则，各项匹配条件须同时满足。";
                };
                bool loading=false;
                EventHandler switches=(s,e)=>{
                    if(loading)return;
                    var next=windowManager.Options.Copy();next.RulesOn=rules.Checked;next.PositionsOn=positions.Checked;
                    if(!ApplyWindowOptions(next,error)){loading=true;rules.Checked=windowManager.Options.RulesOn;positions.Checked=windowManager.Options.PositionsOn;loading=false;}
                };
                rules.CheckedChanged+=switches;positions.CheckedChanged+=switches;
                Action edit=()=>{int i=selected();if(i>=0){WindowRuleDialog(null,i,false,d);fill(i);}};
                grid.CellDoubleClick+=(s,e)=>{if(e.RowIndex>=0)edit();};
                stack.Controls.Add(UI.Row(UI.Button("新增规则",(s,e)=>{WindowRuleDialog(null,-1,false,d);fill(windowManager.Options.Rules.Count-1);},100,true),
                    UI.Button("编辑规则",(s,e)=>edit(),100),UI.Button("启用 / 禁用",(s,e)=>{
                        int i=selected();if(i<0)return;var next=windowManager.Options.Copy();next.Rules[i].Enabled=!next.Rules[i].Enabled;
                        if(ApplyWindowOptions(next,error))fill(i);
                    },116),UI.Button("删除规则",(s,e)=>{
                        int i=selected();if(i<0||!UI.AskConfirm(d,CurrentPalette,"删除窗口规则",windowManager.Options.Rules[i].Description,"删除规则","保留"))return;
                        var next=windowManager.Options.Copy();next.Rules.RemoveAt(i);if(ApplyWindowOptions(next,error))fill(i);
                    },105),UI.Button("完成",(s,e)=>d.Close(),85)),0,3);
                fill(0);StyleDialog(d);d.ShowDialog(this);
            }
        }
        void WindowRuleDialog(ManagedWindow w,int index,bool savePosition,Form owner=null) {
            if(w!=null&&!windowManager.Valid(w))throw new InvalidOperationException("窗口已关闭，请重新选择。");
            if(w!=null&&savePosition)index=windowManager.Options.Rules.FindIndex(rule=>rule.Matches(w.Id));
            var r=index<0?new WindowRule():WindowRule.Read(windowManager.Options.Rules[index].Write());
            if(w!=null&&index<0){r.Path=w.Id.Path;r.ProcessName=w.Id.ProcessName;r.ClassName=w.Id.ClassName;r.Title=w.Id.Title;r.Pin=!savePosition;}
            if(savePosition)r.Position=windowManager.Capture(w);
            using(var d=WindowDialog(savePosition?"保存窗口位置":index<0?"新增规则":"编辑规则",760,640)) {
                d.MinimumSize=new Size(650,585);
                var stack=UI.Stack(d,40,46,46,46,46,46,46,46,46,50,0);
                stack.Controls.Add(WindowLabel("路径和进程名称精确匹配，标题按包含的文字匹配。"),0,0);
                var path=UI.Text();path.Text=r.Path;var proc=UI.Text();proc.Text=r.ProcessName;
                var cls=UI.Text();cls.Text=r.ClassName;var title=UI.Text();title.Text=r.Title;
                stack.Controls.Add(UI.FlexRow(new Control[]{UI.Label("程序完整路径",130),path,UI.Button("浏览",(s,e)=>{
                    using(var picker=new OpenFileDialog{Filter="应用程序 (*.exe)|*.exe",CheckFileExists=true})if(picker.ShowDialog(d)==DialogResult.OK)path.Text=picker.FileName;
                },80)},0,100,0),0,1);
                stack.Controls.Add(UI.FlexRow(new Control[]{UI.Label("进程名称",130),proc},0,100),0,2);
                stack.Controls.Add(UI.FlexRow(new Control[]{UI.Label("窗口类名",130),cls},0,100),0,3);
                stack.Controls.Add(UI.FlexRow(new Control[]{UI.Label("标题包含",130),title},0,100),0,4);
                var enabled=WindowCheck("启用本条规则",r.Enabled);var pin=WindowCheck("自动置顶",r.Pin);
                stack.Controls.Add(UI.Row(enabled,pin),0,5);
                var alpha=WindowCheck("设置透明度",r.Opacity!=0);var percent=UI.Number(r.Opacity==0?100:r.Opacity,30,100,90);
                stack.Controls.Add(UI.Row(alpha,percent,UI.Label("%",30)),0,6);
                var position=WindowCheck("使用已保存的位置和大小",r.Position!=null);position.Enabled=r.Position!=null;
                stack.Controls.Add(UI.Row(position,UI.Label(r.Position==null?"从受管窗口列表保存位置":r.Position.Device.Replace(@"\\.\DISPLAY","显示器 ")+"　"+r.Position.Width+" × "+r.Position.Height+"（96 DPI）",300)),0,7);
                var global=WindowCheck("同时启用位置与大小记忆",windowManager.Options.PositionsOn);
                global.Visible=savePosition;stack.Controls.Add(UI.Row(global),0,8);
                var error=WindowLabel();stack.Controls.Add(error,0,10);
                stack.Controls.Add(UI.Row(UI.Button("保存规则",(s,e)=>{
                    try{
                        r.Path=path.Text.Trim();r.ProcessName=proc.Text.Trim();r.ClassName=cls.Text.Trim();r.Title=title.Text.Trim();
                        r.Enabled=enabled.Checked;r.Pin=pin.Checked;r.Opacity=alpha.Checked?(int)percent.Value:0;
                        var saved=WindowRule.Read(r.Write());if(!position.Checked)saved.Position=null;
                        error.Text=saved.Validate();if(error.Text.Length>0)return;
                        var next=windowManager.Options.Copy();if(index<0)next.Rules.Add(saved);else next.Rules[index]=saved;
                        if(savePosition)next.PositionsOn=global.Checked;
                        if(ApplyWindowOptions(next,error)){
                            windowManager.LastMessage="规则已保存。"+(!next.RulesOn&&(saved.Pin||saved.Opacity>0)?"在「自动规则」开启自动置顶与透明度后生效。":"")+
                                (!next.PositionsOn&&saved.Position!=null?"在「自动规则」开启位置与大小记忆后生效。":"");
                            UpdateWindowView();d.Close();
                        }
                    }catch(Exception ex){error.Text=ex.Message;}
                },115,true),UI.Button("取消",(s,e)=>d.Close(),95)),0,9);
                StyleDialog(d);d.ShowDialog(owner??this);
            }
        }
    }
}
