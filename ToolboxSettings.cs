using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace GuguToolbox
{
    public sealed class ToolboxSettings
    {
        public bool DarkTheme { get; set; }
        public string GamePath { get; set; } = "";
        public string ConfigFilePath { get; set; } = "";
        public string CustomPresetFolder { get; set; } = "";

        public bool IsKeyboardMode { get; set; } = true;
        public byte KeyCode { get; set; } = 0x41;
        public string KeyName { get; set; } = "A";
        public int MouseButtonIndex { get; set; } = 0;
        public double ClickIntervalSeconds { get; set; } = 0.1;

        public bool RemoveSomeLight { get; set; } = true;
        public bool RemoveWaterSurface { get; set; } = true;
        public bool RemoveUnderwater { get; set; } = true;
        public bool RemoveVolumetricCloud { get; set; } = true;
        public bool RemoveWaterReflection { get; set; } = true;
        public bool CloseSomeTreeLight { get; set; } = true;
        public bool RemoveGroundGrass { get; set; } = true;
        public bool RemoveFog { get; set; } = true;

        public static string DefaultSettingsPath
        {
            get
            {
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
                return Path.Combine(appData, "GuguToolbox", "settings.ini");
            }
        }

        public static ToolboxSettings Load(string path = null)
        {
            string targetPath = string.IsNullOrWhiteSpace(path) ? DefaultSettingsPath : path;
            ToolboxSettings settings = new ToolboxSettings();

            if (!File.Exists(targetPath))
            {
                return settings;
            }

            try
            {
                Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (string rawLine in File.ReadAllLines(targetPath, Encoding.UTF8))
                {
                    if (string.IsNullOrWhiteSpace(rawLine) || rawLine.StartsWith("#"))
                    {
                        continue;
                    }

                    int separator = rawLine.IndexOf('=');
                    if (separator <= 0)
                    {
                        continue;
                    }

                    string key = rawLine.Substring(0, separator).Trim();
                    string value = rawLine.Substring(separator + 1);
                    map[key] = value;
                }

                settings.DarkTheme = ReadBool(map, "DarkTheme", false);
                settings.GamePath = ReadString(map, "GamePath", settings.GamePath);
                settings.ConfigFilePath = ReadString(map, "ConfigFilePath", settings.ConfigFilePath);
                settings.CustomPresetFolder = ReadString(map, "CustomPresetFolder", settings.CustomPresetFolder);

                settings.IsKeyboardMode = ReadBool(map, "IsKeyboardMode", settings.IsKeyboardMode);
                settings.KeyCode = ReadByte(map, "KeyCode", settings.KeyCode);
                settings.KeyName = ReadString(map, "KeyName", settings.KeyName);
                settings.MouseButtonIndex = ClampInt(ReadInt(map, "MouseButtonIndex", settings.MouseButtonIndex), 0, 2);
                settings.ClickIntervalSeconds = ClampDouble(ReadDouble(map, "ClickIntervalSeconds", settings.ClickIntervalSeconds), 0.01, 100.0);

                settings.RemoveSomeLight = ReadBool(map, "RemoveSomeLight", settings.RemoveSomeLight);
                settings.RemoveWaterSurface = ReadBool(map, "RemoveWaterSurface", settings.RemoveWaterSurface);
                settings.RemoveUnderwater = ReadBool(map, "RemoveUnderwater", settings.RemoveUnderwater);
                settings.RemoveVolumetricCloud = ReadBool(map, "RemoveVolumetricCloud", settings.RemoveVolumetricCloud);
                settings.RemoveWaterReflection = ReadBool(map, "RemoveWaterReflection", settings.RemoveWaterReflection);
                settings.CloseSomeTreeLight = ReadBool(map, "CloseSomeTreeLight", settings.CloseSomeTreeLight);
                settings.RemoveGroundGrass = ReadBool(map, "RemoveGroundGrass", settings.RemoveGroundGrass);
                settings.RemoveFog = ReadBool(map, "RemoveFog", settings.RemoveFog);
            }
            catch
            {
                return new ToolboxSettings();
            }

            return settings;
        }

        public void Save(string path = null)
        {
            string targetPath = string.IsNullOrWhiteSpace(path) ? DefaultSettingsPath : path;
            string directory = Path.GetDirectoryName(targetPath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            string[] lines =
            {
                "# GUGU方舟工具箱本地配置",
                "DarkTheme=" + DarkTheme,
                "GamePath=" + (GamePath ?? ""),
                "ConfigFilePath=" + (ConfigFilePath ?? ""),
                "CustomPresetFolder=" + (CustomPresetFolder ?? ""),
                "IsKeyboardMode=" + IsKeyboardMode,
                "KeyCode=" + KeyCode.ToString(CultureInfo.InvariantCulture),
                "KeyName=" + (KeyName ?? "A"),
                "MouseButtonIndex=" + MouseButtonIndex.ToString(CultureInfo.InvariantCulture),
                "ClickIntervalSeconds=" + ClickIntervalSeconds.ToString(CultureInfo.InvariantCulture),
                "RemoveSomeLight=" + RemoveSomeLight,
                "RemoveWaterSurface=" + RemoveWaterSurface,
                "RemoveUnderwater=" + RemoveUnderwater,
                "RemoveVolumetricCloud=" + RemoveVolumetricCloud,
                "RemoveWaterReflection=" + RemoveWaterReflection,
                "CloseSomeTreeLight=" + CloseSomeTreeLight,
                "RemoveGroundGrass=" + RemoveGroundGrass,
                "RemoveFog=" + RemoveFog
            };

            File.WriteAllLines(targetPath, lines, new UTF8Encoding(false));
        }

        private static string ReadString(Dictionary<string, string> map, string key, string fallback)
        {
            string value;
            return map.TryGetValue(key, out value) ? value : fallback;
        }

        private static bool ReadBool(Dictionary<string, string> map, string key, bool fallback)
        {
            string value;
            bool parsed;
            return map.TryGetValue(key, out value) && bool.TryParse(value, out parsed) ? parsed : fallback;
        }

        private static byte ReadByte(Dictionary<string, string> map, string key, byte fallback)
        {
            string value;
            byte parsed;
            return map.TryGetValue(key, out value) &&
                byte.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed)
                ? parsed
                : fallback;
        }

        private static int ReadInt(Dictionary<string, string> map, string key, int fallback)
        {
            string value;
            int parsed;
            return map.TryGetValue(key, out value) &&
                int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed)
                ? parsed
                : fallback;
        }

        private static double ReadDouble(Dictionary<string, string> map, string key, double fallback)
        {
            string value;
            double parsed;
            return map.TryGetValue(key, out value) &&
                double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out parsed)
                ? parsed
                : fallback;
        }

        private static int ClampInt(int value, int min, int max)
        {
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }

        private static double ClampDouble(double value, double min, double max)
        {
            if (double.IsNaN(value) || double.IsInfinity(value)) return min;
            if (value < min) return min;
            if (value > max) return max;
            return value;
        }
    }
}
