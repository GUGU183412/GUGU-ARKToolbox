using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace GuguToolbox
{
    public static partial class PatchLibrary
    {
        internal static readonly string[] Extensions = { "pak", "ucas", "utoc" };
        internal const string Prefix = "ShooterGame-Windows_P.";
        internal const string Numbered = "ShooterGame-Windows_1_P.";
        internal static readonly string[] Prefixes = { Prefix, Numbered };

        // File naming alone does not prove who made a patch. Match complete V101.24 sets only.
        private static readonly string[][] YunQSets =
        {
            new[] { Numbered, "b17ac68728631def22feeb7058f974fddece9234526ff347a748cffc1768fee3",
                "bf6a0f754865eb6d463af0f33105cd6296f2af6de73e9d7ef96b0bfdb5447597",
                "b96e153a1dd3525226e3151e1289b6b39ae78260bc47db4203597b724f1d86ac" },
            new[] { Prefix, "ff161752e6485b154c89bfd8f44cc12131a5bad0bd88805bd4cf69e257cb7ffe",
                "48139dc37899c95f347f74e752c697657151fc24b7388028de000ce572f6c75c",
                "d477c7f96f2385bf3b6d76ccc074c51c9805f8e799d2fd612da53295b5f3bdc7" },
            new[] { Prefix, "3403e777b3b2f292d7fe08b1bb4b7480588e2e01560c087588bacea957c88347",
                "3376135ddd2cf2e02bfb53a6f77da5fa01af1b09866ef335cc69c31617cfd83d",
                "b3318eef54fc7a996f698a2f02e94d8826aacae84ccf63b177fe3869bc3234d9" }
        };

        private static string Paks(string game)
        {
            if (string.IsNullOrWhiteSpace(game)) throw new DirectoryNotFoundException("请先选择游戏目录。");
            var folder = Path.Combine(game, "ShooterGame", "Content", "Paks");
            if (!Directory.Exists(folder)) throw new DirectoryNotFoundException("游戏目录中缺少 ShooterGame\\Content\\Paks。");
            return folder;
        }

        private static string HashFile(string path)
        {
            using (var stream = File.OpenRead(path)) return PatchCatalog.Digest(stream);
        }

        public static PatchVariant Inspect(string game, IEnumerable<PatchVariant> known)
        {
            var installed = Scan(game, known, out var conflict);
            if (conflict != null)
                throw new InvalidDataException("同名补丁不完整或与清单不符，已保留原文件。请重新检测后恢复官方默认。");
            return installed;
        }

        // A receipt only identifies the exact three files. It never supplies paths to restore.
        private static string ReceiptPath(string game, IDictionary<string, string> hashes)
        {
            if (hashes.Count != Extensions.Length) return null;
            var prefix = Prefixes.FirstOrDefault(p => Extensions.All(ext => hashes.ContainsKey(p + ext)));
            if (prefix == null) return null;
            var key = prefix + string.Concat(Extensions.Select(ext => hashes[prefix + ext]));
            using (var input = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(key)))
                return Path.Combine(game, "ShooterGame", "GUGU-Backups", "local-" + PatchCatalog.Digest(input) + ".txt");
        }

        internal static void RecordLocal(string game, string zip, IDictionary<string, string> staged)
        {
            var hashes = new Dictionary<string, string>();
            foreach (var prefix in Prefixes)
            foreach (var ext in Extensions)
                if (staged.TryGetValue(prefix + ext, out var path)) hashes.Add(prefix + ext, HashFile(path));
            var receipt = ReceiptPath(game, hashes);
            if (receipt == null) return;
            Directory.CreateDirectory(Path.GetDirectoryName(receipt));
            var temp = receipt + "." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(temp, Path.GetFileName(zip));
                if (File.Exists(receipt)) File.Replace(temp, receipt, null);
                else File.Move(temp, receipt);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }

        private static string LocalSourceFor(string game, IDictionary<string, string> hashes)
        {
            var path = ReceiptPath(game, hashes);
            if (path == null) return null;
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length > 1024 || (info.Attributes & FileAttributes.ReparsePoint) != 0)
                    return null;
                var name = File.ReadAllText(path);
                return name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0 &&
                    name.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) ? name : null;
            }
            catch (IOException) { return null; }
            catch (UnauthorizedAccessException) { return null; }
        }

        internal sealed class PatchConflict
        {
            internal readonly string Game;
            internal readonly Dictionary<string, string> Hashes;
            internal string[] Files => Hashes.Keys.ToArray();
            internal readonly string LocalSource;
            internal readonly string LocalVersion;
            internal bool IsLocal => LocalSource != null || IsYunQ;
            internal bool IsYunQ => Hashes.Count == Extensions.Length && YunQSets.Any(set =>
                Extensions.Select(ext => Hashes.TryGetValue(set[0] + ext, out var hash) ? hash : null)
                    .SequenceEqual(set.Skip(1)));
            internal bool Mixed => Prefixes.All(prefix => Hashes.Keys.Any(file => file.StartsWith(prefix, StringComparison.Ordinal)));

            internal PatchConflict(string game, Dictionary<string, string> hashes)
            {
                Game = game;
                Hashes = hashes;
                LocalSource = LocalSourceFor(game, hashes);
                if (IsYunQ) LocalVersion = "V101.24";
                else if (LocalSource != null)
                {
                    var match = System.Text.RegularExpressions.Regex.Match(LocalSource,
                        @"(?:^|[^a-zA-Z0-9])[vV]?(\d{1,5}(?:\.\d{1,5}){1,3})(?!\d)");
                    if (match.Success) LocalVersion = "V" + match.Groups[1].Value;
                }
            }
        }

        private static Dictionary<string, string> ReadHashes(string folder)
        {
            var hashes = new Dictionary<string, string>();
            foreach (var prefix in Prefixes)
            foreach (var ext in Extensions)
            {
                var file = prefix + ext;
                var path = Path.Combine(folder, file);
                try
                {
                    if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0)
                        throw new IOException("补丁文件是链接，请手动检查 " + path);
                    hashes.Add(file, HashFile(path));
                }
                catch (FileNotFoundException) { }
            }
            return hashes;
        }

        internal static PatchVariant Scan(string game, IEnumerable<PatchVariant> known, out PatchConflict conflict)
        {
            conflict = null;
            var hashes = ReadHashes(Paks(game));
            if (hashes.Count == 0) return null;
            if (hashes.Count == Extensions.Length && Extensions.All(ext => hashes.ContainsKey(Prefix + ext)))
            {
                var match = known.FirstOrDefault(p => Extensions.All(ext => p.Hashes[ext] == hashes[Prefix + ext]));
                if (match != null) return match;
            }
            conflict = new PatchConflict(Path.GetFullPath(game), hashes);
            return null;
        }

        internal static string RestoreDefaults(PatchConflict conflict)
        {
            if (conflict == null) throw new ArgumentNullException(nameof(conflict));
            RequireGameClosed(conflict.Game);
            var folder = Paks(conflict.Game);
            var parent = Path.Combine(conflict.Game, "ShooterGame");
            using (LockPatches(parent))
            {
                var current = ReadHashes(folder);
                if (current.Count != conflict.Hashes.Count ||
                    current.Any(pair => !conflict.Hashes.TryGetValue(pair.Key, out var hash) || hash != pair.Value))
                    throw new InvalidDataException("同名文件已变化，请重新核对后再恢复。");

                RequireGameClosed(conflict.Game);
                var backup = BackupPath(parent);
                Directory.CreateDirectory(backup);
                var moved = new List<string>();
                try
                {
                    foreach (var file in conflict.Files)
                    {
                        File.Move(Path.Combine(folder, file), Path.Combine(backup, file));
                        moved.Add(file);
                    }
                    return backup;
                }
                catch (Exception failure)
                {
                    var errors = new List<Exception> { failure };
                    foreach (var file in moved)
                    {
                        try { File.Move(Path.Combine(backup, file), Path.Combine(folder, file)); }
                        catch (Exception ex) { errors.Add(ex); }
                    }
                    if (errors.Count > 1)
                        throw new IOException("部分文件未能放回，请检查备份目录 " + backup, new AggregateException(errors));
                    try { Directory.Delete(backup); }
                    catch (IOException) { }
                    catch (UnauthorizedAccessException) { }
                    throw;
                }
            }
        }

        internal static string BackupPath(string parent) => Path.Combine(parent, "GUGU-Backups",
            DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N"));

        internal static FileStream LockPatches(string parent)
        {
            return new FileStream(Path.Combine(parent, ".gugu-patch.lock"), FileMode.CreateNew,
                FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        }

        private static void Stage(string zip, PatchVariant package, string work, string[] affected)
        {
            package.Validate();
            using (var input = File.OpenRead(zip))
            {
                if (input.Length != package.Size || PatchCatalog.Digest(input) != package.Sha256)
                    throw new InvalidDataException("ZIP 校验失败。");
                input.Position = 0;
                using (var archive = new ZipArchive(input, ZipArchiveMode.Read))
                {
                    foreach (var ext in affected)
                    {
                        var entry = archive.GetEntry(Prefix + ext);
                        if (entry == null || entry.Length <= 0 || entry.Length > 1024L * 1024 * 1024)
                            throw new InvalidDataException("补丁文件缺失或大小异常。");
                        string path = Path.Combine(work, "new." + ext);
                        entry.ExtractToFile(path);
                        if (HashFile(path) != package.Hashes[ext])
                            throw new InvalidDataException(Prefix + ext + " 校验失败。");
                    }
                }
            }
        }

        // A null target removes only the exact variant the user saw and confirmed.
        public static void Change(string game, PatchVariant expected, PatchVariant target, string zip)
        {
            ChangeCore(game, expected, target, zip, null);
        }

        internal static void ChangeParts(string game, PatchVariant expected, PatchVariant target, Func<PatchAsset,string> resolve)
        {
            if (target?.Parts == null || resolve == null) throw new ArgumentException("缺少组件清单。");
            ChangeCore(game, expected, target, null, resolve);
        }

        private static void ChangeCore(string game, PatchVariant expected, PatchVariant target, string zip, Func<PatchAsset,string> resolve)
        {
            RequireGameClosed(game);
            string prefix = Path.Combine(Paks(game), Prefix);
            string parent = Path.Combine(game, "ShooterGame");
            string work = Path.Combine(parent, ".gugu-" + Guid.NewGuid().ToString("N"));
            using (LockPatches(parent))
            {
                Directory.CreateDirectory(work);
                bool keepBackup = false;
                try
                {
                    var affected = target?.Parts != null && expected != null
                        ? Extensions.Where(ext => expected.Hashes[ext] != target.Hashes[ext]).ToArray()
                        : Extensions;
                    if (resolve != null)
                    {
                        target.Parts.Stage(prefix,work,target,expected,resolve);
                    }
                    else if (target != null) Stage(zip, target, work, affected);
                    RequireGameClosed(game);
                    var current = Inspect(game, expected == null ? new PatchVariant[0] : new[] { expected });
                    if (current != expected || (current == null && target == null))
                        throw new IOException("游戏目录已发生变化，请重新检测。");
                    RequireGameClosed(game);

                    var moved = new List<string>();
                    var written = new List<string>();
                    try
                    {
                        if (current != null)
                            foreach (var ext in affected)
                            {
                                File.Move(prefix + ext, Path.Combine(work, "old." + ext));
                                moved.Add(ext);
                            }
                        if (target != null)
                            foreach (var ext in affected)
                            {
                                File.Move(Path.Combine(work, "new." + ext), prefix + ext);
                                written.Add(ext);
                            }
                    }
                    catch
                    {
                        keepBackup = true;
                        try
                        {
                            foreach (var ext in written) File.Delete(prefix + ext);
                            foreach (var ext in moved) File.Move(Path.Combine(work, "old." + ext), prefix + ext);
                        }
                        catch (Exception ex)
                        {
                            throw new IOException("回滚未完成，请保留并检查备份目录 " + work, ex);
                        }
                        keepBackup = false;
                        throw;
                    }
                }
                finally
                {
                    if (!keepBackup)
                    {
                        try { Directory.Delete(work, true); }
                        catch (IOException) { Trace.WriteLine("未能清理暂存目录 " + work); }
                        catch (UnauthorizedAccessException) { Trace.WriteLine("未能清理暂存目录 " + work); }
                    }
                }
            }
        }
    }
}
