using System;
using System.Collections.Generic;
using System.Linq;

namespace Xiaolu.Desktop {
    internal enum ScriptPositionKind { None, Subtitle, Ocr, Manual, Action, Nearby, Duration, SharedCue }

    internal struct ScriptPosition {
        internal readonly ScriptParagraph Paragraph;
        internal readonly ScriptPositionKind Kind;
        internal ScriptPosition(ScriptParagraph paragraph, ScriptPositionKind kind) {
            Paragraph = paragraph;
            Kind = kind;
        }

        internal static ScriptPosition FromLine(ScriptDocument doc, ScriptLine line, ScriptPositionKind kind) {
            if (doc == null || line == null || line.SourceIndex < 0 || line.SourceIndex >= doc.Paragraphs.Count)
                return new ScriptPosition();
            var entry = doc.Paragraphs[line.SourceIndex];
            return entry.Dialogue == line ? new ScriptPosition(entry, kind) : new ScriptPosition();
        }
    }

    // The reader follows the same snapshot as subtitle proofing. Estimated positions are
    // display-only and never become matches, reviewed lines or Resolve seek requests.
    internal sealed class ScriptPlayback {
        struct Span {
            internal int First, Last;
            internal ScriptPosition Position;
        }
        readonly List<Span> spans = new List<Span>();
        internal readonly Dictionary<string, int> Anchors = new Dictionary<string, int>();
        internal readonly int Start, End;
        internal readonly bool DurationOnly;
        internal readonly int HalfSecond;

        internal ScriptPlayback(ScriptDocument doc, string episode, SubtitleCue[] cues,
            IEnumerable<SubtitleFinding> findings, int start, int end, int fps) {
            Start = start;
            End = end;
            HalfSecond = Math.Max(1, (fps + 1) / 2);
            if (doc == null || doc.Paragraphs.Count == 0) return;

            // Use every segment of a split line. Do not treat an adjacent cue attached
            // to a missing line for audit navigation as evidence of that line.
            var reliable = new Dictionary<SubtitleCue, List<ScriptLine>>();
            foreach (var row in findings) {
                if (row.Line == null || row.Segments.Length == 0) continue;
                foreach (var cue in row.Segments) {
                    if (!Anchors.ContainsKey(cue.Key)) Anchors[cue.Key] = row.Line.LineIndex;
                    if (row.Review) continue;
                    List<ScriptLine> matches;
                    if (!reliable.TryGetValue(cue, out matches)) reliable[cue] = matches = new List<ScriptLine>();
                    if (!matches.Contains(row.Line)) matches.Add(row.Line);
                }
            }
            if (episode == "全部集数" && doc.Episodes.Count == 1) episode = doc.Episodes[0];
            if (String.IsNullOrEmpty(episode) || episode == "全部集数") return;
            var first = doc.Paragraphs.FindIndex(p => p.Ep == episode);
            var last = doc.Paragraphs.FindLastIndex(p => p.Ep == episode);
            if (first < 0) return;
            if (cues.Length == 0 || !doc.Lines.Any(l => l.Ep == episode)) {
                if (end <= start) return;
                DurationOnly = true;
                AddRange(doc, episode, first, last, start, end, ScriptPositionKind.Duration);
                return;
            }

            ScriptLine previous = null;
            int cursor = start;
            for (int i = 0; i <= cues.Length; i++) {
                var cue = i < cues.Length ? cues[i] : null;
                int nextFrame = cue == null ? end : cue.First;
                List<ScriptLine> matches = null;
                if (cue != null) reliable.TryGetValue(cue, out matches);
                if (matches != null && matches.Count > 1) matches.Sort((x, y) => x.LineIndex.CompareTo(y.LineIndex));
                ScriptLine next = matches == null ? null : matches[0];
                if (nextFrame > cursor && (previous != null || i == 0) && (next != null || cue == null)) {
                    int before = spans.Count;
                    // Very short pauses should not flash several action paragraphs.
                    if (nextFrame - cursor >= HalfSecond && previous != next) {
                        AddRange(doc, episode, previous == null ? first : previous.SourceEnd + 1,
                            next == null ? last : next.SourceIndex - 1, cursor, nextFrame, ScriptPositionKind.Action);
                    }
                    if (before == spans.Count)
                        Add(cursor, nextFrame, ScriptPosition.FromLine(doc, previous ?? next, ScriptPositionKind.Nearby));
                }
                if (cue == null) break;
                if (cue.Last <= cursor) continue;
                int from = Math.Max(cursor, cue.First);
                if (matches != null && matches.Count > 1) {
                    var content = matches.Select(l => ScriptPosition.FromLine(doc, l, ScriptPositionKind.SharedCue).Paragraph)
                        .Where(p => p != null && p.Ep == episode).ToList();
                    Distribute(content, from, cue.Last, ScriptPositionKind.SharedCue);
                } else Add(from, cue.Last, ScriptPosition.FromLine(doc, next, ScriptPositionKind.Subtitle));
                cursor = cue.Last;
                previous = matches == null ? null : matches[matches.Count - 1];
            }
        }

        void AddRange(ScriptDocument doc, string episode, int first, int last, int start, int end, ScriptPositionKind kind) {
            var content = new List<ScriptParagraph>();
            for (int i = Math.Max(0, first); i <= last && i < doc.Paragraphs.Count; i++) {
                var p = doc.Paragraphs[i];
                if (p.Ep != episode) return;
                if (p.Kind == ScriptParagraphKind.Action || p.Kind == ScriptParagraphKind.Text ||
                    (kind == ScriptPositionKind.Duration && p.Dialogue != null && !p.Translation))
                    content.Add(p);
            }
            Distribute(content, start, end, kind);
        }

        void Distribute(List<ScriptParagraph> content, int start, int end, ScriptPositionKind kind) {
            if (content.Count == 0 || end <= start) return;
            // Short gaps with many directions should hold a readable line instead of
            // flickering through the entire scene. The other lines stay visible around it.
            int slots = Math.Max(1, (end - start) / HalfSecond);
            if (slots < content.Count) {
                var sampled = new List<ScriptParagraph>();
                for (int i = 0; i < slots; i++)
                    sampled.Add(content[(int)((long)i * content.Count / slots)]);
                content = sampled;
            }
            // Allocate a minimum hold to each paragraph, then distribute the rest by length.
            int weight = content.Sum(p => Weight(p)), done = 0;
            int hold = Math.Min(HalfSecond, (end - start) / content.Count);
            int extra = end - start - hold * content.Count;
            int at = start, count = 0;
            foreach (var p in content) {
                done += Weight(p);
                int until = start + (++count * hold) + (int)((long)extra * done / weight);
                Add(at, until, new ScriptPosition(p, kind));
                at = until;
            }
        }

        static int Weight(ScriptParagraph p) { return Math.Max(10, Math.Min(48, p.Text.Length)); }
        void Add(int first, int last, ScriptPosition position) {
            if (position.Paragraph != null && last > first)
                spans.Add(new Span { First = first, Last = last, Position = position });
        }

        internal ScriptPosition At(int frame) {
            int lo = 0, hi = spans.Count;
            while (lo < hi) {
                int mid = lo + (hi - lo) / 2;
                if (spans[mid].Last <= frame) lo = mid + 1;
                else hi = mid;
            }
            return lo < spans.Count && spans[lo].First <= frame ? spans[lo].Position : new ScriptPosition();
        }
    }
}
