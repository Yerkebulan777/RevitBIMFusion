using Microsoft.Extensions.Logging;

namespace AIManager.Settings
{
    public sealed class SettingsManager : ModuleSettingsManager<AppSettings>
    {
        private static readonly ILogger _defaultLogger = LoggerFactory.Create(b => b.AddDebug()).CreateLogger<SettingsManager>();
        private static readonly Lazy<SettingsManager> _instance = new(() => new SettingsManager());

        private SettingsManager() : base("AIManager", _defaultLogger)
        {
            Initialize();
        }

        public SettingsManager(string moduleName, ILogger logger) : base(moduleName, logger)
        {
            Initialize();
        }

        public static SettingsManager Instance => _instance.Value;
    }
}
