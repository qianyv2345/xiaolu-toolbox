using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Text;
using System.Xml;

namespace Xiaolu.Desktop {
    internal static class EpisodeDurationWorkbook {
        const string Sheet = "http://schemas.openxmlformats.org/spreadsheetml/2006/main";
        const string OfficeRel = "http://schemas.openxmlformats.org/officeDocument/2006/relationships";
        const string PackageRel = "http://schemas.openxmlformats.org/package/2006/relationships";
        const string ContentTypes = "http://schemas.openxmlformats.org/package/2006/content-types";
        const int MaxText = 32767, MaxRows = 1048576;
        static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

        // Stage beside the destination so a failed write or a file open in Excel
        // cannot truncate an earlier report. A new file may not win an overwrite race.
        internal static void Save(EpisodeDurationReport report, string path, bool overwrite) {
            if (!report.CanExport) throw new InvalidOperationException(report.Pending > 0
                ? "还有 " + report.Pending + " 段待分类，请完成标色后重新读取。" : "没有可导出的分集时长。");
            string target = Path.GetFullPath(path);
            string temp = Path.Combine(Path.GetDirectoryName(target), Guid.NewGuid().ToString("N") + ".tmp");
            try {
                using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None)) {
                    using (var zip = new ZipArchive(file, ZipArchiveMode.Create, true)) {
                        AddPackageParts(zip, report.ByColor);
                        WritePart(zip, "xl/worksheets/sheet1.xml", x => WriteSummary(x, report));
                        WritePart(zip, "xl/worksheets/sheet2.xml", x => WriteIntervals(x, report));
                        if (report.ByColor) WritePart(zip, "xl/worksheets/sheet3.xml", x => WriteScenes(x, report));
                    }
                    file.Flush(true);
                }
                if (overwrite && File.Exists(target)) File.Replace(temp, target, null);
                else File.Move(temp, target);
            } finally {
                if (File.Exists(temp)) File.Delete(temp);
            }
        }

        static void WritePart(ZipArchive zip, string path, Action<XmlWriter> write) {
            using (var stream = zip.CreateEntry(path).Open())
            using (var x = XmlWriter.Create(stream, new XmlWriterSettings { Encoding = new UTF8Encoding(false) }))
                write(x);
        }
        static void Element(XmlWriter x, string ns, string name, params string[] attributes) {
            x.WriteStartElement(name, ns);
            for (int i = 0; i < attributes.Length; i += 2) x.WriteAttributeString(attributes[i], attributes[i + 1]);
            x.WriteEndElement();
        }
        static void AddPackageParts(ZipArchive zip, bool byColor) {
            string[] names = byColor ? new[] { "逐集时长", "区间明细", "镜头分类" } : new[] { "逐集时长", "区间明细" };
            WritePart(zip, "[Content_Types].xml", x => {
                x.WriteStartElement("Types", ContentTypes);
                Element(x, ContentTypes, "Default", "Extension", "rels", "ContentType", "application/vnd.openxmlformats-package.relationships+xml");
                Element(x, ContentTypes, "Default", "Extension", "xml", "ContentType", "application/xml");
                const string prefix = "application/vnd.openxmlformats-officedocument.spreadsheetml.";
                Element(x, ContentTypes, "Override", "PartName", "/xl/workbook.xml", "ContentType", prefix + "sheet.main+xml");
                Element(x, ContentTypes, "Override", "PartName", "/xl/styles.xml", "ContentType", prefix + "styles+xml");
                for (int i = 1; i <= names.Length; i++)
                    Element(x, ContentTypes, "Override", "PartName", "/xl/worksheets/sheet" + i + ".xml", "ContentType", prefix + "worksheet+xml");
                x.WriteEndElement();
            });
            WritePart(zip, "_rels/.rels", x => {
                x.WriteStartElement("Relationships", PackageRel);
                Element(x, PackageRel, "Relationship", "Id", "rId1", "Type", OfficeRel + "/officeDocument", "Target", "xl/workbook.xml");
                x.WriteEndElement();
            });
            WritePart(zip, "xl/_rels/workbook.xml.rels", x => {
                x.WriteStartElement("Relationships", PackageRel);
                for (int i = 1; i <= names.Length; i++)
                    Element(x, PackageRel, "Relationship", "Id", "rId" + i, "Type", OfficeRel + "/worksheet", "Target", "worksheets/sheet" + i + ".xml");
                Element(x, PackageRel, "Relationship", "Id", "styles", "Type", OfficeRel + "/styles", "Target", "styles.xml");
                x.WriteEndElement();
            });
            WritePart(zip, "xl/workbook.xml", x => {
                x.WriteStartElement("workbook", Sheet);
                x.WriteStartElement("sheets", Sheet);
                for (int i = 0; i < names.Length; i++) {
                    x.WriteStartElement("sheet", Sheet);
                    x.WriteAttributeString("name", names[i]);
                    x.WriteAttributeString("sheetId", (i + 1).ToString(Invariant));
                    x.WriteAttributeString("r", "id", OfficeRel, "rId" + (i + 1));
                    x.WriteEndElement();
                }
                x.WriteEndElement();
                x.WriteEndElement();
            });
            WritePart(zip, "xl/styles.xml", x => {
                x.WriteStartElement("styleSheet", Sheet);
                // Static Excel styles. Data cells use one line for frame intervals.
                x.WriteRaw(@"<fonts count=""2""><font><sz val=""11""/><name val=""Microsoft YaHei""/></font><font><b/><color rgb=""FFFFFFFF""/><sz val=""11""/><name val=""Microsoft YaHei""/></font></fonts>
<fills count=""3""><fill><patternFill patternType=""none""/></fill><fill><patternFill patternType=""gray125""/></fill><fill><patternFill patternType=""solid""><fgColor rgb=""FF34556C""/><bgColor indexed=""64""/></patternFill></fill></fills>
<borders count=""1""><border><left/><right/><top/><bottom/><diagonal/></border></borders>
<cellStyleXfs count=""1""><xf numFmtId=""0"" fontId=""0"" fillId=""0"" borderId=""0""/></cellStyleXfs>
<cellXfs count=""2""><xf numFmtId=""0"" fontId=""0"" fillId=""0"" borderId=""0"" xfId=""0"" applyAlignment=""1""><alignment vertical=""center""/></xf><xf numFmtId=""0"" fontId=""1"" fillId=""2"" borderId=""0"" xfId=""0"" applyFont=""1"" applyFill=""1"" applyAlignment=""1""><alignment vertical=""center""/></xf></cellXfs>
<cellStyles count=""1""><cellStyle name=""Normal"" xfId=""0"" builtinId=""0""/></cellStyles>");
                x.WriteEndElement();
            });
        }
        static void StartSheet(XmlWriter x, int freeze, params int[] widths) {
            x.WriteStartElement("worksheet", Sheet);
            x.WriteStartElement("sheetViews", Sheet);
            x.WriteStartElement("sheetView", Sheet);
            x.WriteAttributeString("workbookViewId", "0");
            Element(x, Sheet, "pane", "ySplit", freeze.ToString(Invariant), "topLeftCell", "A" + (freeze + 1),
                "activePane", "bottomLeft", "state", "frozen");
            x.WriteEndElement();
            x.WriteEndElement();
            x.WriteStartElement("cols", Sheet);
            for (int i = 0; i < widths.Length; i++) {
                string column = (i + 1).ToString(Invariant);
                Element(x, Sheet, "col", "min", column, "max", column, "width", widths[i].ToString(Invariant), "customWidth", "1");
            }
            x.WriteEndElement();
            x.WriteStartElement("sheetData", Sheet);
        }
        static void Row(XmlWriter x, int n, bool header, params object[] values) {
            if (n > MaxRows) throw new InvalidDataException("区间数超出 Excel 工作表行数上限。请缩小统计范围。");
            x.WriteStartElement("row", Sheet);
            x.WriteAttributeString("r", n.ToString(Invariant));
            x.WriteAttributeString("ht", header ? "25" : "21");
            x.WriteAttributeString("customHeight", "1");
            for (int i = 0; i < values.Length; i++) {
                object value = values[i];
                if (value == null || String.Empty.Equals(value)) continue;
                x.WriteStartElement("c", Sheet);
                x.WriteAttributeString("r", ((char)('A' + i)).ToString() + n.ToString(Invariant));
                if (header) x.WriteAttributeString("s", "1");
                var text = value as string;
                if (text == null) x.WriteElementString("v", Sheet, Convert.ToString(value, Invariant));
                else {
                    if (text.Length > MaxText) throw new InvalidDataException("素材名或工作表标题超过 Excel 单元格长度上限。");
                    x.WriteAttributeString("t", "inlineStr");
                    x.WriteStartElement("is", Sheet);
                    x.WriteStartElement("t", Sheet);
                    x.WriteAttributeString("xml", "space", null, "preserve");
                    x.WriteString(text);
                    x.WriteEndElement();
                    x.WriteEndElement();
                }
                x.WriteEndElement();
            }
            x.WriteEndElement();
        }
        static object EpisodeCell(EpisodeDurationRow row) {
            // Excel numeric cells preserve at most 15 significant digits.
            long episode;
            return row.Numbered && row.Episode.Length <= 15 && Int64.TryParse(row.Episode, out episode)
                ? (object)episode : row.Episode;
        }
        static string Fit(string text, string fallback) { return text.Length <= MaxText ? text : fallback; }
        static void WriteSummary(XmlWriter x, EpisodeDurationReport report) {
            StartSheet(x, 2, 12, 15, 15, 17, 3, 12, 52, 52, 17, 17, 17, 48, 55);
            string classification = report.ByColor ? "分类轨 " + report.TrackNames[report.ClassTrack - 1] + "　绿色＝真人　橙色＝AI" :
                "真人 " + report.TrackNames[report.Live - 1] + "　 AI " + report.TrackNames[report.Ai - 1];
            Row(x, 1, true, report.Project + "　｜　" + report.Timeline + "　｜　" + report.Fps + " fps　｜　" + classification);
            Row(x, 2, true, "集数", "真人（秒）", "AI（秒）", "总时长（秒）", null, "集数", "真人区间", "AI 区间",
                "真人总时长", "AI 总时长", "一集总时长", "轨道核对", "源素材");
            int n = 2;
            foreach (var row in report.Rows) {
                object ep = EpisodeCell(row);
                const string details = "完整区间见「区间明细」";
                Row(x, ++n, false, ep, report.Seconds(row.LiveFrames), report.Seconds(row.AiFrames), report.Seconds(row.TotalFrames),
                    null, ep, Fit(report.Intervals(row.Live), details), Fit(report.Intervals(row.Ai), details),
                    report.Stamp(row.LiveFrames), report.Stamp(row.AiFrames), report.Stamp(row.TotalFrames),
                    Fit(row.Review(report, true), row.Review(report, false) + "，" + details), row.Source);
            }
            x.WriteEndElement();
            Element(x, Sheet, "autoFilter", "ref", "A2:D" + n);
            x.WriteStartElement("mergeCells", Sheet);
            Element(x, Sheet, "mergeCell", "ref", "A1:M1");
            x.WriteEndElement();
            x.WriteEndElement();
        }
        static void WriteIntervals(XmlWriter x, EpisodeDurationReport report) {
            StartSheet(x, 1, 12, 50, 13, 19, 20, 16, 16, 16);
            Row(x, 1, true, "集数", "源素材", "区间类型", "集内起点（帧）", "集内终点（不含）", "时长（帧）", "集内起点", "集内终点");
            int n = 1;
            foreach (var row in report.Rows) {
                object ep = EpisodeCell(row);
                Action<string, List<DurationSpan>> write = (kind, spans) => {
                    foreach (var span in spans)
                        Row(x, ++n, false, ep, row.Source, kind, span.Start, span.End, span.End - span.Start,
                            report.Stamp(span.Start), report.Stamp(span.End));
                };
                write("真人", row.Live);
                write("AI", row.Ai);
                write("空帧", row.Gaps);
                write("重叠", row.Overlaps);
            }
            x.WriteEndElement();
            Element(x, Sheet, "autoFilter", "ref", "A1:H" + n);
            x.WriteEndElement();
        }
        static void WriteScenes(XmlWriter x, EpisodeDurationReport report) {
            StartSheet(x, 1, 10, 12, 48, 12, 14, 12, 20, 18, 20, 17, 19, 15);
            Row(x, 1, true, "镜头", "集数", "源素材", "人工分类", "片段颜色", "视频轨", "开始时间码",
                "时间线起点帧", "时间线终点帧（不含）", "集内起点帧", "集内终点帧（不含）", "时长（帧）");
            int i = 0;
            foreach (var scene in report.Scenes) {
                i++;
                Row(x, i + 1, false, i, EpisodeCell(scene.Row), scene.Row.Source, scene.Category, scene.Color,
                    "V" + report.ClassTrack, scene.Timecode, scene.Start, scene.End,
                    scene.Start - scene.Row.First, scene.End - scene.Row.First, scene.End - scene.Start);
            }
            x.WriteEndElement();
            Element(x, Sheet, "autoFilter", "ref", "A1:L" + (i + 1));
            x.WriteEndElement();
        }
    }
}
