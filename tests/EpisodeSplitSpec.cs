using System;
using System.IO;
using System.Linq;
using System.Drawing;
using System.Collections.Generic;
using System.Windows.Forms;
using Xiaolu.Desktop;

internal static class EpisodeSplitSpec {
    internal const string Sample="集数\t拆集集数\r\n35\t36+37\r\n36\t38+39\r\n37\t40+41\r\n38\t42\r\n39\t43\r\n40\t44\r\n41\t45\r\n42\t46\r\n43\t47\r\n44\t48\r\n45\t49\r\n46\t50\r\n47\t51\r\n48\t52+53\r\n49\t54+55+56\r\n50\t57+58\r\n51\t59+60\r\n52\t61+62\r\n53\t63\r\n54\t64+65\r\n55\t66";
    static int checks;
    static void Check(bool condition,string message){checks++;if(!condition)throw new Exception(message);}
    static void Click(SoftButton button){typeof(Control).GetMethod("OnClick",System.Reflection.BindingFlags.Instance|System.Reflection.BindingFlags.NonPublic).Invoke(button,new object[]{EventArgs.Empty});}
    static Timeline T(string name){return new Timeline{Id=Guid.NewGuid().ToString(),Name=name,Folder="Master / 拆集前的完整时间线"};}
    static void Reject(string text,IEnumerable<Timeline> source){try{EpisodeSplit.Parse(text,source);}catch(InvalidOperationException){checks++;return;}throw new Exception("accepted invalid input: "+text);}
    static IEnumerable<Control> Controls(Control parent){foreach(Control c in parent.Controls){yield return c;foreach(var child in Controls(c))yield return child;}}
    static void Parser(){
        var source=Enumerable.Range(35,21).Select(i=>T(i.ToString())).ToArray();var rows=EpisodeSplit.Parse(Sample,source);
        Check(rows.Count==21&&rows.Sum(r=>r.Names.Length)==31,"21 to 31 mapping");
        Check(rows.SelectMany(r=>r.Names).SequenceEqual(Enumerable.Range(36,31).Select(i=>i.ToString())),"all requested names");
        Check(rows[14].Names.SequenceEqual(new[]{"54","55","56"}),"three-way split");
        Check(EpisodeSplit.Parse("35 → 36＋37",new[]{T("第035集")})[0].Names.SequenceEqual(new[]{"第036集","第037集"}),"padding and full width plus");
        Check(EpisodeSplit.Parse("第35集\t36+37",new[]{T("第35集"),T("35")})[0].Names[0]=="第36集","explicit disambiguation");
        Check(EpisodeSplit.Parse("35\t36\n36\t35",source).Count==2,"swap");
        Check(EpisodeSplit.Parse("35\t35+36",new[]{source[0]})[0].Names[0]=="35","keep original");
        foreach(string text in new[]{"","集数\t拆集集数","35\t36+","35\t36+36","35\t36\n35\t37","35\t36\n36\t36","35\t0","35\t-1","35\t1.5","35\t999999999999","35\t36\textra","60\t61","35\t第36集"})Reject(text,source);
        Reject("35\t36",new[]{T("35"),T("第35集")});Reject("35\t36",new[]{T("35"),T("36")});Reject("剧2第35集\t36",new[]{T("剧2第35集")});Reject("第35集\t36",new[]{T("第35集"),T("第35集")});
        Reject("35\t"+String.Join("+",Enumerable.Range(1000,1000)),new[]{source[0]});
    }
    [STAThread]static int Main(string[] args){
        try{
            Application.EnableVisualStyles();Application.SetCompatibleTextRenderingDefault(false);Parser();
            string folder=Path.GetFullPath(args.Length>0?args[0]:"work/episode-split-tests");Directory.CreateDirectory(folder);Settings.Folder=Path.Combine(folder,"settings");Settings.FilePath=Path.Combine(Settings.Folder,"设置.json");
            using(var owner=new MainForm(null,true)){
                owner.CurrentId="isolated-episode-split";owner.Timelines.AddRange(Enumerable.Range(35,21).Select(i=>T(i.ToString())));
                if(args.Contains("--workbench")){
                    owner.CurrentPalette=Palette.Find(args.Contains("--dark")?"曜石黑":"浅樱粉");
                    using(var dialog=owner.CreateEpisodeSplitDialog()){
                        dialog.Owner=null;dialog.ShowInTaskbar=true;dialog.Text+=" · 隔离测试";dialog.Size=dialog.MinimumSize;
                        ((RoundedTextArea)dialog.Controls.Find("EpisodeSplitInput",true)[0]).Editor.Text=Sample;
                        dialog.Shown+=(s,e)=>{WindowChrome.ShowWindow(dialog.Handle,5);Click(Controls(dialog).OfType<SoftButton>().First(b=>b.Text=="预览对应关系"));};Application.Run(dialog);
                    }return 0;
                }
                foreach(var palette in Palette.All){
                    owner.CurrentPalette=palette;
                    using(var dialog=owner.CreateEpisodeSplitDialog()){
                        dialog.Show();Application.DoEvents();var controls=Controls(dialog).ToArray();var input=(RoundedTextArea)dialog.Controls.Find("EpisodeSplitInput",true)[0];var grid=(DataGridView)dialog.Controls.Find("EpisodeSplitPreview",true)[0];var apply=controls.OfType<SoftButton>().First(b=>b.Text=="执行改名和复制");var preview=controls.OfType<SoftButton>().First(b=>b.Text=="预览对应关系");
                        Check(!apply.Enabled&&grid.Rows.Count==0,"empty preview blocked");input.Editor.Text=Sample;Click(preview);Check(apply.Enabled&&grid.Rows.Count==31,"preview mapping");
                        foreach(var size in new[]{new Size(1120,780),dialog.MinimumSize}){
                            dialog.Size=size;Application.DoEvents();Check(grid.Height>=140&&grid.Width>700,"minimum usable table");
                            foreach(var button in controls.OfType<SoftButton>())Check(button.Right<=button.Parent.ClientSize.Width&&button.Bottom<=button.Parent.ClientSize.Height,"buttons fit");
                            grid.FirstDisplayedScrollingRowIndex=30;input.Editor.SelectionStart=input.Editor.TextLength;input.Editor.ScrollToCaret();Application.DoEvents();
                            using(var image=new Bitmap(dialog.Width,dialog.Height)){dialog.DrawToBitmap(image,new Rectangle(Point.Empty,dialog.Size));image.Save(Path.Combine(folder,palette.Name+"-"+size.Width+".png"));}
                        }
                        Check(grid.DefaultCellStyle.BackColor==palette.Surface,"theme table surface");input.Editor.AppendText("\r\n35\t70");Check(!apply.Enabled&&grid.Rows.Count==0,"changed input invalidates preview");Click(preview);Check(!apply.Enabled,"invalid mapping blocked");dialog.Close();
                    }
                }
            }
            File.WriteAllText(Path.Combine(folder,"result.txt"),"PASS "+checks+" parser/UI checks");Console.WriteLine("PASS "+checks+" parser/UI checks");return 0;
        }catch(Exception error){Console.Error.WriteLine(error);return 1;}
    }
}
