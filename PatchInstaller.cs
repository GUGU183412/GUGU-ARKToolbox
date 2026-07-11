using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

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

                    if (!group.ContainsKey(extension))
                    {
                        group.Add(extension, CreateEntry(entry, extension));
                    }
                }
            }

            List<string> errors = new List<string>();
            foreach (KeyValuePair<string, Dictionary<string, PatchPackageEntry>> item in groups)
            {
                Dictionary<string, PatchPackageEntry> group = item.Value;
                bool hasPak = group.ContainsKey(".pak");
                bool hasUcas = group.ContainsKey(".ucas");
                bool hasUtoc = group.ContainsKey(".utoc");

                if (hasUcas || hasUtoc)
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
}
