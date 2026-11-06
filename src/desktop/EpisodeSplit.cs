using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Xiaolu.Desktop {
    internal sealed class EpisodeSplitRow {
        internal Timeline Source;
        internal string[] Names;
        internal object Payload(){return Data.Map("id",Source.Id,"oldName",Source.Name,"names",Names);}
    }
    internal static class EpisodeSplit {
        static readonly Regex Numbers=new Regex("[0-9]+",RegexOptions.CultureInvariant);
        static int Number(string value){int number;if(!Int32.TryParse(value,NumberStyles.None,CultureInfo.InvariantCulture,out number)||number<1||number>1000000000)throw new InvalidOperationException("集数须为 1 至 1000000000 的整数。");return number;}
        static Match Episode(string name){var matches=Numbers.Matches(name);return matches.Count==1?matches[0]:null;}
        internal static List<EpisodeSplitRow> Parse(string text,IEnumerable<Timeline> timelines){
            var all=timelines.ToArray();var rows=new List<EpisodeSplitRow>();var ids=new HashSet<string>(StringComparer.Ordinal);var names=new HashSet<string>(StringComparer.Ordinal);int line=0,total=0;
            foreach(string raw in (text??"").Replace("\r","").Split('\n')){
                line++;string value=raw.Trim();if(value.Length==0)continue;
                try{
                    string[] cells=value.Contains("\t")?value.Split('\t'):Regex.Split(value,@"\s*(?:→|=>|=|：|:)\s*|\s+",RegexOptions.CultureInvariant);
                    if(cells.Length!=2||cells.Any(c=>String.IsNullOrWhiteSpace(c)))throw new InvalidOperationException("请粘贴两列：原集数和拆集集数，例如 35 → 36+37。");
                    string source=cells[0].Trim(),targets=cells[1].Trim();
                    if(rows.Count==0&&(source=="集数"||source=="原集数"||source=="原时间线")&&(targets=="拆集集数"||targets=="目标集数"||targets=="拆分后集数"))continue;
                    Timeline[] matches;
                    if(Regex.IsMatch(source,@"^[0-9]+$")){
                        int episode=Number(source);
                        matches=all.Where(t=>{var m=Episode(t.Name);int n;return m!=null&&Int32.TryParse(m.Value,out n)&&n==episode;}).ToArray();
                    }else matches=all.Where(t=>t.Name==source).ToArray();
                    if(matches.Length==0)throw new InvalidOperationException("找不到原时间线："+source+"。名称含多个数字时，请粘贴完整名称。");
                    if(matches.Length!=1)throw new InvalidOperationException("原时间线匹配到多条："+source+"。请填写唯一的完整名称；同名时间线需先区分名称。");
                    var timeline=matches[0];var token=Episode(timeline.Name);
                    if(token==null)throw new InvalidOperationException("原名称需只包含一组集数数字："+timeline.Name+"。请先用普通改名功能整理名称。");
                    if(!ids.Add(timeline.Id))throw new InvalidOperationException("重复填写原时间线："+timeline.Name);
                    var parts=targets.Replace('＋','+').Split('+');var output=new List<string>();
                    foreach(string part in parts){
                        int number=Number(part.Trim());int digits=token.Value.StartsWith("0",StringComparison.Ordinal)?token.Length:1;
                        string next=timeline.Name.Substring(0,token.Index)+number.ToString("D"+digits,CultureInfo.InvariantCulture)+timeline.Name.Substring(token.Index+token.Length);
                        if(!names.Add(next))throw new InvalidOperationException("目标名称重复："+next);
                        output.Add(next);if(++total>999)throw new InvalidOperationException("每批最多生成 999 条目标时间线。");
                    }
                    rows.Add(new EpisodeSplitRow{Source=timeline,Names=output.ToArray()});
                }catch(InvalidOperationException error){throw new InvalidOperationException("第 "+line+" 行："+error.Message);}
            }
            if(rows.Count==0)throw new InvalidOperationException("请先粘贴拆集表。");
            foreach(var t in all)if(!ids.Contains(t.Id)&&names.Contains(t.Name))throw new InvalidOperationException("目标名称被表外时间线占用："+t.Name+"。请补全对应关系或调整目标集数。");
            return rows;
        }
    }
}
