using System;
using System.IO;
using System.Text.Json;

namespace FotoLabek.Helpers
{
    public class AppSettings
    {
        public string Language { get; set; } = "PL";
        public bool IsLightTheme { get; set; } = false;
        public string LastFolder { get; set; } = string.Empty;
        public string WatermarkText { get; set; } = "© OGŚ Photography";
        public string WatermarkLogoPath { get; set; } = string.Empty;
        public double WatermarkOpacity { get; set; } = 0.65;
        public int WatermarkPosition { get; set; } = 0;
        public bool EmbedSRGB { get; set; } = true;
        public bool StripMetadataOnExport { get; set; } = true;
        public int ExportSizeIndex { get; set; } = 0;
        public double JpegQuality { get; set; } = 95.0;
        public bool AutoSidecar { get; set; } = true;
    }

    public static class AppSettingsManager
    {
        private static readonly string SettingsPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "FotoLabekPRO",
            "settings_v4.json");

        public static AppSettings Load()
        {
            try
            {
                if (File.Exists(SettingsPath))
                {
                    string json = File.ReadAllText(SettingsPath);
                    var s = JsonSerializer.Deserialize<AppSettings>(json);
                    if (s != null) return s;
                }
            }
            catch { }
            return new AppSettings();
        }

        public static void Save(AppSettings settings)
        {
            try
            {
                string? dir = Path.GetDirectoryName(SettingsPath);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                string json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(SettingsPath, json);
            }
            catch { }
        }
    }
}
