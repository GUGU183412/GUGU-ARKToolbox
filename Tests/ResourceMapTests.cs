using System;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading.Tasks;

namespace GuguToolbox.PatchTests
{
    internal static partial class Program
    {
        private static string MapPackage => Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,
            "..", "..", "..", "Maps", MapManifest.FileName));

        private static void WithMap(Action<string> action)
        {
            var folder = Path.Combine(Path.GetTempPath(), "GuguMapTest-" + Guid.NewGuid().ToString("N"));
            try { action(folder); }
            finally { if (Directory.Exists(folder)) Directory.Delete(folder,true); }
        }

        private static void TestMapCache()
        {
            WithMap(folder => {
                var url = new Uri("https://example.invalid/maps");
                var cache = new MapCache(folder, MapPackage, url);
                AssertTrue(!cache.Exists && !Directory.Exists(folder),"no files before request");
                var data = cache.Fetch().GetAwaiter().GetResult();
                AssertEqual(26, data.Areas.Count, "areas");
                AssertEqual(13, data.Areas.Select(a=>a.Name).Distinct().Count(), "resources");
                AssertTrue(data.Areas.Any(a=>a.Name=="富金属矿" && a.Coordinates=="45.6, 54.2"), "lat before lon");
                var offline = new MapCache(folder, null, url);
                AssertTrue(offline.Open().Chart.Length>1000,"read image offline");
                offline.Remove();
                AssertTrue(!cache.Exists,"removed cached package");
            });
        }

        private static void TestMapIntegrity()
        {
            WithMap(folder => {
                var url = new Uri("https://example.invalid/maps");
                var cache = new MapCache(folder, MapPackage, url);
                cache.Fetch().GetAwaiter().GetResult();
                var wrong = File.ReadAllBytes(MapPackage);
                wrong[100] ^= 1;
                string bad = Path.Combine(folder,"bad.map");
                File.WriteAllBytes(bad,wrong);
                bool rejected = false;
                try { new MapCache(folder,bad,url).Fetch().GetAwaiter().GetResult(); }
                catch(InvalidDataException) { rejected = true; }
                AssertTrue(rejected && cache.Open().Areas.Count==26,"failed update leaves cache intact");
                File.WriteAllBytes(Path.Combine(folder,MapManifest.FileName),wrong);
                try { cache.Open(); throw new Exception("accepted invalid offline file"); }
                catch(InvalidDataException) { }
                cache.Fetch().GetAwaiter().GetResult();
                AssertTrue(cache.Open().Areas.Count==26,"damaged cache repaired");
            });
        }

        private static void TestMapNetwork()
        {
            WithMap(folder => {
                var bytes = File.ReadAllBytes(MapPackage);
                foreach(bool truncated in new[] {true,false})
                {
                    var listener = new TcpListener(IPAddress.Loopback,0);
                    listener.Start();
                    try
                    {
                        var url = new Uri("http://" + listener.LocalEndpoint + "/dragontopia");
                        var serve = Task.Run(() => {
                            using(var client = listener.AcceptTcpClient())
                            using(var stream = client.GetStream())
                            using(var reader = new StreamReader(stream,Encoding.ASCII))
                            {
                                stream.ReadTimeout=5000;
                                while(!string.IsNullOrEmpty(reader.ReadLine())) { }
                                int size = truncated ? 1000 : bytes.Length;
                                var header = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nConnection: close\r\nContent-Length: " + size + "\r\n\r\n");
                                stream.Write(header,0,header.Length);
                                stream.Write(bytes,0,size);
                            }
                        });
                        var cache = new MapCache(folder,null,url);
                        try { cache.Fetch().GetAwaiter().GetResult(); }
                        catch(InvalidDataException) when(truncated) { }
                        serve.GetAwaiter().GetResult();
                        AssertTrue(truncated ? !cache.Exists : cache.Open().Areas.Count==26,"only publish full verified file");
                    }
                    finally { listener.Stop(); }
                }
            });
        }
    }
}
