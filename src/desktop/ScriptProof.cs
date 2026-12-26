using System;
using System.Collections.Generic;
using System.Linq;

namespace Xiaolu.Desktop {
    // Locate a subtitle inside one script line. Unseen ends stay pending across frames.
    internal sealed class ScriptProof {
        readonly string[] expected, observed, extra;
        readonly bool chinese;
        readonly string source;
        readonly int[] starts;
        internal string MissingText { get; private set; }
        string previous;
        internal string Detail { get; private set; }
        internal int Percent { get; private set; }
        internal bool Partial { get; private set; }
        internal bool Different { get; private set; }
        internal bool NeedsReview { get { return Partial || Different; } }
        internal string Label {
            get {
                if (Partial && !Different) return "分段 " + observed.Count(word => word != null) + "/" + expected.Length;
                return (Different ? "疑错 " : "匹配 ") + Percent + "%";
            }
        }

        internal ScriptProof(ScriptLine line, bool zh) {
            chinese = zh;
            source = zh ? (line.ZhClean.Length > 0 ? line.ZhClean : line.Zh)
                                 : (line.EnClean.Length > 0 ? line.EnClean : line.En);
            expected = Tokens(source);
            // Map normalized tokens back to the script, retaining apostrophes and punctuation.
            var offsets = new List<int>();
            bool inWord = false;
            for (int i = 0; i < source.Length; i++) {
                char c = source[i];
                if (!zh && (c == (char)39 || c == '’')) continue;
                bool token = (zh ? ScriptFuzzyMatcher.NormalizeChinese(c.ToString())
                                 : ScriptFuzzyMatcher.NormalizeEnglish(c.ToString())).Length != 0;
                if (token && (zh || !inWord)) offsets.Add(i);
                inWord = token;
            }
            offsets.Add(source.Length);
            starts = offsets.ToArray();
            observed = new string[expected.Length];
            extra = new string[expected.Length + 1];
        }

        string Original(int first, int after) {
            int start = first == 0 ? 0 : starts[first];
            return source.Substring(start, starts[after] - start).Trim();
        }

        string[] Tokens(string text) {
            return chinese ? ScriptFuzzyMatcher.NormalizeChinese(text).Select(c => c.ToString()).ToArray()
                : ScriptFuzzyMatcher.NormalizeEnglish(text).Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        }

        // Small serif I can be read as t, l or 1 and joined to the next word.
        // Only repair a subtitle prefix with matching script context. Never
        // reinterpret an actual script word or guess the spelling of the verb.
        string[] SplitJoinedPronoun(string[] words) {
            if (words.Length == 0 || words[0].Length < 3) return words;
            string first = words[0];
            if ("ilt1".IndexOf(first[0]) < 0 || expected.Contains(first)) return words;
            string next = first.Substring(1);
            bool ambiguous = first[0] != 'i';
            if (ambiguous && (next.Length < 5 || words.Length < 3)) return words;
            for (int i = 0; i + 1 < expected.Length; i++) {
                if (expected[i] != "i" || expected[i + 1] != next) continue;
                if (ambiguous && (i + 3 >= expected.Length || words[1] != expected[i + 2] ||
                                  words[2] != expected[i + 3])) continue;
                var split = new string[words.Length + 1];
                split[0] = "i";
                split[1] = next;
                Array.Copy(words, 1, split, 2, words.Length - 1);
                return split;
            }
            return words;
        }

        bool IsSentenceBoundary(int after) {
            return after == 0 || after == expected.Length ||
                ScriptFuzzyMatcher.TrailingSentencePunct(Original(after - 1, after)) != '\0';
        }

        // A complete utterance ("Enough?!") outranks the same words at the
        // end of a longer sentence ("... is enough?"). Within the same kind
        // of match, retain punctuation to distinguish "Victor!" from "Victor.".
        int TieRank(int end, int length, bool exact, char punctuation) {
            int rank = exact && IsSentenceBoundary(end - length) && IsSentenceBoundary(end) ? 2 : 0;
            if (punctuation != '\0' && ScriptFuzzyMatcher.TrailingSentencePunct(Original(end - 1, end)) == punctuation)
                rank++;
            return rank;
        }

