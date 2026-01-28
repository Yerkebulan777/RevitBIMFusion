using Newtonsoft.Json;
using SiteLayout.Models;
using System.IO;

namespace SiteLayout.Services
{
    public static class SettingsService
    {
        private static readonly string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        private static readonly string SettingsPath = Path.Combine(appData, "RevitBIMFusion", "settings.json");

        public static SiteLayoutParameters LoadLastParameters()
        {
            if (!File.Exists(SettingsPath))
            {
                return new SiteLayoutParameters
                {
                    TotalFloorsCount = 9,
                    ParapetHeightMm = 1200,
                    FirstFloorHeightMm = 4200,
                    TypicalFloorHeightMm = 3300,
                    DeleteExistingLevels = true
                };
            }

            string json = File.ReadAllText(SettingsPath);

            SiteLayoutParameters? parameters = JsonConvert.DeserializeObject<SiteLayoutParameters>(json);

            return parameters ?? new SiteLayoutParameters
            {
                TotalFloorsCount = 9,
                ParapetHeightMm = 1200,
                FirstFloorHeightMm = 4200,
                TypicalFloorHeightMm = 3300,
                DeleteExistingLevels = true
            };
        }

        public static void SaveParameters(SiteLayoutParameters parameters)
        {
            string? directory = Path.GetDirectoryName(SettingsPath);

            if (string.IsNullOrWhiteSpace(directory))
            {
                return;
            }

            if (!Directory.Exists(directory))
            {
                _ = Directory.CreateDirectory(directory);
            }

            string json = JsonConvert.SerializeObject(parameters, Formatting.Indented);
            File.WriteAllText(SettingsPath, json);
        }
    }
}

