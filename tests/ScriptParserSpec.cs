using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Xiaolu.Desktop;
using Xiaolu.Jianying;

internal static class ScriptParserSpec {
    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageW")]
    static extern IntPtr MouseMessage(IntPtr hwnd, int msg, IntPtr buttons, IntPtr point);

    static void MouseAt(Control control, int msg, int x, int y) {
        MouseMessage(control.Handle, msg, new IntPtr(msg == 0x202 ? 0 : 1), new IntPtr((y << 16) | x));
    }

    static int checks;
    static void Check(bool condition, string message) {
        checks++;
        if (!condition) throw new Exception("FAILED: " + message);
    }

    static string WriteDocx(string path, string documentXml) {
        using (var fs = new FileStream(path, FileMode.Create, FileAccess.Write))
        using (var zip = new ZipArchive(fs, ZipArchiveMode.Create)) {
            var contentTypes = zip.CreateEntry("[Content_Types].xml");
            using (var w = new StreamWriter(contentTypes.Open(), new UTF8Encoding(false))) {
                w.Write("<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
                    "<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">" +
                    "<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/>" +
                    "<Default Extension=\"xml\" ContentType=\"application/xml\"/>" +
                    "<Override PartName=\"/word/document.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.wordprocessingml.document.main+xml\"/>" +
                    "</Types>");
            }
            var rels = zip.CreateEntry("_rels/.rels");
            using (var w = new StreamWriter(rels.Open(), new UTF8Encoding(false))) {
                w.Write("<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
                    "<Relationships xmlns=\"http://schemas.openxmlformats.org/package/2006/relationships\">" +
                    "<Relationship Id=\"rId1\" Type=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument\" Target=\"word/document.xml\"/>" +
                    "</Relationships>");
            }
            var doc = zip.CreateEntry("word/document.xml");
            using (var w = new StreamWriter(doc.Open(), new UTF8Encoding(false))) {
                w.Write(documentXml);
            }
        }
        return path;
    }

    static string EscXml(string text) {
        return text.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
    }

    static void TestSceneHeadings() {
        var doc = ScriptParser.ParseLines(new[] {
            "第22集", "场：22-1", "景：山边客栈 夜 内", "人物：阿宁",
            "阿宁：走吧。", "Ning: Let's go.",
            "场：22-2", "景：二楼书房 夜 内", "人物：夫人",
            "夫人：备车。", "Madam: Ready the carriage."
        });
        Check(doc.Lines.Count == 2 && doc.Lines[0].Speaker == "阿宁" && doc.Lines[1].Speaker == "夫人",
            "abbreviated scene labels must not become dialogue or inflate episode totals");
        Check(doc.Lines[0].LineIndex == 0 && doc.Lines[1].LineIndex == 1 &&
            doc.Lines[0].En == "Let's go." && doc.Lines[1].En == "Ready the carriage.",
            "scene changes preserve bilingual pairs and contiguous line numbers");
        var audit = SubtitleAudit.Compare(doc.Lines.ToArray(), new[] {
            new SubtitleCue { First = 0, Text = "走吧。" }, new SubtitleCue { First = 25, Text = "备车。" }
        });
        Check(audit.Count == 2 && audit.All(row => row.Kind == "完全匹配"),
            "episode audit does not report scene descriptions as missing dialogue");

        var mixed = ScriptParser.ParseLines(new[] {
            "景 ： Ella花店　日　外", "景: 街道 外/夜", "景：客厅（日内）",
            "景：快进来！", "景（OS）：三日内必须赶回去。", "景明：二楼书房 夜 内",
            "景：三日内", "小景", "明天再来。"
        });
        Check(mixed.Lines.Select(l => l.Speaker).SequenceEqual(new[] { "景", "景", "景明", "景", "小景" }) &&
            mixed.Lines[0].Tag == "开口" && mixed.Lines[1].Tag == "OS" && mixed.Lines[3].Zh == "三日内",
            "match scene formatting, not a character named 景, a name containing 景, or spoken location text");

        var separate = ScriptParser.ParseLines(new[] {
            "甲：有人吗？", "场：22-2A", "景：门口 日 外", "Sam: Come in.",
            "景：客厅 夜 内", "乙：我在这里。", "景：院子 日 外", "Tom", "别走。"
        });
        Check(separate.Lines.Count == 4 && separate.Lines[0].En == "" && separate.Lines[1].Zh == "" &&
            separate.Lines[2].En == "" && separate.Lines[3].Speaker == "Tom",
            "neither named nor standalone translations attach across scene boundaries");
        var source = new[] { "剧名：归航", "人物小传：兄妹二人", "第22集", "场：22-1", "景：船舱", "人物：小兰",
            "△她放下手中的信。", "小兰", "（OS）", "终于回来了。", "Lan: At last, we're back.",
            "场：22-2", "景：快走！", "人物：小景", "小景：出发。", "Go!" };
        var raw = ScriptParser.ParseLines(source);
        Check(raw.Paragraphs.Select(p=>p.Text).SequenceEqual(source) && raw.Paragraphs.Select(p=>p.Index).SequenceEqual(Enumerable.Range(0,source.Length)),
            "reader keeps every nonempty paragraph in original order");
        Check(raw.Paragraphs[0].Ep==ScriptDocument.Preface && raw.Paragraphs[4].Kind==ScriptParagraphKind.Location &&
            raw.Paragraphs[5].Kind==ScriptParagraphKind.Cast && raw.Paragraphs[6].Kind==ScriptParagraphKind.Action &&
            raw.Paragraphs[7].Kind==ScriptParagraphKind.Speaker && raw.Paragraphs[8].Kind==ScriptParagraphKind.Action,
            "scene context recognises abbreviated location, cast, direction and split name");
        Check(raw.Lines.Count==3 && raw.Lines[0].Tag=="OS" && raw.Lines[0].SourceIndex==9 && raw.Lines[0].SourceEnd==10 &&
            raw.Lines[1].Speaker=="景" && raw.Lines.Last().En=="Go!" && raw.Paragraphs[15].Translation,
            "spoken commands between headings remain dialogue and OS pairs retain exact source positions");
        var name=ScriptParser.ParseLines(new[]{"Eva：Tom。","Eva：你来了。","Eva: You're here.","Ben: Hello.","Ben：你好。"});
        Check(name.Lines.Count==3 && name.Lines[0].En=="Tom。" && name.Lines[0].Zh=="" && !name.Paragraphs[0].Translation &&
            name.Lines[1].En=="You're here." && name.Paragraphs[2].Translation && name.Paragraphs[3].Translation &&
            name.Lines[2].SourceIndex==4 && name.Paragraphs[3].Dialogue==name.Paragraphs[4].Dialogue,
            "standalone Latin name, forward and reverse translations");
    }

    static void TestPlayhead() {
        var doc=ScriptParser.ParseLines(new[]{"第1集","场：1-1","景：街头 夜 外","△路灯亮起。","甲：快进来！","A: Come in quickly.",
            "△他关上门。","△一阵风吹过。","乙：等等。","B: Wait.","丙：等等。","C: Wait.",
            "丁：你先走。","D: Go ahead.","戊：我留下。","E: I'll stay.","△众人散去。","第2集","△另一个场景。","甲：天亮了。"});
        var lines=doc.Lines.Where(l=>l.Ep=="第1集").ToArray();
        var cues=new[]{
            new SubtitleCue{Id="a",First=110,Last=129,Text="Come in"},
            new SubtitleCue{Id="b",First=135,Last=150,Text="quickly!"},
            new SubtitleCue{Id="c",First=200,Last=220,Text="Wait."},
            new SubtitleCue{Id="d",First=225,Last=245,Text="Wait."},
            new SubtitleCue{Id="e",First=255,Last=345,Text="Go ahead. I'll stay."}
        };
        var rows=SubtitleAudit.Compare(lines,cues);
        var map=new ScriptPlayback(doc,"第1集",cues,rows,80,400,25);
        Check(map.At(79).Paragraph==null&&map.At(80).Kind==ScriptPositionKind.Action&&map.At(109).Paragraph.Text.Contains("路灯")&&
            map.At(110).Kind==ScriptPositionKind.Subtitle&&map.At(129).Kind==ScriptPositionKind.Nearby &&
            map.At(135).Paragraph.Dialogue==lines[0],"half-open boundaries and split dialogue at nonzero timeline start");
        Check(map.At(150).Kind==ScriptPositionKind.Action&&map.At(199).Paragraph.Text.Contains("风")&&
            map.At(200).Paragraph.Dialogue==lines[1]&&map.At(225).Paragraph.Dialogue==lines[2]&&
            map.Anchors[cues[0].Key]==map.Anchors[cues[1].Key],"interpolated stage directions and repeated lines retain distinct anchors");
        Check(map.At(255).Kind==ScriptPositionKind.SharedCue&&map.At(255).Paragraph.Dialogue==lines[3]&&
            map.At(344).Paragraph.Dialogue==lines[4]&&map.At(345).Paragraph.Text.Contains("散去")&&map.At(400).Paragraph==null,
            "merged cues advance in script order and stay within their episode");
        Check(map.At(214).Paragraph.Dialogue==lines[1]&&map.At(113).Paragraph.Dialogue==lines[0],"seek backward without walking prior positions");
        var none=new SubtitleCue[0];
        var duration=new ScriptPlayback(doc,"第1集",none,new SubtitleFinding[0],80,400,25);
        Check(duration.DurationOnly&&duration.At(90).Kind==ScriptPositionKind.Duration&&duration.At(399).Paragraph.Text.Contains("散去")&&
            Enumerable.Range(80,320).Select(f=>duration.At(f).Paragraph).All(p=>p.Ep=="第1集"&&!p.Translation),
            "duration fallback excludes translations and later episodes");
        Check(new ScriptPlayback(doc,"全部集数",none,rows,80,400,25).At(200).Paragraph==null &&
            new ScriptPlayback(doc,"第1集",none,rows,80,80,25).At(80).Paragraph==null,"no invented timing for unknown duration or episode");
        var notConfirmed=new[]{new SubtitleFinding {Line=lines[0],Cue=cues[0],Kind="整句缺失"},
            new SubtitleFinding {Line=lines[1],Cue=cues[1],Kind="错词",Segments=new[]{cues[1]}}};
        var partial=new ScriptPlayback(doc,"第1集",cues,notConfirmed,80,400,25);
        Check(!partial.Anchors.ContainsKey(cues[0].Key)&&partial.At(118).Paragraph==null&&partial.At(140).Paragraph==null,
            "a missing or unreliable line is never a reliable reader anchor");
        var silent=ScriptParser.ParseLines(new[]{"△拉开窗帘。","△她停下来。","△阳光洒满房间。"});
        var fast=new ScriptPlayback(silent,"全部集数",none,new SubtitleFinding[0],0,20,25);
        Check(silent.Lines.Count==0 && fast.At(0).Paragraph==silent.Paragraphs[0]&&fast.At(19).Paragraph==fast.At(0).Paragraph,
            "pure action script and a short pause hold a readable position");
        Check(ScriptPosition.FromLine(doc,ScriptParser.ParseLines(new[]{"甲：别走。"}).Lines[0],ScriptPositionKind.Ocr).Paragraph==null,
            "stale hits from another document cannot move the current script");
    }

