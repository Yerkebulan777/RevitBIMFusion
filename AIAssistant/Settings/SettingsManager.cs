using AIFramework.Settings;
using Microsoft.Extensions.Logging;

namespace AIAssistant.Settings
{
    public sealed class SettingsManager : ModuleSettingsManager<AppSettings>
    {
        private static readonly Lazy<SettingsManager> _instance = new(() => new SettingsManager());

        public ModuleSettingsManager()
        {
        }

        public SettingsManager(string moduleName, ILogger logger) : base(moduleName, logger)
        {
        }

        public static SettingsManager Instance => _instance.Value;

    }
}
