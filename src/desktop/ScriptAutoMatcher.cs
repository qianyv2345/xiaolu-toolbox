using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Xiaolu.Desktop {
    internal sealed class ScriptCandidate {
        internal string Path = "";
        internal int Score;
        internal string DisplayName = "";
    }

    internal sealed class ScriptAutoMatchResult {
        internal string FilePath = "";
        internal ScriptDocument Document;
        internal int Score;
    }

    internal static class ScriptAutoMatcher {
        static readonly Regex ProjectSuffixRegex = new Regex(
            @"(?:[\s_\-—·]+(?:精剪|粗剪|剪辑|成片|交付|终版|最终版|定稿|工程|副本|备份|测试|合集|v\d+(?:\.\d+)?))$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly string[] PreferredTokens = {
            "全本", "终稿", "定稿", "正文", "规范化", "已本地化", "localized", "complete", "full"
        };
        static readonly string[] SecondaryPositiveTokens = {
            "修改版", "重编版", "终版", "最终版", "v2", "v3", "v4", "第一季"
        };
        static readonly string[] DiscardTokens = {
            "废弃", "遗弃", "作废", "废稿", "旧版", "不完整", "backup", "bak", "old", "弃用"
        };
        static readonly string[] NonScriptTokens = {
            "顺场表", "接戏表", "人物小传", "分集大纲", "人物大纲", "故事大纲", "大纲", "通告单", "道具表", "服装表", "分镜表", "资产表"
        };
        static readonly HashSet<string> SkipFolderNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase) {
            ".git", "work", "outputs", "node_modules", "__pycache__", "小鹿的妙妙工具箱", "$RECYCLE.BIN", "System Volume Information"
        };

        internal static List<string> BuildSearchRoots(Settings preferences) {
            var roots = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Action<string> addRoot = raw => {
                if (String.IsNullOrWhiteSpace(raw)) return;
                try {
                    string full = Path.GetFullPath(raw.Trim()).TrimEnd('\\');
                    if (full.Length == 2 && full[1] == ':') full += "\\";
                    if (!IsSafeLocalDirectory(full)) return;
                    if (seen.Add(full)) roots.Add(full);
                } catch { }
            };

            if (preferences != null) {
                if (!String.IsNullOrWhiteSpace(preferences.ScriptSearchDirs)) {
                    foreach (string part in preferences.ScriptSearchDirs.Split(new[] { ';', '|', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries)) {
                        addRoot(part);
                    }
                }
                addRoot(preferences.XingJiangProjectsRoot);
                if (!String.IsNullOrWhiteSpace(preferences.ScriptOverlayFile)) {
                    try {
                        string dir = Path.GetDirectoryName(preferences.ScriptOverlayFile);
                        addRoot(dir);
                        if (!String.IsNullOrEmpty(dir)) {
                            var parent = Directory.GetParent(dir);
                            if (parent != null) addRoot(parent.FullName);
                        }
                    } catch { }
                }
            }

            // Include local fixed drives root folders (e.g. D:\, F:\) without blocking on offline network shares.
            try {
                foreach (var drive in DriveInfo.GetDrives()) {
                    if (drive.DriveType == DriveType.Fixed && drive.IsReady) {
                        if (!String.Equals(drive.Name.TrimEnd('\\'), Path.GetPathRoot(Environment.SystemDirectory).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)) {
                            addRoot(drive.Name);
                        }
                    }
                }
            } catch { }

            return roots;
        }

        static bool IsSafeLocalDirectory(string fullPath) {
            if (String.IsNullOrWhiteSpace(fullPath)) return false;
            try {
                if (fullPath.StartsWith(@"\\", StringComparison.Ordinal)) return false;
                string root = Path.GetPathRoot(fullPath);
                if (String.IsNullOrEmpty(root) || root.Length < 2 || root[1] != ':') return false;
                var info = new DriveInfo(root);
                if (info.DriveType != DriveType.Fixed) return false;
                return Directory.Exists(fullPath);
            } catch {
                return false;
            }
        }

        internal static string NormalizeTitle(string name) {
            if (String.IsNullOrWhiteSpace(name)) return "";
            string s = name.Trim();
            for (int i = 0; i < 3; i++) {
                string trimmed = ProjectSuffixRegex.Replace(s, "").Trim();
                if (trimmed.Length >= 2 && trimmed != s) s = trimmed;
                else break;
            }
            var sb = new StringBuilder(s.Length);
            foreach (char raw in s) {
                char ch = raw;
                if (ch >= '\uFF01' && ch <= '\uFF5E') ch = (char)(ch - 0xFEE0);
                if ((ch >= '\u4E00' && ch <= '\u9FFF') || (ch >= '\u3400' && ch <= '\u4DBF') ||
                    (ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z')) {
                    sb.Append(Char.ToLowerInvariant(ch));
                }
            }
            return sb.ToString();
        }

        internal static List<ScriptCandidate> FindCandidates(string projectName, IEnumerable<string> searchRoots, Func<bool> obsolete = null) {
            var candidates = new List<ScriptCandidate>();
            string projNorm = NormalizeTitle(projectName);
            if (projNorm.Length < 2) return candidates;

            var seenFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string root in searchRoots ?? new string[0]) {
                if (obsolete != null && obsolete()) return candidates;
                if (String.IsNullOrWhiteSpace(root) || !Directory.Exists(root)) continue;

                // 1. Direct .docx files in root
                CollectDocxInFolder(root, false, projNorm, "", 0, seenFiles, candidates);

                // 2. Subfolders in root that match project name (depth 1 -> scan depth 2 inside matching project folder)
                string[] subdirs;
                try { subdirs = Directory.GetDirectories(root); } catch { continue; }
                foreach (string sub in subdirs) {
                    if (obsolete != null && obsolete()) return candidates;
                    string folderName = Path.GetFileName(sub);
                    if (SkipFolderNames.Contains(folderName)) continue;
                    string folderNorm = NormalizeTitle(folderName);
                    if (folderNorm.Length < 2) continue;

                    int folderScore = TitleSimilarityBonus(projNorm, folderNorm);
                    if (folderScore <= 0) continue;

                    // Inside matched project directory: scan root + 1 subfolder level
                    CollectDocxInFolder(sub, true, projNorm, folderNorm, folderScore, seenFiles, candidates);
                    string[] innerDirs;
                    try { innerDirs = Directory.GetDirectories(sub); } catch { continue; }
                    foreach (string inner in innerDirs) {
                        if (obsolete != null && obsolete()) return candidates;
                        string innerName = Path.GetFileName(inner);
                        if (SkipFolderNames.Contains(innerName)) continue;
                        int penalty = (String.Equals(innerName, "codex", StringComparison.OrdinalIgnoreCase) ||
                                       String.Equals(innerName, "dobao", StringComparison.OrdinalIgnoreCase) ||
                                       String.Equals(innerName, "outputs", StringComparison.OrdinalIgnoreCase)) ? -25 : -10;
                        CollectDocxInFolder(inner, true, projNorm, folderNorm, folderScore + penalty, seenFiles, candidates);
                    }
                }
            }

            candidates.Sort((a, b) => {
                int cmp = b.Score.CompareTo(a.Score);
                if (cmp != 0) return cmp;
                return String.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase);
            });
            return candidates;
        }

        static void CollectDocxInFolder(string folder, bool insideMatchedFolder, string projNorm, string folderNorm, int baseScore, HashSet<string> seenFiles, List<ScriptCandidate> outList) {
            string[] files;
            try { files = Directory.GetFiles(folder, "*.docx"); } catch { return; }
            foreach (string file in files) {
                string fileName = Path.GetFileName(file);
                if (fileName.StartsWith("~$", StringComparison.Ordinal)) continue;
                string full;
                try { full = Path.GetFullPath(file); } catch { continue; }
                if (!seenFiles.Add(full)) continue;

                string stem = Path.GetFileNameWithoutExtension(file);
                string fileNorm = NormalizeTitle(stem);
                int nameBonus = TitleSimilarityBonus(projNorm, fileNorm);
                if (!insideMatchedFolder && nameBonus <= 0) continue;

                int score = baseScore + nameBonus;
                if (insideMatchedFolder && nameBonus > 0) score += 20;

                foreach (string tok in PreferredTokens) {
                    if (stem.IndexOf(tok, StringComparison.OrdinalIgnoreCase) >= 0) { score += 35; break; }
                }
                foreach (string tok in SecondaryPositiveTokens) {
                    if (stem.IndexOf(tok, StringComparison.OrdinalIgnoreCase) >= 0) { score += 15; break; }
                }
                foreach (string tok in DiscardTokens) {
                    if (stem.IndexOf(tok, StringComparison.OrdinalIgnoreCase) >= 0) { score -= 220; break; }
                }
                foreach (string tok in NonScriptTokens) {
                    if (stem.IndexOf(tok, StringComparison.OrdinalIgnoreCase) >= 0) { score -= 200; break; }
                }

                try {
                    long len = new FileInfo(full).Length;
                    if (len > 40960) score += 8;
                } catch { }

                if (score > 0) {
                    outList.Add(new ScriptCandidate { Path = full, Score = score, DisplayName = fileName });
                }
            }
        }

        static int TitleSimilarityBonus(string projNorm, string targetNorm) {
            if (projNorm == targetNorm) return 120;
            if (targetNorm.Contains(projNorm)) return 90;
            if (projNorm.Contains(targetNorm) && targetNorm.Length >= 3) return 75;
            if (projNorm.Length >= 4 && targetNorm.Length >= 4) {
                double sim = ScriptFuzzyMatcher.ScoreSimilarity(projNorm, targetNorm, true);
                if (sim >= 75.0) return (int)Math.Round(sim * 0.7);
            }
            return 0;
        }

        internal static ScriptAutoMatchResult FindAndParseBest(string projectName, IEnumerable<string> searchRoots, Func<bool> obsolete = null) {
            var candidates = FindCandidates(projectName, searchRoots, obsolete);
            for (int i = 0; i < Math.Min(candidates.Count, 8); i++) {
                if (obsolete != null && obsolete()) return null;
                var c = candidates[i];
                try {
                    var doc = ScriptParser.ParseFile(c.Path);
                    if (doc.Lines.Count >= 5) {
                        return new ScriptAutoMatchResult { FilePath = c.Path, Document = doc, Score = c.Score };
                    }
                } catch { }
            }
            return null;
        }
    }
}
