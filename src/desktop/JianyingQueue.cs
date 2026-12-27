using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Xiaolu.Jianying;

namespace Xiaolu.Desktop {
    // Capture the inputs on the UI thread. A scan never reads controls or writes an output directory.
    internal sealed class JianyingScan {
        internal readonly string Source, Manuscripts, Output;
        internal readonly SubtitleMode Mode;

        internal JianyingScan(string source, string manuscripts, string output, SubtitleMode mode) {
            Source = Normalize(source);
            Manuscripts = Normalize(manuscripts);
            Output = Normalize(output);
            Mode = mode;
        }

        static string Normalize(string path) {
            return (path ?? "").Trim().Trim('"');
        }

        internal string MissingInput {
            get {
                if (Source.Length == 0) return "请选择素材文件夹。";
                if (Mode == SubtitleMode.Manuscript && Manuscripts.Length == 0) return "请选择文稿文件夹，支持 TXT 和 MD。";
                if (Output.Length == 0) return "请选择字幕输出目录。";
                return "";
            }
        }

        internal JianyingQueue Read() {
            var jobs = SubtitlePlan.Scan(Source, Manuscripts, Output, Mode);
            return new JianyingQueue(jobs, LocalOcr.Available(LocalOcr.FindRuntime()));
        }
    }

    // Grid selection is just a highlight. Only checked, unpublished jobs can enter a batch.
    internal sealed class JianyingQueue {
        readonly Dictionary<SubtitleJob, bool> choices = new Dictionary<SubtitleJob, bool>();
        internal readonly IList<SubtitleJob> Jobs;
        internal readonly bool HasRuntime;
        internal int CheckedCount { get; private set; }
        internal int AvailableCount { get { return choices.Count; } }
        internal int ProblemCount { get; private set; }
        internal bool CanStart { get { return HasRuntime && CheckedCount > 0; } }
        internal List<SubtitleJob> RetryBatch { get; private set; }

        internal JianyingQueue(List<SubtitleJob> jobs, bool hasRuntime) {
            Jobs = jobs.AsReadOnly();
            HasRuntime = hasRuntime;
            foreach (var job in jobs) {
                if (!job.Ready) ProblemCount++;
                else if (!job.Published) choices.Add(job, true);
            }
            CheckedCount = choices.Count;
        }

        internal bool IsChecked(SubtitleJob job) {
            bool value;
            return choices.TryGetValue(job, out value) && value;
        }

        internal bool SetChecked(SubtitleJob job, bool value) {
            bool previous;
            if (!choices.TryGetValue(job, out previous) || previous == value) return false;
            choices[job] = value;
            CheckedCount += value ? 1 : -1;
            // The previous batch is invalid as soon as the user's selection changes.
            RetryBatch = null;
            return true;
        }

        internal void MarkSaved(SubtitleJob job) {
            if (!job.Published) return;
            if (IsChecked(job)) CheckedCount--;
            choices.Remove(job);
        }

        internal List<SubtitleJob> CheckedJobs() {
            return Jobs.Where(IsChecked).ToList();
        }

        internal void FinishBatch(List<SubtitleJob> batch) {
            foreach (var job in batch) MarkSaved(job);
            RetryBatch = batch.Any(IsChecked) ? batch : null;
        }

        internal void RestoreSelection(JianyingQueue previous) {
            if (previous.CheckedCount == previous.AvailableCount) return;
            // Refreshing a custom selection must not silently include newly discovered files.
            var selected = new HashSet<string>(previous.CheckedJobs().Select(job => job.MediaPath),
                StringComparer.OrdinalIgnoreCase);
            foreach (var job in Jobs) SetChecked(job, selected.Contains(job.MediaPath));
        }

        internal void SelectFiles(IEnumerable<string> files) {
            var names = new HashSet<string>(files, StringComparer.OrdinalIgnoreCase);
            if (names.Count == 0) return;
            foreach (var job in Jobs) SetChecked(job, names.Contains(Path.GetFileName(job.MediaPath)));
        }
    }
}
