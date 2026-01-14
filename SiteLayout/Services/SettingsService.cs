using SiteLayout.Models;
using System;
using System.IO;
using Newtonsoft.Json;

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

            var json = File.ReadAllText(SettingsPath);
            return JsonConvert.DeserializeObject<MassParameters>(json);
        }

        public static void SaveParameters(MassParameters parameters)
        {
            var directory = Path.GetDirectoryName(SettingsPath);
            if (!Directory.Exists(directory))
                Directory.CreateDirectory(directory);

            var json = JsonConvert.SerializeObject(parameters, Formatting.Indented);
            File.WriteAllText(SettingsPath, json);
        }
    }
}
