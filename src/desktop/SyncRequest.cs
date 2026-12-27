using System;
using System.Collections.Generic;
using System.Linq;

namespace Xiaolu.Desktop {
    // Copy the user choices before crossing the UI/worker boundary. The disk
    // check may involve a slow network drive. Never read controls on that worker.
    internal sealed class SyncRequest {
        internal readonly string Project, Target;
        internal readonly int Interval;
        readonly string[] paths;
        readonly Dictionary<string, string> targets;

        internal SyncRequest(string project, string target, int seconds, IEnumerable<string> sources,
            IDictionary<string, string> mappings) {
            Project = project;
            Target = target;
            Interval = seconds;
            paths = sources.ToArray();
            targets = new Dictionary<string, string>(mappings, StringComparer.OrdinalIgnoreCase);
        }

        internal bool SameAs(SyncRequest other) {
            return Project == other.Project && Target == other.Target && Interval == other.Interval
                && paths.SequenceEqual(other.paths, StringComparer.OrdinalIgnoreCase)
                && targets.Count == other.targets.Count
                && targets.All(pair => other.targets.ContainsKey(pair.Key) && other.targets[pair.Key] == pair.Value);
        }

        internal void CheckTargets(IEnumerable<MediaFolder> available, bool requireDefault) {
            var ids = new HashSet<string>(available.Select(folder => folder.Id), StringComparer.Ordinal);
            if (requireDefault && (String.IsNullOrEmpty(Target) || !ids.Contains(Target)))
                throw new InvalidOperationException("原媒体池父文件夹不可用，请重新选择目标。");
            foreach (var pair in targets) {
                if (!ids.Contains(pair.Value))
                    throw new InvalidOperationException("单独指定的媒体池目录已不可用，请在「选择源文件夹」中重新设置。" + Environment.NewLine + pair.Key);
            }
        }

        internal object ValidateAndBuild() {
            var sources = SyncSources.Validated(paths, true, targets, Target);
            return Data.Map("source", sources[0], "sources", sources, "targetId", Target,
                "mappings", SyncSources.Mappings(sources, targets), "interval", Interval);
        }

        internal void Save(Settings settings) {
            if (String.IsNullOrEmpty(Project)) return;
            object previous;
            bool hadPrevious = settings.Projects.TryGetValue(Project, out previous);
            var next = new Dictionary<string, object>(Data.Obj(previous));
            next["syncSource"] = paths.FirstOrDefault() ?? "";
            next["syncSources"] = paths;
            next["syncMappings"] = SyncSources.Mappings(paths, targets);
            next["syncTarget"] = Target;
            next["syncInterval"] = Interval;
            settings.Projects[Project] = next;
            try { settings.Save(); }
            catch {
                if (hadPrevious) settings.Projects[Project] = previous;
                else settings.Projects.Remove(Project);
                throw;
            }
        }
    }
}
