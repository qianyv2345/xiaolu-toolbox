using System;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed partial class MainForm {
        FolderBatchPage fileTools;
        bool batchRunning;
        TextBox batchInput { get { return fileTools.Input; } }
        ComboBox batchMode { get { return fileTools.Mode; } }

        void BuildFileTools() {
            fileTools = new FolderBatchPage(this, Page("文件工具"), active => batchRunning = active);
        }
    }

    internal sealed partial class FolderBatchPage {
        readonly MainForm owner;
        readonly Action<bool> runningChanged;
        readonly Font headingFont = new Font("Microsoft YaHei UI", 12.5f, FontStyle.Bold);
        readonly Font noteFont = new Font("Microsoft YaHei UI", 9.5f);
        internal readonly TextBox ParentPath = UI.Text(320), Prefix = UI.Text(96), Suffix = UI.Text(96);
        internal readonly NumericUpDown Digits = UI.Number(1, 1, 9, 74);
        internal readonly ComboBox Mode = UI.Combo(200, "编号范围", "自定义名称");
        internal readonly RoundedGrid Grid = (RoundedGrid)UI.Grid();
        internal readonly SoftButton Create = UI.Button("创建文件夹", null, 174, true);
        internal readonly SoftButton Stop = UI.Button("停止创建", null, 110);
        internal readonly SoftButton Refresh = UI.Button("刷新预览", null, 110);
        internal readonly SoftButton SelectAll = UI.Button("全选", null, 66);
        internal readonly SoftButton Clear = UI.Button("取消全选", null, 92);
        readonly SoftButton browse = UI.Button("选择目录", null, 118);
        readonly SoftButton open = UI.Button("打开目录", null, 100);
        readonly Label inputLabel = UI.Label("编号列表"), hint = UI.Label(""), example = UI.Label("");
        internal readonly Label Message = UI.Label("");
        internal readonly StatusBadge Stage = new StatusBadge {
            Name = "FolderBatchStage", AccessibleName = "批量新建状态", Height = 26,
            Margin = Padding.Empty, Anchor = AnchorStyles.Right
        };
        internal TextBox Input { get; private set; }
        TableLayoutPanel numbering;

        internal FolderBatchPage(MainForm owner, Panel page, Action<bool> runningChanged) {
            this.owner = owner;
            this.runningChanged = runningChanged;
            var layout = UI.Stack(page, 80, 0);
            layout.Padding = new Padding(18, 12, 18, 12);
            var destination = BuildDestination();
            layout.Controls.Add(destination, 0, 0);
            var work = new TableLayoutPanel {
                Dock = DockStyle.Fill, Margin = Padding.Empty, RowCount = 1, ColumnCount = 2
            };
            work.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 39));
            work.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 61));
            work.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            TableLayoutPanel rules;
            var card = BuildRules(out rules);
            work.Controls.Add(card, 0, 0);
            work.Controls.Add(BuildPreview(), 1, 0);
            layout.Controls.Add(work, 0, 1);
            FitShortWorkspace(page, layout, destination, card, rules);
            BindEvents(page);
            UpdateMode();
        }

        // A 1080p work area at 200% can be shorter than the nominal minimum.
        // Reclaim spacing and the extra hint row, keeping the editor and actions.
        void FitShortWorkspace(Panel page, TableLayoutPanel layout, Control destination, Control card, TableLayoutPanel rules) {
            bool compact = false;
            EventHandler fit = (s, e) => {
                if (!page.Visible || page.Height == 0) return;
                bool shortPage = page.Height < UI.Px(page, 450);
                if (compact == shortPage) return;
                compact = shortPage;
                Func<int, int, int> px = (normal, small) => UI.Px(page, compact ? small : normal);
                layout.SuspendLayout();
                rules.SuspendLayout();
                try {
                    layout.Padding = new Padding(px(18, 14), px(12, 4), px(18, 14), px(12, 4));
                    layout.RowStyles[0].Height = px(80, 52);
                    destination.Margin = new Padding(0, 0, 0, px(14, 6));
                    destination.Padding = new Padding(px(16, 12), px(10, 0), px(16, 12), px(10, 0));
                    card.Padding = new Padding(px(16, 12), px(12, 4), px(16, 12), px(12, 4));
                    rules.RowStyles[0].Height = px(38, 28);
                    rules.RowStyles[2].Height = px(36, 24);
                    rules.RowStyles[4].Height = px(46, 0);
                    hint.Visible = !compact;
                } finally {
                    rules.ResumeLayout(true);
                    layout.ResumeLayout(true);
                }
            };
            page.VisibleChanged += fit;
            page.SizeChanged += fit;
        }

        internal void ApplyTheme(Palette palette) {
            hint.ForeColor = example.ForeColor = palette.SecondaryText;
        }

        Label Heading(string text) {
            var label = UI.Label(text, 140);
            label.Dock = DockStyle.Fill;
            label.Font = headingFont;
            return label;
        }

        Control BuildDestination() {
            var card = UI.Card(16, 10);
            card.Margin = new Padding(0, 0, 0, 14);
            ParentPath.Name = "FolderBatchParent";
            ParentPath.AccessibleName = "目标目录";
            browse.Name = "FolderBatchBrowse";
            browse.Icon = Icons.Folder;
            open.Name = "FolderBatchOpen";
            open.Ghost = true;
            card.Controls.Add(UI.FlexRow(new Control[] {
                UI.Label("目标目录", 72), ParentPath, browse, open
            }, 0, 100, 0, 0));
            return card;
        }

        Control BuildRules(out TableLayoutPanel rules) {
            RoundCardPanel card;
            rules = UI.CardStack(out card, 16, 12, true, 12, 38, 46, 36, 0, 46, 0);
            card.Margin = new Padding(0, 0, 8, 0);
            var heading = new TableLayoutPanel {
                Dock = DockStyle.Fill, Margin = Padding.Empty, ColumnCount = 2, RowCount = 1
            };
            heading.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            heading.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            heading.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            heading.Controls.Add(Heading("批量新建文件夹"), 0, 0);
            heading.Controls.Add(Stage, 1, 0);
            rules.Controls.Add(heading, 0, 0);
            Mode.Name = "FolderBatchMode";
            Mode.AccessibleName = "命名方式";
            rules.Controls.Add(UI.FlexRow(new Control[] { UI.Label("命名方式", 68), Mode }, 0, 100), 0, 1);
            inputLabel.Dock = DockStyle.Fill;
            rules.Controls.Add(inputLabel, 0, 2);
            var area = new RoundedTextArea { Margin = Padding.Empty };
            Input = area.Editor;
            Input.Name = "FolderBatchInput";
            // Keep one excess character so an oversized paste is rejected as a
            // whole instead of silently accepting the editor's 32K prefix.
            Input.MaxLength = FolderBatch.InputLimit + 1;
            rules.Controls.Add(area, 0, 3);
            hint.Dock = DockStyle.Fill;
            hint.Margin = Padding.Empty;
            hint.Font = noteFont;
            hint.Name = "FolderBatchHint";
            rules.Controls.Add(hint, 0, 4);

            // AutoSize reclaims both rows for the multiline editor in custom mode.
            rules.RowStyles[5].SizeType = SizeType.AutoSize;
            numbering = new TableLayoutPanel {
                Dock = DockStyle.Fill, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
                Margin = Padding.Empty, RowCount = 2, ColumnCount = 1
            };
            numbering.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            numbering.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
            numbering.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
            Prefix.Name = "FolderBatchPrefix";
            Suffix.Name = "FolderBatchSuffix";
            Digits.Name = "FolderBatchDigits";
            Prefix.AccessibleName = "名称前缀";
            Suffix.AccessibleName = "名称后缀";
            Digits.AccessibleName = "编号位数";
            numbering.Controls.Add(UI.FlexRow(new Control[] {
                UI.Label("前缀", 42), Prefix, UI.Label("后缀", 42), Suffix
            }, 0, 50, 0, 50), 0, 0);
            example.AutoEllipsis = true;
            example.Font = noteFont;
            numbering.Controls.Add(UI.FlexRow(new Control[] {
                UI.Label("编号位数", 68), Digits, example
            }, 0, 0, 100), 0, 1);
            rules.Controls.Add(numbering, 0, 5);
            return card;
        }

        Control BuildPreview() {
            var layout = new TableLayoutPanel {
                Dock = DockStyle.Fill, Margin = new Padding(8, 8, 0, 0), RowCount = 3, ColumnCount = 1
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46));
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 50));

            var action = new Panel { Width = 110, Height = 38, Margin = Padding.Empty };
            Refresh.Name = "FolderBatchRefresh";
            Refresh.Icon = Icons.Refresh;
            Stop.Name = "FolderBatchStop";
            Stop.Visible = false;
            Stop.Danger = true;
            Stop.Icon = Icons.Stop;
            Refresh.Dock = Stop.Dock = DockStyle.Fill;
            action.Controls.Add(Refresh);
            action.Controls.Add(Stop);
            SelectAll.Name = "FolderBatchSelectAll";
            Clear.Name = "FolderBatchClear";
            layout.Controls.Add(UI.FlexRow(new Control[] {
                Heading("创建预览"), SelectAll, Clear, action
            }, 100, 0, 0, 0), 0, 0);

            Grid.Name = "FolderBatchGrid";
            Grid.AccessibleName = "文件夹创建预览";
            Grid.AccessibleDescription = "按空格切换勾选，按回车查看完整路径和结果。";
            UI.CheckColumn(Grid);
            UI.Column(Grid, "name", "文件夹名称", 31);
            UI.Column(Grid, "path", "完整路径", 39);
            UI.Column(Grid, "state", "状态", 30);
            Grid.Columns[0].HeaderText = "勾选";
            Grid.Columns[0].ToolTipText = "全选或取消勾选可创建的文件夹";
            Grid.Margin = new Padding(0, 0, 0, 8);
            layout.Controls.Add(Grid, 0, 1);

            var footer = new TableLayoutPanel {
                Dock = DockStyle.Fill, Margin = Padding.Empty, RowCount = 1, ColumnCount = 2
            };
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            footer.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, Create.Width));
            footer.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
            Message.Name = "FolderBatchMessage";
            Message.Dock = DockStyle.Fill;
            Message.Margin = new Padding(0, 0, 8, 0);
            Message.AutoEllipsis = true;
            Create.Name = "FolderBatchCreate";
            Create.Icon = Icons.Check;
            Create.Anchor = AnchorStyles.Right;
            Create.Margin = Padding.Empty;
            footer.Controls.Add(Message, 0, 0);
            footer.Controls.Add(Create, 1, 0);
            layout.Controls.Add(footer, 0, 2);
            return layout;
        }

        void BindEvents(Panel page) {
            ParentPath.TextChanged += (s, e) => SchedulePreview(true);
            foreach (var input in new[] { Input, Prefix, Suffix }) input.TextChanged += (s, e) => SchedulePreview(false);
            Digits.ValueChanged += (s, e) => SchedulePreview(false);
            Mode.SelectedIndexChanged += (s, e) => UpdateMode();
            browse.Click += async (s, e) => await BrowseAsync();
            open.Click += async (s, e) => await OpenAsync();
            Refresh.Click += async (s, e) => await PreviewAsync();
            SelectAll.Click += (s, e) => SelectReady(true);
            Clear.Click += (s, e) => SelectReady(false);
            Create.Click += async (s, e) => await CreateAsync();
            Stop.Click += (s, e) => StopAfterCurrent();
            Grid.CellMouseDown += (s, e) => {
                if (e.Button == MouseButtons.Left && e.RowIndex >= 0 && e.ColumnIndex == 0)
                    ToggleRows(new[] { Grid.Rows[e.RowIndex] });
            };
            Grid.ColumnHeaderMouseClick += (s, e) => {
                if (e.Button == MouseButtons.Left && e.ColumnIndex == 0) SelectReady(selection.Count < selection.Available);
            };
            Grid.CellDoubleClick += (s, e) => {
                if (e.ColumnIndex > 0 && e.RowIndex >= 0) ShowDetails(Grid.Rows[e.RowIndex]);
            };
            Grid.KeyDown += (s, e) => {
                if (e.Modifiers != Keys.None || Grid.CurrentRow == null) return;
                if (e.KeyCode == Keys.Space) {
                    e.SuppressKeyPress = true;
                    ToggleRows(Grid.SelectedRows.Count > 0 ? Grid.SelectedRows.Cast<DataGridViewRow>().ToArray() : new[] { Grid.CurrentRow });
                } else if (e.KeyCode == Keys.Enter) {
                    e.SuppressKeyPress = true;
                    ShowDetails(Grid.CurrentRow);
                }
            };
            previewTimer.Tick += async (s, e) => {
                previewTimer.Stop();
                await PreviewAsync();
            };
            page.Disposed += (s, e) => {
                DisposePreview();
                headingFont.Dispose();
                noteFont.Dispose();
            };
        }

        void ShowDetails(DataGridViewRow row) {
            var item = row.Tag as FolderBatchItem;
            if (item == null) return;
            UI.ShowInfo(owner, owner.CurrentPalette, "文件夹详情", item.Name + "\r\n" + item.Path + "\r\n" + item.State);
        }
    }
}
