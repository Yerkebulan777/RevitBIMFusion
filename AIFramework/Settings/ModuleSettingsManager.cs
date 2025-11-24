using Microsoft.Extensions.Logging;
using Newtonsoft.Json;

namespace AIFramework.Settings
{
    public abstract class ModuleSettingsManager<TSettings>(string moduleName, ILogger logger) where TSettings : class, new()
    {
        private readonly ILogger _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        private readonly string _settingsFilePath = InitializeSettingsPath(moduleName, logger);

        public TSettings Settings { get; protected set; }

        private static string InitializeSettingsPath(string moduleName, ILogger logger)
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
