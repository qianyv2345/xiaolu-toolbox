using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using System.Threading;

namespace Xiaolu.Desktop {
    internal enum FolderBatchState { Pending, ExistingDirectory, FileConflict, Created, Failed }

    internal sealed class FolderBatchItem {
        internal readonly string Name, Path;
        internal readonly FolderBatchState Status;
        readonly string reason;

        internal FolderBatchItem(string name, string path, FolderBatchState status, string reason = "") {
            Name = name;
            Path = path;
            Status = status;
            this.reason = reason;
        }

        internal bool Ready { get { return Status == FolderBatchState.Pending; } }
        internal string State {
            get {
                switch (Status) {
                    case FolderBatchState.Pending: return "待创建";
                    case FolderBatchState.ExistingDirectory: return "已存在，跳过";
                    case FolderBatchState.FileConflict: return "同名文件，跳过";
                    case FolderBatchState.Created: return "已创建";
                    default: return "失败：" + reason;
                }
            }
        }
    }

    // Selection belongs to the planned paths, independently of grid highlighting.
    internal sealed class FolderBatchSelection {
        readonly HashSet<string> excluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        internal int Available { get; private set; }
        internal int Count { get; private set; }
        internal int Conflicts { get; private set; }

        internal void Reset(bool forgetPaths) {
            if (forgetPaths) excluded.Clear();
            Available = Count = Conflicts = 0;
        }

        internal void Load(IEnumerable<FolderBatchItem> plan) {
            Reset(false);
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var item in plan) {
                paths.Add(item.Path);
                if (item.Ready) Available++;
                else Conflicts++;
                if (Includes(item)) Count++;
            }
            excluded.IntersectWith(paths);
        }

        internal bool Includes(FolderBatchItem item) {
            return item.Ready && !excluded.Contains(item.Path);
        }

        internal void Set(FolderBatchItem item, bool selected) {
            if (!item.Ready) return;
            if (selected) {
                if (excluded.Remove(item.Path)) Count++;
            } else if (excluded.Add(item.Path)) Count--;
        }

