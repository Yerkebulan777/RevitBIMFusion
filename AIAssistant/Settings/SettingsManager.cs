using AIFramework.Settings;
using CommonUtils.Logger;

namespace AIAssistant.Settings
{
    public sealed class SettingsManager : ModuleSettingsManager<AppSettings>
    {
        private static readonly Lazy<SettingsManager> _instance = new(() => new SettingsManager());

        public static SettingsManager Instance => _instance.Value;

        private SettingsManager()
            : base("AIAssistant", ModuleLogger.Create<SettingsManager>())
        {
        }
    }
}
