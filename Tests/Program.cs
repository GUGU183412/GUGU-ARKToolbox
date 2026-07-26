using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using GuguToolbox;

namespace GuguToolbox.PatchTests
{
    internal static partial class Program
    {
        private static int _passed;
        private static int _failed;

        private static int Main(string[] args)
        {
            Run("complete IoStore package", TestCompleteIoStorePackage);
            Run("legacy pak package", TestLegacyPakPackage);
            Run("incomplete IoStore package", TestIncompleteIoStorePackage);
            Run("install IoStore package", TestInstallIoStorePackage);
            Run("install legacy pak package", TestInstallLegacyPakPackage);
            Run("restore old patch after write failure", TestRestoreOldPatchAfterWriteFailure);
            Run("report installation progress", TestReportInstallationProgress);
            Run("reject invalid package before writes", TestRejectInvalidPackageBeforeWrites);
            Run("ark terminal theme contract", TestArkTerminalThemeContract);
            Run("ark terminal window composition", TestArkTerminalWindowComposition);
            Run("functional motion contract", TestFunctionalMotionContract);
            Run("release version alignment", TestReleaseVersionAlignment);

            foreach (string zipPath in args)
            {
                string capturedPath = zipPath;
                Run("real archive " + Path.GetFileName(capturedPath), () => TestRealArchive(capturedPath));
            }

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

        private static void TestInstallIoStorePackage()
        {
            WithZip(new Dictionary<string, byte[]>
            {
                { "ShooterGame-Windows_P.pak", Bytes("new-pak") },
                { "ShooterGame-Windows_P.ucas", Bytes("new-ucas") },
                { "ShooterGame-Windows_P.utoc", Bytes("new-utoc") },
                { "docs/guide.pdf", Bytes("guide") },
                { "font/v1.8/winhttp.dll", Bytes("new-font") }
            }, zipPath =>
            {
                string gamePath = Path.Combine(Path.GetDirectoryName(zipPath), "game");
                string paksPath = Path.Combine(gamePath, "ShooterGame", "Content", "Paks");
                string win64Path = Path.Combine(gamePath, "ShooterGame", "Binaries", "Win64");
                Directory.CreateDirectory(paksPath);
                Directory.CreateDirectory(win64Path);

                WriteFile(Path.Combine(paksPath, "ShooterGame-Windows-Chinese.pak"), "old");
                WriteFile(Path.Combine(paksPath, "ShooterGame-Windows-Chinese.ucas"), "old");
                WriteFile(Path.Combine(paksPath, "ShooterGame-Windows-Chinese.utoc"), "old");
                WriteFile(Path.Combine(paksPath, "ShooterGame-Windows_P.pak"), "old");
                WriteFile(Path.Combine(paksPath, "ShooterGame-Windows_P.ucas"), "old");
                WriteFile(Path.Combine(paksPath, "ShooterGame-Windows_P.utoc"), "old");
                WriteFile(Path.Combine(paksPath, "GameOriginal.pak"), "keep");
                WriteFile(Path.Combine(win64Path, "winhttp.dll"), "original-font");

                PatchPackageAnalysis analysis = PatchPackageAnalyzer.Analyze(zipPath);
                PatchInstallationResult result = PatchPackageInstaller.Install(zipPath, gamePath, analysis);

                AssertEqual(4, result.InstalledCount, "three IoStore files and font DLL should install");
                AssertEqual(6, result.DeletedCount, "recognized old translation files should be removed");
                AssertFileContent(Path.Combine(paksPath, "ShooterGame-Windows_P.pak"), "new-pak");
                AssertFileContent(Path.Combine(paksPath, "ShooterGame-Windows_P.ucas"), "new-ucas");
                AssertFileContent(Path.Combine(paksPath, "ShooterGame-Windows_P.utoc"), "new-utoc");
                AssertFileContent(Path.Combine(win64Path, "winhttp.dll"), "new-font");
                AssertFileContent(Path.Combine(win64Path, "winhttp.dll.backup"), "original-font");
                AssertFileContent(Path.Combine(paksPath, "GameOriginal.pak"), "keep");
                AssertFileDoesNotExist(Path.Combine(gamePath, "guide.pdf"));

                PatchPackageInstaller.Install(zipPath, gamePath, analysis);
                AssertFileContent(Path.Combine(win64Path, "winhttp.dll.backup"), "original-font");
            });
        }

        private static void TestRejectInvalidPackageBeforeWrites()
        {
            WithZip(new Dictionary<string, byte[]>
            {
                { "ShooterGame-Windows_P.pak", Bytes("pak") },
                { "ShooterGame-Windows_P.ucas", Bytes("ucas") }
            }, zipPath =>
            {
                string gamePath = Path.Combine(Path.GetDirectoryName(zipPath), "game");
                PatchPackageAnalysis analysis = PatchPackageAnalyzer.Analyze(zipPath);
                bool rejected = false;

                try
                {
                    PatchPackageInstaller.Install(zipPath, gamePath, analysis);
                }
                catch (InvalidDataException)
                {
                    rejected = true;
                }

                AssertTrue(rejected, "invalid package should throw before installation");
                AssertFalse(Directory.Exists(gamePath), "invalid package should not create the game directory");
            });
        }

        private static void TestInstallLegacyPakPackage()
        {
            WithZip(new Dictionary<string, byte[]>
            {
                { "legacy/ShooterGame-Windows-Chinese.pak", Bytes("legacy-pak") }
            }, zipPath =>
            {
                string gamePath = Path.Combine(Path.GetDirectoryName(zipPath), "game");
                Directory.CreateDirectory(gamePath);
                PatchPackageAnalysis analysis = PatchPackageAnalyzer.Analyze(zipPath);
                PatchInstallationResult result = PatchPackageInstaller.Install(zipPath, gamePath, analysis);
                string installedPath = Path.Combine(
                    gamePath, "ShooterGame", "Content", "Paks", "ShooterGame-Windows-Chinese.pak");

                AssertEqual(1, result.InstalledCount, "legacy package should install one file");
                AssertFileContent(installedPath, "legacy-pak");
            });
        }

        private static void TestRestoreOldPatchAfterWriteFailure()
        {
            WithZip(new Dictionary<string, byte[]>
            {
                { "ShooterGame-Windows_P.pak", Bytes("new-pak") },
                { "ShooterGame-Windows_P.ucas", Bytes("new-ucas") },
                { "ShooterGame-Windows_P.utoc", Bytes("new-utoc") }
            }, zipPath =>
            {
                string gamePath = Path.Combine(Path.GetDirectoryName(zipPath), "game");
                string paksPath = Path.Combine(gamePath, "ShooterGame", "Content", "Paks");
                Directory.CreateDirectory(paksPath);
                WriteFile(Path.Combine(paksPath, "ShooterGame-Windows-Chinese.pak"), "old-pak");
                WriteFile(Path.Combine(paksPath, "ShooterGame-Windows-Chinese.ucas"), "old-ucas");
                WriteFile(Path.Combine(paksPath, "ShooterGame-Windows-Chinese.utoc"), "old-utoc");
                Directory.CreateDirectory(Path.Combine(paksPath, "ShooterGame-Windows_P.ucas"));

                PatchPackageAnalysis analysis = PatchPackageAnalyzer.Analyze(zipPath);
                bool failed = false;
                try
                {
                    PatchPackageInstaller.Install(zipPath, gamePath, analysis);
                }
                catch (Exception)
                {
                    failed = true;
                }

                AssertTrue(failed, "destination collision should fail installation");
                AssertFileContent(Path.Combine(paksPath, "ShooterGame-Windows-Chinese.pak"), "old-pak");
                AssertFileContent(Path.Combine(paksPath, "ShooterGame-Windows-Chinese.ucas"), "old-ucas");
                AssertFileContent(Path.Combine(paksPath, "ShooterGame-Windows-Chinese.utoc"), "old-utoc");
                AssertFileDoesNotExist(Path.Combine(paksPath, "ShooterGame-Windows_P.pak"));
                AssertFileDoesNotExist(Path.Combine(paksPath, "ShooterGame-Windows_P.utoc"));
            });
        }

        private static void TestReportInstallationProgress()
        {
            WithZip(new Dictionary<string, byte[]>
            {
                { "ShooterGame-Windows_P.pak", Bytes("pak") },
                { "ShooterGame-Windows_P.ucas", Bytes("ucas") },
                { "ShooterGame-Windows_P.utoc", Bytes("utoc") },
                { "font/winhttp.dll", Bytes("font") }
            }, zipPath =>
            {
                string gamePath = Path.Combine(Path.GetDirectoryName(zipPath), "game");
                Directory.CreateDirectory(gamePath);
                List<PatchInstallProgress> progress = new List<PatchInstallProgress>();
                PatchPackageAnalysis analysis = PatchPackageAnalyzer.Analyze(zipPath);

                PatchInstallationResult result = PatchPackageInstaller.Install(
                    zipPath,
                    gamePath,
                    analysis,
                    update => progress.Add(update));

                AssertEqual(4, result.InstalledCount, "expected four installed files");
                AssertEqual(4, progress.Count, "one progress update per installed file");
                AssertEqual(4, progress[progress.Count - 1].CompletedFiles, "final completed count should match");
                AssertEqual(4, progress[progress.Count - 1].TotalFiles, "final total count should match");
            });
        }

        private static void TestRealArchive(string zipPath)
        {
            if (!File.Exists(zipPath))
            {
                throw new FileNotFoundException("real archive not found", zipPath);
            }

            string root = Path.Combine(Path.GetTempPath(), "GuguToolboxRealZipTests", Guid.NewGuid().ToString("N"));
            string gamePath = Path.Combine(root, "game");
            Directory.CreateDirectory(gamePath);

            try
            {
                PatchPackageAnalysis analysis = PatchPackageAnalyzer.Analyze(zipPath);
                AssertTrue(analysis.IsValid, "real archive should be valid: " + analysis.ErrorMessage);
                AssertEqual(3, analysis.PatchFiles.Count, "real archive should contain one complete IoStore group");
                AssertTrue(analysis.FontDll != null, "real archive should contain winhttp.dll");

                PatchInstallationResult result = PatchPackageInstaller.Install(zipPath, gamePath, analysis);
                AssertEqual(4, result.InstalledCount, "real archive should install four files");

                string paksPath = Path.Combine(gamePath, "ShooterGame", "Content", "Paks");
                foreach (PatchPackageEntry entry in analysis.PatchFiles)
                {
                    AssertNonEmptyFile(Path.Combine(paksPath, entry.FileName));
                }

                AssertNonEmptyFile(Path.Combine(gamePath, "ShooterGame", "Binaries", "Win64", "winhttp.dll"));
                AssertFileDoesNotExist(Path.Combine(gamePath, "教程详细使用说明文档.pdf"));
            }
            finally
            {
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, true);
                }
            }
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

        private static void WriteFile(string path, string content)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllBytes(path, Bytes(content));
        }

        private static void AssertFileContent(string path, string expected)
        {
            if (!File.Exists(path))
            {
                throw new InvalidOperationException("expected file does not exist: " + path);
            }

            string actual = System.Text.Encoding.UTF8.GetString(File.ReadAllBytes(path));
            if (!string.Equals(expected, actual, StringComparison.Ordinal))
            {
                throw new InvalidOperationException(string.Format(
                    "unexpected content for {0}: expected '{1}', actual '{2}'", path, expected, actual));
            }
        }

        private static void AssertFileDoesNotExist(string path)
        {
            if (File.Exists(path))
            {
                throw new InvalidOperationException("unexpected file exists: " + path);
            }
        }

        private static void AssertNonEmptyFile(string path)
        {
            if (!File.Exists(path) || new FileInfo(path).Length == 0)
            {
                throw new InvalidOperationException("expected non-empty file: " + path);
            }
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