        internal void Complete(FolderBatchItem item, FolderBatchItem result) {
            if (!item.Ready) return;
            if (Includes(item)) Count--;
            Available--;
            if (result.Status == FolderBatchState.ExistingDirectory || result.Status == FolderBatchState.FileConflict) Conflicts++;
        }
    }

    internal static class FolderBatch {
        internal const int Limit = 2000;
        internal const int InputLimit = 100000;
        static readonly char[] InvalidNameChars = Path.GetInvalidFileNameChars();
        static readonly Regex ReservedName = new Regex(
            @"^(CON|PRN|AUX|NUL|CONIN\$|CONOUT\$|COM[1-9¹²³]|LPT[1-9¹²³]) *(?:\.|$)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool CreateDirectory(string path, IntPtr attributes);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern int GetFileAttributes(string path);

        internal static List<string> Names(string input, bool custom, string prefix, string suffix, int digits,
                                           CancellationToken token = default(CancellationToken)) {
            if (String.IsNullOrWhiteSpace(input)) throw new ArgumentException("请输入编号范围或文件夹名称。");
            if (input.Length > InputLimit) throw new ArgumentException("输入内容过长，请分批创建。");
            if (digits < 1 || digits > 9) throw new ArgumentException("编号位数应为 1–9。");
            var names = new List<string>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            Action<string> add = name => {
                ValidateName(name);
                if (seen.Add(name)) names.Add(name);
                if (names.Count > Limit) throw new ArgumentException("每批最多创建 " + Limit + " 个文件夹，请拆成多批。");
            };
            if (custom) {
                int lineNumber = 0;
                using (var reader = new StringReader(input)) {
                    string line;
                    while ((line = reader.ReadLine()) != null) {
                        token.ThrowIfCancellationRequested();
                        lineNumber++;
                        if (String.IsNullOrWhiteSpace(line)) continue;
                        try { add(line.Trim()); }
                        catch (ArgumentException error) { throw new ArgumentException("第 " + lineNumber + " 行，" + error.Message); }
                    }
                }
            } else {
                string normalized = Regex.Replace(input, "[０-９]", m => ((char)('0' + m.Value[0] - '０')).ToString());
                normalized = Regex.Replace(normalized, @"(?<=[0-9])[ \t]*[-~～至－–—][ \t]*(?=[0-9])", "-");
                var numbers = new HashSet<int>();
                foreach (string part in Regex.Split(normalized.Trim(), @"[\s,，、;；.。]+")) {
                    token.ThrowIfCancellationRequested();
                    if (part.Length == 0) continue;
                    var match = Regex.Match(part, @"^([0-9]{1,9})(?:-([0-9]{1,9}))?$");
                    if (!match.Success) throw new ArgumentException("无法识别编号「" + Brief(part) + "」，可输入 1-3,6-8 或 1.2.3。");
                    int first = Int32.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
                    int last = match.Groups[2].Success ? Int32.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) : first;
                    if (last < first) throw new ArgumentException("起点不能大于终点，请检查 " + part + "。");
                    if (last - first + 1 > Limit) throw new ArgumentException("每批最多创建 " + Limit + " 个文件夹。");
                    for (int number = first; number <= last; number++)
                        if (numbers.Add(number)) add(prefix + number.ToString("D" + digits, CultureInfo.InvariantCulture) + suffix);
                }
            }
            if (names.Count == 0) throw new ArgumentException("请输入至少一个编号或名称。");
            return names;
        }

        static string Brief(string value) {
            if (String.IsNullOrEmpty(value) || value.Length <= 18) return value;
            return value.Substring(0, Char.IsHighSurrogate(value[17]) ? 17 : 18) + "…";
        }

        static void ValidateName(string name) {
            if (String.IsNullOrWhiteSpace(name) || name == "." || name == ".." || name.Length > 255 ||
                name.EndsWith(".") || name.EndsWith(" ") || name.IndexOfAny(InvalidNameChars) >= 0)
                throw new ArgumentException("名称「" + Brief(name) + "」无效。请检查长度、特殊字符及末尾的点或空格。");
            if (ReservedName.IsMatch(name))
                throw new ArgumentException("「" + Brief(name) + "」为 Windows 保留名称，请换一个名称。");
        }

        internal static string ExistingParent(string parent) {
            string path = (parent ?? "").Trim().Replace('/', '\\');
            // Path.IsPathRooted also accepts drive-relative and current-drive paths.
            bool drive = Regex.IsMatch(path, @"^[A-Za-z]:\\");
            bool share = Regex.IsMatch(path, @"^\\\\(?![.]{1,2}\\)[^\\:*?""<>|]+\\[^\\:*?""<>|]+(?:\\|$)");
            if (!drive && !share) throw new ArgumentException("请选择完整的本地目录或网络共享目录。");
            string root;
            try { root = Path.GetFullPath(path); }
            catch (PathTooLongException) { throw new ArgumentException("目标路径过长，请选择层级较浅的目录。"); }
            catch (NotSupportedException) { throw new ArgumentException("目标路径格式无效，请重新选择目录。"); }
            catch (ArgumentException) { throw new ArgumentException("目标路径格式无效，请重新选择目录。"); }
            if (!Directory.Exists(root)) throw new ArgumentException("目标目录不存在或无法访问，请检查路径和权限。");
            return root;
        }

        internal static List<FolderBatchItem> Plan(string parent, IEnumerable<string> names,
                                                   CancellationToken token = default(CancellationToken)) {
            token.ThrowIfCancellationRequested();
            string root = ExistingParent(parent);
            var result = new List<FolderBatchItem>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (string name in names) {
                token.ThrowIfCancellationRequested();
                ValidateName(name);
                if (!seen.Add(name)) continue;
                if (result.Count >= Limit) throw new ArgumentException("每批最多创建 " + Limit + " 个文件夹。");
                string path = Path.Combine(root, name);
                if (path.Length >= 248) throw new ArgumentException("「" + Brief(name) + "」的路径过长，请缩短目标目录或名称。");
                // A single metadata query also distinguishes an inaccessible path
                // from a missing leaf. Never mark an unknown path as ready.
                int attributes = GetFileAttributes(path);
                FolderBatchState status;
                if (attributes != -1) {
                    status = (attributes & (int)FileAttributes.Directory) != 0
                        ? FolderBatchState.ExistingDirectory : FolderBatchState.FileConflict;
                } else {
                    int error = Marshal.GetLastWin32Error();
                    if (error != 2 && !(error == 3 && Directory.Exists(root)))
                        throw new ArgumentException("无法检查「" + Brief(name) + "」，请确认目标目录可访问后刷新预览。");
                    status = FolderBatchState.Pending;
                }
                result.Add(new FolderBatchItem(name, path, status));
            }
            return result;
        }

        internal static FolderBatchItem Create(FolderBatchItem item) {
            if (!item.Ready) return item;
            // Create only the leaf. A competing writer or a removed parent can
            // change the result after preview, without replacing existing data.
            if (CreateDirectory(item.Path, IntPtr.Zero))
                return new FolderBatchItem(item.Name, item.Path, FolderBatchState.Created);
            int error = Marshal.GetLastWin32Error();
            if (error == 183 || error == 80)
                return new FolderBatchItem(item.Name, item.Path, Directory.Exists(item.Path)
                    ? FolderBatchState.ExistingDirectory : FolderBatchState.FileConflict);
            return new FolderBatchItem(item.Name, item.Path, FolderBatchState.Failed, new Win32Exception(error).Message);
        }

        // Return a small group of completed entries so the UI does not dispatch
        // 2,000 worker tasks. Check cancellation before every filesystem change.
        internal static List<FolderBatchItem> CreateNext(FolderBatchItem[] selected, int offset, CancellationToken token) {
            var results = new List<FolderBatchItem>();
            var elapsed = Stopwatch.StartNew();
            for (int i = offset; i < selected.Length && !token.IsCancellationRequested; i++) {
                results.Add(Create(selected[i]));
                if (results.Count >= 32 || elapsed.ElapsedMilliseconds >= 80) break;
            }
            return results;
        }
    }
}
