using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace Xiaolu.Desktop {
    internal static class TimelineCopyEpisodes {
        internal const int Limit = 999;
        internal const int MaxNumber = 1000000000;
        const string Episode = @"(?:(?:第|EP)\s*)?([0-9]+)(?:\s*[集话])?";
        // Match whole items, including the separator. Never skip an unrecognized fragment.
        static readonly Regex Item = new Regex(
            @"\G" + Episode + @"(?:\s*[-－﹣‐‑–—−~～〜至到]\s*" + Episode + @")?(?:[\s,，、.．。;；/／|｜+＋·]+|\z)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        static int Number(string text) {
            int value;
            if (!Int32.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out value) || value > MaxNumber)
                throw new FormatException("集数应在 0 到 " + MaxNumber + " 之间。");
            return value;
        }

        internal static int[] Parse(string text, out int duplicates) {
            duplicates = 0;
            if (String.IsNullOrWhiteSpace(text)) throw new FormatException("请输入集数。");
            if (text.Length > 32767) throw new FormatException("集数列表过长，请分批复制。");
            text = Regex.Replace(text.Trim(), "[０-９]", m => ((char)('0' + m.Value[0] - '０')).ToString());
            var numbers = new List<int>();
            var seen = new HashSet<int>();
            for (int pos = 0; pos < text.Length;) {
                var item = Item.Match(text, pos);
                if (!item.Success) {
                    string part = text.Substring(pos, Math.Min(16, text.Length - pos));
                    throw new FormatException("无法识别「" + part + "」，请检查集数和分隔符。");
                }
                int first = Number(item.Groups[1].Value);
                int last = item.Groups[2].Success ? Number(item.Groups[2].Value) : first;
                if (last < first) throw new FormatException("请把 " + first + "-" + last + " 改为从小到大的范围。");
                for (int i = first; i <= last; ++i) {
                    if (!seen.Add(i)) { ++duplicates; continue; }
                    if (numbers.Count == Limit) throw new FormatException("一次最多复制 " + Limit + " 集，请分批输入。");
                    numbers.Add(i);
                }
                pos += item.Length;
            }
            return numbers.ToArray();
        }
    }

    // The native single-line editor otherwise drops every line after the first on paste.
    internal sealed class TimelineEpisodeBox : TextBox {
        protected override void WndProc(ref Message m) {
            const int WmPaste = 0x0302;
            if (m.Msg == WmPaste && !ReadOnly) {
                try {
                    string text = Clipboard.GetText();
                    if (text.IndexOfAny(new[] { '\r', '\n', '\t' }) >= 0) {
                        Paste(Regex.Replace(text, @"[\r\n\t]+", " "));
                        return;
                    }
                } catch (ExternalException) { return; }
            }
            base.WndProc(ref m);
        }
    }
}
