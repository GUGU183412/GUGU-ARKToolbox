using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace GuguToolbox
{
    public static class PatchLibrary
    {
        internal static readonly string[] Extensions = { "pak", "ucas", "utoc" };
        private const string Prefix = "ShooterGame-Windows_P.";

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
            var prefix = Path.Combine(Paks(game), Prefix);
            int count = Extensions.Count(ext => File.Exists(prefix + ext));
            if (count == 0) return null;
            if (count == Extensions.Length)
            {
                var hashes = Extensions.ToDictionary(ext => ext, ext => HashFile(prefix + ext));
                var match = known.FirstOrDefault(p => Extensions.All(ext => p.Hashes[ext] == hashes[ext]));
                if (match != null) return match;
            }
            throw new InvalidDataException("同名补丁不完整或与清单不符，已保留原文件。请检查更新或备份后移走同名补丁。");
        }

        public static void RequireGameClosed()
        {
            var games = Process.GetProcessesByName("ArkAscended");
            foreach (var process in games) process.Dispose();
            if (games.Length > 0) throw new IOException("请先退出方舟游戏，再修改游戏文件。");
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
            RequireGameClosed();
            string prefix = Path.Combine(Paks(game), Prefix);
            string parent = Path.Combine(game, "ShooterGame");
            string work = Path.Combine(parent, ".gugu-" + Guid.NewGuid().ToString("N"));
            using (new FileStream(Path.Combine(parent, ".gugu-patch.lock"), FileMode.CreateNew,
                FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose))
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
                    RequireGameClosed();
                    var current = Inspect(game, expected == null ? new PatchVariant[0] : new[] { expected });
                    if (current != expected || (current == null && target == null))
                        throw new IOException("游戏目录已发生变化，请重新检测。");
                    RequireGameClosed();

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
