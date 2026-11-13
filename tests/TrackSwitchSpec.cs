using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xiaolu.Desktop;

internal static class TrackSwitchSpec {
    static int checks;
    static void Check(bool value,string message){checks++;if(!value)throw new Exception(message);}
    static IEnumerable<Control> Controls(Control parent){foreach(Control c in parent.Controls){yield return c;foreach(var child in Controls(c))yield return child;}}
    static void Invalid(string on,string off){bool rejected=false;try{TrackSwitchRule.Validate(on,off);}catch(InvalidOperationException){rejected=true;}Check(rejected,"invalid range blocked: "+on+" / "+off);}
    static T Find<T>(Form form,string name) where T:Control{return (T)form.Controls.Find(name,true)[0];}
    [STAThread]static int Main(string[] args){try{
        Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);
        string folder=Path.GetFullPath("work/track-switch-"+Guid.NewGuid().ToString("N").Substring(0,8));Directory.CreateDirectory(folder);
        Settings.Folder=Path.Combine(folder,"settings");Settings.FilePath=Path.Combine(Settings.Folder,"settings.json");
        foreach(var pair in new[]{new[]{"1-5","6-17"},new[]{"1，3-5,3","7"},new[]{"","1-17"},new[]{"1-17",""}}){TrackSwitchRule.Validate(pair[0],pair[1]);checks++;}
        foreach(var pair in new[]{new[]{"",""},new[]{"1-5","5-17"},new[]{"0",""},new[]{"5-1",""},new[]{"1--3",""},new[]{"1,",""},new[]{"1001",""},new[]{"9999999999999999",""}})Invalid(pair[0],pair[1]);
        using(var owner=new MainForm(null,true)){
            owner.PrepareMediaFixture();owner.Preferences.Projects["other-project"]=Data.Map("unrelated",true);
            int calls=0;string receivedAction=null;object received=null;
            Func<string,object,Task<object>> submit=(action,value)=>{calls++;receivedAction=action;received=value;return Task.FromResult((object)Data.Map("message","模拟分组完成","results",new object[0]));};
            using(var form=owner.CreateTrackDialog(submit)){
                form.Show();Application.DoEvents();var kind=Find<ComboBox>(form,"TrackKind");var on=Find<TextBox>(form,"TrackEnableRange");var off=Find<TextBox>(form,"TrackDisableRange");var apply=Find<Button>(form,"TrackApplyMixed");
                kind.SelectedIndex=1;on.Text="1-5";off.Text="6-17";apply.PerformClick();
                Check(calls==1&&receivedAction=="track_set_mixed"&&Data.Text(received,"kind")=="audio","one submission carries both groups and chosen type");
                Check(Data.Text(received,"enableIndices")=="1-5"&&Data.Text(received,"disableIndices")=="6-17"&&Data.Items(Data.Get(received,"ids")).Length==2,"exact ranges apply to selected timelines");
                off.Text="5-17";apply.PerformClick();Check(calls==1&&Find<Label>(form,"TrackMessage").Text.Contains("重叠"),"overlap is visible and never submitted");
                on.Text="";off.Text="";apply.PerformClick();Check(calls==1&&Find<Label>(form,"TrackMessage").Text.Contains("至少"),"empty rules never submit");
                on.Text="1-5";off.Text="6-17";kind.SelectedIndex=0;on.Text="1";off.Text="2";
                kind.SelectedIndex=2;on.Text="1";off.Text="";kind.SelectedIndex=1;
                Check(on.Text=="1-5"&&off.Text=="6-17","switching type restores the audio rule");form.Close();
            }
            var saved=Settings.Load();var rules=Data.Get(saved.Project(owner.CurrentId),"trackSwitchRules");
            Check(Data.Text(Data.Get(rules,"audio"),"enable")=="1-5"&&Data.Text(Data.Get(rules,"video"),"disable")=="2"&&Data.Text(Data.Get(rules,"subtitle"),"disable")=="","per-type rules survive disk reload");
            Check(Data.Bool(saved.Project("other-project"),"unrelated")&&Data.Get(saved.Project("other-project"),"trackSwitchRules")==null,"other projects are untouched");
            if(args.Contains("--workbench")){
                owner.CurrentPalette=Palette.Find(args.Contains("--dark")?"曜石黑":args.Contains("--white")?"纯净白":"浅樱粉");
                using(var form=owner.CreateTrackDialog(submit)){if(args.Contains("--minimum"))form.Size=form.MinimumSize;form.ShowInTaskbar=true;form.Shown+=(s,e)=>WindowChrome.ShowWindow(form.Handle,5);Application.Run(form);}return 0;
            }
            foreach(var palette in Palette.All){owner.CurrentPalette=palette;using(var form=owner.CreateTrackDialog(submit)){
                form.Show();Check(Find<ComboBox>(form,"TrackKind").SelectedIndex==1&&Find<TextBox>(form,"TrackEnableRange").Text=="1-5","reopen loads remembered audio rules");
                foreach(var size in new[]{new Size(1120,740),form.MinimumSize}){
                    form.Size=size;Application.DoEvents();
                    foreach(var c in Controls(form).Where(c=>c is Button||c is RoundedInputFrame))Check(c.Left>=0&&c.Top>=0&&c.Right<=c.Parent.ClientSize.Width&&c.Bottom<=c.Parent.ClientSize.Height,"track controls fit "+palette.Name+" / "+size+" / "+c.Text);
                    using(var image=new Bitmap(form.Width,form.Height)){form.DrawToBitmap(image,new Rectangle(Point.Empty,form.Size));image.Save(Path.Combine(folder,palette.Name+"-"+size.Width+".png"));}
                }
                form.Close();
            }}
        }
        Console.WriteLine("PASS "+checks+" track-rule validation, saved settings and seven-theme layout checks; "+folder);return 0;
    }catch(Exception error){Console.Error.WriteLine(error);return 1;}}
}
