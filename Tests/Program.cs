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
            Run("clean up partial files on first install failure", TestCleanUpPartialFilesOnFirstInstallFailure);
            Run("backup failure never deletes existing files", TestIncompleteBackup);
            Run("rollback preserves custom filenames", TestCustomRollback);
            Run("renamed managed ZIP and damaged cache", TestRenamedAndDamaged);
            Run("report installation progress", TestReportInstallationProgress);
            Run("reject invalid package before writes", TestRejectInvalidPackageBeforeWrites);
            Run("ark terminal theme contract", TestArkTerminalThemeContract);
            Run("ark terminal window composition", TestArkTerminalWindowComposition);
            Run("functional motion contract", TestFunctionalMotionContract);
            Run("retry clipboard contention without resending keys", TestClipboardRetry);
            Run("release version alignment", TestReleaseVersionAlignment);
            Run("toolbox settings persistence", TestToolboxSettingsPersistence);
            Run("theme default, migration and persistence", TestThemePersistence);
            Run("marker duplicate identity and preservation", TestMarkerDuplicates);
            Run("marker import and empty restore", TestMarkerImport);
            Run("marker backup and undo restore", TestMarkerUndo);
            Run("legacy marker backups", TestLegacyMarkers);
            Run("reject corrupted or stale marker changes", TestMarkerConflicts);
            Run("require backup before marker edit", TestMarkerBackupRequired);
            Run("resource map on demand and offline", TestMapCache);
            Run("map download and interrupted stream", TestMapNetwork);
            Run("map digest and old cache protection", TestMapIntegrity);
            Run("managed patch catalog", TestPatchCatalog);
            Run("partial releases, extra fonts and editions", TestPatchChoices);
            Run("partial catalog updates preserve previous installs", TestPatchHistory);
            Run("single executable offline catalog bootstrap", TestEmbeddedCatalog);
            Run("independent font and text download plan", TestComponentPlans);
            Run("managed patch switch and rollback", TestManagedPatch);
            Run("managed patch tampering and conflicts", TestPatchConflict);
            Run("restore patch defaults before reinstall", TestRestorePatchDefaults);
            Run("reject changed files and roll back locked patch", TestRestorePatchSafety);
            Run("numbered patch conflicts and backup", TestNumberedConflict);
            Run("do not combine two patch groups", TestMixedZip);
            Run("backup on local switch and rollback after write failure", TestLocalSwitch);

            foreach (string zipPath in args)
            {
                string capturedPath = zipPath;
                if (Directory.Exists(capturedPath))
                {
                    Run("byte-identical component installs and font switches", () => TestComponents(capturedPath));
                    continue;
                }
                Run("real archive " + Path.GetFileName(capturedPath), () => TestRealArchive(capturedPath));
            }

            Console.WriteLine("RESULT: {0} passed, {1} failed", _passed, _failed);
            return _failed == 0 ? 0 : 1;
        }

        private static void TestClipboardRetry()
        {
            int attempts = 0;
            var busy = new System.Runtime.InteropServices.COMException("busy", unchecked((int)0x800401D0));
            var result = ClipboardAccess.RetryAsync(() =>
            {
                if (++attempts < 3) throw busy;
                return "grass.SizeScale 0";
            }).GetAwaiter().GetResult();
            AssertTrue(attempts == 3 && result == "grass.SizeScale 0", "transient lock should recover");

            attempts = 0;
            bool timedOut = false;
            try { ClipboardAccess.RetryAsync<bool>(() => { attempts++; throw busy; }).GetAwaiter().GetResult(); }
            catch (TimeoutException) { timedOut = true; }
            AssertTrue(timedOut && attempts > 1 && attempts <= 12, "permanent lock must stop retrying");

            attempts = 0;
            bool denied = false;
            try
            {
                ClipboardAccess.RetryAsync<bool>(() =>
                {
                    attempts++;
                    throw new System.ComponentModel.Win32Exception(5);
                }).GetAwaiter().GetResult();
            }
            catch (System.ComponentModel.Win32Exception ex) { denied = ex.NativeErrorCode == 5; }
            AssertTrue(denied && attempts == 1, "non-clipboard errors must not be retried or called busy");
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
                WriteFile(Path.Combine(paksPath, "ShooterGame-Windows-Sample-Chinese.pak"), "unrelated");
                WriteFile(Path.Combine(paksPath, "GameOriginal.pak"), "keep");
                WriteFile(Path.Combine(win64Path, "winhttp.dll"), "original-font");

                PatchPackageAnalysis analysis = PatchPackageAnalyzer.Analyze(zipPath);
                PatchInstallationResult result = PatchPackageInstaller.Install(zipPath, gamePath, analysis);

                AssertEqual(4, result.InstalledCount, "three IoStore files and font DLL should install");
                AssertEqual(0, result.DeletedCount, "no automatic filename-based cleanup");
                foreach (var ext in PatchLibrary.Extensions)
                    AssertFileContent(Path.Combine(paksPath, "ShooterGame-Windows-Chinese." + ext), "old");
                AssertFileContent(Path.Combine(paksPath, "ShooterGame-Windows-Sample-Chinese.pak"), "unrelated");
                AssertFileContent(Path.Combine(paksPath, "ShooterGame-Windows_P.pak"), "new-pak");
                AssertFileContent(Path.Combine(paksPath, "ShooterGame-Windows_P.ucas"), "new-ucas");
                AssertFileContent(Path.Combine(paksPath, "ShooterGame-Windows_P.utoc"), "new-utoc");
                AssertFileContent(Path.Combine(win64Path, "winhttp.dll"), "new-font");
                AssertFileContent(Path.Combine(win64Path, "winhttp.dll.backup"), "original-font");
                AssertFileContent(Path.Combine(paksPath, "GameOriginal.pak"), "keep");
                AssertFileDoesNotExist(Path.Combine(gamePath, "guide.pdf"));

                RejectInvalid(() => PatchPackageInstaller.Install(zipPath, gamePath, analysis));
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

        private static void TestCleanUpPartialFilesOnFirstInstallFailure()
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
                WriteFile(Path.Combine(paksPath, "chinese_notes.txt"), "keep-me");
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

                AssertTrue(failed, "destination collision on first install should fail");
                AssertFileDoesNotExist(Path.Combine(paksPath, "ShooterGame-Windows_P.pak"));
                AssertFileDoesNotExist(Path.Combine(paksPath, "ShooterGame-Windows_P.utoc"));
                AssertFileContent(Path.Combine(paksPath, "chinese_notes.txt"), "keep-me");
            });
        }

        private static void TestIncompleteBackup()
        {
            WithZip(new Dictionary<string,byte[]> { {Prefix+"pak",Bytes("new")}, {Prefix+"ucas",Bytes("new")}, {Prefix+"utoc",Bytes("new")} }, zip => {
                var game=Path.GetDirectoryName(zip);
                var folder=Path.Combine(game,"ShooterGame","Content","Paks");
                Directory.CreateDirectory(folder);
                string a=Path.Combine(folder,Prefix+"pak"), b=Path.Combine(folder,Prefix+"ucas");
                WriteFile(a,"first");
                WriteFile(b,"busy");
                bool failed=false;
                using(File.Open(b,FileMode.Open,FileAccess.Read,FileShare.Delete))
                {
                    try { PatchPackageInstaller.Install(zip,game,PatchPackageAnalyzer.Analyze(zip)); }
                    catch(IOException) { failed=true; }
                }
                AssertTrue(failed,"incomplete backup must abort");
                AssertFileContent(a,"first");
                AssertFileContent(b,"busy");
            });
        }

        private static void TestCustomRollback()
        {
            WithZip(new Dictionary<string,byte[]> { {"Custom.pak",Bytes("new")} }, zip => {
                var game=Path.GetDirectoryName(zip);
                var folder=Path.Combine(game,"ShooterGame","Content","Paks");
                Directory.CreateDirectory(folder);
                var custom=Path.Combine(folder,"Custom.pak");
                WriteFile(custom,"existing");
                bool failed=false;
                try { PatchPackageInstaller.Install(zip,game,PatchPackageAnalyzer.Analyze(zip),
                    progress=>{ throw new IOException("stop after write"); }); }
                catch(IOException) { failed=true; }
                AssertTrue(failed,"test reached write");
                AssertFileContent(custom,"existing");
            });
        }

        private static void TestRenamedAndDamaged()
        {
            WithManagedZip("sample", (zip,variant)=>{
                AssertTrue(PatchCatalog.MatchLocalZip(zip,new[]{variant})==variant,"renamed archive keeps managed installer");
                AssertTrue(PatchCatalog.Matches(variant,zip),"intact file");
                var data=File.ReadAllBytes(zip);
                data[0]^=1;
                File.WriteAllBytes(zip,data);
                File.SetLastWriteTimeUtc(zip, DateTime.UtcNow.AddMinutes(-5));
                AssertFalse(PatchCatalog.Matches(variant,zip),"wrong hash with identical size");
            });
        }

        private static void TestThemePersistence()
        {
            string path = Path.Combine(Path.GetTempPath(), "gugu-theme-" + Guid.NewGuid().ToString("N") + ".ini");
            try
            {
                AssertFalse(ToolboxSettings.Load(path).DarkTheme, "first launch must be light");
                File.WriteAllText(path, "RemoveFog=False");
                var old = ToolboxSettings.Load(path);
                AssertFalse(old.DarkTheme, "legacy settings must default to light");
                old.DarkTheme = true;
                old.Save(path);
                var saved = ToolboxSettings.Load(path);
                AssertTrue(saved.DarkTheme, "dark selection must survive restart");
                AssertFalse(saved.RemoveFog, "theme must preserve environment settings");
                saved.DarkTheme = false;
                saved.Save(path);
                AssertFalse(ToolboxSettings.Load(path).DarkTheme, "returning to light must persist");
                File.WriteAllText(path, "DarkTheme=unknown");
                AssertFalse(ToolboxSettings.Load(path).DarkTheme, "invalid preference should fall back to light");
            }
            finally { File.Delete(path); }
        }

        private static void TestToolboxSettingsPersistence()
        {
            string root = Path.Combine(Path.GetTempPath(), "GuguToolboxSettingsTests", Guid.NewGuid().ToString("N"));
            string settingsPath = Path.Combine(root, "settings.ini");

            try
            {
                ToolboxSettings original = new ToolboxSettings
                {
                    GamePath = @"D:\SteamLibrary\steamapps\common\ARK Survival Ascended",
                    ConfigFilePath = @"D:\SteamLibrary\GameUserSettings.ini",
                    CustomPresetFolder = @"D:\Presets",
                    IsKeyboardMode = false,
                    KeyCode = 0x45,
                    KeyName = "E",
                    MouseButtonIndex = 1,
                    ClickIntervalSeconds = 0.05,
                    RemoveSomeLight = false,
                    RemoveFog = true
                };
                original.Save(settingsPath);

                ToolboxSettings loaded = ToolboxSettings.Load(settingsPath);
                AssertTrue(loaded.GamePath == original.GamePath, "game path should round-trip");
                AssertTrue(loaded.ConfigFilePath == original.ConfigFilePath, "config path should round-trip");
                AssertTrue(loaded.CustomPresetFolder == original.CustomPresetFolder, "preset folder should round-trip");
                AssertFalse(loaded.IsKeyboardMode, "mouse mode should round-trip");
                AssertEqual(0x45, loaded.KeyCode, "key code should round-trip");
                AssertTrue(loaded.KeyName == "E", "key name should round-trip");
                AssertEqual(1, loaded.MouseButtonIndex, "mouse button index should round-trip");
                AssertTrue(Math.Abs(loaded.ClickIntervalSeconds - 0.05) < 0.0001, "click interval should round-trip");
                AssertFalse(loaded.RemoveSomeLight, "effect toggle should round-trip");
                AssertTrue(loaded.RemoveFog, "effect toggle should round-trip");
            }
            finally
            {
                if (Directory.Exists(root))
                {
                    Directory.Delete(root, true);
                }
            }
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

        private static void TestPatchCatalog()
        {
            var json = ReadSource(Path.Combine("Patches", "catalog.json"));
            var package = PatchCatalog.Parse(json)[0];
            var serializer = new System.Web.Script.Serialization.JavaScriptSerializer();
            RejectInvalid(() => PatchCatalog.Parse(serializer.Serialize(new[]{package,package})));
            RejectInvalid(() => PatchCatalog.Parse(json.Replace("GUGU-", "../GUGU-")));
            package.Version="abc";
            RejectInvalid(package.Validate);
        }

        private static void TestEmbeddedCatalog()
        {
            var empty = Path.Combine(Path.GetTempPath(), "GuguStandalone-" + Guid.NewGuid().ToString("N"));
            var expected = PatchCatalog.Parse(ReadSource(Path.Combine("Patches","catalog.json")));
            var actual = new List<PatchVariant>(PatchCatalog.History(empty,empty));
            AssertEqual(expected.Length,actual.Count,"all variants embedded");
            foreach (var item in expected)
                AssertTrue(actual.Exists(p => p.File==item.File && p.Sha256==item.Sha256 &&
                    p.Parts?.Typeface.Sha256==item.Parts?.Typeface.Sha256),"embedded manifest must match the release");
            AssertFalse(Directory.Exists(empty),"opening the catalog must not write files");
        }

        private static void TestPatchHistory()
        {
            var serializer = new System.Web.Script.Serialization.JavaScriptSerializer();
            var sample = PatchCatalog.Parse(ReadSource(Path.Combine("Patches","catalog.json")))[0];
            sample.Version="9999.1";
            sample.File=$"GUGU-{sample.Version}-{sample.Edition}-{sample.Font}.zip";
            var cache=Path.Combine(Path.GetTempPath(),"GuguCatalog-"+Guid.NewGuid().ToString("N"));
            try
            {
                var first=serializer.Serialize(new[]{sample});
                PatchCatalog.SaveCatalog(cache, first);
                PatchCatalog.SaveCatalog(cache, first);
                sample.Sha256=new string('a',64);
                PatchCatalog.SaveCatalog(cache, serializer.Serialize(new[]{sample}));
                sample.Font="Test";
                sample.FontName="追加字体";
                sample.File=$"GUGU-{sample.Version}-{sample.Edition}-Test.zip";
                PatchCatalog.SaveCatalog(cache, serializer.Serialize(new[]{sample})+new string(' ',70000));
                AssertEqual(3,Directory.GetFiles(cache).Length,"cache identical catalogs only once");
                AssertEqual(3,System.Linq.Enumerable.Count(PatchCatalog.History(cache,cache),p=>p.Version==sample.Version),"same version and replacement hashes preserved");
            }
            finally { if(Directory.Exists(cache)) Directory.Delete(cache,true); }
        }

        private static void RejectInvalid(Action action)
        {
            try { action(); }
            catch (InvalidDataException) { return; }
            throw new InvalidOperationException("invalid patch was accepted");
        }

        private static void TestPatchChoices()
        {
            var serializer = new System.Web.Script.Serialization.JavaScriptSerializer();
            var first = PatchCatalog.Parse(ReadSource(Path.Combine("Patches","catalog.json")))[0];
            first.Version="101.24.1";
            first.Edition="Standard";
            first.Font="Noto";
            first.EditionName=first.FontName=null;
            first.File="GUGU-101.24.1-Standard-Noto.zip";
            string single = serializer.Serialize(new[] {first});
            AssertEqual(1,PatchCatalog.Parse(single).Length,"standalone package");
            string extra = single.Replace("101.24.1","101.100.2").Replace("Standard","Extra").Replace("Noto","Custom");
            RejectInvalid(() => PatchCatalog.Parse(extra));
            var item = serializer.Deserialize<PatchVariant[]>(extra)[0];
            item.EditionName = "新汉化";
            item.FontName = "新字体";
            var sorted = PatchCatalog.Parse(serializer.Serialize(new[] {first,item}));
            AssertTrue(sorted[0].Version == "101.100.2" && sorted[0].EditionLabel == "新汉化" &&
                sorted[0].FontLabel == "新字体", "new identities and numeric version order");
            item.Font = "../abc";
            item.File = "GUGU-" + item.Version + "-Extra-../abc.zip";
            RejectInvalid(() => PatchCatalog.Parse(serializer.Serialize(new[] {item})));
            RejectInvalid(() => PatchCatalog.Parse("[]"));
        }

        private const string Prefix = "ShooterGame-Windows_P.";

        private static void WithManagedZip(string pak, Action<string, PatchVariant> test)
        {
            var hashes = new Dictionary<string, string>();
            var entries = new Dictionary<string, byte[]>();
            foreach (string ext in PatchLibrary.Extensions)
            {
                byte[] data = Bytes(ext == "pak" ? pak : ext);
                entries.Add(Prefix + ext, data);
                using (var stream = new MemoryStream(data)) hashes.Add(ext, PatchCatalog.Digest(stream));
            }
            entries.Add("winhttp.dll", Bytes("ignore"));
            WithZip(entries, path =>
            {
                var package = new PatchVariant {
                    Version = "1.0", File = "GUGU-1.0-Standard-Noto.zip", Edition = "Standard",
                    Font = "Noto", Size = new FileInfo(path).Length, Hashes = hashes
                };
                using (var input = File.OpenRead(path)) package.Sha256 = PatchCatalog.Digest(input);
                test(path, package);
            });
        }

        private static void TestManagedPatch()
        {
            WithManagedZip("first", (zip, first) => WithManagedZip("second", (other, second) =>
            {
                string game = Path.GetDirectoryName(zip);
                var folder = Path.Combine(game, "ShooterGame", "Content", "Paks");
                var dll = Path.Combine(game, "ShooterGame", "Binaries", "Win64", "winhttp.dll");
                var unrelated = Path.Combine(folder, "Other-Chinese.pak");
                WriteFile(unrelated, "keep");
                WriteFile(dll, "original");
                var known = new[] { first, second };
                PatchLibrary.Change(game, null, first, zip);
                AssertTrue(PatchLibrary.Inspect(game, known) == first, "identify original");
                bool failed = false;
                using (File.Open(Path.Combine(folder, Prefix + "utoc"), FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    try { PatchLibrary.Change(game, first, second, other); }
                    catch (IOException) { failed = true; }
                }
                AssertTrue(failed, "locked third file should prevent switch");
                AssertTrue(PatchLibrary.Inspect(game, known) == first, "restore first two files");
                PatchLibrary.Change(game, first, second, other);
                AssertTrue(PatchLibrary.Inspect(game, known) == second, "identify switch");
                RejectInvalid(() => PatchLibrary.Change(game, first, null, null));
                PatchLibrary.Change(game, second, null, null);
                AssertTrue(PatchLibrary.Inspect(game, known) == null, "uninstalled");
                AssertFileContent(dll, "original");
                AssertFileContent(unrelated, "keep");
            }));
        }

        private static void TestPatchConflict()
        {
            WithManagedZip("safe", (zip, package) =>
            {
                var game = Path.GetDirectoryName(zip);
                var folder = Path.Combine(game, "ShooterGame", "Content", "Paks");
                Directory.CreateDirectory(folder);
                var pak = Path.Combine(folder, Prefix + "pak");
                string sha = package.Sha256;
                package.Sha256 = new string('0', 64);
                RejectInvalid(() => PatchLibrary.Change(game, null, package, zip));
                package.Sha256 = sha;
                string hash = package.Hashes["ucas"];
                package.Hashes["ucas"] = new string('0', 64);
                RejectInvalid(() => PatchLibrary.Change(game, null, package, zip));
                package.Hashes["ucas"] = hash;
                AssertFileDoesNotExist(pak);
                PatchLibrary.Change(game, null, package, zip);
                WriteFile(pak, "foreign");
                RejectInvalid(() => PatchLibrary.Change(game, package, null, null));
                File.Delete(Path.Combine(folder, Prefix + "ucas"));
                RejectInvalid(() => PatchLibrary.Change(game, null, package, zip));
                AssertFileContent(pak, "foreign");
            });
        }

        private static void TestRestorePatchDefaults()
        {
            WithManagedZip("safe", (zip, package) =>
            {
                var game = Path.GetDirectoryName(zip);
                var known = new[] { package };
                var folder = Path.Combine(game, "ShooterGame", "Content", "Paks");
                var original = Path.Combine(folder, "ShooterGame-Windows.pak");
                var dll = Path.Combine(game, "ShooterGame", "Binaries", "Win64", "winhttp.dll");
                WriteFile(original, "base");
                WriteFile(dll, "keep");
                WriteFile(Path.Combine(folder, Prefix + "pak"), "foreign");
                PatchLibrary.Scan(game, known, out var partial);
                AssertTrue(partial != null && partial.Files.Length == 1, "incomplete patch should be recoverable");
                var backup = PatchLibrary.RestoreDefaults(partial);
                AssertFileContent(Path.Combine(backup, Prefix + "pak"), "foreign");
                PatchLibrary.Scan(game, known, out var clean);
                AssertTrue(clean == null, "no restore action on clean install");
                PatchLibrary.Change(game, null, package, zip);
                WriteFile(Path.Combine(folder, Prefix + "pak"), "other");
                PatchLibrary.Scan(game, known, out var full);
                AssertTrue(full != null && full.Files.Length == 3, "mismatched group must move together");
                var second = PatchLibrary.RestoreDefaults(full);
                AssertFileContent(Path.Combine(backup, Prefix + "pak"), "foreign");
                AssertFileContent(Path.Combine(second, Prefix + "pak"), "other");
                AssertFileContent(Path.Combine(second, Prefix + "ucas"), "ucas");
                AssertFileContent(Path.Combine(second, Prefix + "utoc"), "utoc");
                AssertTrue(PatchLibrary.Inspect(game, known) == null, "ready for install");
                PatchLibrary.Change(game, null, package, zip);
                AssertTrue(PatchLibrary.Scan(game, known, out var installed) == package && installed == null,
                    "recognized patch should show uninstall only");
                AssertFileContent(original, "base");
                AssertFileContent(dll, "keep");
            });
        }

        private static void TestRestorePatchSafety()
        {
            WithManagedZip("safe", (zip, package) =>
            {
                var game = Path.GetDirectoryName(zip);
                var folder = Path.Combine(game, "ShooterGame", "Content", "Paks");
                var pak = Path.Combine(folder, Prefix + "pak");
                var utoc = Path.Combine(folder, Prefix + "utoc");
                WriteFile(pak, "old");
                WriteFile(utoc, "locked");
                PatchLibrary.Scan(game, new[] { package }, out var old);
                WriteFile(pak, "new");
                RejectInvalid(() => PatchLibrary.RestoreDefaults(old));
                AssertFileContent(pak, "new");
                PatchLibrary.Scan(game, new[] { package }, out var current);
                bool failed = false;
                using (File.Open(utoc, FileMode.Open, FileAccess.Read, FileShare.Read))
                {
                    try { PatchLibrary.RestoreDefaults(current); }
                    catch (IOException) { failed = true; }
                }
                AssertTrue(failed, "locked file should prevent restore");
                AssertFileContent(pak, "new");
                AssertFileContent(utoc, "locked");
            });
        }

        private const string Numbered = "ShooterGame-Windows_1_P.";

        private static void TestNumberedConflict()
        {
            WithManagedZip("safe", (zip, package) =>
            {
                var game = Path.GetDirectoryName(zip);
                var folder = Path.Combine(game, "ShooterGame", "Content", "Paks");
                var known = new[] { package };
                WriteFile(Path.Combine(folder, Numbered+"pak"), "residue");
                WriteFile(Path.Combine(folder, "ShooterGame-Windows_2_P.pak"), "unrelated");
                PatchLibrary.Scan(game, known, out var partial);
                AssertTrue(partial != null && partial.Files.Length == 1, "numbered residue must block install");
                RejectInvalid(() => PatchLibrary.Change(game, null, package, zip));
                RejectInvalid(() => PatchPackageInstaller.Install(zip, game, PatchPackageAnalyzer.Analyze(zip)));
                foreach (var ext in PatchLibrary.Extensions)
                {
                    WriteFile(Path.Combine(folder, Numbered + ext), "other");
                    WriteFile(Path.Combine(folder, Prefix + ext), "managed");
                }
                RejectInvalid(() => PatchLibrary.RestoreDefaults(partial));
                PatchLibrary.Scan(game, known, out var mixed);
                AssertEqual(6, mixed.Files.Length, "both groups must be visible");
                var backup = PatchLibrary.RestoreDefaults(mixed);
                foreach (var ext in PatchLibrary.Extensions)
                {
                    AssertFileContent(Path.Combine(backup, Numbered+ext), "other");
                    AssertFileContent(Path.Combine(backup, Prefix+ext), "managed");
                }
                AssertFileContent(Path.Combine(folder, "ShooterGame-Windows_2_P.pak"), "unrelated");
                PatchLibrary.Change(game, null, package, zip);
                AssertTrue(PatchLibrary.Inspect(game, known) == package, "managed install after recovery");
            });
        }

        private static void TestMixedZip()
        {
            var files = new Dictionary<string,byte[]>();
            foreach (var ext in PatchLibrary.Extensions)
            {
                files.Add(Numbered + ext, Bytes("a"));
                files.Add(Prefix + ext, Bytes("b"));
            }
            WithZip(files, zip => AssertFalse(PatchPackageAnalyzer.Analyze(zip).IsValid, "mixed archive"));
            WithZip(new Dictionary<string,byte[]> { {Numbered+"pak",Bytes("partial")} },
                zip => AssertFalse(PatchPackageAnalyzer.Analyze(zip).IsValid, "missing numbered companions"));
        }

        private static void TestLocalSwitch()
        {
            var files = new Dictionary<string,byte[]>();
            foreach (var ext in PatchLibrary.Extensions) files.Add(Numbered + ext, Bytes("local-" + ext));
            WithManagedZip("original", (managed, package) => WithZip(files, local =>
            {
                var game = Path.GetDirectoryName(managed);
                var folder = Path.Combine(game, "ShooterGame", "Content", "Paks");
                var known = new[] { package };
                WriteFile(Path.Combine(folder, "ShooterGame-Windows-CN.pak"), "keep");
                PatchLibrary.Change(game, null, package, managed);
                var analysis = PatchPackageAnalyzer.Analyze(local);
                RejectInvalid(() => PatchPackageInstaller.Install(local, game, analysis));
                bool failed = false;
                try
                {
                    PatchPackageInstaller.Install(local, game, analysis, progress =>
                    {
                        if (progress.CompletedFiles == 2) throw new IOException("simulated interruption");
                    }, package);
                }
                catch (IOException) { failed = true; }
                AssertTrue(failed && PatchLibrary.Inspect(game, known) == package, "restore GUGU after interruption");
                var result = PatchPackageInstaller.Install(local, game, analysis, expected: package);
                AssertFileContent(Path.Combine(result.BackupDirectory, Prefix + "pak"), "original");
                AssertFileContent(Path.Combine(folder, "ShooterGame-Windows-CN.pak"), "keep");
                PatchLibrary.Scan(game, known, out var installed);
                AssertTrue(installed != null && !installed.Mixed && !installed.IsYunQ, "unknown group should not be branded");
                AssertTrue(Path.GetFileName(local) == installed.LocalSource, "remember local file name only");
                WriteFile(Path.Combine(folder, Numbered + "pak"), "changed");
                PatchLibrary.Scan(game, known, out var changed);
                AssertTrue(changed.LocalSource == null, "discard stale package identity");
                WriteFile(Path.Combine(folder, Numbered + "pak"), "local-pak");
                foreach (var ext in PatchLibrary.Extensions)
                {
                    AssertFileDoesNotExist(Path.Combine(folder, Prefix + ext));
                    AssertFileContent(Path.Combine(folder, Numbered + ext), "local-" + ext);
                }
                PatchLibrary.RestoreDefaults(installed);
                AssertTrue(PatchLibrary.Inspect(game, known) == null, "only unrelated file stays");
            }));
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
                bool hasDll = analysis.FontDll != null;
                if (Path.GetFileName(zipPath).StartsWith("GUGU-"))
                    AssertTrue(!hasDll, "managed packages must not install DLLs");

                PatchInstallationResult result = PatchPackageInstaller.Install(zipPath, gamePath, analysis);
                AssertEqual(hasDll ? 4 : 3, result.InstalledCount, "unexpected installed file count");

                string paksPath = Path.Combine(gamePath, "ShooterGame", "Content", "Paks");
                foreach (PatchPackageEntry entry in analysis.PatchFiles)
                {
                    AssertNonEmptyFile(Path.Combine(paksPath, entry.FileName));
                }

                if (hasDll) AssertNonEmptyFile(Path.Combine(gamePath, "ShooterGame", "Binaries", "Win64", "winhttp.dll"));
                AssertFileDoesNotExist(Path.Combine(gamePath, "教程详细使用说明文档.pdf"));
                if (Path.GetFileName(zipPath).StartsWith("V10.3-"))
                {
                    PatchLibrary.Scan(gamePath, new PatchVariant[0], out var local);
                    AssertTrue(Path.GetFileName(zipPath) == local.LocalSource, "local ZIP name");
                    AssertTrue("V10.3" == local.LocalVersion, "version from local ZIP");
                    PatchLibrary.RestoreDefaults(local);
                    AssertTrue(PatchLibrary.Inspect(gamePath, new PatchVariant[0]) == null, "restore local ZIP");
                }
                if (Path.GetFileName(zipPath).IndexOf("YunQ", StringComparison.OrdinalIgnoreCase) >= 0 &&
                    !Path.GetFileName(zipPath).StartsWith("GUGU-"))
                {
                    PatchLibrary.Scan(gamePath, new PatchVariant[0], out var external);
                    AssertTrue(external != null && external.IsYunQ, "YunQ full hash match");
                    var backup = PatchLibrary.RestoreDefaults(external);
                    foreach (var file in external.Files)
                    {
                        AssertNonEmptyFile(Path.Combine(backup, file));
                        AssertFileDoesNotExist(Path.Combine(paksPath, file));
                    }
                }
                foreach (var package in PatchCatalog.Parse(ReadSource(Path.Combine("Patches", "catalog.json"))))
                {
                    if (package.File != Path.GetFileName(zipPath)) continue;
                    var known = new[] { package };
                    AssertTrue(PatchLibrary.Inspect(gamePath, known) == package, "identify manual install");
                    PatchLibrary.Change(gamePath, package, null, null);
                    PatchLibrary.Change(gamePath, null, package, zipPath);
                    AssertTrue(PatchLibrary.Inspect(gamePath, known) == package, "identify managed install");
                    PatchLibrary.Change(gamePath, package, null, null);
                    AssertTrue(PatchLibrary.Inspect(gamePath, known) == null, "restore base game");
                }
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
