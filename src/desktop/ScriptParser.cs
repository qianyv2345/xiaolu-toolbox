using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml;

namespace Xiaolu.Desktop {
    internal sealed class ScriptLine {
        internal string Ep = "全部";
        internal int EpNumber;
        internal string Speaker = "";
        internal string Tag = "开口";
        internal string Zh = "";
        internal string En = "";
        internal string ZhClean = "";
        internal string EnClean = "";
        internal int LineIndex;
        internal int SourceIndex = -1, SourceEnd = -1;
    }

    internal enum ScriptParagraphKind { Text, Episode, Scene, Location, Cast, Action, Speaker, Dialogue }

    // Keep the original paragraphs independently of the condensed, bilingual proofing list.
    internal sealed class ScriptParagraph {
        internal readonly int Index;
        internal readonly string Ep, Text;
        internal ScriptParagraphKind Kind;
        internal ScriptLine Dialogue;
        bool english;
        internal bool Translation { get { return english && Dialogue != null && Dialogue.Zh.Length != 0; } }
        internal ScriptParagraph(int index, string ep, string text) {
            Index = index; Ep = ep; Text = text;
        }
        internal void Link(ScriptLine line, bool isEnglish) {
            Kind = ScriptParagraphKind.Dialogue;
            Dialogue = line;
            english = isEnglish;
            if (line.SourceIndex < 0 || !isEnglish) line.SourceIndex = Index;
            line.SourceEnd = Index;
        }
    }

    internal sealed class ScriptDocument {
        internal const string Preface = "剧本前言";
        internal string FilePath = "";
        internal readonly List<string> Episodes = new List<string>();
        internal readonly List<ScriptLine> Lines = new List<ScriptLine>();
        internal readonly List<ScriptParagraph> Paragraphs = new List<ScriptParagraph>();
    }

    internal enum ScriptMatchMode {
        None,
        ChineseOnly,
        EnglishWithZh
    }

    internal sealed class ScriptMatchResult {
        internal ScriptLine Line;
        internal double Score;
        internal ScriptMatchMode Mode;
        internal string OcrText = "";
    }