        internal bool Update(string text, bool native = false) {
            if (String.IsNullOrWhiteSpace(text) || previous == text) return false;
            string[] actual = Tokens(text);
            if (!native && !chinese) actual = SplitJoinedPronoun(actual);
            int n = expected.Length, m = actual.Length;
            if (n == 0 || m == 0 || (long)n * m > 2000000) return false;
            previous = text;
            // Semi-global edit distance. Prefer a substitution to deleting and inserting.
            // Break ties in favor of more exact words (e.g. "I [really] want").
            long edit = m + 1L;
            var cost = new long[n + 1, m + 1];
            for (int j = 1; j <= m; j++) cost[0, j] = (edit + 1) * j;
            for (int i = 1; i <= n; i++)
                for (int j = 1; j <= m; j++)
                    cost[i, j] = Math.Min(cost[i - 1, j - 1] + (expected[i - 1] == actual[j - 1] ? 0 : edit + 1),
                        Math.Min(cost[i - 1, j] + edit, cost[i, j - 1] + edit + 1));

            int end = 1;
            for (int i = 2; i <= n; i++)
                if (cost[i, m] < cost[end, m] || (cost[i, m] == cost[end, m] && i <= m)) end = i;
            char punctuation = ScriptFuzzyMatcher.TrailingSentencePunct(text);
            bool exact = cost[end, m] == 0;
            int bestRank = TieRank(end, m, exact, punctuation);
            for (int i = 1; i <= n; i++) {
                if (i == end || cost[i, m] != cost[end, m]) continue;
                int rank = TieRank(i, m, exact, punctuation);
                if (rank <= bestRank) continue;
                end = i;
                bestRank = rank;
            }
            int x = end, y = m;
            var insertions = new Dictionary<int, string>();
            while (y > 0) {
                if (x > 0 && cost[x, y] == cost[x - 1, y - 1] + (expected[x - 1] == actual[y - 1] ? 0 : edit + 1)) {
                    observed[--x] = actual[--y];
                } else if (x > 0 && cost[x, y] == cost[x - 1, y] + edit) {
                    observed[--x] = "";
                } else {
                    string tail;
                    insertions.TryGetValue(x, out tail);
                    insertions[x] = (actual[--y] + " " + tail).TrimEnd();
                }
            }
            for (int i = x; i <= end; i++) {
                string words;
                if (insertions.TryGetValue(i, out words)) extra[i] = words;
                else if ((i > x || x == 0) && (i < end || end == n)) extra[i] = null;
            }
            int seen = 0, correct = 0, added = 0;
            var errors = new List<string>();
            var pending = new List<string>();
            var missing = new List<string>();
            for (int i = 0; i < n;) {
                if (!String.IsNullOrEmpty(observed[i])) { i++; continue; }
                int first = i;
                bool unseen = observed[i] == null;
                while (i < n && observed[i] == observed[first]) i++;
                string fragment = Original(first, i);
                missing.Add(fragment);
                if (unseen) pending.Add(fragment);
            }
            MissingText = String.Join(Environment.NewLine, missing);
            for (int i = 0; i <= n; i++) {
                if (extra[i] != null) {
                    added += extra[i].Split(' ').Length;
                    errors.Add("多出「" + extra[i] + "」");
                }
                if (i == n) break;
                if (observed[i] == null) continue;
                seen++;
                if (observed[i] == expected[i]) correct++;
                else errors.Add(observed[i] == "" ? "疑漏「" + expected[i] + "」"
                    : "剧本「" + expected[i] + "」 识别「" + observed[i] + "」");
            }
            Different = errors.Count > 0;
            Partial = seen < n;
            Percent = Math.Min(Different ? 99 : 100, (int)Math.Round(100.0 * correct / (seen + added)));
            if (Partial) errors.Add("已核 " + seen + "/" + n + (chinese ? " 字" : " 词") +
                "，待核「" + String.Join("」 「", pending) + "」");
            Detail = String.Join("  ·  ", errors);
            return true;
        }
    }
}
