using Newtonsoft.Json;
using SiteLayout.Models;
using System.IO;

namespace SiteLayout.Services
{
    public static class SettingsService
    {
        private static readonly string SettingsPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "RevitBIMFusion",
            "sitelayout_settings.json"
        );

        public static SiteLayoutParameters LoadLastParameters()
        {
            if (!File.Exists(SettingsPath))
            {
                return new SiteLayoutParameters
                {
                    FirstFloorHeightMm = 3500,
                    TypicalFloorHeightMm = 3000,
                    TypicalFloorsCount = 5,
                    DeleteExistingLevels = true
                };
            }

            string json = File.ReadAllText(SettingsPath);
            SiteLayoutParameters? parameters = JsonConvert.DeserializeObject<SiteLayoutParameters>(json);

            return parameters ?? new SiteLayoutParameters
            {
                FirstFloorHeightMm = 3500,
                TypicalFloorHeightMm = 3000,
                TypicalFloorsCount = 5,
                DeleteExistingLevels = true
            };
        }

        public static void SaveParameters(SiteLayoutParameters parameters)
        {
            string? directory = Path.GetDirectoryName(SettingsPath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                _ = Directory.CreateDirectory(directory);
            }

            string json = JsonConvert.SerializeObject(parameters, Formatting.Indented);
            File.WriteAllText(SettingsPath, json);
        }
    }
}

