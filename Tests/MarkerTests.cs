using System;
using System.IO;
using System.Linq;
using System.Text;

namespace GuguToolbox.PatchTests
{
    internal static partial class Program
    {
        private const string GameSection = "[/Script/ShooterGame.ShooterGameUserSettings]\r\n";
        private const string Point = "SavedMinimapMarks=(Name=\"洞 口\",Location=(X=12.0000,Y=-8.1,Z=3),MapName=\"Island\",ID=5)";
        private const string Other = "SavedMinimapMarks=(Name=\"山顶\",Location=(X=12,Y=-8.1,Z=300),MapName=\"Island\",ID=5)";

        private static void WithConfig(string content, Action<string> test)
        {
            string root = Path.Combine(Path.GetTempPath(), "GuguMarkerTests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(root);
            try
            {
                string path = Path.Combine(root, "GameUserSettings.ini");
                File.WriteAllText(path, GameSection + content, new UTF8Encoding(false));
                test(path);
            }
            finally { Directory.Delete(root, true); }
        }

        private static void TestMarkerDuplicates()
        {
            string[] keep = { Point, Other, Point.Replace("Island", "OtherMap"), Point.Replace("洞 口", "洞口"),
                Point.Replace("Z=3", "Z=4"), Point.Replace("ID=5", "ID=8"), Point.Replace("12.0000", "12.0001") };
            string before = string.Join("\r\n", keep) + "\r\n";
            string suffix = "; 保留注释\nGamma=1.5\r\n[Other]\n" + Point + "\n" + Point;
            WithConfig(before + Point + "\r\n" + Point.Replace("12.0000,", "12, ") + "\n" + suffix, path =>
            {
                var store = MarkerStore.Load(path);
                AssertEqual(9, store.Count, "exclude other sections");
                AssertEqual(2, store.Duplicates, "only equivalent records");
                AssertTrue(store.Deduplicate(), "remove duplicates");
                AssertFileContent(path, GameSection + before + suffix);
                store = MarkerStore.Load(path);
                AssertEqual(7, store.Count, "unique count");
                AssertFalse(store.Deduplicate(), "second call no-op");
                AssertEqual(9, store.History().Single().Count, "pre-edit snapshot");
            });
        }

        private static void TestMarkerImport()
        {
            WithConfig("Setting=True\r\n[Other]\nKeep=1", path =>
            {
                var store = MarkerStore.Load(path);
                string input = Point + "\n" + Other + "\n" + Point;
                AssertEqual(1, store.DuplicateImports(input, true), "within preset");
                AssertTrue(store.Import(input, true), "first import");
                AssertFileContent(path, GameSection + "Setting=True\r\n" + Point + "\r\n" + Other + "\r\n[Other]\nKeep=1");
                store = MarkerStore.Load(path);
                AssertEqual(3, store.DuplicateImports(input, true), "already present");
                AssertFalse(store.Import(input, true), "second import no-op");
                var empty = store.History().Single();
                AssertTrue(store.Import(Other + "\n" + Other, false), "replace with unique");
                AssertEqual(1, MarkerStore.Load(path).Count, "replacement de-duped");
                AssertTrue(MarkerStore.Load(path).Restore(empty), "restore empty snapshot");
                AssertFileContent(path, GameSection + "Setting=True\r\n[Other]\nKeep=1");
            });
        }

        private static void TestMarkerUndo()
        {
            WithConfig(Point + "\n" + Point + "\nSetting=first", path =>
            {
                var store = MarkerStore.Load(path);
                store.SaveBackup();
                var manual = store.History().Single();
                AssertFalse(File.ReadAllText(manual.FilePath).Contains("Setting="), "store markers only");
                store.Clear();
                File.WriteAllText(path, GameSection + "Setting=later\r\n" + Other + "\r\n", Encoding.Unicode);
                store = MarkerStore.Load(path);
                AssertTrue(store.Restore(manual), "restore original including duplicates");
                AssertTrue(File.ReadAllBytes(path).Take(2).SequenceEqual(Encoding.Unicode.GetPreamble()), "preserve BOM");
                AssertTrue(File.ReadAllText(path, Encoding.Unicode) == GameSection + "Setting=later\r\n" + Point + "\r\n" + Point + "\r\n",
                    "restored UTF-16 data should preserve unrelated settings and duplicate entries");
                store = MarkerStore.Load(path);
                AssertTrue(store.Restore(store.History().Single(b => b.Reason == "恢复前")), "undo restore");
                AssertTrue(File.ReadAllText(path, Encoding.Unicode) == GameSection + "Setting=later\r\n" + Other + "\r\n",
                    "undo restores the previous marker without changing settings");
            });
        }

        private static void TestLegacyMarkers()
        {
            WithConfig("Setting=now\n" + Point, path =>
            {
                var legacy = GameSection + "Setting=old\n" + Other;
                File.WriteAllText(path + ".backup", legacy);
                File.WriteAllText(path + ".orig.backup", GameSection + Point);
                var store = MarkerStore.Load(path);
                AssertEqual(2, store.History().Count(), "legacy files discovered");
                var backup = store.History().Single(b => b.FilePath.EndsWith(".ini.backup"));
                store.Restore(backup);
                AssertFileContent(path + ".backup", legacy);
                AssertFileContent(path + ".orig.backup", GameSection + Point);
                AssertFileContent(path, GameSection + "Setting=now\n" + Other + "\r\n");
            });
        }

        private static void TestMarkerConflicts()
        {
            WithConfig(Point, path =>
            {
                var store = MarkerStore.Load(path);
                store.SaveBackup();
                var snapshot = store.History().Single();
                File.AppendAllText(snapshot.FilePath, "invalid");
                AssertFalse(store.History().Single().Valid, "corrupt snapshot should be disabled");
                RejectInvalid(() => store.Restore(snapshot));
                RejectInvalid(() => store.Import("not a marker", false));
                File.AppendAllText(path, "\r\nGamma=1.5");
                bool refused = false;
                try { store.Clear(); }
                catch (IOException) { refused = true; }
                AssertTrue(refused, "block stale change");
                AssertFileContent(path, GameSection + Point + "\r\nGamma=1.5");
                File.WriteAllText(path, "[Other]\n" + Point);
                RejectInvalid(() => MarkerStore.Load(path));
            });
        }

        private static void TestMarkerBackupRequired()
        {
            WithConfig(Point, path =>
            {
                File.WriteAllText(path + ".GUGU-markers", "existing");
                bool blocked = false;
                try { MarkerStore.Load(path).Clear(); }
                catch (IOException) { blocked = true; }
                AssertTrue(blocked, "abort when backup failed");
                AssertFileContent(path, GameSection + Point);
                AssertFileContent(path + ".GUGU-markers", "existing");
                AssertEqual(2, Directory.GetFiles(Path.GetDirectoryName(path)).Length, "no stray temp or lock");
            });
        }
    }
}
