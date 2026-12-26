using System;
using System.Collections.Generic;
using System.Linq;
using System.Globalization;
using System.Text.RegularExpressions;

namespace Xiaolu.Desktop {
    internal sealed class CaptionLayout {
        internal readonly string[] Lines;
        internal readonly int[] Lengths;
        internal readonly int Total;
        internal static string Normalize(string text) {
            return (text??"").Replace("\r\n","\n").Replace('\r','\n').Replace('\u2028','\n')
                .Replace('\u2029','\n').Replace('\u0085','\n').Replace('\v','\n');
        }
        internal CaptionLayout(string text) {
            Lines=Normalize(text).Split('\n');
            Lengths=Lines.Select(s=>StringInfo.ParseCombiningCharacters(s).Length).ToArray();
            Total=Lengths.Sum();
        }
        internal string Summary {
            get { return Lines.Length+" 行 · "+Total+" 字符"+
                (Lengths.Length>1?" · 每行 "+String.Join(" / ",Lengths):""); }
        }
        internal string Compact {
            get { return Lines.Length+" 行 · "+Total+" 字符"+
                (Lengths.Length>1?Environment.NewLine+String.Join(" / ",Lengths):""); }
        }
        internal string Numbered {
            get { return String.Join(Environment.NewLine,Lines.Select((s,i)=>
                "第 "+(i+1)+" 行（"+Lengths[i]+" 字符）　"+s)); }
        }
    }

    internal sealed class SubtitleCue {
        internal string Id, Text, Time, EndTime;
        internal int First, Last;
        internal string Key { get { return Id+"|"+First+"|"+Last+"|"+Text; } }
        internal static SubtitleCue[] Read(object snapshot) {
            return Data.Items(Data.Get(snapshot,"cues")).Select(c=>new SubtitleCue {
                Id=Data.Text(c,"id"),Text=Data.Text(c,"text"),Time=Data.Text(c,"tc"),
                EndTime=Data.Text(c,"endTc"),First=Data.Number(c,"first"),Last=Data.Number(c,"last")
            }).ToArray();
        }
    }

    internal sealed class SubtitleFinding {
        internal ScriptLine Line;
        internal SubtitleCue Cue;
        internal string Kind, Original, Actual, Detail, Missing, Time;
        internal SubtitleCue[] Segments=new SubtitleCue[0];
        internal string CaptionDetails {
            get { return String.Join(Environment.NewLine,Segments.Select(c=>{
                var layout=new CaptionLayout(c.Text);
                return c.Time+"  "+layout.Summary+Environment.NewLine+layout.Numbered;
            })); }
        }
        internal bool Review { get { return Kind!="完全匹配" && Kind!="分段匹配"; } }
    }

    // A review belongs to a script line. A selectable row belongs to one cue.
    // Keep missing lines independent even when they share a nearby seek position.
    internal sealed class SubtitleAuditRow {
        internal SubtitleCue Cue;
        internal readonly List<SubtitleFinding> Findings=new List<SubtitleFinding>();
        internal bool MissingLine { get { return Findings[0].Segments.Length==0; } }
        internal bool Review { get { return Findings.Any(f=>f.Review); } }
        internal string Missing { get { return Join(f=>f.Missing); } }
        internal string Original { get { return Join(f=>f.Original); } }
        internal string Difference { get { return Join(f=>f.Detail); } }
        internal string Result {
            get {
                if(Review && Findings.Any(f=>f.Segments.Length>1))return "本句待复核";
                if(!Review && Findings.Count>1)return "合并匹配";
                return String.Join("、",Findings.Where(f=>f.Review==Review).Select(f=>f.Kind).Distinct());
            }
        }
        internal string Position;
        string Join(Func<SubtitleFinding,string> value) {
            return String.Join(Environment.NewLine,Findings.Select(value).Where(s=>!String.IsNullOrEmpty(s)));
        }
        internal static List<SubtitleAuditRow> Build(IEnumerable<SubtitleFinding> findings,ScriptLine[] lines) {
            var result=new List<SubtitleAuditRow>();
            var byCue=new Dictionary<SubtitleCue,SubtitleAuditRow>();
            var numbers=lines.Select((line,i)=>new{line,i}).ToDictionary(x=>x.line,x=>x.i+1);
            foreach(var finding in findings) {
                if(finding.Segments.Length==0) {
                    var missing=new SubtitleAuditRow{Cue=finding.Cue};
                    missing.Findings.Add(finding);result.Add(missing);
                    continue;
                }
                foreach(var cue in finding.Segments) {
                    SubtitleAuditRow row;
                    if(!byCue.TryGetValue(cue,out row)) {
                        row=new SubtitleAuditRow{Cue=cue};byCue.Add(cue,row);result.Add(row);
                    }
                    row.Findings.Add(finding);
                }
            }
            foreach(var row in result) {
                var refs=row.Findings.Where(f=>f.Line!=null).Select(f=>numbers[f.Line]).Distinct().ToArray();
                row.Position=refs.Length==0?"—":"第 "+String.Join("、",refs)+" 句";
                var part=row.Findings.FirstOrDefault(f=>f.Segments.Length>1);
                if(part!=null)row.Position+=" · "+(Array.IndexOf(part.Segments,row.Cue)+1)+"/"+part.Segments.Length;
            }
            return result.OrderBy(r=>r.Cue.First).ToList();
        }
    }

