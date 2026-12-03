using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Xiaolu.Desktop {
    internal struct DurationSpan {
        internal readonly long Start, End;
        internal DurationSpan(long start, long end) { Start = start; End = end; }
    }
    internal sealed class DurationScene {
        internal readonly EpisodeDurationRow Row;
        internal readonly long Start, End;
        internal readonly string Color, Category, Timecode;
        internal DurationScene(EpisodeDurationRow row, long start, long end, string color, string timecode) {
            Row = row; Start = start; End = end; Color = color; Timecode = timecode;
            switch (color.Trim().ToLowerInvariant()) {
                case "green": case "绿色": case "綠色": Category = "真人"; break;
                case "orange": case "橙色": case "桔色": Category = "AI"; break;
                default: Category = "待分类"; break;
            }
        }
        internal string Position { get { return Timecode.Length > 0 ? Timecode : "第 " + Start + " 帧"; } }
    }

    internal sealed class EpisodeDurationRow {
        static readonly Regex EpisodePattern = new Regex(
            @"第\s*(\d+)\s*集|(?:episode|ep)[ _.-]*(\d+)|^(\d+)(?:$|[ _.-])",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        internal readonly string Source, FileName, Episode;
        internal readonly bool Numbered;
        internal readonly long First, Last;
        internal List<DurationSpan> Live, Ai;
        internal readonly List<DurationSpan> Gaps = new List<DurationSpan>(), Overlaps = new List<DurationSpan>();
        internal readonly List<DurationScene> Scenes = new List<DurationScene>();
        internal int Pending { get; private set; }
        internal bool Duplicate, CrossesSource;
        internal long LiveFrames { get { return Live.Sum(x => x.End - x.Start); } }
        internal long AiFrames { get { return Ai.Sum(x => x.End - x.Start); } }
        internal long TotalFrames { get { return Last - First; } }
        internal bool NeedsReview { get { return Duplicate || CrossesSource || Gaps.Count > 0 || Overlaps.Count > 0 || Pending > 0; } }

        internal EpisodeDurationRow(object source, EpisodeDurationReport report) {
            Source = Data.Text(source, "name");
            FileName = Source.Substring(Math.Max(Source.LastIndexOf('/'), Source.LastIndexOf('\\')) + 1);
            int dot = FileName.LastIndexOf('.');
            string stem = dot > 0 ? FileName.Substring(0, dot) : FileName;
            var match = EpisodePattern.Match(stem);
            Numbered = match.Success;
            Episode = Numbered ? String.Concat(match.Groups.Cast<Group>().Skip(1).First(g => g.Success).Value
                .Select(c => (char)('0' + CharUnicodeInfo.GetDecimalDigitValue(c)))).TrimStart('0') : stem;
            if (Numbered && Episode.Length == 0) Episode = "0";
            var clips = Data.Items(Data.Get(source, "clips")).Select(Data.Items).ToArray();
            if (Source.Length == 0 || clips.Length == 0 ||
                clips.Any(c => report.ByColor ? (c.Length < 4 || c.Length > 5 || !(c[3] is string)) : c.Length != 3))
                throw new InvalidDataException("源素材或片段区间不完整，请刷新时间线。");
            var liveSpans = new List<DurationSpan>();
            var aiSpans = new List<DurationSpan>();
            var events = new SortedDictionary<long, int>();
            First = clips.Min(c => Convert.ToInt64(c[1]));
            Last = clips.Max(c => Convert.ToInt64(c[2]));
            foreach (var clip in clips) {
                int track = Convert.ToInt32(clip[0]);
                long start = Convert.ToInt64(clip[1]) - First, end = Convert.ToInt64(clip[2]) - First;
                if ((report.ByColor ? track != report.ClassTrack : (track != report.Live && track != report.Ai)) || end <= start)
                    throw new InvalidDataException("素材「" + FileName + "」的轨号或起止帧无效，请重新读取。");
                string category = track == report.Live ? "真人" : "AI";
                if (report.ByColor) {
                    var scene = new DurationScene(this, First + start, First + end, (string)clip[3],
                        clip.Length > 4 ? Convert.ToString(clip[4]) : "");
                    Scenes.Add(scene);
                    category = scene.Category;
                }
                if (category == "真人") liveSpans.Add(new DurationSpan(start, end));
                else if (category == "AI") aiSpans.Add(new DurationSpan(start, end));
                else Pending++;
                AddEvent(events, start, 1);
                AddEvent(events, end, -1);
            }
            Live = Merge(liveSpans);
            Ai = Merge(aiSpans);
            long previous = 0;
            int active = 0;
            foreach (var point in events) {
                if (point.Key > previous && active != 1)
                    Append(active == 0 ? Gaps : Overlaps, new DurationSpan(previous, point.Key));
                active += point.Value;
                previous = point.Key;
            }
        }

        static void AddEvent(SortedDictionary<long, int> events, long frame, int change) {
            int previous;
            events.TryGetValue(frame, out previous);
            events[frame] = previous + change;
        }
        static List<DurationSpan> Merge(List<DurationSpan> spans) {
            var result = new List<DurationSpan>();
            foreach (var span in spans.OrderBy(x => x.Start)) Append(result, span);
            return result;
        }
        static void Append(List<DurationSpan> spans, DurationSpan next) {
            int last = spans.Count - 1;
            if (last < 0 || next.Start > spans[last].End) spans.Add(next);
            else if (next.End > spans[last].End) spans[last] = new DurationSpan(spans[last].Start, next.End);
        }
        internal string Review(EpisodeDurationReport report, bool withRanges) {
            var issues = new List<string>();
            if (Pending > 0) issues.Add(Pending + " 段待分类");
            if (Duplicate) issues.Add(Numbered ? "相同集号对应多个素材" : "同名素材");
            if (CrossesSource) issues.Add("与其他素材的集内范围交叠");
            if (Gaps.Count > 0) issues.Add(withRanges ? "空帧 " + report.Intervals(Gaps) : "空帧");
            if (Overlaps.Count > 0) issues.Add(withRanges ? "重叠 " + report.Intervals(Overlaps) : "重叠");
            return issues.Count == 0 ? "一致" : String.Join("；", issues);
        }
    }

    internal sealed class EpisodeDurationReport {
        internal readonly string Project, Timeline, TimelineId, Fps, ReadError;
        internal readonly string[] TrackNames;
        internal readonly bool[] TrackEnabled;
        internal readonly EpisodeDurationRow[] Rows;
        internal readonly bool ByColor;
        internal readonly int ClassTrack, Pending;
        internal readonly DurationScene[] Scenes;
        internal bool CanExport { get { return ReadError.Length == 0 && Rows.Length > 0 && Pending == 0; } }
        internal int Live, Ai;
        readonly decimal numerator, denominator;
        readonly int nominal;
        internal EpisodeDurationReport(object data) {
            Project = Data.Text(data, "project");
            Timeline = Data.Text(data, "timeline");
            TimelineId = Data.Text(data, "timelineId");
            Fps = Data.Text(data, "fps");
            ReadError = Data.Text(data, "readError");
            nominal = Data.Number(data, "nominal");
            if (TimelineId.Length == 0 || nominal < 1 ||
                !Decimal.TryParse(Data.Text(data,"numerator"), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out numerator) ||
                !Decimal.TryParse(Data.Text(data,"denominator"), NumberStyles.None, CultureInfo.InvariantCulture, out denominator) ||
                numerator <= 0 || denominator <= 0)
                throw new InvalidDataException("无法确认时间线或帧率，请重新读取。");
            Live = Data.Number(data, "live");
            Ai = Data.Number(data, "ai");
            ByColor = Data.Text(data, "mode") == "color";
            ClassTrack = Data.Number(data, "classTrack", 1);
            var tracks = Data.Items(Data.Get(data, "tracks"));
            TrackEnabled = tracks.Select(t => Data.Bool(t, "enabled")).ToArray();
            TrackNames = tracks.Select((t, i) => {
                string name = Data.Text(t, "name");
                return "V" + (i + 1) + (name == "" ? "" : " · " + name) + (TrackEnabled[i] ? "" : "（已停用）");
            }).ToArray();
            if (ByColor && tracks.Length > 0 && (ClassTrack < 1 || ClassTrack > tracks.Length))
                throw new InvalidDataException("未找到分类轨，请刷新后重新选择。");
            if (!ByColor && tracks.Length >= 2 && (Live < 1 || Ai < 1 || Live > tracks.Length || Ai > tracks.Length || Live == Ai))
                throw new InvalidDataException("真人和 AI 需要两条不同的视频轨。");
            var comparer = new NaturalComparer();
            Rows = Data.Items(Data.Get(data, "sources")).Select(s => new EpisodeDurationRow(s, this))
                .OrderBy(r => !r.Numbered).ThenBy(r => r.Episode, comparer).ThenBy(r => r.Source, StringComparer.Ordinal).ToArray();
            Scenes = Rows.SelectMany(r => r.Scenes).OrderBy(s => s.Start).ThenBy(s => s.End).ToArray();
            Pending = Rows.Sum(r => r.Pending);
            foreach (var group in Rows.GroupBy(r => new { r.Numbered, r.Episode }).Where(g => g.Count() > 1))
                foreach (var row in group) row.Duplicate = true;
            var ordered = Rows.OrderBy(r => r.First).ToArray();
            long previousEnd = Int64.MinValue;
            for (int i = 0; i < ordered.Length; i++) {
                var row = ordered[i];
                row.CrossesSource = previousEnd > row.First || (i + 1 < ordered.Length && ordered[i + 1].First < row.Last);
                previousEnd = Math.Max(previousEnd, row.Last);
            }
        }
        internal long Seconds(long frames) { return (long)Decimal.Floor(frames * denominator / numerator); }
        internal string Stamp(long frames) {
            long seconds = frames / nominal;
            return (seconds >= 60 ? (seconds / 60) + "m" + (seconds % 60).ToString("00") : seconds.ToString())
                + "s" + (frames % nominal).ToString("00") + "f";
        }
        internal string Intervals(IEnumerable<DurationSpan> spans) {
            return String.Join("、", spans.Select(x => Stamp(x.Start) + "–" + Stamp(x.End)));
        }
        internal void SwapTracks() {
            int track = Live; Live = Ai; Ai = track;
            foreach (var row in Rows) { var spans = row.Live; row.Live = row.Ai; row.Ai = spans; }
        }
    }
}