    static void TestScriptSuite(string workDir) {
        TestSceneHeadings();
        var doc = ScriptParser.ParseLines(new[] {
            "《测试双语短剧》",
            "人物小传：",
            "身份：女主",
            "Identity: Heroine",
            "第1集",
            "1-1 客厅 日 内",
            "人物：Perla、Javier",
            "△Perla站在窗前，看着手机。",
            "【字幕：三年后】",
            "[SFX] Phone rings",
            "ON-SCREEN: Three years later",
            "Perla（OS）：我叫Perla……",
            "Perla （OS）: I'm Perla...",
            "Javier：（电话音）老大，怎么半天联系不上你？",
            "Javier: （电话音） Boss, why couldn't I reach you?",
            "Perla：停！（将手里的护肤品全塞给推销员）我全都不要了。",
            "Perla: （冷笑） Stop! (shoves all skincare products at the salesman) I don't want any of them.",
            "第二集：新世界",
            "场景2-1 废墟 夜 外",
            "系统音VO：人类文明全面沦陷……",
            "苏摩（站在原地，眉头紧皱OS）：聊天频道说……",
            "苏摩OS（冰冷）：扔火把转移视线？",
            "VO（系统机械音）：叮！",
            "沈照【vo】：为把证据送进京——",
            "陆寒os：今天是我第一次值夜班。",
            "卡米拉OS：这是什么情况？！",
            "Camila (O.S.): What is going on?!",
            "脱衣舞男（齐声喊）：爱！",
            "Male（齐声喊）: We love you!",
            "第十二集",
            "周兰",
            "今天是你28岁生日。",
            "陈玄（OS）",
            "这具身体虚弱到了极点。",
            "周兰",
            "（情绪崩溃地呼唤陈玄）",
            "小玄。",
            "Perla：Wait!",
            "Perla: Wait!"
        }, "synthetic.docx");

        Check(doc.Episodes.SequenceEqual(new[] { "第1集", "第2集", "第12集" }), "episode segmentation Arabic + Chinese numerals: " + String.Join(",", doc.Episodes));
        Check(doc.Lines.Count == 15, "exact dialogue line count after filtering bios/actions/headers: got " + doc.Lines.Count);

        var l0 = doc.Lines[0];
        Check(l0.Ep == "第1集" && l0.Speaker == "Perla" && l0.Tag == "OS" && l0.Zh == "我叫Perla……" && l0.En == "I'm Perla...", "bilingual OS pair");

        var l1 = doc.Lines[1];
        Check(l1.Ep == "第1集" && l1.Speaker == "Javier" && l1.Tag == "电话音" && l1.Zh == "老大，怎么半天联系不上你？" && l1.En == "Boss, why couldn't I reach you?", "bilingual phone tag & Boss does not falsely trigger OS");

        var l2 = doc.Lines[2];
        Check(l2.Ep == "第1集" && l2.Speaker == "Perla" && l2.Tag == "开口" && l2.ZhClean == "停！我全都不要了。" && l2.EnClean == "Stop! I don't want any of them.", "action cue stripping for zh_clean & en_clean");

        var l3 = doc.Lines[3];
        Check(l3.Ep == "第2集" && l3.Speaker == "系统音" && l3.Tag == "VO" && l3.Zh == "人类文明全面沦陷……" && l3.En == "", "Chinese-only 系统音VO");

        var l4 = doc.Lines[4];
        Check(l4.Ep == "第2集" && l4.Speaker == "苏摩" && l4.Tag == "OS" && l4.Zh == "聊天频道说……", "Chinese-only 苏摩（站在原地，眉头紧皱OS）");

        var l5 = doc.Lines[5];
        Check(l5.Ep == "第2集" && l5.Speaker == "苏摩" && l5.Tag == "OS" && l5.Zh == "扔火把转移视线？", "Chinese-only 苏摩OS（冰冷）");

        var l6 = doc.Lines[6];
        Check(l6.Ep == "第2集" && l6.Speaker == "系统机械音" && l6.Tag == "VO" && l6.Zh == "叮！", "Chinese-only VO（系统机械音）");

        var l7 = doc.Lines[7];
        Check(l7.Speaker == "沈照" && l7.Tag == "VO", "lowercase 【vo】");

        var l8 = doc.Lines[8];
        Check(l8.Speaker == "陆寒" && l8.Tag == "OS", "attached lowercase os");

        var l9 = doc.Lines[9];
        Check(l9.Speaker == "卡米拉" && l9.Tag == "OS" && l9.En == "What is going on?!", "translated speaker pairing");

        var l10 = doc.Lines[10];
        Check(l10.Speaker == "脱衣舞男" && l10.Zh == "爱！" && l10.En == "We love you!", "group speaker bilingual pairing");

        var l11 = doc.Lines[11];
        Check(l11.Ep == "第12集" && l11.Speaker == "周兰" && l11.Tag == "开口" && l11.Zh == "今天是你28岁生日。", "split-line speaker");

        var l12 = doc.Lines[12];
        Check(l12.Ep == "第12集" && l12.Speaker == "陈玄" && l12.Tag == "OS" && l12.Zh == "这具身体虚弱到了极点。", "split-line speaker with OS");

        var l13 = doc.Lines[13];
        Check(l13.Ep == "第12集" && l13.Speaker == "周兰" && l13.Tag == "开口" && l13.Zh == "小玄。", "split-line speaker across bracketed direction");

        var l14 = doc.Lines[14];
        Check(l14.Ep == "第12集" && l14.Speaker == "Perla" && l14.Zh == "Wait!" || (l14.Ep == "第12集" && l14.En == "Wait!"), "short English line");

        // Test real .docx extraction with paragraphs, soft line breaks <w:br/>, tables <w:tbl>, and deleted <w:del>
        string docxPath = Path.Combine(workDir, "sample-script.docx");
        string xml = "<?xml version=\"1.0\" encoding=\"UTF-8\"?>" +
            "<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\">" +
            "<w:body>" +
            "<w:p><w:r><w:t>" + EscXml("第1集") + "</w:t></w:r></w:p>" +
            "<w:p><w:r><w:t>场：1-1</w:t><w:br/><w:t>景：</w:t></w:r><w:r><w:t>木屋 夜 内</w:t></w:r></w:p>" +
            "<w:p><w:r><w:t>" + EscXml("Perla（OS）：我叫Perla……") + "</w:t><w:br/><w:t>" + EscXml("Perla （OS）: I'm Perla...") + "</w:t></w:r>" +
            "<w:del><w:r><w:t>DELETED TEXT</w:t></w:r></w:del></w:p>" +
            "<w:tbl><w:tr><w:tc><w:p><w:r><w:t>" + EscXml("Javier：（电话音）老大，怎么半天联系不上你？") + "</w:t></w:r></w:p></w:tc></w:tr>" +
            "<w:tr><w:tc><w:p><w:r><w:t>" + EscXml("Javier: （电话音） Boss, why...") + "</w:t></w:r></w:p></w:tc></w:tr></w:tbl>" +
            "</w:body></w:document>";
        WriteDocx(docxPath, xml);
        var docxParsed = ScriptParser.ParseFile(docxPath);
        Check(docxParsed.Lines.Count == 2, "real .docx parses soft breaks & tables and ignores <w:del>: got " + docxParsed.Lines.Count);
        Check(docxParsed.Lines[0].Speaker == "Perla" && docxParsed.Lines[0].Tag == "OS" && docxParsed.Lines[0].En == "I'm Perla...", "docx soft-break bilingual");
        Check(docxParsed.Lines[1].Speaker == "Javier" && docxParsed.Lines[1].Tag == "电话音" && docxParsed.Lines[1].En == "Boss, why...", "docx table bilingual");

        // Test fuzzy matching & language routing
        var enMatch = ScriptFuzzyMatcher.Match("Boss, why couldnt I reach you?", doc.Lines, "第1集");
        Check(enMatch.Mode == ScriptMatchMode.EnglishWithZh && enMatch.Line == l1 && enMatch.Score >= 85.0, "English OCR routes to en_clean & returns zh translation: " + enMatch.Score);

        var zhMatch = ScriptFuzzyMatcher.Match("停！我全都不要了", doc.Lines, "第1集");
        Check(zhMatch.Mode == ScriptMatchMode.ChineseOnly && zhMatch.Line == l2 && zhMatch.Score >= 90.0, "Chinese OCR matches action-stripped zh_clean: " + zhMatch.Score);

        var mixedMatch = ScriptFuzzyMatcher.Match("我叫Perla", doc.Lines, "第1集");
        Check(mixedMatch.Mode == ScriptMatchMode.ChineseOnly && mixedMatch.Line == l0, "Mixed Hanzi+Latin OCR routes to zh_clean");

        var epFiltered = ScriptFuzzyMatcher.Match("人类文明全面沦陷", doc.Lines, "第1集");
        Check(epFiltered.Mode == ScriptMatchMode.None, "episode filter blocks cross-episode false match");

        var ep2Matched = ScriptFuzzyMatcher.Match("人类文明全面沦陷", doc.Lines, "第2集");
        Check(ep2Matched.Mode == ScriptMatchMode.ChineseOnly && ep2Matched.Line == l3, "episode filter matches inside selected episode");

        // Test clause-split subtitles, whole-word containment, and sequential line continuity
        var splitLines = new[] {
            new ScriptLine { Ep = "第36集", LineIndex = 578, Speaker = "伊娃", Tag = "开口", Zh = "别再想骗我——！！", En = "You won't fool me again!", ZhClean = "别再想骗我——！！", EnClean = "You won't fool me again!" },
            new ScriptLine { Ep = "第36集", LineIndex = 579, Speaker = "迭戈", Tag = "开口", Zh = "是我！迭戈！你在里面看到什么了？！", En = "It's me! Diego! What did you see in there?", ZhClean = "是我！迭戈！你在里面看到什么了？！", EnClean = "It's me! Diego! What did you see in there?" },
            new ScriptLine { Ep = "第36集", LineIndex = 580, Speaker = "伊娃", Tag = "开口", Zh = "你......真的是迭戈？", En = "Diego? Is it really you?", ZhClean = "你......真的是迭戈？", EnClean = "Diego? Is it really you?" },
            new ScriptLine { Ep = "第36集", LineIndex = 581, Speaker = "迭戈", Tag = "开口", Zh = "我是啊！你到底看到什么了？", En = "Yeah, it's me. What did you see in there?", ZhClean = "我是啊！你到底看到什么了？", EnClean = "Yeah, it's me. What did you see in there?" }
        };
        Check(ScriptFuzzyMatcher.ScoreSimilarity("its me", "its meaningless", false) < 70.0, "whole-word guard prevents substring inside unrelated English word");
        var splitSeq1 = ScriptFuzzyMatcher.Match("It's me!", splitLines, "第36集", -1);
        var splitSeq2 = ScriptFuzzyMatcher.Match("Diego!", splitLines, "第36集", splitSeq1.Line.LineIndex);
        var splitSeq3 = ScriptFuzzyMatcher.Match("What did you see in there?", splitLines, "第36集", splitSeq2.Line.LineIndex);
        var splitSeq4 = ScriptFuzzyMatcher.Match("Diego? Is it really you?", splitLines, "第36集", splitSeq3.Line.LineIndex);
        var splitSeq5 = ScriptFuzzyMatcher.Match("Yeah, it's me.", splitLines, "第36集", splitSeq4.Line.LineIndex);
        var splitSeq6 = ScriptFuzzyMatcher.Match("What did you see in there?", splitLines, "第36集", splitSeq5.Line.LineIndex);
        Check(splitSeq1.Line.LineIndex == 579 && splitSeq2.Line.LineIndex == 579 && splitSeq3.Line.LineIndex == 579, "split subtitles on one multi-clause line stay anchored on line 579 (Diego)");
        Check(splitSeq4.Line.LineIndex == 580 && splitSeq4.Line.Speaker == "伊娃", "next dialogue line advances cleanly to line 580 (Eva)");
        Check(splitSeq5.Line.LineIndex == 581 && splitSeq6.Line.LineIndex == 581, "following line stays anchored on line 581 instead of jumping back to 579");

        // Test 2-3 letter standalone clauses ("Fly.", "No.", "Go!") & anti-false-positive on unrelated clauses
        var flyLines = new[] {
            new ScriptLine { Ep = "第35集", LineIndex = 400, Speaker = "瓦洛恩", Tag = "VO", Zh = "刚学会走，就想着飞。", En = "You just learned to walk and you already want to fly.", ZhClean = "刚学会走，就想着飞。", EnClean = "You just learned to walk and you already want to fly." },
            new ScriptLine { Ep = "第59集", LineIndex = 921, Speaker = "卡门", Tag = "开口", Zh = "（轻声）迭戈啊……飞吧。飞吧。", En = "Go on, Diego. Fly.", ZhClean = "迭戈啊……飞吧。飞吧。", EnClean = "Go on, Diego. Fly." },
            new ScriptLine { Ep = "第59集", LineIndex = 922, Speaker = "卡门", Tag = "开口", Zh = "走吧，别回头。", En = "No. Don't look back.", ZhClean = "走吧，别回头。", EnClean = "No. Don't look back." }
        };
        Check(ScriptFuzzyMatcher.Match("Fly.", flyLines, "第35集").Mode == ScriptMatchMode.None, "3-letter 'Fly.' does not falsely match longer sentence in Ep35");
        var flyCold = ScriptFuzzyMatcher.Match("Fly.", flyLines, "第59集");
        Check(flyCold.Line != null && flyCold.Line.LineIndex == 921 && flyCold.Line.Speaker == "卡门", "3-letter standalone clause 'Fly.' matches 'Go on, Diego. Fly.'");
        var flySeq1 = ScriptFuzzyMatcher.Match("Go on, Diego.", flyLines, "第59集", -1);
        var flySeq2 = ScriptFuzzyMatcher.Match("Fly.", flyLines, "第59集", flySeq1.Line.LineIndex);
        Check(flySeq1.Line.LineIndex == 921 && flySeq2.Line.LineIndex == 921, "sequential playback 'Go on, Diego.' -> 'Fly.' stays anchored on line 921");
        var noCold = ScriptFuzzyMatcher.Match("No.", flyLines, "第59集");
        Check(noCold.Line != null && noCold.Line.LineIndex == 922, "2-letter standalone clause 'No.' matches cleanly");

        var realtor = new ScriptLine { Ep = "第29集", En = "I heard you’re a real estate agent. I happen to be looking to buy a place, so I wanted to ask you about it." };
        foreach (string prefix29 in new[] { "theard", "Iheard", "lheard", "1heard" }) {
            var proof29 = new ScriptProof(realtor, false);
            proof29.Update("I heard you're a real estate agent.");
            proof29.Update("I happen to be looking to buy a place, so I wanted to ask you about it.");
            string read29 = prefix29 + " you're a real estate agent.";
            var located29 = ScriptFuzzyMatcher.Match(read29, new[] { realtor }, realtor.Ep);
            Check(located29.Line == realtor, "locate joined prefix " + prefix29);
            proof29.Update(read29);
            Check(!proof29.NeedsReview && proof29.Percent == 100, "joined prefix on replay " + proof29.Detail);
            var cold29 = new ScriptProof(realtor, false);
            cold29.Update(read29);
            Check(cold29.Label == "分段 7/24" && !cold29.Different, "first pass " + cold29.Label);
        }
        foreach (string wrong in new[] { "I hear you're a real estate agent.", "I heard you're a fake estate agent.",
            "theard you're the real estate agent.", "I theard you're a real estate agent." }) {
            var wrongProof = new ScriptProof(realtor, false);
            wrongProof.Update(wrong);
            Check(wrongProof.Different, "real word difference retained: " + wrong);
        }
        const string outfits = "Two outfits a season is enough?";
        const string ending46 = "People will think I'm abusing you!";
        var line46 = new ScriptLine { Ep = "第46集", En = "(exclaiming) Enough?! " + outfits + " " + ending46 };
        line46.EnClean = ScriptParser.CleanForMatch(line46.En);
        var proof46 = new ScriptProof(line46, false);
        proof46.Update(outfits);
        proof46.Update(ending46);
        Check(proof46.MissingText == "Enough?!", "do not count a sentence ending as a separate caption");
        proof46.Update("Enough?");
        Check(!proof46.NeedsReview && proof46.Percent == 100, "episode 46 replay: " + proof46.Label + " " + proof46.Detail);
        var forward46 = new ScriptProof(line46, false);
        forward46.Update("Enough?");
        Check(forward46.MissingText == outfits + " " + ending46, "standalone clause takes priority over sentence suffix");
        forward46.Update("ENOUGH?!");
        Check(forward46.Label == "分段 1/13", "punctuation changes do not count the same caption twice");
        forward46.Update(outfits);
        forward46.Update(ending46);
        Check(!forward46.NeedsReview, "episode 46 forward playback");
        var lastClause = new ScriptProof(new ScriptLine { En = "Is that enough? Enough?!" }, false);
        lastClause.Update("Enough?");
        Check(lastClause.MissingText == "Is that enough?", "independent sentence can also occur last");
        const string victorTail = "He said you’d crossed him and told us to teach you a lesson. He wanted us to... knock your teeth out and bring them back so he could string them into a necklace.";
        var victor = new ScriptLine { Ep = "第27集", En = "It was Victor! It was Victor. " + victorTail };
        var repeatProof = new ScriptProof(victor, false);
        var repeatGate = new ScriptOcrMonitor.SubtitleDebounce();
        foreach (var fragment in new[] { "It was Victor!", "It was Victor.", victorTail }) {
            Check(repeatGate.ShouldEmit(fragment), "different subtitle punctuation reaches proof");
            var hit = ScriptFuzzyMatcher.Match(fragment, new[] { victor }, victor.Ep);
            Check(hit.Line == victor, "repeated sentence locates script line");
            repeatProof.Update(fragment);
        }
        Check(!repeatProof.NeedsReview && repeatProof.Percent == 100 && repeatProof.MissingText == "",
            "both Victor clauses counted: " + repeatProof.Label + " " + repeatProof.Detail);
        var reverseVictor = new ScriptProof(victor, false);
        reverseVictor.Update("It was Victor.");
        reverseVictor.Update(victorTail);
        Check(reverseVictor.MissingText == "It was Victor!", "period alone leaves exclamation pending");
        reverseVictor.Update("IT WAS VICTOR.");
        Check(reverseVictor.MissingText == "It was Victor!", "replay does not consume missing clause");
        reverseVictor.Update("It was Victor！");
        Check(!reverseVictor.NeedsReview, "reverse order and full-width punctuation");
        var zhRepeat = new ScriptProof(new ScriptLine { Zh = "是维克多！是维克多。" }, true);
        zhRepeat.Update("是维克多！");
        zhRepeat.Update("是维克多。");
        Check(!zhRepeat.NeedsReview, "repeated Chinese sentence");
        var flat = new byte[760 * 120 * 4];
        var mark = new byte[flat.Length];
        for (int i = 0; i < 10; i++) for (int c = 0; c < 3; c++) mark[(i * 760 + 300) * 4 + c] = 255;
        Check(ScriptOcrMonitor.ComputeFrameDiff(flat, mark).HasChanged, "punctuation-only high contrast change reaches OCR");

        // Test pixel debounce
        using (var bmpA = new Bitmap(64, 32, PixelFormat.Format32bppArgb))
        using (var bmpB = new Bitmap(64, 32, PixelFormat.Format32bppArgb)) {
            using (var g = Graphics.FromImage(bmpA)) g.Clear(Color.Black);
            using (var g = Graphics.FromImage(bmpB)) g.Clear(Color.Black);
            byte[] pixA = ScriptOcrMonitor.ExtractBgraBytes(bmpA);
            byte[] pixB = ScriptOcrMonitor.ExtractBgraBytes(bmpB);
            Check(!ScriptOcrMonitor.ComputeFrameDiff(pixA, pixB).HasChanged, "identical frames skipped by debounce");
            using (var g = Graphics.FromImage(bmpB)) using (var br = new SolidBrush(Color.White)) g.DrawString("Hello", SystemFonts.DefaultFont, br, 4, 4);
            byte[] pixC = ScriptOcrMonitor.ExtractBgraBytes(bmpB, pixB);
            Check(Object.ReferenceEquals(pixB, pixC), "frame sampling reuses correctly sized buffers");
            Check(ScriptOcrMonitor.ComputeFrameDiff(pixA, pixC).HasChanged, "subtitle text change triggers OCR");
        }

        var debounce = new ScriptOcrMonitor.SubtitleDebounce();
        Check(debounce.ShouldEmit("") && !debounce.ShouldEmit(" "), "initial blank emits waiting once");
        Check(debounce.ShouldEmit("Go on") && !debounce.ShouldEmit("GO ON"), "unchanged normalized OCR result is suppressed");
        Check(!debounce.ShouldEmit("") && debounce.PendingEmpty, "first blank forces a confirmation on a stationary frame");
        Check(!debounce.ShouldEmit("Go on") && !debounce.PendingEmpty, "a single blank does not clear the active line");
        Check(!debounce.ShouldEmit("") && debounce.ShouldEmit("") && !debounce.PendingEmpty && !debounce.ShouldEmit(""), "confirmed blank clears the previous line only once");
        using (var monitor = new ScriptOcrMonitor(null)) {
            var queued = new ScriptOcrStatus();
            Check(monitor.IsCurrent(queued), "monitor accepts a current result");
            monitor.SetAnchorLine(12);
            Check(!monitor.IsCurrent(queued), "manual anchor invalidates pending OCR");
            monitor.Configure(Rectangle.Empty, flyLines, "第59集", 6, false);
            var current = new ScriptOcrStatus { Generation = 2 };
            monitor.Configure(Rectangle.Empty, flyLines, "第59集", 6, false);
            Check(monitor.IsCurrent(current), "identical configuration keeps pending OCR valid");
            monitor.Configure(Rectangle.Empty, flyLines, "第59集", 6, true);
            Check(!monitor.IsCurrent(current), "pausing invalidates queued OCR");
        }

        // Test DPI / Monitor region clamping & normalization
        var monitors = new List<WindowMonitor> {
            new WindowMonitor { Bounds = new Rectangle(0, 0, 1920, 1080), Dpi = 96, Primary = true },
            new WindowMonitor { Bounds = new Rectangle(1920, 0, 2560, 1440), Dpi = 144, Primary = false }
        };
        var picked = ScreenRegionPicker.NormalizePhysical(new Point(2500, 1200), new Point(3400, 1340), monitors[1].Bounds);
        Check(picked == new Rectangle(2500, 1200, 900, 140) && ScreenRegionPicker.IsValidRegion(picked, monitors), "150% secondary monitor physical coordinate normalization");
        Check(ScreenRegionPicker.ClampToMonitors(new Rectangle(6000, 6000, 200, 80), monitors).IsEmpty, "off-monitor saved region safely invalidated");

        // Test Word joining
        var words = new[] {
            new OcrWord { text = "why?", x = 140, y = 40, width = 40, height = 20, score = 0.9 },
            new OcrWord { text = "Boss,", x = 60, y = 40, width = 60, height = 20, score = 0.95 },
            new OcrWord { text = "second line", x = 60, y = 75, width = 100, height = 20, score = 0.92 }
        };
        Check(ScriptOcrMonitor.JoinOcrWords(words,"\n")=="Boss, why?\nsecond line","OCR layout preserves visual rows");
        Check(ScriptOcrMonitor.JoinOcrWords(words) == "Boss, why? second line", "OCR word ordering & line joining");

        // Test multi-monitor ScreenRegionPicker mask creation & physical bounds
        var liveMonitors = WindowNative.Monitors();
        if (liveMonitors.Count > 0) {
            using (var session = ScreenRegionPicker.CreateSessionForTest(liveMonitors, Palette.Find("浅樱粉").Accent)) {
                session.ShowAllNonModal();
                Application.DoEvents();
                Check(session.FormsForTest.Count == liveMonitors.Count, "picker creates one mask form per monitor (" + liveMonitors.Count + ")");
                for (int mi = 0; mi < liveMonitors.Count; mi++) {
                    var f = session.FormsForTest[mi];
                    var expected = liveMonitors[mi].Bounds;
                    var actual = ScreenRegionPicker.PickerSession.PhysicalBoundsOf(f);
                    bool enabled = ScreenRegionPicker.IsWindowEnabled(f.Handle);
                    Console.WriteLine("MONITOR[{0}] {1}: expected={2} actual={3} dpi={4} enabled={5}", mi, liveMonitors[mi].Device, expected, actual, liveMonitors[mi].Dpi, enabled);
                    Check(enabled, "monitor mask window must remain enabled for mouse input: " + liveMonitors[mi].Device);
                    Check(Math.Abs(actual.X - expected.X) <= 2 && Math.Abs(actual.Y - expected.Y) <= 2 &&
                          Math.Abs(actual.Width - expected.Width) <= 2 && Math.Abs(actual.Height - expected.Height) <= 2,
                          "monitor mask bounds match physical monitor bounds: " + liveMonitors[mi].Device);
                }
            }
        }

        // Test synthetic ScriptAutoMatcher title normalization & ranking
        Check(ScriptAutoMatcher.NormalizeTitle("判我零级，我即是创世神_精剪_v2") == "判我零级我即是创世神", "auto-matcher strips project editing suffixes");
        string suiteRoot = Path.Combine(workDir, "auto-match-suite");
        if (Directory.Exists(suiteRoot)) Directory.Delete(suiteRoot, true);
        string pDir = Path.Combine(suiteRoot, "判我零级，我即是创世神");
        string pDiscardDir = Path.Combine(pDir, "废弃");
        string mDir = Path.Combine(suiteRoot, "山海经之万物归藏");
        Directory.CreateDirectory(pDiscardDir);
        Directory.CreateDirectory(mDir);
        string validBodyXml = "<?xml version=\"1.0\" encoding=\"UTF-8\"?><w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body>" +
            "<w:p><w:r><w:t>第1集</w:t></w:r></w:p>" +
            "<w:p><w:r><w:t>苏摩（OS）：第一句台词测试。</w:t></w:r></w:p>" +
            "<w:p><w:r><w:t>苏摩：第二句台词测试。</w:t></w:r></w:p>" +
            "<w:p><w:r><w:t>林清：第三句台词测试。</w:t></w:r></w:p>" +
            "<w:p><w:r><w:t>苏摩：第四句台词测试。</w:t></w:r></w:p>" +
            "<w:p><w:r><w:t>林清：第五句台词测试。</w:t></w:r></w:p>" +
            "</w:body></w:document>";
        WriteDocx(Path.Combine(pDiscardDir, "判我零级（废弃）.docx"), validBodyXml);
        WriteDocx(Path.Combine(pDir, "判我零级，我即是创世神顺场表.docx"), validBodyXml);
        string preferredDocx = WriteDocx(Path.Combine(pDir, "（全本）已本地化 判我零级，我即是创世神.docx"), validBodyXml);
        string mountainDocx = WriteDocx(Path.Combine(mDir, "山海经之万物归藏.docx"), validBodyXml);
        var autoRes1 = ScriptAutoMatcher.FindAndParseBest("判我零级，我即是创世神_精剪", new[] { suiteRoot });
        Check(autoRes1 != null && String.Equals(autoRes1.FilePath, Path.GetFullPath(preferredDocx), StringComparison.OrdinalIgnoreCase), "auto-matcher chooses full localized script over discard/schedule files");
        var autoRes2 = ScriptAutoMatcher.FindAndParseBest("山海经之万物归藏", new[] { suiteRoot });
        Check(ScriptAutoMatcher.FindAndParseBest("山海经之万物归藏", new[] { suiteRoot }, () => true) == null, "obsolete project search stops before parsing candidates");
        Check(autoRes2 != null && String.Equals(autoRes2.FilePath, Path.GetFullPath(mountainDocx), StringComparison.OrdinalIgnoreCase), "auto-matcher finds exact project script folder");

        // Test timeline name -> episode extraction & auto-episode HUD switching
        int tlNum;
        string tlLabel;
        Check(ScriptParser.TryExtractEpisodeFromTimelineName("35", out tlNum, out tlLabel) && tlNum == 35 && tlLabel == "第35集", "timeline '35' -> 第35集");
        Check(ScriptParser.TryExtractEpisodeFromTimelineName("35_竖屏对齐", out tlNum, out tlLabel) && tlLabel == "第35集", "timeline '35_竖屏对齐' -> 第35集");
        Check(ScriptParser.TryExtractEpisodeFromTimelineName("36备份", out tlNum, out tlLabel) && tlLabel == "第36集", "timeline '36备份' -> 第36集");
        Check(ScriptParser.TryExtractEpisodeFromTimelineName("0001", out tlNum, out tlLabel) && tlLabel == "第1集", "timeline '0001' -> 第1集");
        Check(ScriptParser.TryExtractEpisodeFromTimelineName("EP08_精剪", out tlNum, out tlLabel) && tlLabel == "第8集", "timeline 'EP08_精剪' -> 第8集");
        Check(ScriptParser.TryExtractEpisodeFromTimelineName("第三十二集", out tlNum, out tlLabel) && tlNum == 32 && tlLabel == "第32集", "timeline '第三十二集' -> 第32集");
        Check(ScriptParser.TryExtractEpisodeFromTimelineName("判我零级_05", out tlNum, out tlLabel) && tlNum == 5 && tlLabel == "第5集", "timeline '判我零级_05' -> 第5集");
        Check(!ScriptParser.TryExtractEpisodeFromTimelineName("0000", out tlNum, out tlLabel), "timeline '0000' ignored");
        Check(!ScriptParser.TryExtractEpisodeFromTimelineName("Timeline 1", out tlNum, out tlLabel), "default Resolve 'Timeline 1' ignored");
        Check(!ScriptParser.TryExtractEpisodeFromTimelineName("模版_v2", out tlNum, out tlLabel), "version suffix '_v2' ignored");
        Check(!ScriptParser.TryExtractEpisodeFromTimelineName("4K_片头", out tlNum, out tlLabel), "resolution prefix '4K' ignored");

        // Test Settings persistence & Floating UI across 5 themes
        Settings.Folder = Path.Combine(workDir, "settings");
        Settings.FilePath = Path.Combine(Settings.Folder, "设置.json");
        var prefs = new Settings { ScriptSearchDirs = suiteRoot };
        string mockTimeline = "2_竖屏对齐";
        using (var hud = new ScriptOverlayForm(prefs, Palette.Find("浅樱粉"), SystemIcons.Application, false, null, null, null, null, null, () => mockTimeline, offlineLayout:true)) {
            hud.LoadParsedDocument(doc, null, true, false);
            hud.ShowOverlay();
            Application.DoEvents();
            Check(prefs.ScriptOverlayEpisode == "第2集", "HUD initially selects 第2集 from active timeline '2_竖屏对齐'");
            Check(hud.SyncEpisodeFromTimeline("第1集_定稿", true) && prefs.ScriptOverlayEpisode == "第1集", "HUD switches episode when Resolve timeline changes to 第1集");
            Check(hud.SyncEpisodeFromTimeline("12精剪") && prefs.ScriptOverlayEpisode == "第12集", "HUD switches episode to 第12集 for timeline '12精剪'");
            Check(hud.SyncEpisodeFromTimeline("0000") == false && prefs.ScriptOverlayEpisode == "第12集", "non-episode timeline '0000' keeps current episode");
            Check(hud.SyncEpisodeFromTimeline("35") == false && prefs.ScriptOverlayEpisode == "第12集", "unknown episode number not in script keeps current episode");
            Check(hud.SyncEpisodeFromTimeline("0002_备份") && prefs.ScriptOverlayEpisode == "第2集", "HUD switches episode to 第2集 for timeline '0002_备份'");
            hud.LoadScriptFile(docxPath, "第1集", true);
            Application.DoEvents();
            Check(hud.HitTestResizeBorder(new Point(2, hud.Height / 2)) == 10, "HUD left border hit test");
            Check(hud.HitTestResizeBorder(new Point(hud.Width - 2, hud.Height / 2)) == 11, "HUD right border hit test");
            Check(hud.HitTestResizeBorder(new Point(hud.Width / 2, 2)) == 12, "HUD top border hit test");
            Check(hud.HitTestResizeBorder(new Point(hud.Width - 3, hud.Height - 3)) == 17, "HUD bottom-right corner hit test");
            Check(hud.HitTestResizeBorder(new Point(hud.Width / 2, hud.Height / 2)) == 0, "HUD center does not trigger resize");

            hud.Width = 720;
            hud.SetFontSizeMode(2);
            Application.DoEvents();
            Check(hud.Width == 720, "HUD accepts custom width resize");

            hud.ApplyMonitorStatus(new ScriptOcrStatus { State = ScriptWatchState.Matched, OcrText = "我叫Perla", Match = mixedMatch });
            Application.DoEvents();
            int zhHeight = hud.Height;
            Check(!hud.TranslationVisible && hud.Width == 720, "HUD hides translation on Chinese match while keeping width");
            hud.ApplyMonitorStatus(new ScriptOcrStatus { State = ScriptWatchState.Matched, OcrText = "I'm Perla", Match = enMatch });
            Application.DoEvents();
            int enHeight = hud.Height;
            Check(hud.TranslationVisible && enHeight > zhHeight && hud.Width == 720, "HUD expands for Chinese translation on English match while keeping width");

            hud.SetFontSizeMode(1);
            Application.DoEvents();

            Check(!hud.HideFromCapture && !prefs.ScriptOverlayExcludeCapture, "floating HUD stays visible to screenshot tools by default");

            // Test bilingual display toggle (shows both Zh and En even on Chinese OCR)
            hud.SetBilingualMode(true);
            hud.ApplyMonitorStatus(new ScriptOcrStatus { State = ScriptWatchState.Matched, OcrText = "我叫Perla", Match = mixedMatch });
            Application.DoEvents();
            int bilingualZhHeight = hud.Height;
            Check(hud.BilingualDisplay && hud.TranslationVisible && bilingualZhHeight > zhHeight, "bilingual mode expands to show Zh+En even on Chinese OCR");
            using (var img = new Bitmap(hud.Width, hud.Height)) {
                hud.DrawToBitmap(img, new Rectangle(Point.Empty, hud.Size));
                img.Save(Path.Combine(workDir, "hud-bilingual-zh.png"), ImageFormat.Png);
            }

            // Test focus mode: only Settings + Close visible, narrow width (<=260px), and multi-line auto-wrap
            hud.SetFocusMode(true);
            Application.DoEvents();
            Check(hud.FocusMode && hud.VisibleTopBarControlCountForTest == 2 && hud.MinimumSize.Width <= 240, "focus mode simplifies toolbar and allows narrow subtitle width");
            hud.Width = 250;
            var shortLine = new ScriptLine { Ep = "第1集", Speaker = "Perla", Tag = "开口", Zh = "好的。", En = "Okay." };
            hud.ApplyMonitorStatus(new ScriptOcrStatus {
                State = ScriptWatchState.Matched, OcrText = "Okay.",
                Match = new ScriptMatchResult { Line = shortLine, Score = 100.0, Mode = ScriptMatchMode.EnglishWithZh, OcrText = "Okay." }
            });
            Application.DoEvents();
            int narrowShortHeight = hud.Height;

            var longLine = new ScriptLine {
                Ep = "第1集", Speaker = "Perla", Tag = "OS",
                Zh = "这是一句需要在窄小专注模式下自动换行展示的完整中文台词对照测试内容，不能被截断。",
                En = "This is a long bilingual subtitle line that must wrap cleanly across multiple rows inside narrow focus mode."
            };
            hud.ApplyMonitorStatus(new ScriptOcrStatus {
                State = ScriptWatchState.Matched, OcrText = longLine.En,
                Match = new ScriptMatchResult { Line = longLine, Score = 100.0, Mode = ScriptMatchMode.EnglishWithZh, OcrText = longLine.En }
            });
            Application.DoEvents();
            int narrowLongHeight = hud.Height;
            Check(hud.Width == 250 && narrowLongHeight > narrowShortHeight + 40, "narrow focus HUD auto-wraps long bilingual subtitle lines (" + narrowShortHeight + " -> " + narrowLongHeight + ")");
            using (var img = new Bitmap(hud.Width, hud.Height)) {
                hud.DrawToBitmap(img, new Rectangle(Point.Empty, hud.Size));
                img.Save(Path.Combine(workDir, "hud-focus-bilingual.png"), ImageFormat.Png);
            }

            hud.SetFocusMode(false);
            hud.SetBilingualMode(false);
            Application.DoEvents();
            Check(!hud.FocusMode && hud.VisibleTopBarControlCountForTest == 9 && hud.Width == 720 && hud.MinimumSize.Width > 240, "exiting focus mode restores full toolbar and previous custom width");

            // Test independent full-episode preview window: visited marks, skipped-line gap detection, filter & persistence
            hud.LoadParsedDocument(doc, "第2集", false, false);
            hud.TogglePreviewWindow();
            Application.DoEvents();
            var pv = hud.PreviewWindow;
            Check(pv.Visible && pv.SelectedEpisodeForTest == "第2集" && pv.FilteredCountForTest >= 4, "preview window opens and lists full episode lines");
            var ep2Lines = doc.Lines.Where(l => l.Ep == "第2集").ToList();
            foreach(int n in new[]{0,2}) {
                var live=ScriptTextInput.Match(ep2Lines[n].Zh,ep2Lines,n,true);
                hud.ApplyMonitorStatus(live);
            }
            Check(hud.TranslationVisible && pv.GapCountForTest==0,"native seek shows Chinese without inferring missing dialogue");
            hud.ApplyMonitorStatus(ScriptTextInput.Match("",ep2Lines,-1,true));
            Check(!hud.TranslationVisible && pv.ActiveLineIndexForTest==-1,"native gap clears both windows");
            pv.ClearVisitedMarks();
            hud.ApplyMonitorStatus(new ScriptOcrStatus { State = ScriptWatchState.Matched, OcrText = ep2Lines[0].Zh, Match = new ScriptMatchResult { Line = ep2Lines[0], Score = 100.0, Mode = ScriptMatchMode.ChineseOnly } });
            hud.ApplyMonitorStatus(new ScriptOcrStatus { State = ScriptWatchState.Matched, OcrText = ep2Lines[2].Zh, Match = new ScriptMatchResult { Line = ep2Lines[2], Score = 100.0, Mode = ScriptMatchMode.ChineseOnly } });
            Application.DoEvents();
            Check(pv.VisitedCountForTest == 2 && pv.GapCountForTest == 1 && pv.ActiveLineIndexForTest == ep2Lines[2].LineIndex, "preview marks skipped middle line as gap (疑漏)");
            using (var pvImg = new Bitmap(pv.Width, pv.Height)) {
                pv.DrawToBitmap(pvImg, new Rectangle(Point.Empty, pv.Size));
                pvImg.Save(Path.Combine(workDir, "hud-episode-preview.png"), ImageFormat.Png);
            }
            pv.SetOnlyUnmatched(true);
            Application.DoEvents();
            Check(pv.FilteredCountForTest < ep2Lines.Count && pv.FilteredCountForTest >= 2, "unmatched/gap filter hides already-matched prior lines while keeping active/gaps");
            pv.SetOnlyUnmatched(false);
            pv.SyncEpisode("第1集");
            Check(pv.VisitedCountForTest == 0 && pv.GapCountForTest == 0, "an unvisited episode does not inherit another episode's counts");
            var firstLine = doc.Lines.First(line => line.Ep == "第1集");
            pv.ApplyMonitorStatus(new ScriptOcrStatus { State = ScriptWatchState.Matched, Match = new ScriptMatchResult { Line = firstLine } });
            pv.SyncEpisode("全部集数");
            Check(pv.VisitedCountForTest == 3 && pv.GapCountForTest == 1, "all-episode counts do not create gaps across episode boundaries");
            pv.SyncEpisode("第1集");
            pv.ClearVisitedMarks();
            pv.SyncEpisode("第2集");
            Check(pv.VisitedCountForTest == 2 && pv.GapCountForTest == 1, "clearing one episode preserves other episode marks");
            hud.TogglePreviewWindow();
            pv.ApplyMonitorStatus(new ScriptOcrStatus { State = ScriptWatchState.Matched, Match = new ScriptMatchResult { Line = ep2Lines[1] } });
            hud.TogglePreviewWindow();
            Check(pv.VisitedCountForTest == 3 && pv.GapCountForTest == 0, "hidden preview catches up when reopened");
            pv.ClearVisitedMarks();
            Check(pv.VisitedCountForTest == 0 && pv.GapCountForTest == 0, "clear visited marks resets gap tracking cleanly");
            const string prefix = "Why does it feel like Alex has been acting";
            const string suffix = "differently toward me lately?";
            var sample = new ScriptDocument();
            sample.Episodes.Add("第27集");
            var alex = new ScriptLine { Ep = "第27集", Speaker = "卡米拉", Tag = "OS",
                Zh = "为什么总感觉，艾利克斯最近对我的态度，发生着微妙的变化。", En = prefix + " " + suffix };
            sample.Lines.Add(alex);
            sample.Lines.Add(new ScriptLine { Ep = alex.Ep, LineIndex = 1, En = "Where are you going?", Zh = "你去哪儿？" });
            hud.LoadParsedDocument(sample, alex.Ep, false, false);
            Func<string, ScriptOcrStatus> feed = text => {
                var hit = ScriptFuzzyMatcher.Match(text, sample.Lines, alex.Ep, pv.ActiveLineIndexForTest);
                Check(hit.Line != null, "located " + text);
                var status = new ScriptOcrStatus { State = ScriptWatchState.Matched, OcrText = text, Match = hit };
                hud.ApplyMonitorStatus(status);
                return status;
            };
            var first = feed(prefix).Proof;
            Check(first.Partial && !first.Different && first.Detail.Contains("9/13") && pv.ReviewCount == 1, "prefix is pending");
            feed(prefix);
            Check(first.Partial && pv.VisitedCountForTest == 0, "duplicate frame does not finish a line");
            feed(suffix);
            Check(!first.NeedsReview && first.Percent == 100 && pv.VisitedCountForTest == 1, "split subtitle completes");
            pv.ClearVisitedMarks();
            var reverse = feed(suffix).Proof;
            Check(reverse.Partial && reverse.Detail.Contains("4/13"), "suffix alone stays pending");
            feed(prefix.Replace("Alex", "Alice"));
            Check(reverse.Different && !reverse.Partial && reverse.Percent == 92 && reverse.Detail.Contains("alice"), "single wrong word in reverse order");
            feed(suffix);
            feed(sample.Lines[1].En);
            pv.SetOnlyUnmatched(true);
            Check(pv.ReviewCount == 1 && pv.FilteredCountForTest == 2 && pv.VisitedCountForTest == 1, "retain prior mismatch under filter");
            pv.Size = pv.MinimumSize;
            Application.DoEvents();
            foreach (var palette in Palette.All) {
                pv.Style(palette);
                pv.Refresh();
                Application.DoEvents();
                using (var shot = new Bitmap(pv.Width, pv.Height)) {
                    pv.DrawToBitmap(shot, new Rectangle(Point.Empty, pv.Size));
                    shot.Save(Path.Combine(workDir, "proof-" + palette.Name + ".png"), ImageFormat.Png);
                    if (Environment.GetEnvironmentVariable("XIAOLU_PROOF_WINDOW_TEST") == "1") {
                        pv.Activate();
                        pv.Refresh();
                        Application.DoEvents();
                        System.Threading.Thread.Sleep(130);
                        using (var g = Graphics.FromImage(shot)) g.CopyFromScreen(pv.Location, Point.Empty, pv.Size);
                        shot.Save(Path.Combine(workDir, "proof-live-" + palette.Name + ".png"), ImageFormat.Png);
                    }
                }
            }
            feed(prefix);
            Check(pv.ReviewCount == 0 && pv.VisitedCountForTest == 2, "corrected fragment clears mismatch");
            feed(alex.En.Replace("has ", ""));
            Check(reverse.Detail.Contains("疑漏「has」"), "missing word");
            feed(alex.En.Replace("been", "really been"));
            Check(reverse.Detail.Contains("多出「really」"), "extra word");
            feed(alex.En.ToUpperInvariant().Replace("?", "!"));
            Check(!reverse.NeedsReview, "ignore punctuation and case");
            pv.ClearVisitedMarks();
            alex.En = "Take down that chick first! She’s in the way!";
            alex.Zh = "（嚣张）先把这个碍事的小妞拿下！";
            alex.Speaker = "打手1";
            var part = feed("Take down that chick first!").Proof;
            Check(part.MissingText == "She’s in the way!" && part.Detail.Contains(part.MissingText), "original case, punctuation and contraction");
            var panel = pv.Controls.Cast<Control>().Single(c => c.GetType().Name == "PreviewListPanel");
            var reader = panel.Controls.OfType<TextBox>().Single();
            string copied = null;
            pv.WriteClipboard = value => copied = value;
            foreach (var palette in Palette.All) {
                pv.Style(palette);
                pv.Refresh();
                Application.DoEvents();
                if (Environment.GetEnvironmentVariable("XIAOLU_PROOF_WINDOW_TEST") == "1") {
                    pv.Activate();
                    System.Threading.Thread.Sleep(100);
                    using (var shot = new Bitmap(pv.Width, pv.Height)) {
                        using (var g = Graphics.FromImage(shot)) g.CopyFromScreen(pv.Location, Point.Empty, pv.Size);
                        shot.Save(Path.Combine(workDir, "copy-live-" + palette.Name + ".png"), ImageFormat.Png);
                    }
                }
            }
            int scale = pv.DeviceDpi;
            for (int y = 35 * scale / 96; y < panel.Height && copied == null; y += 4) {
                MouseAt(panel, 0x200, 60 * scale / 96, y);
                if (panel.Cursor != Cursors.Hand) continue;
                MouseAt(panel, 0x201, 60 * scale / 96, y);
                MouseAt(panel, 0x202, 60 * scale / 96, y);
            }
            Check(copied == part.MissingText, "one click copies missing script text only");
            foreach (string original in new[] { alex.Zh, alex.En }) {
                for (int y = 39 * scale / 96; y < panel.Height; y += 4) {
                    MouseAt(panel, 0x201, 48 * scale / 96, y);
                    if (reader.Visible && reader.Text == original) break;
                    if (reader.Visible) MouseAt(reader, 0x202, 2, 2);
                }
                Check(reader.Visible && reader.ReadOnly && reader.Text == original, "selectable source text");
                MouseAt(reader, 0x200, 80, 5);
                MouseAt(reader, 0x202, 80, 5);
                Check(reader.SelectionLength > 0 && original.Contains(reader.SelectedText), "native drag selects text");
                var args = new KeyEventArgs(Keys.Control | Keys.C);
                typeof(Control).GetMethod("OnKeyDown", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)
                    .Invoke(reader, new object[] { args });
                Check(copied == reader.SelectedText && args.Handled, "Ctrl+C routes selection to clipboard");
                panel.Focus();
            }
            var zhProof = new ScriptProof(new ScriptLine { Zh = "走吧！快点。" }, true);
            zhProof.Update("走吧");
            Check(zhProof.MissingText == "快点。", "Chinese punctuation retained");
            var gapProof = new ScriptProof(new ScriptLine { En = "I really want to go home." }, false);
            gapProof.Update("I want to go home.");
            Check(gapProof.MissingText == "really", "copy internal omission");
            pv.SetOnlyUnmatched(false);
            pv.ClearVisitedMarks();
            Check(pv.ReviewCount == 0 && pv.VisitedCountForTest == 0, "reset proof state");
            var repeated=new ScriptDocument();
            repeated.Episodes.Add(alex.Ep);
            repeated.Lines.Add(new ScriptLine{Ep=alex.Ep,En="Wait! Wait!"});
            hud.LoadParsedDocument(repeated,alex.Ep,false,false);
            foreach(int f in new[]{20,20,10}){
                var hit=ScriptTextInput.Match("Wait!",repeated.Lines,0,true);
                hit.Cue=new SubtitleCue{Id="clip"+f,First=f,Last=f+5,Text="Wait!"};
                hud.ApplyMonitorStatus(hit);
                Check(hit.Proof.Partial==(f==20),"native proof keyed by clip and time");
            }
            pv.ReconcileNativeProofs(alex.Ep,new SubtitleCue[0]);
            Check(pv.VisitedCountForTest==0,"deleted evidence cannot turn into a reviewed line");
            hud.TogglePreviewWindow();
            Check(!pv.Visible, "preview window hides independently cleanly");
            hud.LoadScriptFile(docxPath, "第1集", true);
            Application.DoEvents();

            hud.SetClickThrough(true);
            Application.DoEvents();
            Check(hud.ClickThrough, "click-through enabled");
            hud.SetClickThrough(false);
            Application.DoEvents();
            Check(!hud.ClickThrough, "click-through disabled");

            foreach (var palette in Palette.All) {
                hud.Style(palette);
                Application.DoEvents();
                using (var img = new Bitmap(hud.Width, hud.Height)) {
                    hud.DrawToBitmap(img, new Rectangle(Point.Empty, hud.Size));
                    img.Save(Path.Combine(workDir, "hud-" + palette.Name + ".png"), ImageFormat.Png);
                }
            }
            hud.HideOverlay();
        }
        var reloaded = Settings.Load();
        Check(reloaded.ScriptOverlayFile == Path.GetFullPath(docxPath) && reloaded.ScriptOverlayEpisode == "第1集", "settings persisted script file and episode");
        Check(reloaded.ScriptOverlayFontMode == 1 && reloaded.ScriptSearchDirs == suiteRoot, "settings persisted font mode and search dirs");
        Check(!reloaded.ScriptOverlayBilingualMode && !reloaded.ScriptOverlayFocusMode && reloaded.ScriptOverlayFocusW == 250, "settings persisted focus width and toggles");
        Check(reloaded.ScriptPreviewFollowMatch && reloaded.ScriptPreviewShowEnglish && reloaded.ScriptPreviewTopMost, "settings persisted episode preview defaults");
        TestEpisodeMenuSwitch(workDir);
        TestProjectIsolation(workDir);
    }

