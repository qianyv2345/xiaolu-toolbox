using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    // Checks live on Timeline. The grid's native selection is only the keyboard/mouse
    // highlight, scoped to the visible rows in one Resolve project.
    internal sealed class TimelineGridRows {
        readonly DataGridView grid;
        readonly IList<Timeline> source;
        readonly NaturalComparer names = new NaturalComparer();
        readonly Dictionary<string, Timeline> byId = new Dictionary<string, Timeline>(StringComparer.Ordinal);
        readonly Dictionary<string, DataGridViewRow> visibleRows = new Dictionary<string, DataGridViewRow>(StringComparer.Ordinal);
        int sortColumn = 2;
        bool descending;

        internal string ProjectId { get; private set; }
        internal bool IsBinding { get; private set; }
        internal int CheckedCount { get; private set; }
        internal int VisibleCheckedCount { get; private set; }
        internal int HiddenCheckedCount { get { return CheckedCount - VisibleCheckedCount; } }
        internal bool AllVisibleChecked { get { return grid.RowCount > 0 && VisibleCheckedCount == grid.RowCount; } }

        internal TimelineGridRows(DataGridView grid, IList<Timeline> source) {
            this.grid = grid;
            this.source = source;
        }

        // Reindex only when the source snapshot changes, never on a keystroke.
        internal void IndexSource() {
            byId.Clear();
            foreach (var item in source) byId[item.Id] = item;
        }

        internal void UpdateProgress(string id, string message) {
            Timeline item;
            if (String.IsNullOrEmpty(id) || !byId.TryGetValue(id, out item) || item.Result == message) return;
            item.Result = message;
            DataGridViewRow row;
            if (visibleRows.TryGetValue(id, out row)) row.Cells[6].Value = message;
        }

        internal bool ChangeSort(int column) {
            if (column != 1 && column != 2) return false;
            descending = column == sortColumn && !descending;
            sortColumn = column;
            return true;
        }

        internal void Bind(string project, IEnumerable<Timeline> visible, bool resetScroll) {
            var values = sortColumn == 1
                ? (descending ? visible.OrderByDescending(t => t.Index) : visible.OrderBy(t => t.Index)).ToList()
                : (descending ? visible.OrderByDescending(t => t.Name, names) : visible.OrderBy(t => t.Name, names)).ToList();
            bool sameProject = ProjectId == project;
            if (sameProject && SameOrder(values)) {
                for (int i = 0; i < values.Count; i++) UpdateRow(grid.Rows[i], values[i]);
            } else {
                ReplaceRows(values, sameProject, resetScroll);
            }
            ProjectId = project;
            CheckedCount = source.Count(t => t.Checked);
            VisibleCheckedCount = values.Count(t => t.Checked);
            var arrow = descending ? " ↓" : " ↑";
            SetHeader(1, "编号" + (sortColumn == 1 ? arrow : ""));
            SetHeader(2, "时间线" + (sortColumn == 2 ? arrow : ""));
        }

        void SetHeader(int column, string text) {
            if (grid.Columns[column].HeaderText != text) grid.Columns[column].HeaderText = text;
        }

        bool SameOrder(List<Timeline> values) {
            if (grid.RowCount != values.Count) return false;
            for (int i = 0; i < values.Count; i++)
                if (((Timeline)grid.Rows[i].Tag).Id != values[i].Id) return false;
            return true;
        }

        static void UpdateRow(DataGridViewRow row, Timeline value) {
            // A fresh snapshot replaces Timeline instances, including for unchanged
            // IDs. Subsequent checks and progress updates must target the new objects.
            row.Tag = value;
            SetCell(row.Cells[0], value.Checked);
            SetCell(row.Cells[1], value.Index);
            SetCell(row.Cells[2], value.Name);
            SetCell(row.Cells[3], value.Folder);
            SetCell(row.Cells[4], value.Tracks);
            SetCell(row.Cells[5], value.Output);
            SetCell(row.Cells[6], value.Result);
        }

        static void SetCell(DataGridViewCell cell, object value) {
            if (!Object.Equals(cell.Value, value)) cell.Value = value;
        }

        void ReplaceRows(List<Timeline> values, bool sameProject, bool resetScroll) {
            var highlights = new HashSet<string>(StringComparer.Ordinal);
            int first = sameProject && !resetScroll ? grid.FirstDisplayedScrollingRowIndex : -1;
            string top = first < 0 ? null : ((Timeline)grid.Rows[first].Tag).Id;
            var cursor = sameProject && grid.CurrentRow != null ? (Timeline)grid.CurrentRow.Tag : null;
            int column = cursor == null ? 0 : grid.CurrentCell.ColumnIndex;
            if (sameProject) {
                foreach (DataGridViewRow row in grid.SelectedRows) highlights.Add(((Timeline)row.Tag).Id);
            }
            IsBinding = true;
            grid.SuspendLayout();
            try {
                visibleRows.Clear();
                grid.Rows.Clear();
                if (values.Count == 0) return;
                var rows = new DataGridViewRow[values.Count];
                int cursorIndex = -1, topIndex = -1;
                for (int i = 0; i < values.Count; i++) {
                    var t = values[i];
                    var row = new DataGridViewRow { Height = grid.RowTemplate.Height, Tag = t };
                    row.CreateCells(grid, t.Checked, t.Index, t.Name, t.Folder, t.Tracks, t.Output, t.Result);
                    rows[i] = row;
                    visibleRows[t.Id] = row;
                    if (cursor != null && cursor.Id == t.Id) cursorIndex = i;
                    if (top != null && top == t.Id) topIndex = i;
                }
                grid.Rows.AddRange(rows);
                if (cursorIndex >= 0) grid.CurrentCell = rows[cursorIndex].Cells[column];
                // AddRange and assigning CurrentCell implicitly select a row in WinForms.
                grid.ClearSelection();
                if (highlights.Count > 0) {
                    foreach (var row in rows)
                        if (highlights.Contains(((Timeline)row.Tag).Id)) row.Selected = true;
                }
                if (resetScroll && grid.FirstDisplayedScrollingRowIndex > 0)
                    grid.FirstDisplayedScrollingRowIndex = 0;
                else if (first >= 0)
                    grid.FirstDisplayedScrollingRowIndex = topIndex >= 0 ? topIndex : Math.Min(first, rows.Length - 1);
            } finally {
                IsBinding = false;
                grid.ResumeLayout();
            }
        }

        internal void SetChecked(DataGridViewRow row, bool value) {
            var item = (Timeline)row.Tag;
            if (item.Checked == value) return;
            item.Checked = value;
            row.Cells[0].Value = value;
            CheckedCount += value ? 1 : -1;
            VisibleCheckedCount += value ? 1 : -1;
        }

        internal void ClearHidden() {
            foreach (var t in source)
                if (t.Checked && !visibleRows.ContainsKey(t.Id)) t.Checked = false;
            CheckedCount = VisibleCheckedCount;
        }
    }
}