    internal static class SubtitleAudit {
        sealed class Word {
            internal string Key, Raw;
            internal int Row;
        }
        static List<Word> Words(string[] rows,bool zh) {
            var result=new List<Word>();
            for(int i=0;i<rows.Length;i++) {
                var parts=Regex.Matches(rows[i],zh?@"[\p{L}\p{Nd}]":@"[\p{L}\p{Nd}]+(?:['’][\p{L}\p{Nd}]+)*");
                for(int j=0;j<parts.Count;j++) {
                    int start=j==0?0:parts[j].Index;
                    int end=j+1==parts.Count?rows[i].Length:parts[j+1].Index;
                    result.Add(new Word {Row=i,Raw=rows[i].Substring(start,end-start),
                        Key=parts[j].Value.ToLowerInvariant().Replace("’","'")});
                }
            }
            return result;
        }
        internal static string Source(ScriptLine line,bool zh) {
            return zh?(line.ZhClean.Length>0?line.ZhClean:line.Zh):(line.EnClean.Length>0?line.EnClean:line.En);
        }
        internal static string Channel(string text,bool zh) {
            return String.Join("\n",CaptionLayout.Normalize(text).Split('\n').Where(x=>ScriptParser.ContainsHanzi(x)==zh));
        }
        internal static IEnumerable<SubtitleFinding> LiveRows(ScriptLine[] lines,SubtitleCue[] cues) {
            // An unfiltered multi-episode script may exceed the audit budget.
            // Keep live fuzzy matching available even without sequence hints.
            if(lines.Select(l=>l.Ep).Distinct().Take(2).Count()>1)return new SubtitleFinding[0];
            try { return Compare(lines,cues); }
            catch(InvalidOperationException) { return new SubtitleFinding[0]; }
        }
        internal static List<SubtitleFinding> Compare(ScriptLine[] lines,SubtitleCue[] cues) {
            var result=new List<SubtitleFinding>();
            foreach(bool zh in new[]{true,false}) {
                var actual=cues.Select(c=>Channel(c.Text,zh)).ToArray();
                if(actual.All(String.IsNullOrWhiteSpace))continue;
                var original=lines.Select(l=>Source(l,zh)).ToArray();
                Align(lines,cues,original,actual,zh,result);
            }
            return result.OrderBy(r=>r.Cue.First).ThenBy(r=>r.Line==null?Int32.MaxValue:r.Line.LineIndex).ToList();
        }
        // Align the complete word streams. Line/clip boundaries break ties but never
        // force a cut. Two cost rows plus a byte per backpointer bound memory.
        static void Align(ScriptLine[] lines,SubtitleCue[] cues,string[] original,string[] actual,bool zh,List<SubtitleFinding> result) {
            var a=Words(original,zh);var b=Words(actual,zh);
            int n=a.Count,m=b.Count;
            if((long)(n+1)*(m+1)>64000000)throw new InvalidOperationException("文本过长，请确认只选中一集。");
            var path=new byte[n+1,m+1];
            int[] prev=new int[m+1],cur=new int[m+1];
            for(int j=1;j<=m;j++)prev[j]=j*10;
            for(int i=1;i<=n;i++) {
                cur[0]=i*10;
                for(int j=1;j<=m;j++) {
                    bool startA=i==1||a[i-2].Row!=a[i-1].Row;
                    bool startB=j==1||b[j-2].Row!=b[j-1].Row;
                    int cost=prev[j-1]+(a[i-1].Key==b[j-1].Key?0:14)+(startA==startB?0:1);
                    if(prev[j]+10<=cost){cost=prev[j]+10;path[i,j]=1;}
                    if(cur[j-1]+10<=cost){cost=cur[j-1]+10;path[i,j]=2;}
                    cur[j]=cost;
                }
                var swap=prev;prev=cur;cur=swap;
            }
            int[] toB=Enumerable.Repeat(-1,n).ToArray(),toA=Enumerable.Repeat(-1,m).ToArray();
            var used=new HashSet<int>();
            for(int i=n,j=m;i>0||j>0;) {
                if(j==0||(i>0&&path[i,j]==1)){i--;continue;}
                if(i==0||path[i,j]==2){j--;continue;}
                toB[--i]=--j;toA[j]=i;used.Add(b[j].Row);
            }
            // Attach insertions only within an aligned cue. Standalone cues stay extra.
            int prior=-1;
            for(int j=0;j<m;j++) {
                if(j==0||b[j].Row!=b[j-1].Row)prior=-1;
                if(toA[j]>=0)prior=toA[j];else toA[j]=prior;
            }
            for(int j=m-2;j>=0;j--)if(toA[j]<0&&b[j].Row==b[j+1].Row)toA[j]=toA[j+1];
            var owners=Enumerable.Range(0,m).Where(j=>toA[j]>=0).ToLookup(j=>a[toA[j]].Row);
            var shared=Enumerable.Range(0,m).Where(j=>toA[j]>=0).ToLookup(j=>b[j].Row,j=>a[toA[j]].Row);
            var expected=Enumerable.Range(0,n).ToLookup(i=>a[i].Row);
            var next=cues.Last();
            for(int row=lines.Length-1;row>=0;row--) {
                var indices=expected[row].ToArray();
                var span=owners[row].Select(j=>b[j].Row).Distinct().ToArray();
                if(span.Length==0) {
                    if(indices.Length>0)result.Add(new SubtitleFinding{Line=lines[row],Cue=next,Time="邻近 "+next.Time,
                        Original=original[row],Missing=original[row],Kind="整句缺失",Detail="无对应片段，定位到邻近字幕"});
                    continue;
                }
                next=cues[span[0]];
                var missing=new List<string>();var wrong=new List<string>();var extra=new List<string>();
                int correct=0,previousMissing=-2;
                foreach(int i in indices) {
                    int j=toB[i];
                    if(j<0) {
                        if(missing.Count>0 && previousMissing+1!=i)missing.Add(Environment.NewLine);
                        missing.Add(a[i].Raw);previousMissing=i;
                    }
                    else if(a[i].Key!=b[j].Key)wrong.Add(a[i].Raw.Trim()+" → "+b[j].Raw.Trim());
                    else correct++;
                }
                foreach(int j in owners[row])if(toB[toA[j]]!=j)extra.Add(b[j].Raw);
                var issues=new List<string>();var details=new List<string>();
                string lost=String.Concat(missing).Trim();
                if(missing.Count>0){issues.Add("缺词");details.Add("缺「"+lost+"」");}
                if(wrong.Count>0){issues.Add("错词");details.Add(String.Join("、",wrong));}
                if(extra.Count>0){issues.Add("多词");details.Add("多「"+String.Concat(extra).Trim()+"」");}
                if(correct*2<Math.Max(indices.Length,owners[row].Count()))issues.Insert(0,"低置信度待人工核对");
                bool split=span.Length>1||shared[span[0]].Distinct().Count()>1;
                result.Add(new SubtitleFinding{Line=lines[row],Cue=next,Segments=span.Select(k=>cues[k]).ToArray(),Time=next.Time+" – "+cues[span.Last()].EndTime,
                    Original=original[row],Actual=String.Join("\n",span.Select(k=>actual[k])),Missing=lost,
                    Detail=String.Join(" · ",details),Kind=issues.Count==0?(split?"分段匹配":"完全匹配"):String.Join("、",issues)});
            }
            for(int k=0;k<cues.Length;k++)if(!used.Contains(k)&&!String.IsNullOrWhiteSpace(actual[k]))
                result.Add(new SubtitleFinding{Cue=cues[k],Segments=new[]{cues[k]},Time=cues[k].Time,Actual=actual[k],Kind="多余字幕"});
        }
    }
}
