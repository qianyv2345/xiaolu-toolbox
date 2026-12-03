using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        void OpenEpisodeDuration() {
            if (CurrentId == "") { SetStatus("请先连接达芬奇并打开要统计的时间线。"); return; }
            string project = CurrentId;
            using (var dialog = new EpisodeDurationForm(this, CurrentPalette, async args => {
                CheckContext(project);
                var data = await Backend.Call("episode_duration", project, args);
                CheckContext(project);
                return data;
            }, detect: async args => {
                CheckContext(project);
                var result = await RunCommand("episode_scene_cuts", args, false);
                if (result == null) throw new InvalidOperationException(statusLabel.Text);
                return result;
            })) dialog.ShowDialog(this);
        }
    }

    internal sealed class EpisodeDurationForm : ThemedForm {
        readonly Func<object, Task<object>> read;
        readonly Func<object, Task<object>> detect;
        readonly Func<string, string> chooseFile;
        readonly ComboBox live = UI.Combo(190), ai = UI.Combo(190);
        readonly ComboBox mode = UI.Combo(172, "按两条轨道", "按片段颜色"), classTrack = UI.Combo(175);
        readonly SoftButton cut = UI.Button("探测场景切点", null, 148), view = UI.Button("逐集汇总", null, 108);
        readonly SoftButton readColors = UI.Button("读取人工分类", null, 128);
        readonly Control trackTools, colorTools;
        readonly SoftButton refresh = UI.Button("刷新时间线", null, 116), swap = UI.Button("对调轨道", null, 102);
        readonly SoftButton save = UI.Button("导出 Excel", null, 136, true), open = UI.Button("打开上次导出", null, 136);
        readonly SoftButton detailToggle = UI.Button("展开明细", null, 120);
        readonly Label context = UI.Label("当前时间线"), status = UI.Label("");
        readonly DataGridView grid = UI.Grid(), shots = UI.Grid();
        readonly RoundedTextArea details = new RoundedTextArea();
        EpisodeDurationReport report;
        bool busy, writing, detecting, previewCurrent, showShots = true;
        string savedFile, detailError;

        internal EpisodeDurationForm(Form owner, Palette palette, Func<object, Task<object>> read, Func<string, string> chooseFile = null,
            Func<object, Task<object>> detect = null) {
            this.read = read;
            this.detect = detect;
            this.chooseFile = chooseFile ?? ChooseFile;
            Text = "分集时长统计";
            Icon = owner.Icon;
            Font = owner.Font;
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterParent;
            var area = Screen.FromControl(owner).WorkingArea.Size;
            MinimumSize = new Size(Math.Min(760, area.Width), Math.Min(530, area.Height));
            Size = new Size(Math.Min(1040, area.Width), Math.Min(720, area.Height));
            ShowInTaskbar = false;

            var layout = UI.Stack(this, 46, 46, 48, 0, 52, 104, 48);
            layout.RowStyles[5].SizeType = SizeType.AutoSize;
            context.AutoEllipsis = true;
            layout.Controls.Add(UI.FlexRow(new Control[] { context, refresh }, 100, 0), 0, 0);
            mode.AccessibleName = "统计方式";
            layout.Controls.Add(UI.Row(UI.Label("统计方式", 74), mode, cut, readColors, view), 0, 1);
            live.AccessibleName = "真人轨道";
            ai.AccessibleName = "AI 轨道";
            classTrack.AccessibleName = "分类轨道";
            trackTools = UI.FlexRow(new Control[] { UI.Label("真人轨道", 74), live, UI.Label("AI 轨道", 66), ai, swap }, 0, 50, 0, 50, 0);
            colorTools = UI.FlexRow(new Control[] { UI.Label("分类轨道", 74), classTrack,
                UI.Label("右键时间线片段 → 片段颜色　绿色＝真人，橙色＝AI", 374) }, 0, 100, 0);
            var trackArea = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
            trackArea.Controls.Add(trackTools); trackArea.Controls.Add(colorTools);
            layout.Controls.Add(trackArea, 0, 2);
            grid.MultiSelect = false;
            grid.AccessibleName = "逐集时长";
            UI.Column(grid, "episode", "集数", 62);
            UI.Column(grid, "source", "源素材", 180);
            UI.Column(grid, "live", "真人（秒）", 94);
            UI.Column(grid, "ai", "AI（秒）", 85);
            UI.Column(grid, "total", "整集（秒）", 94);
            UI.Column(grid, "issues", "轨道核对", 190);
            shots.MultiSelect = false;
            shots.AccessibleName = "镜头分类";
            UI.Column(shots, "number", "镜头", 50);
            UI.Column(shots, "source", "源素材", 190);
            UI.Column(shots, "category", "人工分类", 95);
            UI.Column(shots, "color", "片段颜色", 85);
            UI.Column(shots, "start", "开始时间码／帧", 145);
            UI.Column(shots, "duration", "时长（帧）", 94);
            var results = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(0, 6, 0, 6) };
            results.Controls.Add(grid); results.Controls.Add(shots);
            layout.Controls.Add(results, 0, 3);
            status.Dock = DockStyle.Fill;
            status.TextAlign = ContentAlignment.MiddleLeft;
            layout.Controls.Add(UI.FlexRow(new Control[] { status, detailToggle }, 100, 0), 0, 4);
            details.Dock = DockStyle.Top;
            details.Height = 104;
            details.Editor.ReadOnly = true;
            details.Editor.AccessibleName = "所选行明细";
            layout.Controls.Add(details, 0, 5);
            detailToggle.Click += (s, e) => SetDetailsExpanded(!details.Visible);
            SetDetailsExpanded(false);
            var close = UI.Button("关闭", (s, e) => Close(), 90);
            var exportActions = UI.Row(save, open);
            exportActions.Padding = Padding.Empty;
            layout.Controls.Add(UI.FlexRow(new Control[] { exportActions, close }, 100, 0), 0, 6);
            CancelButton = close;

            grid.SelectionChanged += (s, e) => ShowDetails();
            shots.SelectionChanged += (s, e) => ShowDetails();
            view.Click += (s, e) => { showShots = !showShots; SetModeControls(); ShowDetails(); };
            cut.Click += async (s, e) => await DetectScenes();
            mode.SelectedIndexChanged += async (s, e) => {
                SetModeControls();
                if (!busy) await LoadPreview(report != null);
            };
            classTrack.SelectedIndexChanged += async (s, e) => {
                if (!busy && ColorMode && classTrack.SelectedIndex >= 0) await LoadPreview(report != null);
            };
            refresh.Click += async (s, e) => await LoadPreview(false);
            readColors.Click += async (s, e) => await LoadPreview(report != null);
            live.SelectedIndexChanged += async (s, e) => await ChangeTrack(true);
            ai.SelectedIndexChanged += async (s, e) => await ChangeTrack(false);
            swap.Click += async (s, e) => {
                if (busy || report == null) return;
                int nextLive = ai.SelectedIndex + 1, nextAi = live.SelectedIndex + 1;
                await SelectPair(nextLive, nextAi);
            };
            save.Click += async (s, e) => await SaveReport();
            open.Click += (s, e) => {
                try { Process.Start(new ProcessStartInfo(savedFile) { UseShellExecute = true }); }
                catch (Exception ex) { Error("无法打开统计表。" + ex.Message); }
            };
            Shown += async (s, e) => await LoadPreview(false);
            FormClosing += (s, e) => { if (writing || detecting) e.Cancel = true; };
            palette.Apply(this);
            ApplyWindowTheme(palette);
            SetModeControls();
            UpdateButtons();
        }

        bool ColorMode { get { return mode.SelectedIndex == 1; } }
        void SetModeControls() {
            trackTools.Visible = !ColorMode;
            colorTools.Visible = ColorMode;
            cut.Visible = view.Visible = readColors.Visible = ColorMode;
            view.Text = showShots ? "逐集汇总" : "逐镜查看";
            shots.Visible = ColorMode && showShots;
            grid.Visible = !ColorMode || !showShots;
        }
        void UpdateButtons() {
            bool pairAvailable = !busy && report != null && report.TrackNames.Length >= 2;
            live.Enabled = ai.Enabled = swap.Enabled = pairAvailable;
            classTrack.Enabled = !busy && report != null && report.TrackNames.Length > 0;
            refresh.Enabled = mode.Enabled = view.Enabled = readColors.Enabled = !busy;
            cut.Enabled = !busy && detect != null && report != null && report.TrackNames.Length > 0 && contextBound;
            save.Enabled = !busy && previewCurrent && report != null && report.CanExport;
            open.Visible = !String.IsNullOrEmpty(savedFile);
            open.Enabled = !busy && !String.IsNullOrEmpty(savedFile);
        }
        Task ChangeTrack(bool changedLive) {
            if (busy || report == null || live.SelectedIndex < 0 || ai.SelectedIndex < 0)
                return Task.FromResult(0);
            int nextLive = live.SelectedIndex + 1, nextAi = ai.SelectedIndex + 1;
            if (nextLive == nextAi) {
                if (changedLive) nextAi = report.Live;
                else nextLive = report.Ai;
            }
            return SelectPair(nextLive, nextAi);
        }
        Task SelectPair(int nextLive, int nextAi) {
            if (previewCurrent && nextLive == report.Ai && nextAi == report.Live) {
                busy = true;
                try { report.SwapTracks(); Display(report); }
                finally { busy = false; UpdateButtons(); }
                return Task.FromResult(0);
            }
            return LoadPreview(true, nextLive, nextAi);
        }
        bool contextBound;
        async Task<EpisodeDurationReport> Fetch(string timelineId, int liveTrack, int aiTrack, int colorTrack = 0) {
            object data = await read(Data.Map("timelineId", timelineId, "live", liveTrack, "ai", aiTrack,
                "mode", ColorMode ? "color" : "tracks", "classTrack", colorTrack > 0 ? colorTrack : Math.Max(1, classTrack.SelectedIndex + 1)));
            return await Task.Run(() => new EpisodeDurationReport(data));
        }
        async Task LoadPreview(bool bound, int liveTrack = 0, int aiTrack = 0) {
            if (busy) return;
            busy = true;
            UpdateButtons();
            status.Text = "正在读取当前时间线…";
            try {
                var next = await Fetch(bound ? report.TimelineId : "",
                    liveTrack > 0 ? liveTrack : Math.Max(1, live.SelectedIndex + 1),
                    aiTrack > 0 ? aiTrack : (ai.SelectedIndex >= 0 ? ai.SelectedIndex + 1 : 2));
                if (IsDisposed) return;
                if (report == null && !ColorMode && next.TrackNames.Length == 1) {
                    mode.SelectedIndex = 1;
                    next = await Fetch(next.TimelineId, 1, 2, 1);
                }
                if (!IsDisposed) Display(next);
            } catch (Exception ex) { if (!IsDisposed) ReadFailed(ex); }
            finally { if (!IsDisposed) { busy = false; UpdateButtons(); } }
        }
        static void BindTrack(ComboBox box, string[] tracks, int selected) {
            if (!tracks.SequenceEqual(box.Items.Cast<string>())) {
                box.BeginUpdate();
                try { box.Items.Clear(); box.Items.AddRange(tracks); }
                finally { box.EndUpdate(); }
            }
            box.SelectedIndex = selected >= 1 && selected <= tracks.Length ? selected - 1 : -1;
        }
        void Display(EpisodeDurationReport next) {
            string selection = grid.CurrentRow == null ? null : ((EpisodeDurationRow)grid.CurrentRow.Tag).Source;
            detailError = null;
            report = next;
            contextBound = true;
            previewCurrent = next.ReadError.Length == 0;
            BindTrack(live, next.TrackNames, next.Live);
            BindTrack(ai, next.TrackNames, next.Ai);
            BindTrack(classTrack, next.TrackNames, next.ByColor ? next.ClassTrack : next.Live);
            context.Text = next.Project + "　/　" + next.Timeline + "　·　" + next.Fps + " fps";
            grid.SuspendLayout();
            try {
                grid.Rows.Clear();
                var rows = next.Rows.Select(r => {
                    var item = new DataGridViewRow { Height = grid.RowTemplate.Height, Tag = r };
                    item.CreateCells(grid, r.Episode, r.FileName, next.Seconds(r.LiveFrames), next.Seconds(r.AiFrames),
                        next.Seconds(r.TotalFrames), r.Review(next, false));
                    return item;
                }).ToArray();
                if (rows.Length > 0) {
                    grid.Rows.AddRange(rows);
                    var selected = rows.FirstOrDefault(r => ((EpisodeDurationRow)r.Tag).Source == selection) ?? rows[0];
                    grid.CurrentCell = selected.Cells[0];
                }
            } finally { grid.ResumeLayout(); }
            shots.SuspendLayout();
            try {
                shots.Rows.Clear();
                var items = next.Scenes.Select((scene, i) => {
                    var item = new DataGridViewRow { Height = shots.RowTemplate.Height, Tag = scene };
                    item.CreateCells(shots, i + 1, scene.Row.FileName, scene.Category, ColorText(scene), scene.Position, scene.End - scene.Start);
                    return item;
                }).ToArray();
                if (items.Length > 0) {
                    shots.Rows.AddRange(items);
                    int pending = Array.FindIndex(next.Scenes, s => s.Category == "待分类");
                    shots.CurrentCell = items[Math.Max(0, pending)].Cells[0];
                }
            } finally { shots.ResumeLayout(); }
            ShowDetails();
            if (!previewCurrent) Error(next.ReadError + " 可以刷新或改选其他轨道。");
            else if (next.ByColor) {
                status.Text = next.Scenes.Length == 0 ? "分类轨上没有启用的视频片段，请检查轨道或换轨后读取。" :
                    next.Scenes.Length + " 个镜头，" + next.Pending + " 段待分类。" +
                    (next.Pending > 0 ? "在达芬奇完成标色后点「读取人工分类」。" : "已完成分类，可以导出逐集时长和镜头清单。");
            }
            else if (next.TrackNames.Length < 2) status.Text = "当前时间线只有 " + next.TrackNames.Length + " 条视频轨，统计需要两条。";
            else if (next.Rows.Length == 0) status.Text = "所选轨道没有启用的视频片段。请检查轨道和片段开关，或换一对轨道。";
            else {
                string disabled = !next.TrackEnabled[next.Live - 1] ? "真人轨已停用，按 0 秒统计。" :
                    !next.TrackEnabled[next.Ai - 1] ? "AI 轨已停用，按 0 秒统计。" : "";
                status.Text = next.Rows.Length + " 项素材，" + next.Rows.Count(r => r.NeedsReview)
                    + " 项待核对。" + disabled + "秒数向下取整，整集时长从该素材的首帧算至末段结束。";
            }
        }
        void SetDetailsExpanded(bool expanded) {
            detailToggle.Text = expanded ? "收起明细" : "展开明细";
            detailToggle.Icon = expanded ? Icons.ChevronUp : Icons.ChevronDown;
            details.Visible = expanded;
            if (expanded) ShowDetails();
        }
        void ShowDetails() {
            if (!details.Visible) return;
            if (detailError != null) { details.Editor.Text = detailError; return; }
            if (ColorMode && showShots) {
                var scene = shots.CurrentRow == null ? null : shots.CurrentRow.Tag as DurationScene;
                if (scene == null || report == null) { details.Editor.Clear(); return; }
                details.Editor.Text = "源素材　" + scene.Row.Source + Environment.NewLine +
                    "开始　" + scene.Position + "　　时间线帧　[" + scene.Start + ", " + scene.End + ")" + Environment.NewLine +
                    "集内区间　" + report.Stamp(scene.Start - scene.Row.First) + "–" + report.Stamp(scene.End - scene.Row.First) +
                    "　　分类　" + scene.Category;
                return;
            }
            var row = grid.CurrentRow == null ? null : grid.CurrentRow.Tag as EpisodeDurationRow;
            if (row == null || report == null) { details.Editor.Clear(); return; }
            details.Editor.Text = String.Join(Environment.NewLine, new[] {
                "源素材　" + row.Source,
                "真人　" + (row.Live.Count == 0 ? "无" : report.Intervals(row.Live)),
                "AI　" + (row.Ai.Count == 0 ? "无" : report.Intervals(row.Ai)),
                "核对　" + row.Review(report, true)
            });
        }
        void Error(string message) {
            status.Text = detailError = message;
            SetDetailsExpanded(true);
        }
        void ReadFailed(Exception ex) {
            previewCurrent = contextBound = false;
            grid.Rows.Clear();
            shots.Rows.Clear();
            context.Text = "尚未取得本次时间线统计";
            Error(ex.Message);
        }
        static string ColorText(DurationScene scene) {
            if (scene.Category == "真人") return "绿色";
            if (scene.Category == "AI") return "橙色";
            switch (scene.Color.ToLowerInvariant()) {
                case "": return "未标色";
                case "beige": return "米色";
                case "purple": return "紫色";
                case "blue": return "蓝色";
                default: return "其他（" + scene.Color + "）";
            }
        }
        async Task DetectScenes() {
            if (busy || detect == null || report == null || !contextBound) return;
            int track = ColorMode ? classTrack.SelectedIndex + 1 : report.Live;
            if (track <= 0 || track > report.TrackNames.Length) return;
            string message = "时间线　" + report.Timeline + Environment.NewLine + "分类轨　" + report.TrackNames[track - 1]
                + Environment.NewLine + "达芬奇将在新副本上探测整条时间线的切点。副本分类轨原有的绿、橙片段会转为待分类。";
            if (!UI.AskConfirm(this, WindowPalette, "探测场景切点", message, "创建副本并探测")) return;
            busy = detecting = true;
            UpdateButtons();
            status.Text = "达芬奇正在分类副本上探测切点，请等待分析完成…";
            try {
                var result = await detect(Data.Map("timelineId", report.TimelineId, "classTrack", track,
                    "token", Guid.NewGuid().ToString("N").Substring(0, 8)));
                string copyId = Data.Text(result, "timelineId");
                if (copyId.Length == 0 || copyId == report.TimelineId) throw new InvalidDataException("未能确认分类副本，请在达芬奇核对后刷新。");
                mode.SelectedIndex = 1; showShots = true; SetModeControls();
                Display(await Fetch(copyId, 1, 2, track));
                if (previewCurrent) status.Text = "分类轨切前 " + Data.Number(result, "before") + " 段，切后 "
                    + Data.Number(result, "after") + " 段。请在当前副本给镜头标色，再点「读取人工分类」。";
            } catch (Exception ex) { ReadFailed(ex); }
            finally { busy = detecting = false; UpdateButtons(); }
        }
        string ChooseFile(string suggested) {
            using (var picker = new SaveFileDialog { Filter = "Excel 工作簿 (*.xlsx)|*.xlsx", DefaultExt = "xlsx",
                FileName = suggested, AddExtension = true, RestoreDirectory = true, OverwritePrompt = true }) {
                return picker.ShowDialog(this) == DialogResult.OK ? picker.FileName : null;
            }
        }
        static string SuggestedName(EpisodeDurationReport value) {
            string label = value.Project + "_" + value.Timeline;
            foreach (char c in Path.GetInvalidFileNameChars()) label = label.Replace(c, '_');
            if (label.Length > 120) label = label.Substring(0, 120);
            return label.TrimEnd(' ', '.') + "_真人与AI时长.xlsx";
        }
        async Task SaveReport() {
            if (busy || !previewCurrent || report == null || !report.CanExport) return;
            busy = true;
            UpdateButtons();
            try {
                string path = chooseFile(SuggestedName(report));
                if (String.IsNullOrEmpty(path)) return;
                bool overwrite = File.Exists(path);
                status.Text = "正在核对时间线并读取最新剪辑…";
                EpisodeDurationReport latest;
                try { latest = await Fetch(report.TimelineId, report.Live, report.Ai); }
                catch (Exception ex) { if (!IsDisposed) ReadFailed(ex); return; }
                if (IsDisposed) return;
                Display(latest);
                if (!latest.CanExport) return;
                writing = true;
                status.Text = "正在保存 Excel…";
                await Task.Run(() => EpisodeDurationWorkbook.Save(latest, path, overwrite));
                savedFile = path;
                status.Text = "已导出 " + latest.Rows.Length + " 项素材　·　" + Path.GetFileName(path);
            } catch (Exception ex) {
                if (!IsDisposed) Error("无法保存统计表，请检查文件占用和目录写入权限。" + Environment.NewLine + ex.Message);
            } finally {
                writing = false;
                if (!IsDisposed) { busy = false; UpdateButtons(); }
            }
        }
    }
}
