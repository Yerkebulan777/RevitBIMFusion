#nullable enable

using CommonUtils.Logger;
using Newtonsoft.Json;

namespace AIFramework.Settings
{
    public abstract class ModuleSettingsManager<TSettings> where TSettings : class, new()
    {
        private readonly IModuleLogger _logger;
        private readonly string _settingsFilePath;

        protected ModuleSettingsManager(string moduleName, IModuleLogger logger)
        {
            if (string.IsNullOrWhiteSpace(moduleName))
            {
                throw new ArgumentException("Module name must be provided.", nameof(moduleName));
            }

            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

            _logger = logger ?? throw new ArgumentNullException(nameof(logger));

            _settingsFilePath = Path.Combine(appData, moduleName, "settings.json");

            EnsureDirectoryExists();

            Settings = LoadSettingsInternal();
        }

        public TSettings Settings { get; protected set; }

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
                _logger.Error(ex, "Error loading settings, using defaults.");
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
                _logger.Information("Settings saved.");
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Error saving settings.");
            }
        }
    }
}
