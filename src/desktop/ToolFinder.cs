using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal sealed class ToolFinder : ThemedForm {
        readonly ToolDestination[] entries;
        readonly TextBox query;
        readonly RoundedGrid results;
        readonly Label hint;
        readonly SoftButton open;
        internal ToolDestination Destination { get; private set; }

        internal ToolFinder(MainForm host, IEnumerable<ToolDestination> items) {
            entries = items.ToArray();
            Name = "ToolFinder";
            Text = "查找工具";
            Icon = host.Icon;
            Font = host.Font;
            ShowInTaskbar = MinimizeBox = false;
            StartPosition = FormStartPosition.CenterParent;
            Size = new Size(640, 524);
            MinimumSize = new Size(490, 370);

            var layout = UI.Stack(this, 50, 0, 48);
            query = UI.Text();
            query.Name = "ToolQuery";
            query.AccessibleName = "工具名称或关键词";
            var label = UI.Label("搜索", 48);
            layout.Controls.Add(UI.FlexRow(new Control[] { label, query }, 0, 100), 0, 0);

            results = (RoundedGrid)UI.Grid();
            results.Name = "ToolResults";
            results.AccessibleName = "匹配的工具";
            results.MultiSelect = false;
            results.EmptyMessage = "没有匹配的工具，试试“字幕”“文件夹”或“渲染”。";
            UI.Column(results, "title", "工具", 68);
            UI.Column(results, "module", "所属模块", 32);
            layout.Controls.Add(results, 0, 1);

            hint = UI.Label("", 250);
            hint.AutoEllipsis = true;
            open = UI.Button("打开", (s, e) => Confirm(), 88, true);
            open.Name = "OpenTool";
            var cancel = UI.Button("取消", null, 80);
            cancel.DialogResult = DialogResult.Cancel;
            layout.Controls.Add(UI.FlexRow(new Control[] { hint, cancel, open }, 100, 0, 0), 0, 2);
            CancelButton = cancel;
            AcceptButton = open;
            query.TextChanged += (s, e) => Filter();
            query.KeyDown += MoveSelection;
            results.CellMouseClick += (s, e) => {
                if (e.RowIndex >= 0 && e.Button == MouseButtons.Left) Confirm();
            };
            results.KeyDown += (s, e) => {
                if (e.KeyCode == Keys.Enter && e.Modifiers == Keys.None) {
                    e.SuppressKeyPress = true;
                    Confirm();
                }
            };
            host.CurrentPalette.Apply(this);
            hint.ForeColor = host.CurrentPalette.SecondaryText;
            ApplyWindowTheme(host.CurrentPalette);
            Shown += (s, e) => { Filter(); query.Focus(); };
        }

        void Filter() {
            var matches = ToolDestination.Find(entries, query.Text).ToArray();
            results.SuspendLayout();
            try {
                results.Rows.Clear();
                foreach (var item in matches) {
                    int row = results.Rows.Add(item.Title, item.Section);
                    results.Rows[row].Tag = item;
                }
                open.Enabled = matches.Length > 0;
                if (open.Enabled) {
                    results.CurrentCell = results[0, 0];
                    results.FirstDisplayedScrollingRowIndex = 0;
                }
                hint.Text = matches.Length + " 项    ↑ ↓ 选择    Enter 打开";
            } finally { results.ResumeLayout(); }
        }

        void MoveSelection(object sender, KeyEventArgs e) {
            if (e.Modifiers != Keys.None || (e.KeyCode != Keys.Down && e.KeyCode != Keys.Up)) return;
            e.SuppressKeyPress = true;
            if (results.CurrentCell == null) return;
            int target = results.CurrentCell.RowIndex + (e.KeyCode == Keys.Down ? 1 : -1);
            results.CurrentCell = results[0, Math.Max(0, Math.Min(target, results.RowCount - 1))];
        }

        void Confirm() {
            if (results.CurrentRow == null || !open.Enabled) return;
            Destination = results.CurrentRow.Tag as ToolDestination;
            if (Destination != null) DialogResult = DialogResult.OK;
        }
    }
}
