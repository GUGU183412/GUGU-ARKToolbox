using System;
using System.IO;

namespace GuguToolbox.PatchTests
{
    internal static partial class Program
    {
        private static void TestArkTerminalThemeContract()
        {
            string appXaml = ReadSource("App.xaml");
            string project = ReadSource("GUGUToolbox.csproj");
            string theme = ReadSource(Path.Combine("Themes", "ArkTheme.xaml"));

            AssertSourceContains(appXaml, "Themes/ArkTheme.xaml", "application should merge the Ark theme");
            AssertSourceContains(project, "Themes\\ArkTheme.xaml", "project should compile the Ark theme");
            AssertSourceContains(theme, "x:Key=\"ArkBackgroundBrush\"", "theme should define the background token");
            AssertSourceContains(theme, "x:Key=\"ArkAccentBrush\"", "theme should define the accent token");
            AssertSourceContains(theme, "x:Key=\"ArkPrimaryButton\"", "theme should define the primary button");
            AssertSourceContains(theme, "x:Key=\"ArkCard\"", "theme should define the card surface");
            AssertSourceContains(theme, "FocusVisualStyle", "theme should preserve visible keyboard focus");
        }

        private static void TestArkTerminalWindowComposition()
        {
            string window = ReadSource("MainWindow.xaml");

            AssertSourceContains(window, "Width=\"860\"", "window should use the expanded terminal width");
            AssertSourceContains(window, "Height=\"680\"", "window should use the expanded terminal height");
            AssertSourceContains(window, "x:Name=\"MainTabs\"", "main navigation should have a stable name");
            AssertSourceContains(window, "方舟生存终端", "header should communicate the product-specific direction");
            AssertSourceContains(window, "x:Name=\"installProgressBar\"", "installer should expose visible progress");
            AssertSourceContains(window, "MinimizeButton_Click", "custom chrome should provide minimize behavior");

            string installButton = ReadOpeningTag(window, "x:Name=\"btnInstall\"");
            AssertSourceContains(installButton, "Style=\"{StaticResource ArkPrimaryButton}\"", "install action should use the shared primary style");
            AssertSourceDoesNotContain(installButton, "Background=", "disabled state must not be overridden by a local background");
        }

        private static void TestFunctionalMotionContract()
        {
            string window = ReadSource("MainWindow.xaml");
            string codeBehind = ReadSource("MainWindow.xaml.cs");

            AssertSourceContains(window, "x:Key=\"WindowEntranceStoryboard\"", "window should define entrance motion");
            AssertSourceContains(window, "SelectionChanged=\"MainTabs_SelectionChanged\"", "tabs should trigger content motion");
            AssertSourceContains(codeBehind, "SystemParameters.ClientAreaAnimation", "motion should respect Windows animation settings");
            AssertSourceContains(codeBehind, "AnimateDropZone", "drop zone should provide functional drag feedback");
            AssertSourceContains(codeBehind, "installProgressBar.Value", "installer should report per-file visual progress");
        }

        private static void TestReleaseVersionAlignment()
        {
            AssertSourceContains(ReadSource("MainWindow.xaml"), "V0.1.7", "window version should be 0.1.7");
            AssertSourceContains(ReadSource("release.ps1"), "$version = \"0.1.7\"", "release script should package 0.1.7");
            AssertSourceContains(ReadSource(Path.Combine("Properties", "AssemblyInfo.cs")), "AssemblyVersion(\"0.1.7.0\")", "assembly version should be 0.1.7.0");
            AssertSourceContains(ReadSource("README.md"), "GUGU方舟工具箱V0.1.7", "README should point to the current package");
        }

        private static string ReadSource(string relativePath)
        {
            string root = Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "..", "..", ".."));
            string path = Path.Combine(root, relativePath);
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("source file not found", path);
            }

            return File.ReadAllText(path);
        }

        private static void AssertSourceContains(string source, string expected, string message)
        {
            if (source.IndexOf(expected, StringComparison.Ordinal) < 0)
            {
                throw new InvalidOperationException(message + ": missing " + expected);
            }
        }

        private static void AssertSourceDoesNotContain(string source, string forbidden, string message)
        {
            if (source.IndexOf(forbidden, StringComparison.Ordinal) >= 0)
            {
                throw new InvalidOperationException(message + ": found " + forbidden);
            }
        }

        private static string ReadOpeningTag(string source, string marker)
        {
            int markerIndex = source.IndexOf(marker, StringComparison.Ordinal);
            if (markerIndex < 0)
            {
                throw new InvalidOperationException("opening tag marker not found: " + marker);
            }

            int start = source.LastIndexOf('<', markerIndex);
            int end = source.IndexOf('>', markerIndex);
            if (start < 0 || end < 0)
            {
                throw new InvalidOperationException("opening tag is incomplete: " + marker);
            }

            return source.Substring(start, end - start + 1);
        }
    }
}
