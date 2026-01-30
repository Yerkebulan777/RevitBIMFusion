using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using System.IO;

namespace AIManager.Settings
{
    public abstract class ModuleSettingsManager<TSettings> where TSettings : class, new()
    {
        private readonly ILogger _logger;
        private readonly string _settingsFilePath;
        public TSettings Settings { get; protected set; } = new TSettings();

        protected ModuleSettingsManager(string moduleName, ILogger logger)
        {
            CommonUtils.Guards.ArgumentNullException.ThrowIfNull(logger, nameof(logger));
            _logger = logger;
            _settingsFilePath = InitializeSettingsPath(moduleName);
        }

        private static string InitializeSettingsPath(string moduleName)
        {
            if (string.IsNullOrWhiteSpace(moduleName))
            {
                throw new ArgumentException("Module name must be provided.", nameof(moduleName));
            }

            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

            return Path.Combine(appData, moduleName, "settings.json");
        }

        protected void Initialize()
        {
            EnsureDirectoryExists();
            Settings = LoadSettingsInternal();
        }

        protected virtual void EnsureDirectoryExists()
        {
            string? directory = Path.GetDirectoryName(_settingsFilePath);
            if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            {
                _ = Directory.CreateDirectory(directory);
            }
        }

        private TSettings LoadSettingsInternal()
        {
            try
            {
                if (File.Exists(_settingsFilePath))
                {
                    string json = File.ReadAllText(_settingsFilePath);
                    return JsonConvert.DeserializeObject<TSettings>(json) ?? new TSettings();
                }

                TSettings defaults = new();
                SaveInternal(defaults);
                return defaults;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error loading settings, using defaults.");
                return new TSettings();
            }
        }

        public void Reload()
        {
            Settings = LoadSettingsInternal();
        }

        public void SaveSettings()
        {
            SaveInternal(Settings);
        }

        protected void SaveInternal(TSettings settings)
        {
            try
            {
                string json = JsonConvert.SerializeObject(settings, Formatting.Indented);
                File.WriteAllText(_settingsFilePath, json);
                _logger.LogInformation("Settings saved.");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error saving settings.");
            }
        }
    }
}
