using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace GuguToolbox
{
    public class PatchAsset
    {
        public string File { get; set; }
        public long Size { get; set; }
        public string Sha256 { get; set; }

        public virtual void Validate()
        {
            if (Size <= 0 || Size > 1024L * 1024 * 1024 || !IsHash(Sha256) ||
                !new[] {"core","text","font"}.Any(kind => File == $"GUGU-{kind}-{Sha256}.zip"))
                throw new InvalidDataException("汉化组件清单无效。");
        }

        protected static bool IsHash(string text)
        {
            return text != null && Regex.IsMatch(text, @"\A[0-9a-f]{64}\z");
        }
    }

    public sealed class PatchVariant : PatchAsset
    {
        public string Version { get; set; }
        public string Edition { get; set; }
        public string Font { get; set; }
        public string EditionName { get; set; }
        public string FontName { get; set; }
        public string EditionLabel => Edition == "Standard" ? "普通中文" :
            Edition == "Bilingual" ? "恐龙物品双语" : EditionName;
        public string FontLabel => Font == "Noto" ? "Noto Sans SC Medium" :
            Font == "YunQ" ? "抖音美好体" : FontName;
        public PatchParts Parts { get; set; }
        public Dictionary<string, string> Hashes { get; set; }

        public string Label()
        {
            return "V" + Version + "  ·  " + EditionLabel + "  ·  " + FontLabel;
        }

        private static bool ValidOption(string id, string label)
        {
            return Regex.IsMatch(id ?? "", @"\A[A-Za-z][A-Za-z0-9_]{0,31}\z") &&
                !string.IsNullOrWhiteSpace(label) && label.Length <= 40 &&
                !Regex.IsMatch(label, @"[\p{Cc}\p{Cf}]");
        }

        public override void Validate()
        {
            System.Version parsed;
            if (!System.Version.TryParse(Version, out parsed) || parsed.ToString() != Version ||
                !ValidOption(Edition, EditionLabel) || !ValidOption(Font, FontLabel) ||
                File != $"GUGU-{Version}-{Edition}-{Font}.zip" || Size <= 0 || Size > 1024L * 1024 * 1024 ||
                !IsHash(Sha256) || Hashes == null || Hashes.Count != 3 ||
                PatchLibrary.Extensions.Any(ext => !Hashes.ContainsKey(ext) || !IsHash(Hashes[ext])))
                throw new InvalidDataException("汉化版本清单中的文件名、大小或校验值无效。");
            Parts?.Validate();
        }
    }

    public static class PatchCatalog
    {
        private const int CatalogLimit = 1024 * 1024;
        private const string Release = "https://github.com/GUGU183412/GUGU-ARKToolbox/releases/download/patches/";
        private static readonly HttpClient Client = new HttpClient
        {
            Timeout = TimeSpan.FromSeconds(40),
            MaxResponseContentBufferSize = CatalogLimit
        };

        public static readonly string Folder = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Patches");
        internal static readonly string Cache = Path.Combine(Path.GetDirectoryName(ToolboxSettings.DefaultSettingsPath), "Patches");

        public static PatchVariant[] Parse(string json)
        {
            var packages = new JavaScriptSerializer().Deserialize<PatchVariant[]>(json);
            if (packages == null || packages.Length == 0 || packages.Any(p => p == null))
                throw new InvalidDataException("汉化清单为空或格式错误。");
            foreach (var package in packages)
                package.Validate();
            if (packages.Select(p => p.File).Distinct(StringComparer.OrdinalIgnoreCase).Count() != packages.Length ||
                packages.GroupBy(p => new { p.Version, p.Edition }).Any(g => g.Select(p => p.EditionLabel).Distinct().Count() != 1) ||
                packages.GroupBy(p => new { p.Version, p.Font }).Any(g => g.Select(p => p.FontLabel).Distinct().Count() != 1))
                throw new InvalidDataException("汉化清单含重复组合或名称不一致。");
            return packages.OrderByDescending(p => new Version(p.Version)).ToArray();
        }

        private static IEnumerable<PatchVariant> EmbeddedPackages()
        {
            using (var stream = typeof(PatchCatalog).Assembly.GetManifestResourceStream("GuguToolbox.Patches.catalog.json"))
            {
                if (stream == null) throw new InvalidDataException("工具箱缺少内置汉化清单。");
                using (var reader = new StreamReader(stream)) return Parse(reader.ReadToEnd());
            }
        }

        internal static IEnumerable<PatchVariant> History(string folder, string cache)
        {
            var files = new List<string>();
            if (Directory.Exists(cache)) files.AddRange(Directory.GetFiles(cache, "catalog-*.json").OrderByDescending(File.GetLastWriteTimeUtc));
            files.Add(Path.Combine(folder, "catalog.json"));
            var items = new List<PatchVariant>();
            foreach (var file in files)
            {
                try
                {
                    if (File.Exists(file) && new FileInfo(file).Length <= CatalogLimit)
                        items.AddRange(Parse(File.ReadAllText(file)));
                }
                catch (Exception ex) { System.Diagnostics.Trace.WriteLine(ex.Message); }
            }
            // Keep the built-in choices available offline, even with a partial online update.
            items.AddRange(EmbeddedPackages());
            return items.OrderByDescending(p => new Version(p.Version))
                .GroupBy(p => p.File + ":" + p.Sha256, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.FirstOrDefault(p => p.Parts != null) ?? g.First());
        }

        public static IEnumerable<PatchVariant> Known() => History(Folder,Cache)
            .GroupBy(p => p.File, StringComparer.OrdinalIgnoreCase).Select(g => g.First());

        internal static void SaveCatalog(string cache, string json)
        {
            // Keep previous combinations and installation hashes when a release is updated in parts.
            byte[] data = System.Text.Encoding.UTF8.GetBytes(json);
            if (data.Length > CatalogLimit) throw new InvalidDataException("汉化清单过大。");
            Directory.CreateDirectory(cache);
            string file = Path.Combine(cache, "catalog-" + Digest(new MemoryStream(data)) + ".json");
            string temp = file + "." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllBytes(temp,data);
                if (File.Exists(file)) File.Replace(temp, file, null);
                else File.Move(temp, file);
            }
            finally { File.Delete(temp); }
        }

        public static async Task<PatchVariant[]> CheckAsync(CancellationToken token)
        {
            using (var response = await Client.GetAsync(Release + "catalog.json", token).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();
                var json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                var packages = Parse(json);
                token.ThrowIfCancellationRequested();
                SaveCatalog(Cache,json);
                return packages;
            }
        }

        // Memoize for display only. Fetch and installation recheck the bytes they consume.
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string,Tuple<DateTime,long,string>> Hashes =
            new System.Collections.Concurrent.ConcurrentDictionary<string,Tuple<DateTime,long,string>>(StringComparer.OrdinalIgnoreCase);

        internal static bool Matches(PatchAsset package, string path, bool refresh = false)
        {
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists || info.Length != package.Size) return false;
                Tuple<DateTime,long,string> previous;
                if (!refresh && Hashes.TryGetValue(path,out previous) &&
                    previous.Item1 == info.LastWriteTimeUtc && previous.Item2 == info.Length)
                    return previous.Item3 == package.Sha256;
                using (var stream = File.OpenRead(path))
                {
                    string actual = Digest(stream);
                    Hashes[path] = Tuple.Create(info.LastWriteTimeUtc, info.Length, actual);
                    return actual == package.Sha256;
                }
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        internal static string VerifiedPath(PatchAsset package, bool refresh = false)
        {
            if (package == null) return null;
            package.Validate();
            string cached = Path.Combine(Cache, package.Sha256 + ".zip");
            if (Matches(package,cached,refresh)) return cached;
            string bundled = Path.Combine(Folder,package.File);
            return Matches(package,bundled,refresh) ? bundled : null;
        }

        public static string LocalPath(PatchAsset package) =>
            VerifiedPath(package) ?? Path.Combine(Cache, package.Sha256 + ".zip");

        public static bool Available(PatchAsset package) => VerifiedPath(package) != null;

        // Older toolboxes cached whole ZIPs. Never fetch one as a substitute for a missing component.
        internal static string OfflineFallback(PatchVariant target, PatchAsset[] needed)
        {
            return target?.Parts != null && needed.Any(a => !Available(a)) ? VerifiedPath(target) : null;
        }

        internal static PatchVariant[] LoadOptions()
        {
            var options = Known().ToArray();
            foreach (var package in options)
            {
                var components = PatchParts.Required(package,null).Select(Available).ToArray();
                if (package.Parts != null && components.Contains(false)) VerifiedPath(package);
            }
            return options;
        }

        internal static PatchVariant MatchLocalZip(string path, IEnumerable<PatchVariant> known)
        {
            var named = known.FirstOrDefault(p => string.Equals(p.File, Path.GetFileName(path), StringComparison.OrdinalIgnoreCase));
            if (named != null) return named; // Stage rejects renamed or corrupt content under a reserved filename.
            long length = new FileInfo(path).Length;
            return known.FirstOrDefault(p => p.Size == length && Matches(p,path));
        }

        internal static string Digest(Stream stream)
        {
            using (var hash = SHA256.Create())
                return BitConverter.ToString(hash.ComputeHash(stream)).Replace("-", "").ToLowerInvariant();
        }

        public static async Task<string> FetchAsync(PatchAsset package, IProgress<int> progress, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            string local = VerifiedPath(package, true);
            token.ThrowIfCancellationRequested();
            if (local != null) return local;

            Directory.CreateDirectory(Cache);
            string destination = Path.Combine(Cache, package.Sha256 + ".zip");
            string temp = Path.Combine(Cache, Guid.NewGuid().ToString("N") + ".part");
            try
            {
                using (var timeout = CancellationTokenSource.CreateLinkedTokenSource(token))
                {
                    timeout.CancelAfter(TimeSpan.FromMinutes(20));
                    using (var response = await Client.GetAsync(Release + package.File,
                        HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false))
                    {
                        response.EnsureSuccessStatusCode();
                        using (var input = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                        using (timeout.Token.Register(input.Dispose))
                        using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
                        {
                            var buffer = new byte[81920];
                            int previous = -1;
                            int read;
                            while ((read = await input.ReadAsync(buffer, 0, buffer.Length, timeout.Token).ConfigureAwait(false)) > 0)
                            {
                                if (output.Position + read > package.Size)
                                    throw new InvalidDataException("下载大小超出清单记录。");
                                output.Write(buffer, 0, read);
                                int percent = (int)(output.Position * 100 / package.Size);
                                if (percent != previous)
                                    progress?.Report(percent);
                                previous = percent;
                            }
                            output.Position = 0;
                            if (output.Length != package.Size || Digest(output) != package.Sha256)
                                throw new InvalidDataException("汉化包下载不完整或校验失败，请重新下载。");
                        }
                    }
                }
                token.ThrowIfCancellationRequested();
                if (File.Exists(destination))
                    File.Replace(temp, destination, null);
                else
                    File.Move(temp, destination);
                var info = new FileInfo(destination);
                Hashes[destination] = Tuple.Create(info.LastWriteTimeUtc, package.Size, package.Sha256);
                return destination;
            }
            finally
            {
                File.Delete(temp);
            }
        }
    }
}
