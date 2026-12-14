using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace GuguToolbox
{
    internal sealed class ResourceArea
    {
        public string Name, Color;
        public double Lat, Lon;
        public string Coordinates => string.Format(CultureInfo.InvariantCulture, "{0:F1}, {1:F1}", Lat, Lon);
    }

    internal sealed class MapData
    {
        public byte[] Chart;
        public readonly List<ResourceArea> Areas = new List<ResourceArea>();

        internal static MapData Read(byte[] bytes)
        {
            if (bytes.Length != MapManifest.Size) throw new InvalidDataException("地图包大小异常");
            using (var sha = SHA256.Create())
                if (!BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "")
                    .Equals(MapManifest.Digest, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException("地图包校验失败");

            var map = new MapData();
            using (var zip = new ZipArchive(new MemoryStream(bytes), ZipArchiveMode.Read))
            {
                using (var stream = zip.GetEntry("chart.jpg").Open())
                using (var output = new MemoryStream())
                {
                    stream.CopyTo(output);
                    map.Chart = output.ToArray();
                }
                using (var reader = new StreamReader(zip.GetEntry("areas.csv").Open()))
                {
                    reader.ReadLine();
                    string line;
                    while ((line = reader.ReadLine()) != null)
                    {
                        var cells = line.Split(',');
                        var area = new ResourceArea {
                            Name = cells[0], Color = cells[1],
                            Lat = double.Parse(cells[2], CultureInfo.InvariantCulture),
                            Lon = double.Parse(cells[3], CultureInfo.InvariantCulture)
                        };
                        if (!(area.Lat >= 0 && area.Lat <= 100 && area.Lon >= 0 && area.Lon <= 100))
                            throw new InvalidDataException("坐标超出地图范围");
                        map.Areas.Add(area);
                    }
                }
            }
            if (map.Areas.Count != MapManifest.Areas || map.Areas.Select(a=>a.Name).Distinct().Count() != MapManifest.Kinds)
                throw new InvalidDataException("资源列表不完整");
            return map;
        }
    }

    internal sealed class MapCache
    {
        private readonly string path;
        private readonly string localSource;
        private readonly Uri address;
        private static readonly HttpClient Client = new HttpClient { Timeout = TimeSpan.FromSeconds(50) };
        public bool Local => localSource != null;
        public bool Exists => File.Exists(path);

        public static MapCache Create()
        {
            string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "GuguToolbox", "Maps");
            string folder = Path.GetDirectoryName(typeof(MapCache).Assembly.Location);
            string source = Path.Combine(folder, "MapSource.txt");
            string bundled = Path.Combine(folder, "Maps", MapManifest.FileName);
            string local = File.Exists(bundled) ? bundled : File.Exists(source) ? File.ReadAllText(source).Trim() : null;
            return new MapCache(root, local, new Uri("https://github.com/GUGU183412/GUGU-ARKToolbox/releases/download/v0.1.9/" + MapManifest.FileName));
        }

        internal MapCache(string root, string local, Uri url)
        {
            if (url.Scheme != Uri.UriSchemeHttps && !(url.IsLoopback && url.Scheme == Uri.UriSchemeHttp))
                throw new ArgumentException("地图包需要 HTTPS 地址");
            path = Path.Combine(root, MapManifest.FileName);
            localSource = local;
            address = url;
        }

        private static byte[] ReadFile(string file)
        {
            using (var stream = File.OpenRead(file))
            {
                if (stream.Length != MapManifest.Size) throw new InvalidDataException("地图包大小异常");
                using (var reader = new BinaryReader(stream)) return reader.ReadBytes(MapManifest.Size);
            }
        }

        public MapData Open() => MapData.Read(ReadFile(path));
        public void Remove() => File.Delete(path);

        public async Task<MapData> Fetch()
        {
            byte[] bytes;
            if (Local)
                bytes = ReadFile(localSource);
            else
            {
                using (var response = await Client.GetAsync(address, HttpCompletionOption.ResponseHeadersRead).ConfigureAwait(false))
                {
                    response.EnsureSuccessStatusCode();
                    if (response.RequestMessage.RequestUri.Scheme != "https" && !address.IsLoopback)
                        throw new InvalidDataException("下载地址不安全");
                    using (var stream = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    {
                        stream.ReadTimeout = 15000;
                        bytes = new byte[MapManifest.Size];
                        int read = 0;
                        while (read < bytes.Length)
                        {
                            int amount = stream.Read(bytes, read, bytes.Length - read);
                            if (amount == 0) throw new InvalidDataException("地图包下载不完整");
                            read += amount;
                        }
                        if (stream.ReadByte() != -1) throw new InvalidDataException("地图包大小异常");
                    }
                }
            }
            var map = MapData.Read(bytes);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
            try
            {
                File.WriteAllBytes(temp, bytes);
                if (Exists) File.Replace(temp, path, null);
                else File.Move(temp, path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
            return map;
        }
    }
}
