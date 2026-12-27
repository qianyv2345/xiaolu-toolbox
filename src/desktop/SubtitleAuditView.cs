using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    // Hold the exact document slice and Resolve IDs used for a single check.
    // A later selection must never redirect a pending request or its seek target.
    internal sealed class SubtitleAuditContext {
        internal readonly ScriptLine[] Lines;
        internal readonly int Track;
        internal readonly Func<bool> IsCurrent;
        readonly string project, timeline;
        readonly Func<string, string, object, Task<object>> call;

        internal SubtitleAuditContext(ScriptLine[] lines, string project, string timeline, int track,
            Func<bool> isCurrent, Func<string, string, object, Task<object>> call) {
            Lines = lines;
            this.project = project;
            this.timeline = timeline;
            Track = track;
            IsCurrent = isCurrent;
            this.call = call;
        }

        internal async Task<object> Read() {
            var reply = await call("subtitle_snapshot", project, Data.Map("timelineId", timeline, "track", Track));
            if (Data.Text(reply, "projectId") != project || Data.Text(reply, "timelineId") != timeline)
                throw new InvalidOperationException("项目或时间线已切换，请重新打开核对窗口。");
            int resolved = Data.Number(reply, "track");
            if (Track > 0 && resolved > 0 && resolved != Track)
                throw new InvalidOperationException("字幕轨已切换，请重新选择字幕轨。");
            return reply;
        }

        internal Task Seek(SubtitleCue cue) {
            return call("subtitle_seek", project, Data.Map("timelineId", timeline, "frame", cue.First));
        }
    }

    internal sealed class SubtitleAuditView : ThemedForm {
        readonly SubtitleAuditContext context;
        readonly Action<string> copyText;
        readonly Timer monitor = new Timer { Interval = 300 };
        readonly RoundedGrid grid = (RoundedGrid)UI.Grid();
        readonly Label heading = UI.Label(""), counter = UI.Label(""), state = UI.Label("");
        readonly StatusBadge badge = new StatusBadge { AutoFit = false, Width = 136 };
        readonly SoftButton reload = UI.Button("重新核对", null, 124);
        readonly SoftButton previous = UI.Button("上一个问题", null, 102);
        readonly SoftButton next = UI.Button("下一个问题", null, 102);
        readonly SoftButton copy = UI.Button("复制待补原文", null, 126);
        readonly SoftButton seek = UI.Button("定位播放头", null, 118, true);
        readonly SoftButton errorDetails = UI.Button("查看详情", null, 96);
        readonly SoftCheckBox filter = new SoftCheckBox { Text = "仅看待复核", AutoSize = true };
        readonly RoundedTextArea original = new RoundedTextArea(), actual = new RoundedTextArea(), notes = new RoundedTextArea();
        readonly Label scriptTitle = UI.Label("剧本原文"), captionTitle = UI.Label("实际字幕");
        readonly List<int> issues = new List<int>();
        readonly Font headingFont, detailFont;
        readonly TableLayoutPanel layout, toolbar, titles, panels;
        List<SubtitleAuditRow> rows = new List<SubtitleAuditRow>();
        bool loading, seeking, filling, resizePending;
        string error = "";
        const string Hint = "点击时间码或在表格中按回车定位播放头。分段 1/2 表示该句的第一条字幕。字符数含空格和标点。";

        internal SubtitleAuditView(Form owner, Palette palette, SubtitleAuditContext context, Action<string> copyText) {
            this.context = context;
            this.copyText = copyText;
            Font = owner.Font;
            Icon = owner.Icon;
            TopMost = owner.TopMost;
            AutoScaleMode = AutoScaleMode.Dpi;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(1100, 700);
            MinimumSize = new Size(800, 500);
            Text = "字幕文字核对 · " + context.Lines[0].Ep + "  （仅核对字幕文字，不验证实际配音）";
            headingFont = new Font(Font.FontFamily, Font.Size * 1.25f, FontStyle.Bold);
            detailFont = new Font(Font, FontStyle.Bold);

            layout = UI.Stack(this, 48, 48, 0, 38, 110, 48);
            layout.Padding = new Padding(18, 10, 18, 8);
            heading.Name = "AuditSummary";
            heading.Font = headingFont;
            heading.AutoEllipsis = true;
            badge.Name = "AuditBadge";
            badge.Font = Font;
            reload.Name = "AuditReload";
            reload.Icon = Icons.Refresh;
            layout.Controls.Add(UI.FlexRow(new Control[] { heading, badge, reload }, 100, 0, 0), 0, 0);

            filter.Name = "AuditFilter";
            previous.Name = "AuditPrevious";
            next.Name = "AuditNext";
            copy.Name = "AuditCopy";
            seek.Name = "AuditSeek";
            counter.Name = "AuditPosition";
            counter.AutoEllipsis = true;
            toolbar = UI.FlexRow(new Control[] { filter, previous, next, counter, copy, seek }, 0, 0, 0, 100, 0, 0);
            layout.Controls.Add(toolbar, 0, 1);
            ConfigureGrid();
            layout.Controls.Add(grid, 0, 2);

            scriptTitle.Name = "AuditScriptTitle";
            captionTitle.Name = "AuditCaptionTitle";
            var noteTitle = UI.Label("核对说明");
            foreach (var title in new[] { scriptTitle, captionTitle, noteTitle }) {
                title.Font = detailFont;
                title.AutoEllipsis = true;
                title.Height = 30;
            }
            titles = UI.FlexRow(new Control[] { scriptTitle, captionTitle, noteTitle }, 32, 40, 28);
            layout.Controls.Add(titles, 0, 3);
            panels = UI.FlexRow(new Control[] { original, actual, notes }, 32, 40, 28);
            panels.Padding = Padding.Empty;
            SetReadOnly(original, "AuditOriginal", "剧本原文");
            SetReadOnly(actual, "AuditActual", "实际字幕");
            SetReadOnly(notes, "AuditNotes", "核对说明");
            layout.Controls.Add(panels, 0, 4);

            state.Name = "AuditState";
            state.AutoEllipsis = true;
            errorDetails.Name = "AuditErrorDetails";
            layout.Controls.Add(UI.FlexRow(new Control[] { state, errorDetails }, 100, 0), 0, 5);
            errorDetails.Click += (s, e) => UI.ShowInfo(this, WindowPalette, "核对详情", error);
            reload.Click += async (s, e) => await Reload();
            filter.CheckedChanged += (s, e) => { if (!filling && EnsureCurrent()) FillGrid(Selected); };
            previous.Click += (s, e) => MoveIssue(-1);
            next.Click += (s, e) => MoveIssue(1);
            copy.Click += (s, e) => CopyMissing();
            seek.Click += async (s, e) => await Seek();
            monitor.Tick += (s, e) => EnsureCurrent();
            Shown += async (s, e) => { monitor.Start(); await Reload(); };
            layout.SizeChanged += (s, e) => FitDetails();
            ShowResults(false);
            palette.Apply(this);
            ApplyWindowTheme(palette);
        }

        static void SetReadOnly(RoundedTextArea box, string name, string title) {
            box.Dock = DockStyle.Fill;
            box.Editor.Name = name;
            box.Editor.AccessibleName = title;
            box.Editor.ReadOnly = true;
        }

        void ConfigureGrid() {
            grid.Name = "AuditResults";
            grid.AccessibleName = "本集字幕核对结果";
            grid.MultiSelect = false;
            grid.Margin = new Padding(0, 8, 0, 0);
            grid.RowTemplate.Height = 40;
            grid.Columns.Add(new DataGridViewButtonColumn {
                Name = "time", HeaderText = "时间码定位", Width = 150,
                AutoSizeMode = DataGridViewAutoSizeColumnMode.None, SortMode = DataGridViewColumnSortMode.NotSortable
            });
            AddFixedColumn("type", "核对结果", 118);
            AddFixedColumn("position", "剧本位置 / 分段", 142);
            UI.Column(grid, "actual", "实际字幕");
            AddFixedColumn("counts", "行数 / 总字符", 132);
            AddFixedColumn("lengths", "每行字符", 110);
            grid.SizeChanged += (s, e) => {
                if (!LayoutPrepared || Disposing || IsDisposed) return;
                grid.Columns["lengths"].Visible = grid.Width >= UI.Px(grid, 890);
                if (!IsHandleCreated || resizePending || grid.CurrentRow == null) return;
                resizePending = true;
                BeginInvoke(new Action(() => {
                    resizePending = false;
                    if (!Disposing && !IsDisposed) RevealSelection();
                }));
            };
            grid.CurrentCellChanged += (s, e) => {
                if (filling || Disposing) return;
                if (!seeking) Status(Hint);
                UpdateSelection();
            };
            grid.CellContentClick += async (s, e) => {
                if (e.RowIndex >= 0 && e.ColumnIndex == 0 && grid.CurrentRow != null && e.RowIndex == grid.CurrentRow.Index) await Seek();
            };
            grid.KeyDown += async (s, e) => {
                if (e.KeyData != Keys.Enter) return;
                e.SuppressKeyPress = true;
                await Seek();
            };
        }

        void AddFixedColumn(string key, string title, int width) {
            UI.Column(grid, key, title);
            grid.Columns[key].AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
            grid.Columns[key].Width = width;
        }

        void ShowResults(bool show) {
            layout.SuspendLayout();
            toolbar.Visible = titles.Visible = panels.Visible = show;
            layout.RowStyles[1].Height = show ? UI.RowHeight(this, 48) : 0;
            layout.RowStyles[3].Height = show ? UI.RowHeight(this, 38) : 0;
            layout.RowStyles[4].Height = show ? UI.RowHeight(this, 110) : 0;
            if (show) FitDetails();
            reload.Primary = !show;
            layout.ResumeLayout(true);
        }

        void FitDetails() {
            if (!LayoutPrepared || !panels.Visible || Disposing) return;
            // Reserve three fully visible rows on short displays. The read-only
            // text areas scroll independently if the selected cue is longer.
            int reserved = layout.Padding.Vertical + grid.Margin.Vertical + grid.ColumnHeadersHeight + 3 * grid.RowTemplate.Height;
            reserved += (int)(layout.RowStyles[0].Height + layout.RowStyles[1].Height +
                layout.RowStyles[3].Height + layout.RowStyles[5].Height);
            int height = Math.Max(UI.Px(this, 92), Math.Min(UI.Px(this, 110), layout.Height - reserved));
            if (layout.RowStyles[4].Height != height) layout.RowStyles[4].Height = height;
        }

        // The grid scrolls a new current cell into view, but not an existing
        // one when the window shrinks. Keep its matching details in sight.
        void RevealSelection() {
            if (grid.CurrentRow == null || grid.Height <= grid.ColumnHeadersHeight) return;
            int first = grid.FirstDisplayedScrollingRowIndex;
            int count = Math.Max(1, grid.DisplayedRowCount(false));
            int index = grid.CurrentRow.Index;
            if (first >= 0 && (index < first || index >= first + count))
                grid.FirstDisplayedScrollingRowIndex = Math.Max(0, index - count / 2);
        }

        internal bool EnsureCurrent() {
            if (IsDisposed || Disposing) return false;
            if (context.IsCurrent()) return true;
            Close();
            return false;
        }

        SubtitleAuditRow Selected {
            get { return grid.CurrentRow == null ? null : grid.CurrentRow.Tag as SubtitleAuditRow; }
        }

        void Status(string text, Exception problem = null) {
            error = problem == null ? "" : text + Environment.NewLine + problem.Message;
            state.Text = problem == null ? text : text + "　" + problem.Message.Split('\r', '\n')[0];
            errorDetails.Visible = problem != null;
        }

        void Summary(int track, int count, string message, BadgeTone tone) {
            string source = track > 0 ? "ST" + track : "自动选轨";
            heading.Text = context.Lines[0].Ep + "  ·  " + source + "　" + context.Lines.Length + " 句剧本" +
                (count > 0 ? "  ·  " + count + " 条字幕" : "");
            badge.Text = message;
            badge.Tone = tone;
        }

        async Task Reload() {
            if (loading || seeking || !EnsureCurrent()) return;
            var previousRow = Selected;
            loading = true;
            reload.Enabled = false;
            reload.Text = "核对中";
            rows.Clear();
            grid.EmptyMessage = "正在读取字幕轨…";
            Summary(context.Track, 0, "正在读取", BadgeTone.Neutral);
            Status("仅读取本集字幕文字，不修改字幕或剧本。");
            FillGrid(null);
            try {
                var data = await context.Read();
                if (!EnsureCurrent()) return;
                int track = Data.Number(data, "track");
                var cues = SubtitleCue.Read(data);
                if (cues.Length == 0) {
                    Summary(track > 0 ? track : context.Track, 0, "暂无字幕", BadgeTone.Neutral);
                    grid.EmptyMessage = "未找到可用字幕。请在剧本悬浮窗选择有内容的字幕轨，再重新核对。";
                    return;
                }
                grid.EmptyMessage = "正在按剧本顺序核对本集字幕…";
                Summary(track, cues.Length, "正在核对", BadgeTone.Neutral);
                var result = await Task.Run(() => SubtitleAuditRow.Build(SubtitleAudit.Compare(context.Lines, cues), context.Lines));
                if (!EnsureCurrent()) return;
                rows = result;
                int reviews = rows.Count(r => r.Review);
                Summary(track, cues.Length, reviews > 0 ? reviews + " 条待复核" : "无需复核",
                    reviews > 0 ? BadgeTone.Warning : BadgeTone.Success);
                grid.EmptyMessage = "没有可核对的文字，请检查所选剧集与字幕轨。";
                Status(Hint);
            } catch (Exception ex) {
                if (!EnsureCurrent()) return;
                Summary(context.Track, 0, "核对失败", BadgeTone.Danger);
                grid.EmptyMessage = "核对未完成。请检查时间线与字幕轨，再重新核对。";
                Status("核对失败", ex);
            } finally {
                if (!IsDisposed && !Disposing) {
                    loading = false;
                    reload.Text = "重新核对";
                    reload.Enabled = true;
                    ShowResults(rows.Count > 0);
                    var keep = previousRow == null ? null : rows.FirstOrDefault(r => r.Cue.Key == previousRow.Cue.Key &&
                        r.MissingLine == previousRow.MissingLine && r.Position == previousRow.Position);
                    FillGrid(keep);
                }
            }
        }

        DataGridViewRow CreateRow(SubtitleAuditRow value) {
            var row = (DataGridViewRow)grid.RowTemplate.Clone();
            var caption = value.MissingLine ? null : new CaptionLayout(value.Cue.Text);
            row.CreateCells(grid, (value.MissingLine ? "邻近 " : "") + value.Cue.Time, value.Result, value.Position,
                caption == null ? "无对应字幕" : String.Join(" / ", caption.Lines),
                caption == null ? "—" : caption.Lines.Length + " 行 · " + caption.Total + " 字符",
                caption == null ? "—" : String.Join(" / ", caption.Lengths));
            row.Tag = value;
            if (value.Review) row.Cells[1].Style.Font = detailFont;
            row.Cells[1].ToolTipText = value.Result + Environment.NewLine + value.Difference;
            row.Cells[2].ToolTipText = value.Original;
            row.Cells[3].ToolTipText = caption == null ? value.Original : caption.Numbered;
            return row;
        }

        void FillGrid(SubtitleAuditRow keep) {
            filling = true;
            grid.SuspendLayout();
            try {
                issues.Clear();
                grid.Rows.Clear();
                if (!loading && !rows.Any(r => r.Review)) filter.Checked = false;
                var visible = new List<DataGridViewRow>();
                int selected = 0;
                foreach (var row in rows) {
                    if (filter.Checked && !row.Review) continue;
                    if (row == keep) selected = visible.Count;
                    if (row.Review) issues.Add(visible.Count);
                    visible.Add(CreateRow(row));
                }
                if (visible.Count > 0) {
                    grid.Rows.AddRange(visible.ToArray());
                    grid.CurrentCell = grid.Rows[selected].Cells["actual"];
                }
            } finally {
                grid.ResumeLayout();
                filling = false;
            }
            UpdateSelection();
            RevealSelection();
        }

        int Neighbor(int direction) {
            int current = grid.CurrentRow == null ? -1 : grid.CurrentRow.Index;
            int index = issues.BinarySearch(current);
            int target = index >= 0 ? index + direction : (~index) + (direction < 0 ? -1 : 0);
            return target < 0 || target >= issues.Count ? -1 : issues[target];
        }

        void MoveIssue(int direction) {
            if (loading || seeking || !EnsureCurrent()) return;
            int target = Neighbor(direction);
            if (target >= 0) grid.CurrentCell = grid.Rows[target].Cells["actual"];
        }

        void UpdateSelection() {
            var row = Selected;
            bool ready = !loading && !seeking;
            filter.Enabled = ready && issues.Count > 0;
            previous.Enabled = ready && Neighbor(-1) >= 0;
            next.Enabled = ready && Neighbor(1) >= 0;
            seek.Enabled = ready && row != null;
            seek.Text = seeking ? "正在定位" : row != null && row.MissingLine ? "定位邻近字幕" : "定位播放头";
            copy.Enabled = ready && row != null && !String.IsNullOrEmpty(row.Missing);
            counter.Text = row == null ? "" : row.Review ?
                "问题 " + (issues.BinarySearch(grid.CurrentRow.Index) + 1) + " / " + issues.Count :
                "第 " + (grid.CurrentRow.Index + 1) + " / " + grid.Rows.Count + " 项";
            scriptTitle.Text = row == null || row.Position == "—" ? "剧本原文" : "剧本原文　" + row.Position;
            captionTitle.Text = row == null ? "实际字幕" : row.MissingLine ? "实际字幕　整句缺失" :
                "实际字幕　" + row.Cue.Time + " – " + row.Cue.EndTime;
            original.Editor.Text = row == null ? "" : String.IsNullOrEmpty(row.Original) ? "无对应剧本台词" : row.Original;
            notes.Editor.Text = row == null ? "" : Describe(row);
            if (row == null) actual.Editor.Text = "";
            else if (row.MissingLine) actual.Editor.Text = "无对应字幕。邻近时间码为 " + row.Cue.Time + "。";
            else {
                var caption = new CaptionLayout(row.Cue.Text);
                actual.Editor.Text = String.Join(Environment.NewLine, caption.Lines) + Environment.NewLine + Environment.NewLine + caption.Summary;
            }
        }

        static string Describe(SubtitleAuditRow row) {
            string result = row.Result;
            var segments = row.Findings.FirstOrDefault(f => f.Segments.Length > 1);
            if (row.Review && segments != null)
                result += " · " + String.Join("、", row.Findings.Where(f => f.Review).Select(f => f.Kind).Distinct());
            if (!String.IsNullOrEmpty(row.Difference)) result += Environment.NewLine + row.Difference;
            if (segments != null) {
                // A sentence-level mismatch can belong to another part of the
                // same sentence. Keep the middle column specific to this cue.
                result += Environment.NewLine + "整句字幕　" +
                    String.Join(" / ", segments.Segments.Select(c => CaptionLayout.Normalize(c.Text).Replace("\n", " / ")));
            } else if (row.Findings.Count > 1) result += Environment.NewLine + row.Position;
            return result;
        }

        void CopyMissing() {
            var row = Selected;
            if (loading || seeking || row == null || String.IsNullOrEmpty(row.Missing) || !EnsureCurrent()) return;
            try {
                copyText(row.Missing);
                Status("已复制待补原文　" + row.Position);
            } catch (Exception ex) { Status("复制失败", ex); }
        }

        async Task Seek() {
            var row = Selected;
            if (loading || seeking || row == null || !EnsureCurrent()) return;
            seeking = true;
            reload.Enabled = false;
            UpdateSelection();
            Status("正在定位到 " + row.Cue.Time + "…");
            try {
                await context.Seek(row.Cue);
                if (EnsureCurrent()) Status((row.MissingLine ? "已定位到邻近字幕　" : "播放头已定位到　") + row.Cue.Time);
            } catch (Exception ex) {
                if (EnsureCurrent()) Status("定位失败", ex);
            } finally {
                if (!IsDisposed && !Disposing) {
                    seeking = false;
                    reload.Enabled = true;
                    UpdateSelection();
                }
            }
        }

        protected override void Dispose(bool disposing) {
            if (disposing) {
                monitor.Dispose();
                if (headingFont != null) headingFont.Dispose();
                if (detailFont != null) detailFont.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
