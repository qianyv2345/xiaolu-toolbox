using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    // Parse the complete response before replacing any live UI collection.
    // Stable ids belong to one project. Timelines with reused ids in another
    // project must never inherit an earlier batch selection or result.
    internal sealed class ResolveProjectCatalog {
        internal readonly string Id, Name;
        internal readonly Timeline[] Timelines;
        internal readonly string[] FolderNames, Presets;
        internal readonly MediaFolder[] Folders;
        internal readonly bool OmittedFolders;

        internal ResolveProjectCatalog(object state, string previousId, IEnumerable<Timeline> previous) {
            Id = Data.Text(state, "projectId");
            Name = Data.Text(state, "projectName");
            var existing = Id != "" && Id == previousId ? previous.ToDictionary(t => t.Id) : null;
            var timelineIds = new HashSet<string>(StringComparer.Ordinal);
            var timelines = new List<Timeline>();
            foreach (object item in Data.Items(Data.Get(state, "timelines"))) {
                var timeline = new Timeline {
                    Id = Data.Text(item, "id"), Index = Data.Number(item, "index"),
                    Name = Data.Text(item, "name"), Folder = Data.Text(item, "folder"),
                    Output = Data.Text(item, "outputName"), Tracks = Data.Number(item, "tracks")
                };
                if (timeline.Id == "" || !timelineIds.Add(timeline.Id))
                    throw new InvalidOperationException("时间线标识缺失或重复，请刷新项目后重试。");
                Timeline old;
                if (existing != null && existing.TryGetValue(timeline.Id, out old)) {
                    timeline.Checked = old.Checked;
                    timeline.Result = old.Result;
                }
                timelines.Add(timeline);
            }
            Timelines = timelines.ToArray();
            FolderNames = new[] { "全部文件夹" }.Concat(Timelines.Select(t => t.Folder).Distinct().OrderBy(n => n)).ToArray();
            Presets = Data.Items(Data.Get(state, "presets")).Select(Convert.ToString).ToArray();
            var folders = Data.Items(Data.Get(state, "folders")).Select(item => new MediaFolder {
                Id = Data.Text(item, "id"), Path = Data.Text(item, "path")
            }).ToArray();
            // The bridge addresses bins by id. If an id is ambiguous neither
            // of the two choices can safely be represented by that id.
            Folders = folders.Where(f => !String.IsNullOrWhiteSpace(f.Id))
                .GroupBy(f => f.Id, StringComparer.Ordinal).Where(group => group.Count() == 1)
                .Select(group => group.First()).ToArray();
            OmittedFolders = folders.Length != Folders.Length;
        }
    }

    internal static class MediaFolderPicker {
        // Keep the native drop-down and its scroll position intact when the
        // response is unchanged. Defer changes while a user is choosing an item.
        internal static bool Refresh(ComboBox box, IList<MediaFolder> folders, string wantedId,
            bool projectChanged, bool firstOnEmpty = false) {
            if (box.DroppedDown) {
                if (!projectChanged) return false;
                box.DroppedDown = false;
            }
            bool rebuild = box.Items.Count != folders.Count;
            int selection = -1;
            for (int i = 0; i < folders.Count; i++) {
                var folder = folders[i];
                if (folder.Id == wantedId && selection < 0) selection = i;
                if (rebuild) continue;
                var old = box.Items[i] as MediaFolder;
                if (old == null || old.Id != folder.Id || old.Path != folder.Path) rebuild = true;
            }
            if (firstOnEmpty && folders.Count > 0 && String.IsNullOrEmpty(wantedId)) selection = 0;
            if (!rebuild && box.SelectedIndex == selection) return true;
            box.BeginUpdate();
            try {
                if (rebuild) {
                    box.Items.Clear();
                    box.Items.AddRange(folders.ToArray());
                }
                if (selection != box.SelectedIndex) box.SelectedIndex = selection;
            } finally { box.EndUpdate(); }
            return true;
        }
    }
}
