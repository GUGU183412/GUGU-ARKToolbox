using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using GuguToolbox;

namespace GuguToolbox.PatchTests
{
    internal static class Program
    {
        private static int _passed;
        private static int _failed;

        private static int Main(string[] args)
        {
            Run("complete IoStore package", TestCompleteIoStorePackage);
            Run("legacy pak package", TestLegacyPakPackage);
            Run("incomplete IoStore package", TestIncompleteIoStorePackage);

            Console.WriteLine("RESULT: {0} passed, {1} failed", _passed, _failed);
            return _failed == 0 ? 0 : 1;
        }

        private static void TestCompleteIoStorePackage()
        {
            WithZip(new Dictionary<string, byte[]>
            {
                { "ShooterGame-Windows_P.pak", Bytes("pak") },
                { "ShooterGame-Windows_P.ucas", Bytes("ucas") },
                { "ShooterGame-Windows_P.utoc", Bytes("utoc") },
                { "docs/guide.pdf", Bytes("guide") },
                { "font/v1.8/winhttp.dll", Bytes("font") }
            }, zipPath =>
            {
                PatchPackageAnalysis analysis = PatchPackageAnalyzer.Analyze(zipPath);
                AssertTrue(analysis.IsValid, "complete IoStore package should be valid");
                AssertEqual(3, analysis.PatchFiles.Count, "three patch files should be selected");
                AssertTrue(analysis.FontDll != null, "nested winhttp.dll should be detected");
            });
        }

        private static void TestLegacyPakPackage()
        {
            WithZip(new Dictionary<string, byte[]>
            {
                { "legacy/ShooterGame-Windows-Chinese.pak", Bytes("legacy") }
            }, zipPath =>
            {
                PatchPackageAnalysis analysis = PatchPackageAnalyzer.Analyze(zipPath);
                AssertTrue(analysis.IsValid, "legacy pak package should remain valid");
                AssertEqual(1, analysis.PatchFiles.Count, "legacy package should select one file");
            });
        }

        private static void TestIncompleteIoStorePackage()
        {
            WithZip(new Dictionary<string, byte[]>
            {
                { "ShooterGame-Windows_P.pak", Bytes("pak") },
                { "ShooterGame-Windows_P.ucas", Bytes("ucas") }
            }, zipPath =>
            {
                PatchPackageAnalysis analysis = PatchPackageAnalyzer.Analyze(zipPath);
                AssertFalse(analysis.IsValid, "incomplete IoStore group should be rejected");
                AssertContains(analysis.ErrorMessage, ".utoc", "missing component should be named");
            });
        }

        private static void Run(string name, Action test)
        {
            try
            {
                test();
                _passed++;
                Console.WriteLine("PASS: {0}", name);
            }
            catch (Exception ex)
            {
                _failed++;
                Console.WriteLine("FAIL: {0}: {1}", name, ex.Message);
            }
        }

        private static void WithZip(IDictionary<string, byte[]> entries, Action<string> test)
        {
            string root = Path.Combine(Path.GetTempPath(), "GuguToolboxTests", Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            string zipPath = Path.Combine(root, "patch.zip");

            try
            {
                using (ZipArchive archive = ZipFile.Open(zipPath, ZipArchiveMode.Create))
                {
                    foreach (KeyValuePair<string, byte[]> item in entries)
                    {
                        ZipArchiveEntry entry = archive.CreateEntry(item.Key);
                        using (Stream stream = entry.Open())
                        {
                            stream.Write(item.Value, 0, item.Value.Length);
                        }
                    }
                }

                test(zipPath);
            }
            finally
            {
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, true);
                }
            }
        }

        private static byte[] Bytes(string value)
        {
            return System.Text.Encoding.UTF8.GetBytes(value);
        }

        private static void AssertTrue(bool condition, string message)
        {
            if (!condition)
            {
                throw new InvalidOperationException(message);
            }
        }

        private static void AssertFalse(bool condition, string message)
        {
            AssertTrue(!condition, message);
        }

        private static void AssertEqual(int expected, int actual, string message)
        {
            if (expected != actual)
            {
                throw new InvalidOperationException(string.Format("{0}: expected {1}, actual {2}", message, expected, actual));
            }
        }

        private static void AssertContains(string actual, string expected, string message)
        {
            if (actual == null || actual.IndexOf(expected, StringComparison.OrdinalIgnoreCase) < 0)
            {
                throw new InvalidOperationException(string.Format("{0}: expected '{1}' in '{2}'", message, expected, actual));
            }
        }
    }
}
