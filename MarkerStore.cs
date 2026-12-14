using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace GuguToolbox
{
    // A read-only snapshot. Re-read the file after each edit.
    public sealed class MarkerStore
    {
        private const string Section = "[/Script/ShooterGame.ShooterGameUserSettings]";
        private const string Prefix = "SavedMinimapMarks=";
        private const string Header = "GUGU-MARKERS-1 ";
        private static readonly UTF8Encoding Utf8 = new UTF8Encoding(false, true);
        private readonly string path;
        private readonly byte[] original;
        private readonly Encoding encoding;
        private readonly string[] lines;
        private readonly List<int> indices = new List<int>();
        private readonly string newline;
        private readonly int sectionEnd;
        private string Folder => path + ".GUGU-markers";
        public int Count => indices.Count;
        public int Duplicates { get; private set; }
        public string Export() => string.Join("\n", indices.Select(i => lines[i].Trim()));

        public sealed class Backup
        {
            internal string FilePath;
            internal string Fingerprint;
            internal bool Legacy;
            public string Reason { get; internal set; }
            public DateTime Created { get; internal set; }
            public int Count { get; internal set; }
            public bool Valid => Fingerprint != null;
        }

        public static MarkerStore Load(string path)
        {
            return new MarkerStore(Path.GetFullPath(path));
        }

        private MarkerStore(string file)
        {
            path = file;
            original = File.ReadAllBytes(file);
            encoding = GetEncoding(original);
            int skip = encoding.GetPreamble().Length;
            string text = encoding.GetString(original, skip, original.Length - skip);
            if (text.IndexOf('\0') >= 0)
                throw new InvalidDataException("无法识别配置文件编码。");

            var end = Regex.Match(text, @"\r\n|\n|\r");
            newline = end.Success ? end.Value : Environment.NewLine;
            // Keep the original line terminator on each non-marker line.
            lines = Regex.Matches(text, @"[^\r\n]*(?:\r\n|\r|\n|$)")
                .Cast<Match>().Where(m => m.Length > 0).Select(m => m.Value).ToArray();
            bool active = false, found = false;
            sectionEnd = lines.Length;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < lines.Length; i++)
            {
                var value = lines[i].Trim();
                if (value.StartsWith("[") && value.EndsWith("]"))
                {
                    if (active) sectionEnd = i;
                    active = value.Equals(Section, StringComparison.OrdinalIgnoreCase);
                    if (active && found) throw new InvalidDataException("存在多个游戏设置区段，请先检查配置。");
                    if (active) found = true;
                }
                else if (active && value.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase))
                {
                    indices.Add(i);
                    if (!seen.Add(Key(value))) Duplicates++;
                }
            }
            if (!found) throw new InvalidDataException("未找到方舟游戏设置区段，请选择正确的 GameUserSettings.ini。");
        }

        private static Encoding GetEncoding(byte[] bytes)
        {
            Encoding[] formats = { new UTF32Encoding(false, true, true), new UTF32Encoding(true, true, true),
                new UnicodeEncoding(false, true, true), new UnicodeEncoding(true, true, true), new UTF8Encoding(true, true) };
            return formats.FirstOrDefault(e => bytes.Take(e.GetPreamble().Length).SequenceEqual(e.GetPreamble())) ?? Utf8;
        }

        // Keep quoted text, tags, map, character, full XYZ precision and all other fields.
        // Only ignore layout whitespace and trailing decimal zeros outside strings.
        private static string Key(string line)
        {
            string data = line.Trim().Substring(Prefix.Length).Trim();
            var result = new StringBuilder();
            bool quoted = false;
            for (int i = 0; i < data.Length; i++)
            {
                char c = data[i];
                if (quoted && c == '\\' && i + 1 < data.Length)
                {
                    result.Append(c).Append(data[++i]);
                    continue;
                }
                if (c == '"') quoted = !quoted;
                if (quoted || !char.IsWhiteSpace(c)) result.Append(c);
            }
            // Never normalize within a quoted label.
            return Regex.Replace(result.ToString(), @"""(?:\\.|[^""\\])*""|(?<==)(-?\d+)\.(\d+)(?=[,)])", m =>
            {
                if (m.Value[0] == '"') return m.Value;
                return m.Value.TrimEnd('0').TrimEnd('.');
            });
        }

        private static string Digest(byte[] data)
        {
            using (var sha = SHA256.Create()) return BitConverter.ToString(sha.ComputeHash(data)).Replace("-", "");
        }

        private static string[] ReadLines(string text)
        {
            return text.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                .Select(s => s.Trim()).Where(s => s.Length > 0).ToArray();
        }

        private static string[] ParseIncoming(string text)
        {
            var values = ReadLines(text);
            if (values.Length == 0) throw new InvalidDataException("预设中没有标记。");
            for (int i = 0; i < values.Length; i++)
            {
                if (values[i].StartsWith("(")) values[i] = Prefix + values[i];
                if (!values[i].StartsWith(Prefix + "(") || !values[i].EndsWith(")") ||
                    !values[i].Contains("Location=(") || values[i].Contains("\0"))
                    throw new InvalidDataException("预设包含无效标记，未写入。");
            }
            return values;
        }

        public int DuplicateImports(string text, bool append)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            if (append) foreach (int i in indices) seen.Add(Key(lines[i]));
            return ParseIncoming(text).Count(m => !seen.Add(Key(m)));
        }

        private void CheckUnchanged()
        {
            if (!File.ReadAllBytes(path).SequenceEqual(original))
                throw new IOException("配置已变更，请重新读取后再操作。");
        }

        public void SaveBackup()
        {
            CheckUnchanged();
            WriteBackup("手动备份");
        }

        private void WriteBackup(string reason)
        {
            Directory.CreateDirectory(Folder);
            string name = DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture)
                + "_" + reason + "_" + Guid.NewGuid().ToString("N") + ".bak";
            string body = Export();
            string text = Header + Digest(Utf8.GetBytes(body)) + "\n" + body;
            string target = Path.Combine(Folder, name);
            string temp = target + ".tmp";
            try
            {
                File.WriteAllText(temp, text, Utf8);
                File.Move(temp, target);
            }
            finally { File.Delete(temp); }
        }

        private string ReadBackup(Backup item)
        {
            if (item.Legacy)
            {
                if (item.FilePath != path + ".backup" && item.FilePath != path + ".orig.backup")
                    throw new InvalidDataException("该备份属于其他配置。");
                return Load(item.FilePath).Export();
            }
            if (Path.GetDirectoryName(item.FilePath) != Folder)
                throw new InvalidDataException("该备份属于其他配置。");
            string text = Utf8.GetString(File.ReadAllBytes(item.FilePath));
            int boundary = text.IndexOf('\n');
            if (boundary < 0) throw new InvalidDataException("备份不完整。");
            string body = text.Substring(boundary + 1);
            if (text.Substring(0, boundary) != Header + Digest(Utf8.GetBytes(body)) ||
                ReadLines(body).Any(l => !l.StartsWith(Prefix, StringComparison.OrdinalIgnoreCase) || l.Contains("\0")))
                throw new InvalidDataException("备份校验失败。");
            return body;
        }

        public IEnumerable<Backup> History()
        {
            var items = new List<Backup>();
            if (Directory.Exists(Folder))
                foreach (string file in Directory.GetFiles(Folder, "*.bak"))
                {
                    var parts = Path.GetFileName(file).Split('_');
                    if (parts.Length == 3) items.Add(new Backup { FilePath = file, Reason = parts[1] });
                }
            if (File.Exists(path + ".backup"))
                items.Add(new Backup { FilePath = path + ".backup", Legacy = true, Reason = "旧版备份" });
            if (File.Exists(path + ".orig.backup"))
                items.Add(new Backup { FilePath = path + ".orig.backup", Legacy = true, Reason = "旧版原始备份" });

            foreach (var item in items)
            {
                try
                {
                    item.Created = File.GetLastWriteTime(item.FilePath);
                    string body = ReadBackup(item);
                    item.Count = ReadLines(body).Length;
                    item.Fingerprint = Digest(Utf8.GetBytes(body));
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException ||
                                           ex is InvalidDataException || ex is DecoderFallbackException)
                {
                    item.Reason = "备份不可用";
                }
            }
            return items.OrderByDescending(b => b.Created);
        }

        public bool Restore(Backup item)
        {
            if (item == null || !item.Valid) throw new InvalidDataException("备份不可用。");
            string body = ReadBackup(item);
            if (Digest(Utf8.GetBytes(body)) != item.Fingerprint)
                throw new InvalidDataException("备份已变更，请重新选择。");
            return Replace(ReadLines(body), "恢复前");
        }

        public bool Clear() => Replace(new string[0], "清空前");

        public bool Deduplicate()
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var remove = new HashSet<int>(indices.Where(i => !seen.Add(Key(lines[i]))));
            if (remove.Count == 0) return false;
            return Commit(string.Concat(lines.Where((line, i) => !remove.Contains(i))), "去重前");
        }

        public bool Import(string content, bool append)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal);
            if (append) foreach (int i in indices) seen.Add(Key(lines[i]));
            var add = ParseIncoming(content).Where(line => seen.Add(Key(line))).ToArray();
            if (!append) return Replace(add, "替换前");
            if (add.Length == 0) return false;
            return WriteMarkers(add, false, "追加前");
        }

        private bool Replace(string[] markers, string reason)
        {
            if (indices.Select(i => lines[i].Trim()).SequenceEqual(markers)) return false;
            return WriteMarkers(markers, true, reason);
        }

        private bool WriteMarkers(string[] markers, bool replace, string reason)
        {
            int insertion = indices.Count == 0 ? sectionEnd : replace ? indices.First() : indices.Last() + 1;
            var remove = replace ? new HashSet<int>(indices) : new HashSet<int>();
            var output = new StringBuilder();
            for (int i = 0; i <= lines.Length; i++)
            {
                if (i == insertion && markers.Length > 0)
                {
                    if (output.Length > 0 && output[output.Length - 1] != '\n' && output[output.Length - 1] != '\r')
                        output.Append(newline);
                    output.Append(string.Join(newline, markers)).Append(newline);
                }
                if (i < lines.Length && !remove.Contains(i)) output.Append(lines[i]);
            }
            return Commit(output.ToString(), reason);
        }

        private bool Commit(string updated, string reason)
        {
            byte[] bytes = encoding.GetPreamble().Concat(encoding.GetBytes(updated)).ToArray();
            string temp = path + ".gugu-" + Guid.NewGuid().ToString("N") + ".tmp";
            using (new FileStream(path + ".gugu-lock", FileMode.CreateNew, FileAccess.Write,
                FileShare.None, 1, FileOptions.DeleteOnClose))
            {
                try
                {
                    CheckUnchanged();
                    File.WriteAllBytes(temp, bytes);
                    WriteBackup(reason);
                    CheckUnchanged();
                    File.Replace(temp, path, null);
                    return true;
                }
                finally { File.Delete(temp); }
            }
        }
    }
}
