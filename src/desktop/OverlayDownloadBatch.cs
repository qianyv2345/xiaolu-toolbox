using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Xiaolu.Desktop {
    // A single directory pass. The request contains only values captured on the
    // window thread, so even a slow network share never blocks the dialog.
    internal sealed class OverlayDownloadBatch {
        internal sealed class Choice {
            internal string Name, Video, Image;
        }
        internal sealed class Match {
            internal string Video = "", Image = "", VideoIssue = "", ImageIssue = "";
            internal bool Ready { get { return VideoIssue == "" && ImageIssue == ""; } }
        }
        internal readonly Match[] Rows;
        readonly Dictionary<string, string> stamps = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        internal bool Ready { get { return Rows.Length > 0 && Rows.All(row => row.Ready); } }
        static readonly string[] Temporary = { ".crdownload", ".part", ".partial", ".download", ".tmp", ".temp",
            ".downloading", ".aria2", ".filepart", ".xltd", ".td", ".!ut", ".!qb", ".opdownload" };

        internal OverlayDownloadBatch(string root, Choice[] choices, bool video, bool image, bool ordered, bool automatic) {
            var all = new HashSet<string>(Directory.GetFiles(root), StringComparer.OrdinalIgnoreCase);
            Rows = choices.Select(c => new Match()).ToArray();
            bool differentNames = choices.Select(c => c.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count() == choices.Length;
            foreach (bool picture in new[] { false, true }) {
                if (picture ? !image : !video) continue;
                var extensions = picture ? OverlayMatching.ImageExtensions : OverlayMatching.Extensions;
                var files = all.Where(path => extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase) &&
                    !Temporary.Contains(Path.GetExtension(Path.GetFileNameWithoutExtension(path)), StringComparer.OrdinalIgnoreCase))
                    .OrderBy(Path.GetFileName, new NaturalComparer()).ToArray();
                string type = picture ? "图片" : "视频";
                for (int i = 0; i < choices.Length; i++) {
                    var choice = choices[i];
                    string path = picture ? choice.Image : choice.Video;
                    string issue = "";
                    if (String.IsNullOrEmpty(path)) {
                        if (ordered) {
                            if (differentNames && files.Length == choices.Length) path = files[i];
                            else issue = type + "无法按顺序匹配";
                        } else {
                            var found = OverlayMatching.Candidates(choice.Name, files, picture);
                            if (found.Length == 1) path = found[0];
                            else issue = found.Length > 1 ? type + "有多个候选" : "未匹配到" + type;
                        }
                    }
                    if (issue == "") issue = Probe(path, type, all, automatic && !picture);
                    if (picture) { Rows[i].Image = path ?? ""; Rows[i].ImageIssue = issue; }
                    else { Rows[i].Video = path ?? ""; Rows[i].VideoIssue = issue; }
                }
            }
            if (video) {
                foreach (var group in Rows.Where(r => r.Video != "").GroupBy(r => r.Video, StringComparer.OrdinalIgnoreCase))
                    if (group.Count() > 1) foreach (var row in group) row.VideoIssue = "视频重复匹配，请指定不同文件";
            }
        }

        string Probe(string path, string type, HashSet<string> all, bool checkMovie) {
            if (stamps.ContainsKey(path)) return "";
            // Some downloaders preallocate the final file and keep a sidecar until complete.
            string stem = Path.Combine(Path.GetDirectoryName(path) ?? "", Path.GetFileNameWithoutExtension(path));
            if (Temporary.Any(s => all.Contains(path + s) || all.Contains(stem + s + Path.GetExtension(path))))
                return type + "下载中";
            try {
                // Briefly deny concurrent writers. Release immediately so the downloader
                // and Resolve never inherit a lock from a previous scan.
                using (var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) {
                    if (file.Length <= 0) return type + "为空，等待下载";
                    string extension = Path.GetExtension(path).ToLowerInvariant();
                    if (checkMovie && (extension == ".mp4" || extension == ".mov" || extension == ".m4v") &&
                        !HasMovieData(file)) return "视频结构不完整，等待下载";
                    var info = new FileInfo(path);
                    stamps.Add(path, file.Length + "/" + info.LastWriteTimeUtc.Ticks + "/" + info.CreationTimeUtc.Ticks);
                }
                return "";
            } catch (FileNotFoundException) { return type + "文件已移走"; }
            catch (DirectoryNotFoundException) { return type + "目录不可用"; }
            catch (UnauthorizedAccessException) { return type + "无读取权限"; }
            catch (IOException) { return type + "正在写入或暂不可读"; }
        }

        // A stalled transfer can be closed and keep the same length for a long
        // time. Inspect only top-level headers, seeking over large media payloads.
        internal static bool HasMovieData(Stream file) {
            bool metadata = false, media = false;
            long end = file.Length;
            var header = new byte[8];
            for (int i = 0; i < 1024 && file.Position <= end - 8; i++) {
                long start = file.Position;
                if (file.Read(header, 0, 8) != 8) return false;
                long size = BigEndian(header, 4);
                bool movie = header[4] == 'm' && header[5] == 'o' && header[6] == 'o' && header[7] == 'v';
                bool data = header[4] == 'm' && header[5] == 'd' && header[6] == 'a' && header[7] == 't';
                if (size == 1) {
                    if (file.Read(header, 0, 8) != 8) return false;
                    size = BigEndian(header, 8);
                } else if (size == 0) size = end - start;
                if (size < file.Position - start || size > end - start) return false;
                if (size > file.Position - start) {
                    metadata |= movie;
                    media |= data;
                }
                if (metadata && media) return true;
                file.Position = start + size;
            }
            return false;
        }

        static long BigEndian(byte[] bytes, int count) {
            long n = 0;
            for (int i = 0; i < count; i++) n = (n << 8) | bytes[i];
            return n;
        }

        internal bool SameFiles(OverlayDownloadBatch other) {
            if (other == null || !Ready || !other.Ready || Rows.Length != other.Rows.Length) return false;
            for (int i = 0; i < Rows.Length; i++) {
                if (!String.Equals(Rows[i].Video, other.Rows[i].Video, StringComparison.OrdinalIgnoreCase) ||
                    !String.Equals(Rows[i].Image, other.Rows[i].Image, StringComparison.OrdinalIgnoreCase)) return false;
            }
            return stamps.Count == other.stamps.Count && stamps.All(entry => {
                string previous;
                return other.stamps.TryGetValue(entry.Key, out previous) && previous == entry.Value;
            });
        }
    }
}
