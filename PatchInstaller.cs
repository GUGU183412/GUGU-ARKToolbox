using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace GuguToolbox
{
    public sealed class PatchPackageEntry
    {
        public string ArchivePath { get; set; }
        public string FileName { get; set; }
        public string Extension { get; set; }
    }

    public sealed class PatchPackageAnalysis
    {
        public PatchPackageAnalysis()
        {
            PatchFiles = new List<PatchPackageEntry>();
        }

        public bool IsValid { get; set; }
        public string ErrorMessage { get; set; }
        public List<PatchPackageEntry> PatchFiles { get; private set; }
        public PatchPackageEntry FontDll { get; set; }
        public bool HasTranslationGroup => PatchFiles.Any(f => PatchLibrary.Prefixes.Any(prefix =>
            string.Equals(Path.GetFileNameWithoutExtension(f.FileName) + ".", prefix, StringComparison.OrdinalIgnoreCase)));
    }

    public static class PatchPackageAnalyzer
    {
        private static readonly string[] PatchExtensions = { ".pak", ".ucas", ".utoc" };

        public static PatchPackageAnalysis Analyze(string zipPath)
        {
            if (string.IsNullOrWhiteSpace(zipPath))
            {
                throw new ArgumentException("补丁文件路径不能为空。", "zipPath");
            }

            if (!File.Exists(zipPath))
            {
                throw new FileNotFoundException("补丁文件不存在。", zipPath);
            }

            PatchPackageAnalysis result = new PatchPackageAnalysis();
            Dictionary<string, Dictionary<string, PatchPackageEntry>> groups =
                new Dictionary<string, Dictionary<string, PatchPackageEntry>>(StringComparer.OrdinalIgnoreCase);

            using (ZipArchive archive = ZipFile.OpenRead(zipPath))
            {
                foreach (ZipArchiveEntry entry in archive.Entries)
                {
                    if (string.IsNullOrEmpty(entry.Name))
                    {
                        continue;
                    }

                    string fileName = Path.GetFileName(entry.Name);
                    if (fileName.Equals("winhttp.dll", StringComparison.OrdinalIgnoreCase))
                    {
                        if (result.FontDll == null)
                        {
                            result.FontDll = CreateEntry(entry, ".dll");
                        }
                        continue;
                    }

                    string extension = Path.GetExtension(fileName).ToLowerInvariant();
                    if (!IsPatchExtension(extension))
                    {
                        continue;
                    }

                    string stem = Path.GetFileNameWithoutExtension(fileName);
                    Dictionary<string, PatchPackageEntry> group;
                    if (!groups.TryGetValue(stem, out group))
                    {
                        group = new Dictionary<string, PatchPackageEntry>(StringComparer.OrdinalIgnoreCase);
                        groups.Add(stem, group);
                    }

                    if (group.ContainsKey(extension))
                    {
                        result.ErrorMessage = "压缩包内存在重名补丁文件：" + fileName;
                        return result;
                    }
                    group.Add(extension, CreateEntry(entry, extension));
                }
            }

            List<string> errors = new List<string>();
            if (PatchLibrary.Prefixes.All(p => groups.ContainsKey(p.TrimEnd('.'))))
                errors.Add("压缩包同时含有 _P 和 _1_P 两套汉化，请选择单独的汉化包。");
            foreach (KeyValuePair<string, Dictionary<string, PatchPackageEntry>> item in groups)
            {
                Dictionary<string, PatchPackageEntry> group = item.Value;
                bool hasPak = group.ContainsKey(".pak");
                bool hasUcas = group.ContainsKey(".ucas");
                bool hasUtoc = group.ContainsKey(".utoc");

                if (hasUcas || hasUtoc || PatchLibrary.Prefixes.Contains(item.Key + ".", StringComparer.OrdinalIgnoreCase))
                {
                    List<string> missing = new List<string>();
                    if (!hasPak) missing.Add(".pak");
                    if (!hasUcas) missing.Add(".ucas");
                    if (!hasUtoc) missing.Add(".utoc");

                    if (missing.Count > 0)
                    {
                        errors.Add(string.Format("补丁组 {0} 缺少 {1}", item.Key, string.Join("、", missing)));
                        continue;
                    }
                }

                AddIfPresent(result.PatchFiles, group, ".pak");
                AddIfPresent(result.PatchFiles, group, ".ucas");
                AddIfPresent(result.PatchFiles, group, ".utoc");
            }

            if (errors.Count > 0)
            {
                result.IsValid = false;
                result.ErrorMessage = string.Join(Environment.NewLine, errors);
                result.PatchFiles.Clear();
                return result;
            }

            if (result.PatchFiles.Count == 0 && result.FontDll == null)
            {
                result.IsValid = false;
                result.ErrorMessage = "压缩包中未找到可安装的汉化补丁文件。";
                return result;
            }

            result.IsValid = true;
            return result;
        }

        private static bool IsPatchExtension(string extension)
        {
            foreach (string candidate in PatchExtensions)
            {
                if (extension.Equals(candidate, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }
            return false;
        }

        private static PatchPackageEntry CreateEntry(ZipArchiveEntry entry, string extension)
        {
            return new PatchPackageEntry
            {
                ArchivePath = entry.FullName,
                FileName = Path.GetFileName(entry.Name),
                Extension = extension
            };
        }

        private static void AddIfPresent(
            ICollection<PatchPackageEntry> target,
            IDictionary<string, PatchPackageEntry> group,
            string extension)
        {
            PatchPackageEntry entry;
            if (group.TryGetValue(extension, out entry))
            {
                target.Add(entry);
            }
        }
    }

    public sealed class PatchInstallationResult
    {
        public PatchInstallationResult()
        {
            InstalledFiles = new List<string>();
            DeletedFiles = new List<string>();
        }

        public int InstalledCount
        {
            get { return InstalledFiles.Count; }
        }

        public int DeletedCount
        {
            get { return DeletedFiles.Count; }
        }

        public List<string> InstalledFiles { get; private set; }
        public List<string> DeletedFiles { get; private set; }
        public string BackupDirectory { get; internal set; }
    }

    public sealed class PatchInstallProgress
    {
        public int CompletedFiles { get; set; }
        public int TotalFiles { get; set; }
        public string FileName { get; set; }
    }

    public static class PatchPackageInstaller
    {
        public static PatchInstallationResult Install(
            string zipPath,
            string gamePath,
            PatchPackageAnalysis analysis,
            Action<PatchInstallProgress> reportProgress = null,
            PatchVariant expected = null)
        {
            if (analysis == null)
            {
                throw new ArgumentNullException("analysis");
            }

            if (!analysis.IsValid)
            {
                throw new InvalidDataException(analysis.ErrorMessage ?? "补丁包无效。待安装文件未写入游戏目录。");
            }

            if (!File.Exists(zipPath))
            {
                throw new FileNotFoundException("补丁文件不存在。", zipPath);
            }

            if (string.IsNullOrWhiteSpace(gamePath) || !Directory.Exists(gamePath))
            {
                throw new DirectoryNotFoundException("ARK 游戏目录不存在。" + Environment.NewLine + gamePath);
            }

            PatchLibrary.RequireGameClosed(gamePath);
            var parent = Path.Combine(gamePath, "ShooterGame");
            Directory.CreateDirectory(parent);
            using (PatchLibrary.LockPatches(parent))
                return InstallLocked(zipPath, gamePath, analysis, reportProgress, expected);
        }

        private static PatchInstallationResult InstallLocked(string zipPath, string gamePath,
            PatchPackageAnalysis analysis, Action<PatchInstallProgress> reportProgress, PatchVariant expected)
        {
            string temporaryDirectory = Path.Combine(
                Path.GetTempPath(),
                "GuguToolboxPatch",
                Guid.NewGuid().ToString("N"));

            Directory.CreateDirectory(temporaryDirectory);

            string fontTargetPath = null;
            string fontRollbackPath = null;
            string fontBackupPath = null;
            bool fontBackupCreated = false;
            bool fontInstallStarted = false;
            bool retainBackup = false;
            var removed = new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase);
            int completedFiles = 0;
            int totalFiles = analysis.PatchFiles.Count + (analysis.FontDll == null ? 0 : 1);
            List<string> writtenPatchPaths = new List<string>();

            try
            {
                Dictionary<string, string> stagedPatchFiles = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                string stagedFontDll = null;

                using (ZipArchive archive = ZipFile.OpenRead(zipPath))
                {
                    foreach (PatchPackageEntry patchFile in analysis.PatchFiles)
                    {
                        string stagedPath = Path.Combine(temporaryDirectory, patchFile.FileName);
                        ExtractEntry(archive, patchFile, stagedPath);
                        stagedPatchFiles.Add(patchFile.FileName, stagedPath);
                    }

                    if (analysis.FontDll != null)
                    {
                        stagedFontDll = Path.Combine(temporaryDirectory, "winhttp.dll");
                        ExtractEntry(archive, analysis.FontDll, stagedFontDll);
                    }
                }

                PatchInstallationResult result = new PatchInstallationResult();
                string paksFolder = Path.Combine(gamePath, "ShooterGame", "Content", "Paks");
                string binariesFolder = Path.Combine(gamePath, "ShooterGame", "Binaries", "Win64");

                PatchLibrary.RequireGameClosed(gamePath);
                if (stagedPatchFiles.Count > 0)
                {
                    Directory.CreateDirectory(paksFolder);
                    if (analysis.HasTranslationGroup)
                    {
                        // Only move a GUGU installation explicitly confirmed by the user.
                        var current = PatchLibrary.Inspect(gamePath, expected == null ? new PatchVariant[0] : new[] { expected });
                        if (current != expected) throw new IOException("游戏目录已变化，请重新检测。");
                        PatchLibrary.RequireGameClosed(gamePath);
                        if (current != null)
                        {
                            result.BackupDirectory = PatchLibrary.BackupPath(Path.Combine(gamePath, "ShooterGame"));
                            Directory.CreateDirectory(result.BackupDirectory);
                            foreach (var ext in PatchLibrary.Extensions)
                            {
                                var file = PatchLibrary.Prefix + ext;
                                var path = Path.Combine(paksFolder, file);
                                var backup = Path.Combine(result.BackupDirectory, file);
                                File.Move(path, backup);
                                removed.Add(path, backup);
                            }
                        }
                    }

                    foreach (KeyValuePair<string, string> patchFile in stagedPatchFiles)
                    {
                        string targetPath = Path.Combine(paksFolder, patchFile.Key);
                        using (var input = File.OpenRead(patchFile.Value))
                        using (var output = new FileStream(targetPath,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                        {
                            writtenPatchPaths.Add(targetPath);
                            input.CopyTo(output);
                        }
                        result.InstalledFiles.Add(patchFile.Key);
                        completedFiles++;
                        ReportProgress(reportProgress, completedFiles, totalFiles, patchFile.Key);
                    }
                }

                if (stagedFontDll != null)
                {
                    Directory.CreateDirectory(binariesFolder);
                    fontTargetPath = Path.Combine(binariesFolder, "winhttp.dll");
                    fontBackupPath = fontTargetPath + ".backup";

                    if (File.Exists(fontTargetPath))
                    {
                        fontRollbackPath = Path.Combine(temporaryDirectory, "rollback", "winhttp.dll");
                        Directory.CreateDirectory(Path.GetDirectoryName(fontRollbackPath));
                        File.Copy(fontTargetPath, fontRollbackPath, true);

                        if (!File.Exists(fontBackupPath))
                        {
                            File.Copy(fontTargetPath, fontBackupPath, true);
                            fontBackupCreated = true;
                        }
                    }

                    fontInstallStarted = true;
                    File.Copy(stagedFontDll, fontTargetPath, true);
                    result.InstalledFiles.Add("winhttp.dll");
                    completedFiles++;
                    ReportProgress(reportProgress, completedFiles, totalFiles, "winhttp.dll");
                }

                if (analysis.HasTranslationGroup)
                    PatchLibrary.RecordLocal(gamePath, zipPath, stagedPatchFiles);
                return result;
            }
            catch (Exception failure)
            {
                // Never infer changes from a partially populated backup directory.
                var errors = new List<Exception>();
                foreach (var path in writtenPatchPaths)
                {
                    try { File.Delete(path); }
                    catch (Exception ex) { errors.Add(ex); }
                }
                foreach (var original in removed)
                {
                    try { File.Move(original.Value, original.Key); }
                    catch (Exception ex) { errors.Add(ex); }
                }
                if (fontInstallStarted)
                {
                    try { RestoreFontFile(fontTargetPath, fontRollbackPath, fontInstallStarted, fontBackupPath, fontBackupCreated); }
                    catch (Exception ex) { errors.Add(ex); }
                }
                if (errors.Count > 0)
                {
                    retainBackup = true;
                    errors.Insert(0, failure);
                    var backups = removed.Values.Select(Path.GetDirectoryName).Distinct().Concat(new[] { temporaryDirectory });
                    throw new IOException("回滚未完成，请检查备份目录 " + string.Join("、", backups), new AggregateException(errors));
                }
                throw;
            }
            finally
            {
                if (!retainBackup && Directory.Exists(temporaryDirectory))
                {
                    try { Directory.Delete(temporaryDirectory, true); }
                    catch (IOException ex) { System.Diagnostics.Trace.WriteLine(ex.Message); }
                    catch (UnauthorizedAccessException ex) { System.Diagnostics.Trace.WriteLine(ex.Message); }
                }
            }
        }

        private static void ExtractEntry(ZipArchive archive, PatchPackageEntry selectedEntry, string targetPath)
        {
            ZipArchiveEntry archiveEntry = null;
            foreach (ZipArchiveEntry candidate in archive.Entries)
            {
                if (candidate.FullName.Equals(selectedEntry.ArchivePath, StringComparison.Ordinal))
                {
                    archiveEntry = candidate;
                    break;
                }
            }

            if (archiveEntry == null)
            {
                throw new InvalidDataException("压缩包内容已变化，找不到文件：" + selectedEntry.ArchivePath);
            }

            using (Stream input = archiveEntry.Open())
            using (FileStream output = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                input.CopyTo(output);
            }
        }

        private static void ReportProgress(
            Action<PatchInstallProgress> reportProgress,
            int completedFiles,
            int totalFiles,
            string fileName)
        {
            if (reportProgress == null)
            {
                return;
            }

            reportProgress(new PatchInstallProgress
            {
                CompletedFiles = completedFiles,
                TotalFiles = totalFiles,
                FileName = fileName
            });
        }

        private static void RestoreFontFile(
            string fontTargetPath,
            string fontRollbackPath,
            bool fontInstallStarted,
            string fontBackupPath,
            bool fontBackupCreated)
        {
            if (!string.IsNullOrEmpty(fontRollbackPath) && File.Exists(fontRollbackPath))
            {
                if (File.Exists(fontTargetPath))
                {
                    File.Delete(fontTargetPath);
                }
                File.Copy(fontRollbackPath, fontTargetPath, true);
            }
            else if (fontInstallStarted && !string.IsNullOrEmpty(fontTargetPath) && File.Exists(fontTargetPath))
            {
                File.Delete(fontTargetPath);
            }

            if (fontBackupCreated && !string.IsNullOrEmpty(fontBackupPath) && File.Exists(fontBackupPath))
            {
                File.Delete(fontBackupPath);
            }
        }
    }
}
