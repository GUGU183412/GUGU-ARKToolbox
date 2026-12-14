using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace GuguToolbox
{
    // Each positive length consumes a slice of translation data. A negative
    // length repeats the same compressed font entry at that location.
    public sealed class PatchParts
    {
        public PatchAsset Core { get; set; }
        public PatchAsset Text { get; set; }
        public PatchAsset Typeface { get; set; }
        public int[] Layout { get; set; }
        public string Index { get; set; }

        public void Validate()
        {
            if (Core == null || Text == null || Typeface == null ||
                Core.File != $"GUGU-core-{Core.Sha256}.zip" ||
                Text.File != $"GUGU-text-{Text.Sha256}.zip" ||
                Typeface.File != $"GUGU-font-{Typeface.Sha256}.zip" ||
                Layout == null || Layout.Length == 0 || Layout.Length > 1024 ||
                Layout.Any(x => x==0) || Layout.Where(x=>x<0).Distinct().Count()!=1 ||
                Layout.Sum(x=>Math.Abs((long)x)) > 256L*1024*1024 ||
                Layout.Where(x=>x>0).Sum(x=>(long)x) == 0 ||
                string.IsNullOrWhiteSpace(Index) || Index.Length > 65536)
                throw new InvalidDataException("汉化组件布局无效。");
            Core.Validate();
            Text.Validate();
            Typeface.Validate();
            try { Convert.FromBase64String(Index); }
            catch (FormatException) { throw new InvalidDataException("汉化索引无效。"); }
        }

        internal static IEnumerable<PatchAsset> Required(PatchVariant target, PatchVariant current)
        {
            if (target.Parts == null) { yield return target; yield break; }
            var parts = target.Parts;
            if (current == null || target.Hashes["ucas"] != current.Hashes["ucas"] ||
                target.Hashes["utoc"] != current.Hashes["utoc"]) yield return parts.Core;
            if (parts.Text.Sha256 != current?.Parts?.Text.Sha256) yield return parts.Text;
            if (parts.Typeface.Sha256 != current?.Parts?.Typeface.Sha256) yield return parts.Typeface;
        }

        private static void ReadExact(Stream stream, byte[] bytes, int offset, int size)
        {
            while (size > 0)
            {
                int n = stream.Read(bytes,offset,size);
                if (n == 0) throw new InvalidDataException("组件数据不完整。");
                offset += n;
                size -= n;
            }
        }

        private static void ReadZip(PatchAsset part, string path, Action<ZipArchive> read)
        {
            using (var input = File.OpenRead(path))
            {
                if (input.Length != part.Size || PatchCatalog.Digest(input) != part.Sha256)
                    throw new InvalidDataException("组件校验失败，请重新下载。");
                input.Position = 0;
                using (var archive = new ZipArchive(input,ZipArchiveMode.Read)) read(archive);
            }
        }

        private static void ReadBlock(PatchAsset asset, string path, string name, byte[] bytes)
        {
            ReadZip(asset,path,zip => {
                var entry = zip.GetEntry(name);
                if (entry == null || entry.Length != bytes.Length)
                    throw new InvalidDataException("组件长度与清单不一致。");
                using (var stream = entry.Open()) ReadExact(stream,bytes,0,bytes.Length);
            });
        }

        internal void Stage(string prefix, string work, PatchVariant target, PatchVariant current,
            Func<PatchAsset,string> resolve)
        {
            target.Validate();
            var needed = Required(target,current).ToList();
            if (needed.Contains(Core))
                ReadZip(Core,resolve(Core),zip => {
                    foreach (var ext in new[] {"ucas","utoc"})
                    {
                        var item = zip.GetEntry(Path.GetFileName(prefix)+ext);
                        if (item == null || item.Length <= 0 || item.Length > 1024L*1024*1024)
                            throw new InvalidDataException("公共文件缺失或过大。");
                        item.ExtractToFile(Path.Combine(work,"new."+ext));
                    }
                });
            var text = new byte[Layout.Where(n=>n>0).Sum()];
            var font = new byte[-Layout.First(n=>n<0)];
            bool reuseText = !needed.Contains(Text), reuseFont = !needed.Contains(Typeface);
            if (reuseText || reuseFont)
            {
                // The final PAK hash is checked before touching any existing file.
                using (var old = File.OpenRead(prefix+"pak"))
                {
                    int cursor = 0;
                    bool copied = false;
                    foreach (int n in current.Parts.Layout)
                    {
                        if (n>0 && reuseText)
                        {
                            ReadExact(old,text,cursor,n);
                            cursor+=n;
                        }
                        else if (n<0 && reuseFont && !copied)
                        {
                            if (-n != font.Length) throw new InvalidDataException("字体长度不匹配。");
                            ReadExact(old,font,0,font.Length);
                            copied = true;
                        }
                        else old.Seek(Math.Abs(n),SeekOrigin.Current);
                    }
                }
            }
            if (!reuseText) ReadBlock(Text,resolve(Text),"text.bin",text);
            if (!reuseFont) ReadBlock(Typeface,resolve(Typeface),"font.bin",font);
            using (var output = File.Create(Path.Combine(work,"new.pak")))
            {
                int cursor = 0;
                foreach(int n in Layout)
                {
                    if (n<0) output.Write(font,0,font.Length);
                    else { output.Write(text,cursor,n); cursor+=n; }
                }
                using (var index = new GZipStream(new MemoryStream(Convert.FromBase64String(Index)),CompressionMode.Decompress))
                {
                    var buffer = new byte[8192];
                    int total=0, count;
                    while ((count=index.Read(buffer,0,buffer.Length))>0)
                    {
                        total+=count;
                        if (total>1024*1024) throw new InvalidDataException("索引过大。");
                        output.Write(buffer,0,count);
                    }
                }
            }
            foreach(var ext in PatchLibrary.Extensions)
            {
                if (ext!="pak" && !needed.Contains(Core)) continue;
                using(var input=File.OpenRead(Path.Combine(work,"new."+ext)))
                    if (PatchCatalog.Digest(input)!=target.Hashes[ext])
                        throw new InvalidDataException("合成的 "+ext+" 与原包校验值不符。");
            }
        }
    }
}