    static T Field<T>(object owner, string name) {
        return (T)owner.GetType().GetField(name, System.Reflection.BindingFlags.Instance |
            System.Reflection.BindingFlags.NonPublic).GetValue(owner);
    }

    static void TestEpisodeMenuSwitch(string workDir) {
        Settings.Folder = Path.Combine(workDir, "menu-settings");
        Settings.FilePath = Path.Combine(Settings.Folder, "设置.json");
        var prefs = new Settings();
        var first = ScriptParser.ParseLines(Enumerable.Range(1, 30).SelectMany(i => new[] {
            "第" + i + "集", "林青：第一部开场。"
        }));
        var second = ScriptParser.ParseLines(new[] { "第1集", "夏月：第二部开场。", "第2集", "夏月：第二部结束。" });
        using (var hud = new ScriptOverlayForm(prefs, Palette.Find("浅樱粉"), SystemIcons.Application, false, offlineLayout:true)) {
            hud.LoadParsedDocument(first, "第2集", false);
            hud.ShowOverlay();
            var preview = hud.PreviewWindow;
            preview.ShowPreview(hud.Bounds);
            var picker = Field<ComboBox>(hud, "epCombo");
            var previewPicker = Field<ComboBox>(preview, "epCombo");
            var menu = Field<ContextMenuStrip>(hud, "moreMenu");
            var episodes = Field<ToolStripMenuItem>(hud, "epMenuRoot");
            var rows = Field<ContextMenuStrip>(preview, "rowMenu");
            menu.Show(hud, Point.Empty);
            episodes.ShowDropDown();
            Application.DoEvents();
            var sameName = episodes.DropDownItems[1];
            var removed = episodes.DropDownItems[3];
            Check(menu.Visible && episodes.DropDown.Visible, "HUD episode submenu opened");
            Check(episodes.DropDownItems.Count == picker.Items.Count &&
                episodes.DropDownItems.Cast<ToolStripMenuItem>().Single(i => i.Checked).Text == picker.Text,
                "full episode range remains accessible from the focus menu and shows selection");
            var scripts = menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Text == "剧本与匹配");
            var display = menu.Items.OfType<ToolStripMenuItem>().Single(i => i.Text == "显示设置");
            Check(scripts.DropDownItems.OfType<ToolStripMenuItem>().Any(i => i.Text.Contains("自动切集")) &&
                display.DropDownItems.OfType<ToolStripMenuItem>().Any(i => i.Text == "台词字号"),
                "script matching and display settings are grouped under their respective menus");
            hud.LoadParsedDocument(second, "第2集", false);
            Check(!menu.Visible && !episodes.DropDown.Visible, "replacing script closes both HUD menus");
            sameName.PerformClick();
            removed.PerformClick();
            Check(picker.Text == "第2集" && preview.SelectedEpisodeForTest == "第2集",
                "old episode commands ignore a new script even with reused names and fewer episodes");

            menu.Show(hud, Point.Empty);
            var chooseFirst = episodes.DropDownItems[1];
            picker.Items[1] = "第3集";
            chooseFirst.PerformClick();
            Check(picker.Text == "第2集", "a renamed episode cannot inherit the old command by index");
            picker.Items[1] = "第1集";
            chooseFirst.PerformClick();
            menu.Close();
            Check(picker.Text == "第1集" && preview.SelectedEpisodeForTest == "第1集", "fresh episode command still works");
            menu.Show(hud, Point.Empty);
            Check(Object.ReferenceEquals(chooseFirst, episodes.DropDownItems[1]) &&
                episodes.DropDownItems.Cast<ToolStripMenuItem>().Single(i => i.Checked).Text == "第1集",
                "reopening settings reuses episode commands and refreshes the selected episode");
            menu.Close();
            int invoked = 0;
            preview.AuditEpisode = preview.WriteClipboard = value => invoked++;
            var panel = Field<Control>(preview, "listPanel");
            MouseMessage(panel.Handle, 0x204, new IntPtr(2), new IntPtr((20 << 16) | 24));
            Application.DoEvents();
            var oldRows = rows.Items.OfType<ToolStripMenuItem>().ToArray();
            Check(rows.Visible && oldRows.Length >= 4, "preview entry actions opened");
            hud.LoadParsedDocument(first, "第2集", false);
            Check(!rows.Visible, "script change closes preview entry actions");
            foreach (var item in oldRows) item.PerformClick();
            Check(invoked == 0 && preview.ActiveLineIndexForTest == -1 && preview.VisitedCountForTest == 0 &&
                picker.Text == "第2集", "old preview commands cannot copy, mark, audit or anchor in another script");

            foreach (var box in new[] { picker, previewPicker }) {
                box.DroppedDown = true;
                Application.DoEvents();
                Check(box.DroppedDown, "episode list opened");
                hud.LoadParsedDocument(hud.Document == first ? second : first, "第1集", false);
                Check(!box.DroppedDown && box.Text == "第1集", "script replacement closes open episode list");
            }
            Check(hud.SyncEpisodeFromTimeline("第2集", true) && preview.SelectedEpisodeForTest == "第2集",
                "automatic timeline selection still follows the current script");
            MouseMessage(panel.Handle, 0x204, new IntPtr(2), new IntPtr((20 << 16) | 24));
            rows.Items.OfType<ToolStripMenuItem>().Single(i => i.Text == "复制中文台词").PerformClick();
            Check(invoked == 1, "current preview row still accepts copy");
            rows.Close();
        }
    }

    static object Snapshot(string id, int episode) {
        return Data.Map("connected", id.Length > 0, "projectId", id, "projectName", id.Length == 0 ? "" : "同名剧集",
            "currentTimelineId", id + episode, "currentTimelineName", "第" + episode + "集", "timelines", new object[0],
            "folders", new object[0], "presets", new object[0], "sync", Data.Map("state", "stopped", "rows", new object[0]));
    }

    static void TestProjectIsolation(string workDir) {
        Settings.Folder = Path.Combine(workDir, "project-settings");
        Settings.FilePath = Path.Combine(Settings.Folder, "设置.json");
        using (var main = new MainForm(null, true)) {
            Exception failure = null;
            main.Shown += async (sender, args) => {
                try { await CheckProjectChanges(main, workDir); }
                catch (Exception error) { failure = error; }
                finally { main.TestClose(); }
            };
            Application.Run(main);
            if (failure != null) throw failure;
        }
    }

    static async Task CheckProjectChanges(MainForm main, string workDir) {
        string firstPath = Path.Combine(workDir, "first.txt");
        string secondPath = Path.Combine(workDir, "second.txt");
        File.WriteAllText(firstPath, "第1集\n林青：第一部开场。\n第2集\n林青：第一部结束。", Encoding.UTF8);
        File.WriteAllText(secondPath, "第1集\n夏月：第二部开场。\n第2集\n夏月：第二部结束。", Encoding.UTF8);
        main.Preferences.XingJiangProjectsRoot = workDir;
        main.Preferences.ScriptOverlayFile = secondPath;
        main.ApplySnapshot(Snapshot("A", 1));
        using (var overlay = main.EnsureScriptOverlay(false)) {
            Check(overlay.Document == null || overlay.Document.Lines.Count == 0, "connected project does not restore an unrelated global script");
            var tools = Field<List<ToolDestination>>(main, "tools");
            var viewer = ToolDestination.Find(tools, "全集预览").First();
            main.Preferences.ScriptPreviewTopMost = false;
            viewer.Open();
            var preview = overlay.PreviewWindow;
            Check(overlay.PreviewVisible && !overlay.Visible && preview.ImportDocument != null,
                "opening preview via search does not require the other floating window");
            viewer.Open();
            Check(overlay.PreviewVisible && preview == overlay.PreviewWindow, "repeat search reuses the open viewer");
            var import = Field<SoftButton>(preview, "btnImport");
            var filters = Field<Panel>(preview, "controlsPanel");
            Check(import.Visible && import.Primary && import.Enabled && Field<SoftButton>(overlay, "btnImport").Primary &&
                !filters.Visible && !Field<SoftButton>(preview, "btnLocate").Visible, "empty viewer offers only relevant actions");
            var originalImport = preview.ImportDocument;
            string picked = "none";
            preview.ImportDocument = path => picked = path;
            import.PerformClick();
            Check(picked == null && import.Visible, "import button requests a picker; cancellation retains the empty state");
            preview.ImportDocument = originalImport;
            Func<string, DragEventArgs> dropping = path => new DragEventArgs(
                new DataObject(DataFormats.FileDrop, new[] { path }), 0, 0, 0, DragDropEffects.Copy, DragDropEffects.None);
            Action<string, DragEventArgs> drag = (evt, arg) => typeof(Control).GetMethod(evt,
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).Invoke(preview, new object[] { arg });
            var invalid = dropping("unsupported.mp4");
            drag("OnDragEnter", invalid);
            Check(invalid.Effect == DragDropEffects.None, "preview rejects non-script files");
            var supported = dropping(firstPath);
            drag("OnDragEnter", supported);
            Check(supported.Effect == DragDropEffects.Copy && preview.AllowDrop, "preview accepts a dropped text script");
            drag("OnDragDrop", supported);
            Check(overlay.Document.FilePath == firstPath && !import.Visible && Field<SoftButton>(overlay, "btnAudit").Primary &&
                !Field<SoftButton>(overlay, "btnImport").Primary && filters.Visible, "successful import moves emphasis to review");
            var replacing = dropping(secondPath);
            drag("OnDragEnter", replacing);
            drag("OnDragDrop", replacing);
            Check(replacing.Effect == DragDropEffects.None && overlay.Document.FilePath == firstPath, "the populated viewer ignores an accidental drop");
            string empty = Path.Combine(workDir, "empty.md");
            File.WriteAllText(empty, "", Encoding.UTF8);
            var previousDoc = overlay.Document;
            preview.ApplyMonitorStatus(new ScriptOcrStatus {State=ScriptWatchState.Matched, OcrText="第一部开场。",
                Match=ScriptFuzzyMatcher.Match("第一部开场。",previousDoc.Lines,"第1集")});
            int visited = preview.VisitedCountForTest;
            bool rejected = false;
            try { overlay.LoadScriptFile(empty); } catch (InvalidDataException) { rejected = true; }
            Check(rejected && overlay.Document == previousDoc && visited > 0 && preview.VisitedCountForTest == visited &&
                main.Preferences.ScriptOverlayFile == firstPath, "an empty script cannot erase the current script or marks");
            overlay.TogglePreviewWindow();
            Check(Data.Text(main.Preferences.Project("A"), "scriptFile") == firstPath, "manual selection binds only to current project");
            main.Preferences.Projects["B"] = Data.Map("scriptFile", secondPath, "scriptEpisode", "第1集");
            main.ApplySnapshot(Snapshot("B", 2));
            Check(overlay.Document.FilePath != firstPath && Data.Text(main.Preferences.Project("B"), "scriptFile") == secondPath, "project change cannot bind the old script through auto episode switching");
            await main.ScriptMatchTask;
            Check(overlay.Document.FilePath == secondPath && main.Preferences.ScriptOverlayEpisode == "第2集", "bound script loads with latest timeline episode");
            Check(Data.Text(Settings.Load().Project("B"), "scriptEpisode") == "第2集", "current episode persists on the correct project");
            main.ApplySnapshot(Snapshot("", 1));
            main.ApplySnapshot(Snapshot("B", 1));
            Check(main.Preferences.ScriptOverlayEpisode == "第1集", "reconnecting to the same project resynchronizes episode");
            main.ApplySnapshot(Snapshot("C", 2));
            Check(overlay.Document.Lines.Count == 0 && Data.Text(main.Preferences.Project("C"), "scriptFile") == "", "unbound project clears the previous script without acquiring a binding");
            main.ApplySnapshot(Snapshot("A", 2));
            Task deferred = main.ScriptMatchTask;
            main.ApplySnapshot(Snapshot("C", 1));
            await deferred;
            Check(overlay.Document.Lines.Count == 0 && Data.Text(main.Preferences.Project("C"), "scriptFile") == "", "rapid switching discards a pending project load");
            main.ApplySnapshot(Snapshot("B", 1));
            overlay.LoadScriptFile(firstPath);
            await main.ScriptMatchTask;
            Check(overlay.Document.FilePath == firstPath, "a late automatic match cannot overwrite a manual import");
            Check(Data.Text(Settings.Load().Project("B"), "scriptFile") == firstPath, "the manual choice replaces the saved binding");
        }
    }

    static void ProbeOcrRuntimeIfRequested(string[] args, string workDir) {
        if (!args.Contains("--test-ocr")) return;
        string runtime = ScriptOcrMonitor.ResolveRuntime();
        if (runtime == null) throw new Exception("OCR runtime not available for --test-ocr");
        var lines = new[] {
            new ScriptLine { Ep = "第1集", Speaker = "Javier", Tag = "电话音", Zh = "老大，怎么半天联系不上你？", ZhClean = "老大，怎么半天联系不上你？", En = "Boss, why couldn't I reach you?", EnClean = "Boss, why couldn't I reach you?" },
            new ScriptLine { Ep = "第1集", Speaker = "Perla", Tag = "OS", Zh = "我叫Perla……", ZhClean = "我叫Perla……", En = "I'm Perla...", EnClean = "I'm Perla..." }
        };
        using (var ocr = new LocalOcr(runtime, Path.Combine(workDir, "ocr-logs"))) {
            foreach (int model in new[] { 6, 5 }) {
                var punctuationProof = new ScriptProof(new ScriptLine { En = "It was Victor! It was Victor." }, false);
                foreach (string caption in new[] { "It was Victor!", "It was Victor." }) {
                    using (var bmp = new Bitmap(620, 112, PixelFormat.Format32bppArgb)) {
                        using (var g = Graphics.FromImage(bmp))
                        using (var f = new Font("Arial", 32f, FontStyle.Bold)) {
                            g.Clear(Color.Black);
                            g.DrawString(caption, f, Brushes.White, 32, 23);
                        }
                        var words = ocr.RecognizeBitmapAsync(bmp, System.Threading.CancellationToken.None, model).GetAwaiter().GetResult();
                        string read = ScriptOcrMonitor.JoinOcrWords(words);
                        punctuationProof.Update(read);
                        Console.WriteLine("OCR v{0} {1} => {2} ({3})", model, caption, read, punctuationProof.Label);
                    }
                }
                Check(!punctuationProof.NeedsReview && punctuationProof.Percent == 100, "OCR distinguishes repeated Victor clauses v" + model);
                using (var bmp = new Bitmap(760, 120, PixelFormat.Format32bppArgb)) {
                    using (var g = Graphics.FromImage(bmp)) {
                        g.Clear(Color.Black);
                        using (var f = new Font("Microsoft YaHei UI", 26f, FontStyle.Bold))
                        using (var br = new SolidBrush(Color.White)) {
                            g.DrawString("Boss, why couldn't I reach you?", f, br, 24, 34);
                        }
                    }
                    var words = ocr.RecognizeBitmapAsync(bmp, System.Threading.CancellationToken.None, model).GetAwaiter().GetResult();
                    string joined = ScriptOcrMonitor.JoinOcrWords(words);
                    var match = ScriptFuzzyMatcher.Match(joined, lines, "第1集");
                    Console.WriteLine("OCR v{0} recognized=\"{1}\" -> matched={2} ({3:F1}%)", model, joined, match.Line == null ? "NONE" : match.Line.Zh, match.Score);
                    Check(match.Mode == ScriptMatchMode.EnglishWithZh && match.Line == lines[0], "end-to-end offline OCR v" + model + " matched bilingual line");
                }
            }
        }
    }

    static void TestSubtitleAudit() {
        var layout=new CaptionLayout("I'd've\u2028known!");
        Check(layout.Lengths.SequenceEqual(new[]{6,6})&&layout.Total==12,"Resolve L SEP counts excluding line breaks");
        Check(new CaptionLayout("A B\r\n你好。\rC\nD\u2029e\u0301😀").Lengths.SequenceEqual(new[]{3,3,1,1,2}),"spaces punctuation CRLF and text elements");
        Check(new CaptionLayout("a\n\nb").Lengths.SequenceEqual(new[]{1,0,1}),"empty middle line");
        var raw="Hello\u2028world!";
        var one=new ScriptLine{En="Hello world."};
        var item=new SubtitleCue{Text=raw,Time="01:00:00:00"};
        var finding=SubtitleAudit.Compare(new[]{one},new[]{item}).Single();
        Check(finding.Kind=="完全匹配"&&finding.Actual=="Hello\nworld!"&&item.Text==raw,"raw separator retained for identity only");
        Check(finding.CaptionDetails.Contains("2 行 · 11 字符")&&finding.CaptionDetails.Contains("第 2 行（6 字符）")&&!finding.CaptionDetails.Contains("\u2028"),"selected caption details");
        var lines=new[]{"Hello world.","Yes.","Yes.","I like tea.","Please stay here.","Go now.","Stop."}
            .Select((s,i)=>new ScriptLine{En=s,LineIndex=i}).ToArray();
        var cues=new[]{"Hello","world!","Yes.","Yes.","I lake tea.","Go now. Stop.","Extra."}
            .Select((s,i)=>new SubtitleCue{Id="id"+i,First=2*i,Last=2*i+1,Time="t"+i,Text=s}).ToArray();
        var rows=SubtitleAudit.Compare(lines,cues);
        Check(rows[0].Segments.Length==2&&rows[0].Segments.All(c=>new CaptionLayout(c.Text).Lengths.Length==1),"split cues keep independent line counts");
        Check(rows[4].Segments.Length==0&&rows[4].CaptionDetails=="","missing line never counts adjacent cue");
        Check(rows.Count==8&&rows.Count(x=>x.Kind=="分段匹配")==3,"split and merged cues");
        Check(rows[1].Cue==cues[2]&&rows[2].Cue==cues[3],"separate identical utterances");
        Check(rows[3].Kind=="错词"&&rows[3].Detail.Contains("like → lake"),"wrong English word");
        Check(rows[4].Kind=="整句缺失"&&rows[4].Missing==lines[4].En&&rows[4].Cue==cues[5],"missing utterance near next cue");
        Check(rows.Last().Kind=="多余字幕","extra cue");
        var line=new ScriptLine{En="I really like tea.",Zh="我喜欢茶。"};
        var cue=new SubtitleCue{Text="I like tea!\n我喜换茶。"};
        var both=SubtitleAudit.Compare(new[]{line},new[]{cue});
        Check(both.Any(x=>x.Missing=="really")&&both.Any(x=>x.Detail.Contains("欢 → 换")),"bilingual channels");
        cue.Text="I really like hot tea";
        Check(SubtitleAudit.Compare(new[]{line},new[]{cue})[0].Kind=="多词","insertion");
        cue.Text="Completely unrelated";
        Check(SubtitleAudit.Compare(new[]{line},new[]{cue})[0].Kind.Contains("低置信度"),"uncertain pair");
        cue.Text="I really like tea.\n我喜欢茶。";
        var dual=ScriptTextInput.Match(cue.Text,new[]{line},-1,true);
        Check(dual.Match.Line==line&&dual.OcrText==cue.Text&&dual.Match.OcrText==cue.Text,"native bilingual raw payload");
        var display=SubtitleAuditRow.Build(rows,lines);
        Check(display.Count==cues.Length+1,"one row per cue plus missing dialogue");
        Check(display[0].Position=="第 1 句 · 1/2"&&display[1].Position=="第 1 句 · 2/2"&&display[1].Cue==cues[1],"split rows retain individual seek targets");
        Check(display[5].MissingLine&&display[5].Missing==lines[4].En&&display[5].Cue==cues[5],"missing line keeps its copy and seek targets");
        Check(display[6].Findings.Count==2&&display[6].Result=="合并匹配"&&display[6].Original==lines[5].En+Environment.NewLine+lines[6].En,"merged cue shows both script lines once");
        Check(display.Count(r=>r.Review)==3&&display.Last().Position=="—","review filtering on displayed rows");
        var previous=rows[3].Detail;
        cues[4].Text="I like tea.";
        Check(SubtitleAudit.Compare(lines,cues)[3].Kind=="完全匹配"&&rows[3].Detail==previous,"recheck updated text independently");
        cues[4].First++;
        Check(SubtitleAudit.Compare(lines,cues)[3].Cue.First==9,"moved caption");
        Check(SubtitleAudit.Compare(lines,cues.Take(6).ToArray()).All(r=>r.Kind!="多余字幕"),"deleted extra cue");
        var native=new ScriptProof(line,false);
        Check(native.Update("Ireally like tea.",true)&&native.NeedsReview,"native does not split joined pronoun");
        Check(ScriptTextInput.Match("",lines,-1,true).Match==null,"empty frame clears display");
        Check(ScriptTextInput.Match("Yes.",lines,2,true).Match.Line==lines[2],"sequence anchor follows repeat");
    }

    [STAThread]
    static int Main(string[] args) {
        try {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            string workDir = Path.GetFullPath(args.Length > 0 && !args[0].StartsWith("--") ? args[0] : "work/script-parser-tests");
            Directory.CreateDirectory(workDir);
            TestScriptSuite(workDir);
            TestSubtitleAudit();
            TestPlayhead();
            ProbeOcrRuntimeIfRequested(args, workDir);
            File.WriteAllText(Path.Combine(workDir, "result.txt"), "PASS " + checks + " script parser & HUD checks");
            Console.WriteLine("PASS " + checks + " script parser & HUD checks");
            return 0;
        } catch (Exception error) {
            Console.Error.WriteLine(error);
            return 1;
        }
    }
}
