using AIFramework.Settings;
using Microsoft.Extensions.Logging;

namespace AIAssistant.Settings
{
    public sealed class SettingsManager : ModuleSettingsManager<AppSettings>
    {
        private static readonly ILogger _defaultLogger = LoggerFactory.Create(b => b.AddDebug()).CreateLogger<SettingsManager>();
        private static readonly Lazy<SettingsManager> _instance = new(() => new SettingsManager());

        // Private ctor with defaults
        private SettingsManager() : base("AIAssistant", _defaultLogger)
        {
            Initialize();
        }

        // Public ctor for DI/custom usage
        public SettingsManager(string moduleName, ILogger logger) : base(moduleName, logger)
        {
            Initialize();
        }

        public static SettingsManager Instance => _instance.Value;
    }
}
