using System.IO;
using System.Text.Json;
using MEP_Hangers.Domain.Enums;
using MEP_Hangers.Domain.Models;

namespace MEP_Hangers.Infrastructure.Configuration
{
    public class AppSettings
    {
        public Dictionary<string, CategorySettings> CategoryDefaults { get; set; } = new()
        {
            { MepCategory.Pipe.ToString(), new CategorySettings { BoundaryOffsetMm = 5.0, IncludeInsulation = true } },
            { MepCategory.Duct.ToString(), new CategorySettings { BoundaryOffsetMm = 5.0, IncludeInsulation = true } },
            { MepCategory.CableTray.ToString(), new CategorySettings { BoundaryOffsetMm = 0.5, IncludeInsulation = false } }
        };

        public double DefaultSpacingMm { get; set; } = 1200.0;
        public double DefaultFirstOffsetMm { get; set; } = 200.0;
        public double DefaultLastOffsetMm { get; set; } = 0.0;
        public bool SkipClashingSupports { get; set; } = true;
        public bool DetectStructuralFloor { get; set; } = true;
        public bool EnableManualExtraRodHeight { get; set; } = false;
        public double AdditionalRodHeightMm { get; set; } = 24.0;
    }

    public class CategorySettings
    {
        public double BoundaryOffsetMm { get; set; }
        public bool IncludeInsulation { get; set; }
    }

    public class AppConfigManager
    {
        private static readonly string ConfigPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "MEP_Hangers",
            "config.json"
        );

        public AppSettings LoadSettings()
        {
            try
            {
                if (File.Exists(ConfigPath))
                {
                    string json = File.ReadAllText(ConfigPath);
                    var settings = JsonSerializer.Deserialize<AppSettings>(json);
                    if (settings != null) return settings;
                }
            }
            catch
            {
                // Fall back to default
            }

            var defaultSettings = new AppSettings();
            SaveSettings(defaultSettings);
            return defaultSettings;
        }

        public void SaveSettings(AppSettings settings)
        {
            try
            {
                string? dir = Path.GetDirectoryName(ConfigPath);
                if (dir != null && !Directory.Exists(dir))
                {
                    Directory.CreateDirectory(dir);
                }

                string json = JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true });
                File.WriteAllText(ConfigPath, json);
            }
            catch
            {
                // Ignore config write failures
            }
        }
    }
}