    internal static class ScriptParser {
        const string WmlNs = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
        static readonly Regex EpArabicOrChineseRegex = new Regex(
            @"^(?:[#*=\-【\[\s]*)(?:第\s*([0-9]+|[零〇一二两三四五六七八九十百千]+)\s*集|EP(?:ISODE)?\s*\.?\s*0*([0-9]+))(?:\s*[】\]=\-*#]|\s*[：:\-—]|\s+|$)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex TimelineExplicitEpRegex = new Regex(
            @"(?:第\s*0*([0-9]{1,3}|[零〇一二两三四五六七八九十百千]+)\s*集|(?<![A-Za-z])EP(?:ISODE)?[\s._\-]*0*([0-9]{1,3})(?![0-9A-Za-z]))",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex TimelineResolveDefaultRegex = new Regex(
            @"^(?:timeline|untitled)\s*\d+$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex TimelineLeadingNumRegex = new Regex(
            @"^\s*0*([0-9]{1,3})(?=$|[\s_\-—·(（\[\u4e00-\u9fff])(?![\.\dKkPp])",
            RegexOptions.Compiled);
        static readonly Regex TimelineTrailingNumRegex = new Regex(
            @"(?:[\s_\-—·]|[\u4e00-\u9fff])0*([0-9]{1,3})$",
            RegexOptions.Compiled);
        static readonly Regex TimelineTrailingVersionGuardRegex = new Regex(
            @"(?:版|稿|轮|次|ver|v)\s*[0-9]+$",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex SceneNumberRegex = new Regex(@"^(?:场\s*[：:]\s*)?\d+\s*[-－—\.]\s*\d+(?:\s|$|[A-Za-z\u4e00-\u9fff])", RegexOptions.Compiled);
        // A single 景 can also be a character name. Require a location and a separate time/interior marker.
        const string SceneTime = @"(?:日|夜|晨|昏|清晨|凌晨|白天|深夜|夜晚|傍晚|黄昏|黎明)";
        const string SceneSeparator = @"[\s/／·\-]*";
        static readonly Regex SceneLocationRegex = new Regex(
            @"^景\s*[：:]\s*\S.*[\s（(·/／\-](?:" + SceneTime + SceneSeparator + @"[内外]|[内外]" + SceneSeparator + SceneTime + @")[）)]?$",
            RegexOptions.Compiled);
        static readonly Regex LocationLabel = new Regex(@"^景\s*[：:]", RegexOptions.Compiled);
        static readonly Regex CastHeader = new Regex(@"^(?:人物|角色|出场人物|主要人物|CHARACTERS?)\s*[：:]", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        static readonly Regex SceneLabel = new Regex(@"^(?:场景\s*\d+|(?:场景|场次|分场|SCENE\s+\d+|INT\.|EXT\.|INT/EXT\.)\s*[：:])", RegexOptions.Compiled | RegexOptions.IgnoreCase);
        static readonly Regex NonDialogueHeaderRegex = new Regex(
            @"^(?:人物|角色|出场人物|主要人物|人物小传|人物介绍|人物关系|人物性格|说话方式|身份|年龄|族裔|身高|身形|外貌|标签|性格|核心需求|代表台词|音色|声线|中文原名|中文备选|英文|西班牙文|葡萄牙文|日文|韩文|场景|分镜|闪回|回忆|时间|地点|道具|服装|妆造|字幕|花字|屏幕字|画面文字|字幕条|后期|音效|音乐|BGM|配乐|转场|画面|镜头|景别|机位|提示|备注|附注|剧名|片名|标题|集数|编剧|导演|简介|梗概|大纲|分场|场次|PO|卡点|时长|字数|INT\.|EXT\.|INT/EXT\.|SCENE\s+\d+|CHARACTERS?|SETTING|TITLE|SUBTITLE|CAPTION|ON[\s\-]?SCREEN(?:\s*TEXT)?|SCREEN\s*TEXT|IDENTITY|PERSONALITY|SPEECH\s*STYLE|AGE|SFX|NOTE)\s*[：:]",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex NonDialoguePrefixNoColonRegex = new Regex(
            @"^(?:场景\s*\d+|分镜\s*\d+|闪回结束|回忆结束|闪回[：:]?|回忆[：:]?|本集完|剧终|未完待续|全剧终|ON[\s\-]?SCREEN(?:\s*TEXT)?\b|SCREEN\s*TEXT\b)",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex SceneChineseHeaderRegex = new Regex(@"^第\s*[0-9零〇一二两三四五六七八九十百千]+\s*场(?:\s|$|[：:])", RegexOptions.Compiled);
        static readonly Regex PureBracketLineRegex = new Regex(@"^[\(（\[【].*[\)）\]】]$", RegexOptions.Compiled);

        static readonly Regex PhoneTagRegex = new Regex(
            @"电话音|电话里|电话中|通话中|对讲机|(?<![A-Za-z])(?:on\s+phone|telephone|phone\s+call|intercom|radio)(?![A-Za-z])",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex PurePhoneWordRegex = new Regex(@"^(?:电话|phone)$", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex VoTagRegex = new Regex(
            @"(?:(?<![A-Za-z])V\.?O\.?|(?<=[a-z\u4e00-\u9fff])(?:VO|vo|V\.O\.?))(?![A-Za-z])|旁白|画外音|(?<![A-Za-z])voice[\s-]*over(?![A-Za-z])",
            RegexOptions.Compiled);
        static readonly Regex OsTagRegex = new Regex(
            @"(?:(?<![A-Za-z])O\.?S\.?|(?<=[a-z\u4e00-\u9fff])(?:OS|os|O\.S\.?))(?![A-Za-z])|内心独白|内心|心声|独白|传音|(?<![A-Za-z])off[\s-]*screen(?![A-Za-z])",
            RegexOptions.Compiled);
        static readonly Regex BracketTokenVoRegex = new Regex(@"(?<![A-Za-z])V\.?O\.?(?![A-Za-z])", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        static readonly Regex BracketTokenOsRegex = new Regex(@"(?<![A-Za-z])O\.?S\.?(?![A-Za-z])", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        static readonly Regex AllParenGroupsRegex = new Regex(@"[\(（][^\)）\r\n]*[\)）]|\[[^\]\r\n]*\]|【[^】\r\n]*】", RegexOptions.Compiled);
        static readonly Regex MultiSpaceRegex = new Regex(@"\s+", RegexOptions.Compiled);
        static readonly Regex StripTagFromSpeakerRegex = new Regex(
            @"(?:(?<![A-Za-z])(?:O\.?S\.?|V\.?O\.?)|(?<=[a-z\u4e00-\u9fff])(?:OS|VO|os|vo|O\.S\.?|V\.O\.?))(?![A-Za-z])|电话音|对讲机|画外音|内心独白",
            RegexOptions.Compiled);
        static readonly Regex StripTagInBracketRegex = new Regex(
            @"(?<![A-Za-z])(?:O\.?S\.?|V\.?O\.?)(?![A-Za-z])|电话音|电话里|电话中|通话中|对讲机|画外音|内心独白|旁白",
            RegexOptions.IgnoreCase | RegexOptions.Compiled);

        internal static ScriptDocument ParseFile(string path) {
            if (String.IsNullOrWhiteSpace(path)) throw new ArgumentException("剧本文件路径不能为空。");
            string full = Path.GetFullPath(path);
            if (!File.Exists(full)) throw new FileNotFoundException("找不到剧本文件：" + full, full);
            string ext = Path.GetExtension(full);
            string[] lines;
            if (String.Equals(ext, ".docx", StringComparison.OrdinalIgnoreCase)) {
                lines = ExtractDocxLines(full);
            } else if (String.Equals(ext, ".txt", StringComparison.OrdinalIgnoreCase) || String.Equals(ext, ".md", StringComparison.OrdinalIgnoreCase)) {
                lines = File.ReadAllLines(full, Encoding.UTF8);
            } else {
                throw new InvalidDataException("目前仅支持 .docx（及 .txt / .md）剧本文件。");
            }
            return ParseLines(lines, full);
        }

        internal static string[] ExtractDocxLines(string path) {
            var info = new FileInfo(path);
            if (info.Length > 64L * 1024L * 1024L) throw new InvalidDataException("剧本文件过大（超过 64 MB）。");
            var result = new List<string>();
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            using (var archive = new ZipArchive(stream, ZipArchiveMode.Read)) {
                ZipArchiveEntry docEntry = null;
                foreach (var entry in archive.Entries) {
                    if (String.Equals(entry.FullName.Replace('\\', '/'), "word/document.xml", StringComparison.OrdinalIgnoreCase)) {
                        docEntry = entry;
                        break;
                    }
                }
                if (docEntry == null) throw new InvalidDataException("无效的 .docx 文件：缺少 word/document.xml。");
                var doc = new XmlDocument { PreserveWhitespace = true, XmlResolver = null };
                using (var xmlStream = docEntry.Open()) {
                    var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
                    using (var reader = XmlReader.Create(xmlStream, settings)) {
                        doc.Load(reader);
                    }
                }
                var paragraphs = doc.GetElementsByTagName("p", WmlNs);
                foreach (XmlNode p in paragraphs) {
                    var sb = new StringBuilder();
                    AppendWmlText(p, sb);
                    string raw = NormalizeSpaces(sb.ToString());
                    if (raw.Length == 0) {
                        result.Add("");
                        continue;
                    }
                    string[] split = raw.Split('\n');
                    foreach (string part in split) result.Add(part.Trim());
                }
            }
            return result.ToArray();
        }

        static void AppendWmlText(XmlNode node, StringBuilder sb) {
            foreach (XmlNode child in node.ChildNodes) {
                if (child.NodeType != XmlNodeType.Element) continue;
                if (child.NamespaceURI == WmlNs) {
                    string local = child.LocalName;
                    if (local == "pPr" || local == "rPr" || local == "del" || local == "instrText" || local == "fldSimple") continue;
                    if (local == "t") { sb.Append(child.InnerText); continue; }
                    if (local == "br" || local == "cr") { sb.Append('\n'); continue; }
                    if (local == "tab") { sb.Append(' '); continue; }
                }
                AppendWmlText(child, sb);
            }
        }

        static string NormalizeSpaces(string text) {
            if (String.IsNullOrEmpty(text)) return "";
            return text.Replace("\r\n", "\n").Replace('\r', '\n')
                .Replace('\u00A0', ' ').Replace('\u3000', ' ')
                .Replace("\u200B", "").Replace("\uFEFF", "");
        }

        internal static ScriptDocument ParseLines(IEnumerable<string> rawLines, string filePath = "") {
            var doc = new ScriptDocument { FilePath = filePath ?? "" };
            var normalizedLines = new List<string>();
            bool hasEpisodeHeadings = false;
            foreach (string raw in rawLines ?? new string[0]) {
                string trimmed = NormalizeSpaces(raw).Trim();
                if (trimmed.Length == 0) continue;
                normalizedLines.Add(trimmed);
                int dummyNum;
                string dummyEp;
                if (!hasEpisodeHeadings && TryParseEpisodeHeading(trimmed, out dummyNum, out dummyEp)) {
                    hasEpisodeHeadings = true;
                }
            }

            string currentEp = "";
            int currentEpNum = 0;
            var episodeSeen = new HashSet<string>(StringComparer.Ordinal);
            bool sawEpisodeHeading = false;
            string pendingSpeaker = "";
            string pendingTag = "";
            ScriptParagraph pendingName = null;
            int sceneStart = 0;

            for (int i = 0; i < normalizedLines.Count; i++) {
                string line = normalizedLines[i];
                int epNum;
                string epLabel;
                if (TryParseEpisodeHeading(line, out epNum, out epLabel)) {
                    sawEpisodeHeading = true;
                    currentEp = epLabel;
                    currentEpNum = epNum;
                    pendingSpeaker = "";
                    pendingTag = "";
                    sceneStart = doc.Lines.Count;
                    if (episodeSeen.Add(currentEp)) doc.Episodes.Add(currentEp);
                    doc.Paragraphs.Add(new ScriptParagraph(i, currentEp, line) { Kind = ScriptParagraphKind.Episode });
                    continue;
                }

                string effectiveEp = sawEpisodeHeading ? currentEp : hasEpisodeHeadings ? ScriptDocument.Preface : "未分集";
                var paragraph = new ScriptParagraph(i, effectiveEp, line);
                doc.Paragraphs.Add(paragraph);
                // Keep the title, biographies and synopsis in the reader only.
                if (hasEpisodeHeadings && !sawEpisodeHeading) continue;

                paragraph.Kind = ClassifyParagraph(normalizedLines, i);
                if (paragraph.Kind != ScriptParagraphKind.Text) {
                    if (paragraph.Kind == ScriptParagraphKind.Scene || paragraph.Kind == ScriptParagraphKind.Location)
                        sceneStart = doc.Lines.Count;
                    // Stage directions inside split-line dialogue keep pendingSpeaker alive and may carry a tag.
                    if (pendingSpeaker != "" && PureBracketLineRegex.IsMatch(line)) {
                        string inner = line.Length >= 2 ? line.Substring(1, line.Length - 2).Trim() : "";
                        string bTag = DetectTag(inner, true);
                        if (bTag != "") pendingTag = PickMoreSpecificTag(pendingTag, bTag);
                    } else {
                        pendingSpeaker = "";
                        pendingTag = "";
                    }
                    continue;
                }

                int effectiveEpNum = sawEpisodeHeading ? currentEpNum : 0;
                // Only dialogue within the same scene can be the other half of a bilingual pair.
                ScriptLine previous = doc.Lines.Count > sceneStart ? doc.Lines[doc.Lines.Count - 1] : null;

                int colon = FindSpeakerColon(line);
                if (colon <= 0) {
                    if (pendingSpeaker != "") {
                        string useSpeaker = pendingSpeaker;
                        string useTag = String.IsNullOrEmpty(pendingTag) ? "开口" : pendingTag;
                        string body = StripLeadingTagBrackets(line, ref useTag);
                        pendingSpeaker = "";
                        pendingTag = "";
                        if (body.Length > 0) AddDialogueLine(doc, paragraph, effectiveEpNum, useSpeaker, useTag, body, previous);
                        if (paragraph.Dialogue != null) pendingName.Kind = ScriptParagraphKind.Speaker;
                        continue;
                    }
                    if (TryAttachStandaloneEnglishLine(previous, line, effectiveEp)) {
                        paragraph.Link(previous, true);
                        continue;
                    }
                    string bracketTag, bracketBody;
                    if (TryParseLeadingTagOnlyLine(line, out bracketTag, out bracketBody)) {
                        AddDialogueLine(doc, paragraph, effectiveEpNum, "", bracketTag, bracketBody, previous);
                        continue;
                    }
                    if (LooksLikeSplitLineSpeaker(line)) {
                        string sp, tg;
                        ParseSpeakerAndTag(line, out sp, out tg);
                        if (sp.Length > 0 || tg != "") {
                            pendingSpeaker = sp;
                            pendingTag = tg;
                            pendingName = paragraph;
                        }
                    }
                    continue;
                }

                pendingSpeaker = "";
                pendingTag = "";
                string speakerPart = line.Substring(0, colon).Trim();
                string bodyPart = line.Substring(colon + 1).Trim();
                if (bodyPart.Length == 0) continue;

                string speaker, tag;
                ParseSpeakerAndTag(speakerPart, out speaker, out tag);
                bodyPart = StripLeadingTagBrackets(bodyPart, ref tag);
                if (bodyPart.Length == 0) continue;
                if (String.IsNullOrEmpty(tag)) tag = "开口";

                // A standalone Latin name must not absorb the next Chinese line
                // when that line has its own explicitly labelled translation.
                if (previous != null && previous.Zh.Length == 0 && previous.Speaker == speaker &&
                    line[colon] == '：' && i + 1 < normalizedLines.Count &&
                    previous.SourceEnd == i - 1 && normalizedLines[i - 1].StartsWith(speakerPart + "：", StringComparison.Ordinal) &&
                    normalizedLines[i + 1].StartsWith(speakerPart + ":", StringComparison.Ordinal) &&
                    ContainsHanzi(bodyPart) && IsEnglishBody(normalizedLines[i + 1].Substring(speakerPart.Length + 1)))
                    previous = null;
                AddDialogueLine(doc, paragraph, effectiveEpNum, speaker, tag, bodyPart, previous);
            }

            if (doc.Episodes.Count == 0 && doc.Paragraphs.Count > 0) {
                doc.Episodes.Add("未分集");
            }
            return doc;
        }

        static bool LooksLikeSplitLineSpeaker(string line) {
            if (String.IsNullOrWhiteSpace(line) || line.Length > 22) return false;
            char first = line[0], last = line[line.Length - 1];
            if (first == '“' || first == '"' || first == '\'' || last == '”' || last == '"') return false;
            int depth = 0;
            foreach (char c in line) {
                if (c == '(' || c == '（' || c == '[' || c == '【') { depth++; continue; }
                if (c == ')' || c == '）' || c == ']' || c == '】') { if (depth > 0) depth--; continue; }
                if (depth == 0 && (c == '。' || c == '！' || c == '？' || c == '!' || c == '?' ||
                    c == '，' || c == ',' || c == '、' || c == '；' || c == ';' || c == '…' || c == '.')) {
                    return false;
                }
            }
            string bare = AllParenGroupsRegex.Replace(line, " ").Trim();
            if (bare.Length > 14) return false;
            // Reject space-separated cast lists like "陆寒 周远航 陈姐"
            if (bare.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Length > 2) return false;
            return ContainsHanzi(line) || ContainsLatinLetter(line);
        }

        static bool IsEnglishBody(string body) {
            string clean = CleanForMatch(body);
            return ContainsLatinLetter(clean) && !ContainsHanzi(clean);
        }

        static void AddDialogueLine(ScriptDocument doc, ScriptParagraph paragraph, int epNum, string speaker, string tag, string body, ScriptLine prev) {
            string ep = paragraph.Ep;
            string bodyClean = CleanForMatch(body);
            string langCheck = bodyClean.Length > 0 ? bodyClean : body;
            bool hasHanzi = ContainsHanzi(langCheck);
            bool hasLatin = ContainsLatinLetter(langCheck);
            if (!hasHanzi && !hasLatin) return;

            bool pair = prev != null && prev.Ep == ep &&
                (hasHanzi ? prev.Zh.Length == 0 && prev.En.Length > 0 : prev.En.Length == 0 && prev.Zh.Length > 0) &&
                SpeakersCompatible(prev.Speaker, speaker);
            var target = prev;
            if (!pair) {
                target = new ScriptLine { Ep = ep, EpNumber = epNum, Speaker = speaker, Tag = tag, LineIndex = doc.Lines.Count };
                doc.Lines.Add(target);
            } else {
                if (hasHanzi && target.Speaker.Length == 0 && speaker.Length > 0) target.Speaker = speaker;
                if (target.Tag == "开口" && tag != "开口") target.Tag = tag;
            }
            if (hasHanzi) { target.Zh = body; target.ZhClean = bodyClean; }
            else { target.En = body; target.EnClean = bodyClean; }
            paragraph.Link(target, !hasHanzi);
        }

        static bool TryAttachStandaloneEnglishLine(ScriptLine prev, string line, string ep) {
            if (prev == null || prev.Ep != ep || prev.Zh.Length == 0 || prev.En.Length > 0) return false;
            if (ContainsHanzi(line) || !ContainsLatinLetter(line)) return false;
            if (IsAllUpperDirection(line)) return false;
            string tag = prev.Tag;
            string cleaned = StripLeadingTagBrackets(line, ref tag);
            if (cleaned.Length == 0) return false;
            prev.En = cleaned;
            prev.EnClean = CleanForMatch(cleaned);
            if (prev.Tag == "开口" && tag != "开口") prev.Tag = tag;
            return true;
        }

        static bool TryParseLeadingTagOnlyLine(string line, out string tag, out string body) {
            tag = ""; body = "";
            string temp = line.Trim();
            string found = "";
            string stripped = StripLeadingTagBrackets(temp, ref found);
            if (found != "" && stripped.Length > 0 && stripped != temp) {
                tag = found;
                body = stripped;
                return true;
            }
            return false;
        }

        static bool IsAllUpperDirection(string text) {
            string trimmed = text.Trim();
            if (trimmed.Length < 4) return false;
            if (trimmed.StartsWith("FADE ", StringComparison.OrdinalIgnoreCase) ||
                trimmed.StartsWith("CUT TO", StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        static bool SpeakersCompatible(string a, string b) {
            string na = NormalizeSpeakerKey(a);
            string nb = NormalizeSpeakerKey(b);
            if (na.Length == 0 || nb.Length == 0) return true;
            if (String.Equals(na, nb, StringComparison.OrdinalIgnoreCase)) return true;
            // Translated speaker names in bilingual scripts (e.g., 系统音 -> System, 苏摩 -> Su Mo).
            bool aHanzi = ContainsHanzi(na);
            bool bHanzi = ContainsHanzi(nb);
            return aHanzi != bHanzi;
        }

        static string NormalizeSpeakerKey(string speaker) {
            if (String.IsNullOrEmpty(speaker)) return "";
            return MultiSpaceRegex.Replace(speaker.Trim(), "");
        }

        internal static bool TryParseEpisodeHeading(string line, out int epNumber, out string label) {
            epNumber = 0; label = "";
            if (String.IsNullOrWhiteSpace(line)) return false;
            string trimmed = line.Trim();
            var m = EpArabicOrChineseRegex.Match(trimmed);
            if (!m.Success) return false;
            string token = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
            int num;
            if (!Int32.TryParse(token, out num)) num = ParseChineseNumber(token);
            if (num <= 0 && token != "0" && token != "零" && token != "〇") return false;
            epNumber = num;
            label = "第" + num + "集";
            return true;
        }

        internal static bool TryExtractEpisodeFromTimelineName(string timelineName, out int epNumber, out string label) {
            epNumber = 0; label = "";
            if (String.IsNullOrWhiteSpace(timelineName)) return false;
            string trimmed = timelineName.Trim();
            if (TimelineResolveDefaultRegex.IsMatch(trimmed)) return false;

            var m = TimelineExplicitEpRegex.Match(trimmed);
            if (m.Success) {
                string token = m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
                int num;
                if (!Int32.TryParse(token, out num)) num = ParseChineseNumber(token);
                if (num >= 1 && num <= 500) {
                    epNumber = num;
                    label = "第" + num + "集";
                    return true;
                }
            }

            var lead = TimelineLeadingNumRegex.Match(trimmed);
            if (lead.Success) {
                int num;
                if (Int32.TryParse(lead.Groups[1].Value, out num) && num >= 1 && num <= 500) {
                    epNumber = num;
                    label = "第" + num + "集";
                    return true;
                }
                return false;
            }

            if (!TimelineTrailingVersionGuardRegex.IsMatch(trimmed)) {
                var trail = TimelineTrailingNumRegex.Match(trimmed);
                if (trail.Success) {
                    int num;
                    if (Int32.TryParse(trail.Groups[1].Value, out num) && num >= 1 && num <= 500) {
                        epNumber = num;
                        label = "第" + num + "集";
                        return true;
                    }
                }
            }
            return false;
        }

        internal static int ParseChineseNumber(string text) {
            if (String.IsNullOrEmpty(text)) return -1;
            int total = 0, section = 0, current = 0;
            foreach (char ch in text) {
                int digit = -1;
                switch (ch) {
                    case '零': case '〇': digit = 0; break;
                    case '一': digit = 1; break;
                    case '二': case '两': digit = 2; break;
                    case '三': digit = 3; break;
                    case '四': digit = 4; break;
                    case '五': digit = 5; break;
                    case '六': digit = 6; break;
                    case '七': digit = 7; break;
                    case '八': digit = 8; break;
                    case '九': digit = 9; break;
                }
                if (digit >= 0) {
                    current = digit;
                    continue;
                }
                int unit = 0;
                switch (ch) {
                    case '十': unit = 10; break;
                    case '百': unit = 100; break;
                    case '千': unit = 1000; break;
                }
                if (unit > 0) {
                    if (current == 0) current = 1;
                    section += current * unit;
                    current = 0;
                } else if (ch == '万') {
                    section += current;
                    if (section == 0) section = 1;
                    total += section * 10000;
                    section = 0;
                    current = 0;
                } else {
                    return -1;
                }
            }
            return total + section + current;
        }

        static ScriptParagraphKind ClassifyParagraph(List<string> lines, int index) {
            string line = lines[index];
            char first = line[0];
            if (first == '△' || first == '▲' || first == '※' || first == '★' || first == '☆' ||
                first == '◆' || first == '◇' || first == '●' || first == '○' ||
                first == '【' || first == '[' || first == '［' || first == '#') {
                return ScriptParagraphKind.Action;
            }
            if (line.StartsWith("//", StringComparison.Ordinal) || line.StartsWith("/*", StringComparison.Ordinal) ||
                line.StartsWith("---", StringComparison.Ordinal) || line.StartsWith("===", StringComparison.Ordinal)) {
                return ScriptParagraphKind.Action;
            }
            if (SceneNumberRegex.IsMatch(line) || SceneChineseHeaderRegex.IsMatch(line) || SceneLabel.IsMatch(line))
                return ScriptParagraphKind.Scene;
            if (CastHeader.IsMatch(line)) return ScriptParagraphKind.Cast;
            if (first == '景' && (SceneLocationRegex.IsMatch(line) ||
                (index > 0 && index + 1 < lines.Count && LocationLabel.IsMatch(line) &&
                SceneNumberRegex.IsMatch(lines[index - 1]) && CastHeader.IsMatch(lines[index + 1]) &&
                line.IndexOfAny(new[] { '。', '？', '！', '!', '?', '…' }) < 0)))
                return ScriptParagraphKind.Location;
            if (NonDialogueHeaderRegex.IsMatch(line) || NonDialoguePrefixNoColonRegex.IsMatch(line))
                return ScriptParagraphKind.Action;
            if (PureBracketLineRegex.IsMatch(line) && FindSpeakerColon(line) < 0) {
                if (AllParenGroupsRegex.Replace(line, "").Trim().Length == 0) return ScriptParagraphKind.Action;
            }
            return ScriptParagraphKind.Text;
        }

        static int FindSpeakerColon(string line) {
            int depth = 0;
            int outsideCount = 0;
            for (int i = 0; i < line.Length; i++) {
                char c = line[i];
                if (c == '(' || c == '（' || c == '[' || c == '【') { depth++; continue; }
                if (c == ')' || c == '）' || c == ']' || c == '】') { if (depth > 0) depth--; continue; }
                if (depth == 0) {
                    if (c == '：' || c == ':') {
                        if (c == ':' && i > 0 && i + 1 < line.Length && Char.IsDigit(line[i - 1]) && Char.IsDigit(line[i + 1])) continue;
                        if (c == ':' && i + 2 < line.Length && line[i + 1] == '/' && line[i + 2] == '/') continue;
                        if (i == 0 || outsideCount > 26) return -1;
                        return i;
                    }
                    if (c == '。' || c == '！' || c == '？' || c == '!' || c == '?') return -1;
                    outsideCount++;
                }
            }
            return -1;
        }

        static string DetectTag(string text, bool insideBracket) {
            if (String.IsNullOrWhiteSpace(text)) return "";
            if (PhoneTagRegex.IsMatch(text)) return "电话音";
            if (insideBracket) {
                string[] pieces = text.Split(new[] { ',', '，', '、', '/', ' ' }, StringSplitOptions.RemoveEmptyEntries);
                foreach (string piece in pieces) {
                    if (PurePhoneWordRegex.IsMatch(piece.Trim())) return "电话音";
                }
            }
            if (VoTagRegex.IsMatch(text) || (insideBracket && BracketTokenVoRegex.IsMatch(text))) return "VO";
            if (OsTagRegex.IsMatch(text) || (insideBracket && BracketTokenOsRegex.IsMatch(text))) return "OS";
            return "";
        }

        static void ParseSpeakerAndTag(string speakerPart, out string speaker, out string tag) {
            tag = "";
            var bracketTexts = new List<string>();
            foreach (Match m in AllParenGroupsRegex.Matches(speakerPart)) {
                string val = m.Value;
                if (val.Length >= 2) bracketTexts.Add(val.Substring(1, val.Length - 2).Trim());
            }

            foreach (string bt in bracketTexts) {
                string t = DetectTag(bt, true);
                if (t != "") { tag = PickMoreSpecificTag(tag, t); }
            }

            string bare = AllParenGroupsRegex.Replace(speakerPart, " ").Trim();
            string bareTag = DetectTag(bare, false);
            if (bareTag != "") tag = PickMoreSpecificTag(tag, bareTag);

            string cleanBare = StripTagFromSpeakerRegex.Replace(bare, " ");
            cleanBare = MultiSpaceRegex.Replace(cleanBare, " ").Trim();

            if (cleanBare.Length == 0 && bracketTexts.Count > 0) {
                // Case like "VO（系统机械音）：叮！" -> use non-tag role inside brackets as speaker.
                foreach (string bt in bracketTexts) {
                    string candidate = StripTagInBracketRegex.Replace(bt, " ");
                    candidate = candidate.Trim(' ', ',', '，', '、', '-', '—', '·', ':');
                    if (candidate.Length > 0) {
                        cleanBare = candidate;
                        break;
                    }
                }
            }

            speaker = cleanBare;
        }

        static string PickMoreSpecificTag(string current, string next) {
            if (String.IsNullOrEmpty(current)) return next;
            if (next == "电话音") return next;
            if (next == "VO" && current != "电话音") return next;
            return current;
        }

        static string StripLeadingTagBrackets(string body, ref string tag) {
            string current = body.Trim();
            while (current.Length > 2) {
                char open = current[0];
                char close;
                if (open == '(') close = ')';
                else if (open == '（') close = '）';
                else if (open == '[') close = ']';
                else if (open == '【') close = '】';
                else break;

                int end = current.IndexOf(close, 1);
                if (end < 0) break;
                string inner = current.Substring(1, end - 1).Trim();
                string foundTag = DetectTag(inner, true);
                if (foundTag == "") break;

                tag = PickMoreSpecificTag(tag, foundTag);
                current = current.Substring(end + 1).TrimStart();
            }
            return current;
        }

        internal static string CleanForMatch(string text) {
            if (String.IsNullOrWhiteSpace(text)) return "";
            string stripped = AllParenGroupsRegex.Replace(text, match => {
                int beforeIdx = match.Index - 1;
                int afterIdx = match.Index + match.Length;
                bool asciiBefore = beforeIdx >= 0 && IsAsciiWordOrPunct(text[beforeIdx]);
                bool asciiAfter = afterIdx < text.Length && IsAsciiWordOrPunct(text[afterIdx]);
                return asciiBefore && asciiAfter ? " " : "";
            });
            return MultiSpaceRegex.Replace(stripped, " ").Trim();
        }

        static bool IsAsciiWordOrPunct(char c) {
            return (c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '!' || c == '?' || c == ',' || c == '.' || c == ';' || c == ':';
        }

        internal static bool ContainsHanzi(string text) {
            if (String.IsNullOrEmpty(text)) return false;
            foreach (char ch in text) {
                if ((ch >= '\u4E00' && ch <= '\u9FFF') || (ch >= '\u3400' && ch <= '\u4DBF')) return true;
            }
            return false;
        }

        internal static bool ContainsLatinLetter(string text) {
            if (String.IsNullOrEmpty(text)) return false;
            foreach (char ch in text) {
                if ((ch >= 'A' && ch <= 'Z') || (ch >= 'a' && ch <= 'z')) return true;
            }
            return false;
        }
    }

    internal static class ScriptFuzzyMatcher {
        static readonly Regex ClauseSplitRegex = new Regex(@"[.!?;。！？；\r\n]+", RegexOptions.Compiled);

        internal static ScriptMatchResult Match(string ocrText, IList<ScriptLine> lines, string episodeFilter = "", int anchorLineIndex = -1) {
            if (String.IsNullOrWhiteSpace(ocrText) || lines == null || lines.Count == 0) {
                return new ScriptMatchResult { Mode = ScriptMatchMode.None, OcrText = ocrText ?? "" };
            }

            bool isChinese = ScriptParser.ContainsHanzi(ocrText);
            string ocrNorm = isChinese ? NormalizeChinese(ocrText) : NormalizeEnglish(ocrText);
            if (isChinese && ocrNorm.Length == 0) {
                return new ScriptMatchResult { Mode = ScriptMatchMode.None, OcrText = ocrText };
            }
            if (!isChinese && CountLatinLetters(ocrNorm) < 2) {
                return new ScriptMatchResult { Mode = ScriptMatchMode.None, OcrText = ocrText };
            }

            char ocrEndPunct = TrailingSentencePunct(ocrText);
            bool filterEp = !String.IsNullOrWhiteSpace(episodeFilter) && episodeFilter != "全部集数";
            ScriptLine best = null;
            double bestScore = 0.0;
            double bestRank = -1.0;

            for (int i = 0; i < lines.Count; i++) {
                var item = lines[i];
                if (filterEp && !String.Equals(item.Ep, episodeFilter, StringComparison.Ordinal)) continue;

                string rawCand = isChinese
                    ? (item.ZhClean.Length > 0 ? item.ZhClean : item.Zh)
                    : (item.EnClean.Length > 0 ? item.EnClean : item.En);
                if (rawCand.Length == 0) continue;

                string candNorm = isChinese ? NormalizeChinese(rawCand) : NormalizeEnglish(rawCand);
                if (candNorm.Length == 0) continue;

                double score = ScoreCandidate(ocrNorm, ocrEndPunct, candNorm, rawCand, isChinese, anchorLineIndex == item.LineIndex);
                double rank = score + ContinuityBonus(anchorLineIndex, item.LineIndex, score);
                if (rank > bestRank) {
                    bestRank = rank;
                    bestScore = score;
                    best = item;
                }
            }

            double minThreshold = ocrNorm.Length <= 1 ? 85.0 : (isChinese && ocrNorm.Length == 2 ? 70.0 : 58.0);
            if (best == null || bestScore < minThreshold) {
                return new ScriptMatchResult { Mode = ScriptMatchMode.None, Score = bestScore, OcrText = ocrText };
            }

            return new ScriptMatchResult {
                Line = best,
                Score = Math.Min(100.0, bestScore),
                Mode = isChinese ? ScriptMatchMode.ChineseOnly : ScriptMatchMode.EnglishWithZh,
                OcrText = ocrText
            };
        }

        static double ContinuityBonus(int anchorLineIndex, int candidateLineIndex, double baseScore) {
            if (anchorLineIndex < 0 || baseScore < 58.0) return 0.0;
            int delta = candidateLineIndex - anchorLineIndex;
            if (delta == 0) return 3.8;
            if (delta >= 1 && delta <= 4) return 2.2 - 0.35 * (delta - 1);
            if (delta >= -2 && delta < 0) return 0.4;
            return 0.0;
        }

        internal static char TrailingSentencePunct(string text) {
            if (String.IsNullOrWhiteSpace(text)) return '\0';
            string s = text.Trim();
            for (int i = s.Length - 1; i >= 0; i--) {
                char c = s[i];
                if (c == '?' || c == '？') return '?';
                if (c == '!' || c == '！') return '!';
                if (c == '.' || c == '。') return '.';
                if (Char.IsLetterOrDigit(c) || (c >= '\u4E00' && c <= '\u9FFF')) break;
            }
            return '\0';
        }

        static double ScoreCandidate(string ocrNorm, char ocrEndPunct, string candNorm, string rawCand, bool isChinese, bool anchoredOnSameLine) {
            if (ocrNorm == candNorm) return 100.0;
            double best = ScoreSimilarity(ocrNorm, candNorm, isChinese);

            if (candNorm.Length > ocrNorm.Length && ocrNorm.Length >= 2) {
                int pos = 0;
                int limit = rawCand.Length;
                foreach (Match sep in ClauseSplitRegex.Matches(rawCand)) {
                    int end = sep.Index;
                    if (end > pos) {
                        string piece = rawCand.Substring(pos, end - pos);
                        char piecePunct = sep.Value[0];
                        if (piecePunct == '？') piecePunct = '?';
                        else if (piecePunct == '！') piecePunct = '!';
                        else if (piecePunct == '。') piecePunct = '.';
                        best = Math.Max(best, ScoreClause(ocrNorm, ocrEndPunct, piece, piecePunct, isChinese));
                    }
                    pos = sep.Index + sep.Length;
                }
                if (pos < limit) {
                    string tail = rawCand.Substring(pos);
                    best = Math.Max(best, ScoreClause(ocrNorm, ocrEndPunct, tail, '\0', isChinese));
                }
                if (anchoredOnSameLine && !isChinese && ocrNorm.Length < 4 && ContainsWholeWords(candNorm, ocrNorm)) {
                    best = Math.Max(best, 84.0);
                }
            }
            return best;
        }

        static double ScoreClause(string ocrNorm, char ocrEndPunct, string rawClause, char clausePunct, bool isChinese) {
            string clauseNorm = isChinese ? NormalizeChinese(rawClause) : NormalizeEnglish(rawClause);
            if (clauseNorm.Length == 0) return 0.0;
            if (ocrNorm == clauseNorm) {
                double punctBonus = (ocrEndPunct != '\0' && ocrEndPunct == clausePunct) ? 0.8 : 0.0;
                return 96.0 + punctBonus;
            }
            double sim = ScoreSimilarity(ocrNorm, clauseNorm, isChinese);
            return sim * 0.94;
        }

        static int CountLatinLetters(string s) {
            int count = 0;
            foreach (char ch in s) if (ch >= 'a' && ch <= 'z') count++;
            return count;
        }

        internal static string NormalizeChinese(string text) {
            if (String.IsNullOrEmpty(text)) return "";
            var sb = new StringBuilder(text.Length);
            foreach (char raw in text) {
                char ch = ToHalfWidthAscii(raw);
                if ((ch >= '\u4E00' && ch <= '\u9FFF') || (ch >= '\u3400' && ch <= '\u4DBF') ||
                    (ch >= '0' && ch <= '9') || (ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z')) {
                    sb.Append(Char.ToLowerInvariant(ch));
                }
            }
            return sb.ToString();
        }

        internal static string NormalizeEnglish(string text) {
            if (String.IsNullOrEmpty(text)) return "";
            var sb = new StringBuilder(text.Length);
            bool lastSpace = true;
            foreach (char raw in text) {
                char ch = ToHalfWidthAscii(raw);
                if ((ch >= 'a' && ch <= 'z') || (ch >= 'A' && ch <= 'Z') || (ch >= '0' && ch <= '9')) {
                    sb.Append(Char.ToLowerInvariant(ch));
                    lastSpace = false;
                } else if (ch == '\'' || ch == '’') {
                    // Keep contractions cohesive (I'm -> im) for OCR consistency.
                } else if (!lastSpace) {
                    sb.Append(' ');
                    lastSpace = true;
                }
            }
            return sb.ToString().Trim();
        }

        static char ToHalfWidthAscii(char c) {
            if (c == '\u3000') return ' ';
            if (c >= '\uFF01' && c <= '\uFF5E') return (char)(c - 0xFEE0);
            return c;
        }

        internal static double ScoreSimilarity(string a, string b, bool isChinese) {
            if (a == b) return 100.0;
            if (a.Length == 0 || b.Length == 0) return 0.0;

            int maxLen = Math.Max(a.Length, b.Length);
            int dist = Levenshtein(a, b);
            double fullRatio = 100.0 * (1.0 - (double)dist / maxLen);

            string shorter = a.Length <= b.Length ? a : b;
            string longer = a.Length <= b.Length ? b : a;
            int minPartialLen = isChinese ? 2 : 4;

            if (shorter.Length >= minPartialLen && (isChinese ? longer.Contains(shorter) : ContainsWholeWords(longer, shorter))) {
                double containment = 88.0 + 12.0 * ((double)shorter.Length / longer.Length);
                return Math.Max(fullRatio, containment);
            }

            double partial = 0.0;
            if (shorter.Length >= (isChinese ? 3 : 5) && longer.Length > shorter.Length && longer.Length <= 240) {
                int win = shorter.Length;
                int limit = longer.Length - win;
                for (int start = 0; start <= limit; start++) {
                    if (!isChinese && start > 0 && longer[start - 1] != ' ') continue;
                    int end = start + win;
                    if (!isChinese && end < longer.Length && longer[end] != ' ') {
                        int space = longer.IndexOf(' ', end);
                        end = space >= 0 ? space : longer.Length;
                    }
                    string slice = longer.Substring(start, end - start);
                    int d = Levenshtein(shorter, slice);
                    double s = 100.0 * (1.0 - (double)d / Math.Max(shorter.Length, slice.Length));
                    if (s > partial) partial = s;
                    if (partial >= 99.9) break;
                }
                double lengthFactor = shorter.Length < longer.Length * 0.45 ? 0.90 : 0.96;
                partial *= lengthFactor;
            }

            if (!isChinese) {
                double tokenOverlap = TokenMatchScore(a, b);
                return Math.Max(fullRatio, Math.Max(partial, tokenOverlap));
            }
            return Math.Max(fullRatio, partial);
        }

        static bool ContainsWholeWords(string text, string phrase) {
            int idx = 0;
            while (idx <= text.Length - phrase.Length) {
                int pos = text.IndexOf(phrase, idx, StringComparison.Ordinal);
                if (pos < 0) return false;
                bool leftOk = pos == 0 || text[pos - 1] == ' ';
                int after = pos + phrase.Length;
                bool rightOk = after == text.Length || text[after] == ' ';
                if (leftOk && rightOk) return true;
                idx = pos + 1;
            }
            return false;
        }

        static double TokenMatchScore(string a, string b) {
            var ta = a.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            var tb = b.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (ta.Length == 0 || tb.Length == 0) return 0.0;
            var setA = new HashSet<string>(ta, StringComparer.Ordinal);
            var setB = new HashSet<string>(tb, StringComparer.Ordinal);
            int common = 0;
            foreach (string w in setA) if (setB.Contains(w)) common++;
            if (common == 0) return 0.0;
            int minCount = Math.Min(setA.Count, setB.Count);
            int maxCount = Math.Max(setA.Count, setB.Count);
            double recall = (double)common / minCount;
            double jaccard = (double)common / (setA.Count + setB.Count - common);
            if (minCount == 1 && maxCount >= 3) return jaccard * 75.0;
            return (recall * 0.55 + jaccard * 0.45) * 95.0;
        }

        internal static int Levenshtein(string a, string b) {
            int n = a.Length, m = b.Length;
            if (n == 0) return m;
            if (m == 0) return n;
            var prev = new int[m + 1];
            var curr = new int[m + 1];
            for (int j = 0; j <= m; j++) prev[j] = j;
            for (int i = 1; i <= n; i++) {
                curr[0] = i;
                char ca = a[i - 1];
                for (int j = 1; j <= m; j++) {
                    int cost = ca == b[j - 1] ? 0 : 1;
                    int del = prev[j] + 1;
                    int ins = curr[j - 1] + 1;
                    int sub = prev[j - 1] + cost;
                    curr[j] = del < ins ? (del < sub ? del : sub) : (ins < sub ? ins : sub);
                }
                var tmp = prev; prev = curr; curr = tmp;
            }
            return prev[m];
        }
    }
}
