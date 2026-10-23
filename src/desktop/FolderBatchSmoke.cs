using System;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        async Task WaitFolderBatchPreview(){
            for(int attempt=0;attempt<200&&(batchPreviewTimer.Enabled||batchPreviewing);attempt++)await Task.Delay(25);
            Check(!batchPreviewTimer.Enabled&&!batchPreviewing,"automatic preview settles and timer stops");
        }
        internal async Task RunFolderBatchSmoke(string folder){
            string root=Path.Combine(folder,"test-data-"+Guid.NewGuid().ToString("N"));Directory.CreateDirectory(root);
            var original=CurrentPalette;
            try{
                var names=FolderBatch.Names("1-3,6-8",false,"","",1);
                Check(String.Join(",",names)=="1,2,3,6,7,8","disjoint ranges preserve gaps");
                Check(FolderBatch.Names("1.2.3.6.7.8",false,"","",1).SequenceEqual(names),"dot separated numbers");
                Check(String.Join(",",FolderBatch.Names("6-8,1-3,2",false,"","",1))=="6,7,8,1,2,3","input order and overlap deduplication");
                Check(String.Join(",",FolderBatch.Names("0，2；4至5\n7~8",false,"第","集",3))=="第000集,第002集,第004集,第005集,第007集,第008集","prefix suffix zero padding and separators");
                Check(String.Join("|",FolderBatch.Names("素材\n成片\n版本1.2\nA\na",true,"忽略","忽略",3))=="素材|成片|版本1.2|A","custom names dots and case insensitive deduplication");
                foreach(string bad in new[]{"8-6","1-999999999","-1","1/a","","CON","NUL.txt","..","a/b","末尾.","A:B"}){
                    bool rejected=false;try{FolderBatch.Names(bad,!(bad=="8-6"||bad=="1-999999999"||bad=="-1"||bad=="1/a"),"","",1);}catch(ArgumentException){rejected=true;}
                    Check(rejected,"reject invalid input "+bad);
                }
                bool invalidSuffix=false;try{FolderBatch.Names("1",false,""," ",1);}catch(ArgumentException){invalidSuffix=true;}Check(invalidSuffix,"reject trailing space");
                bool invalidParent=false;try{FolderBatch.Plan(Path.Combine(root,"missing"),names);}catch(ArgumentException){invalidParent=true;}Check(invalidParent&&!Directory.Exists(Path.Combine(root,"missing")),"preview does not create missing parent");
                Directory.CreateDirectory(Path.Combine(root,"1"));File.WriteAllText(Path.Combine(root,"1","keep.txt"),"preserve directory");File.WriteAllText(Path.Combine(root,"6"),"preserve file");
                var plan=FolderBatch.Plan(root,names);
                Check(plan.Count(p=>p.Ready)==4&&plan[0].State=="已存在，跳过"&&plan[3].State=="同名文件，跳过","preview detects existing entries");
                Check(!Directory.Exists(Path.Combine(root,"3")),"preview has no creation side effects");
                Directory.CreateDirectory(Path.Combine(root,"2"));
                var results=plan.Where(p=>p.Ready).Select(FolderBatch.Create).ToArray();
                Check(results.Count(s=>s=="已创建")==3&&results.Count(s=>s=="已存在，跳过")==1,"concurrent existence is skipped accurately");
                Check(File.ReadAllText(Path.Combine(root,"6"))=="preserve file"&&File.ReadAllText(Path.Combine(root,"1","keep.txt"))=="preserve directory","existing content preserved");
                string failure=FolderBatch.Create(new FolderBatchItem{Path=Path.Combine(root,"missing-parent","leaf")});
                Check(failure.StartsWith("失败：")&&!Directory.Exists(Path.Combine(root,"missing-parent")),"failure does not create parent directories");

                string uiRoot=Path.Combine(root,"界面创建");Directory.CreateDirectory(uiRoot);
                Navigate("文件工具");batchParent.Text=uiRoot;batchInput.Text="1-3,6-8";await WaitFolderBatchPreview();
                Check(batchGrid.Rows.Count==6&&batchCreate.Enabled,"preview enables create");
                Check(Directory.GetDirectories(uiRoot).Length==0,"automatic preview never creates folders");
                batchInput.Text="10-12";
                var stale=PreviewFolderBatchAsync();
                Check(batchInput.Enabled&&batchParent.Enabled,"preview keeps inputs editable");
                batchInput.Text="20-22";await stale;
                Check(batchGrid.Rows.Count==0&&!batchCreate.Enabled,"stale result is discarded");
                await WaitFolderBatchPreview();
                Check(String.Join(",",batchGrid.Rows.Cast<DataGridViewRow>().Select(r=>Convert.ToString(r.Cells[1].Value)))=="20,21,22","latest edit wins during active preview");
                batchInput.Text="invalid";stale=PreviewFolderBatchAsync();batchInput.Text="30";await stale;await WaitFolderBatchPreview();
                Check(batchGrid.Rows.Count==1&&Convert.ToString(batchGrid.Rows[0].Cells[1].Value)=="30"&&batchCreate.Enabled,"stale error does not replace latest preview");
                batchInput.Text="40";batchInput.Text="50";batchInput.Text="1-3,6-8";
                Check(batchPreviewTimer.Enabled&&!batchCreate.Enabled,"edits debounce and disable old creation");
                await WaitFolderBatchPreview();Check(batchGrid.Rows.Count==6,"rapid edits coalesce to final names");
                batchGrid.Rows[1].Cells[0].Value=false;
                await CreateFolderBatchAsync();
                Check(Directory.GetDirectories(uiRoot).Length==5&&!Directory.Exists(Path.Combine(uiRoot,"2")),"UI creates only checked folders");
                Check(batchGrid.Rows.Cast<DataGridViewRow>().Count(r=>Convert.ToString(r.Cells[3].Value)=="已创建")==5,"UI reports actual results");
                batchPrefix.Text="第";Check(batchGrid.Rows.Count==0&&!batchCreate.Enabled,"changed conditions invalidate preview");
                await WaitFolderBatchPreview();Check(Convert.ToString(batchGrid.Rows[0].Cells[1].Value)=="第1","prefix automatically refreshes");
                batchMode.SelectedIndex=1;batchInput.Text="素材\r\n成片\r\n第一集";await WaitFolderBatchPreview();
                Check(batchGrid.Rows.Count==3&&!batchPrefix.Enabled&&!batchDigits.Enabled,"custom mode disables numbering fields");
                foreach(var palette in Palette.All){
                    CurrentPalette=palette;ApplyTheme();Navigate("文件工具");
                    CaptureWindow(this,Path.Combine(folder,"folder-batch-custom-"+palette.Name+".png"));
                    Check(batchGrid.BackgroundColor==palette.Surface,"grid follows theme");
                }
                batchMode.SelectedIndex=0;batchInput.Text="1-3,6-8";batchSuffix.Text="集";batchDigits.Value=3;await WaitFolderBatchPreview();
                Check(Convert.ToString(batchGrid.Rows[0].Cells[1].Value)=="第001集","suffix and digits automatically refresh");
                CurrentPalette=Palette.Find("浅樱粉");ApplyTheme();Size=new Size(1100,720);Application.DoEvents();
                CaptureWindow(this,Path.Combine(folder,"folder-batch-numbered-minimum.png"));
                Check(batchGrid.Height>=100&&batchCreate.Parent.ClientRectangle.Contains(batchCreate.Bounds),"minimum window keeps preview and create visible");
                Check(batchParent.Parent is RoundedInputFrame&&batchPrefix.Parent is RoundedInputFrame,"rounded single-line inputs");
                batchParent.Text="";Check(!batchPreviewTimer.Enabled&&batchGrid.Rows.Count==0&&!batchCreate.Enabled,"empty target clears preview without scanning");
                batchParent.Text=uiRoot;await WaitFolderBatchPreview();Check(batchGrid.Rows.Count==6,"target directory automatically refreshes");
                batchInput.Text="";Check(!batchPreviewTimer.Enabled&&!batchCreate.Enabled,"empty names stop pending preview");
                File.WriteAllText(Path.Combine(folder,"result.txt"),"PASS: automatic preview on all naming inputs/target, debounce, editable inputs during checks, stale results/errors discarded, one check at a time, idle timer stops, empty fields, disjoint ranges, custom names, validation, read-only preview, existing content preservation, selected-only creation, seven themes and minimum window. Test directories only; images are DrawToBitmap.");
            }finally{CurrentPalette=original;ApplyTheme();}
        }
    }
}
