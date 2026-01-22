using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace AIManager.Settings
{
    public sealed class SettingsManager : ModuleSettingsManager<AppSettings>
    {
        private static readonly ILogger _defaultLogger = NullLogger<SettingsManager>.Instance;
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
