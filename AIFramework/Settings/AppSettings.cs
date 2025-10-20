#nullable enable

namespace AIFramework.Settings
{
    public class ProxySettings
    {
        public bool UseProxy { get; set; }
        public int Port { get; set; } = 8080;
        public string? Host { get; set; } = string.Empty;
        public string? Username { get; set; } = string.Empty;
        public string? Password { get; set; } = string.Empty;


        public string? GetProxyUrl()
        {
            if (!UseProxy || string.IsNullOrWhiteSpace(Host))
            {
                return null;
            }
            else
            {
                return (string?)(string.IsNullOrEmpty(Username) ? $"http://{Host}:{Port}" : $"http://{Username}:{Password}@{Host}:{Port}");
            }
        }
    }

    public class AppSettings
    {
        public int CacheExpirationHours { get; set; } = 24;
        public string Theme { get; set; } = "Light";
        public int MaxHistoryItems { get; set; } = 100;
        public ProxySettings ProxySettings { get; set; } = new();
        public int RequestTimeoutSeconds { get; set; } = 60;
        public int MaxRetryCount { get; set; } = 3;
        public int RetryDelayMs { get; set; } = 1000;
    }
}
