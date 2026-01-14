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
            "mass_settings.json"
        );

        public static MassParameters LoadLastParameters()
        {
            if (!File.Exists(SettingsPath))
            {
                return new MassParameters
                {
                    FirstFloorHeight = 3500,
                    TypicalFloorHeight = 3000,
                    TypicalFloorsCount = 5
                };
            }

            string json = File.ReadAllText(SettingsPath);
            return JsonConvert.DeserializeObject<MassParameters>(json);
        }

        public static void SaveParameters(MassParameters parameters)
        {
            string directory = Path.GetDirectoryName(SettingsPath);
            if (!Directory.Exists(directory))
            {
                _ = Directory.CreateDirectory(directory);
            }

            string json = JsonConvert.SerializeObject(parameters, Formatting.Indented);
            File.WriteAllText(SettingsPath, json);
        }
    }
}
