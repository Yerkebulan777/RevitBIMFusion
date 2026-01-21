using Newtonsoft.Json;
using System.IO;

namespace AIManager.Telemetry
{
    public class TokenUsageInfo
    {
        public string Provider { get; set; } = string.Empty;
        public string ModelName { get; set; } = string.Empty;
        public int PromptTokens { get; set; }
        public int CompletionTokens { get; set; }
        public int TotalTokens => PromptTokens + CompletionTokens;
        public DateTime Timestamp { get; set; } = DateTime.UtcNow;
    }

    public class TokenUsageStatistics
    {
        public int TotalTokens { get; set; }
        public int TotalPromptTokens { get; set; }
        public int TotalCompletionTokens { get; set; }
        public int RequestCount { get; set; }
        public DateTime FirstRequest { get; set; }
        public DateTime LastRequest { get; set; }
        public Dictionary<string, int> TokensByProvider { get; set; } = [];
        public Dictionary<string, int> TokensByModel { get; set; } = [];
    }

    public sealed class TokenUsageTracker
    {
        private static readonly Lazy<TokenUsageTracker> _instance = new(() => new TokenUsageTracker());
        public static TokenUsageTracker Instance => _instance.Value;

        private readonly List<TokenUsageInfo> _usageHistory = [];
        private readonly object _lock = new();

        private TokenUsageTracker()
        {
        }

        public void AddUsage(TokenUsageInfo usage)
        {
            if (usage == null)
            {
                return;
            }

            lock (_lock)
            {
                _usageHistory.Add(usage);
            }
        }

        public TokenUsageStatistics GetStatistics()
        {
            lock (_lock)
            {
                return !_usageHistory.Any()
                    ? new TokenUsageStatistics()
                    : new TokenUsageStatistics
                    {
                        TotalTokens = _usageHistory.Sum(u => u.TotalTokens),
                        TotalPromptTokens = _usageHistory.Sum(u => u.PromptTokens),
                        TotalCompletionTokens = _usageHistory.Sum(u => u.CompletionTokens),
                        RequestCount = _usageHistory.Count,
                        FirstRequest = _usageHistory.Min(u => u.Timestamp),
                        LastRequest = _usageHistory.Max(u => u.Timestamp),
                        TokensByProvider = _usageHistory
                        .GroupBy(u => u.Provider)
                        .ToDictionary(g => g.Key, g => g.Sum(u => u.TotalTokens)),
                        TokensByModel = _usageHistory
                        .GroupBy(u => u.ModelName)
                        .ToDictionary(g => g.Key, g => g.Sum(u => u.TotalTokens))
                    };
            }
        }

        public void ResetStatistics()
        {
            lock (_lock)
            {
                _usageHistory.Clear();
            }
        }

        public void SaveStatistics(string filePath)
        {
            // Create a consistent snapshot to avoid race conditions while serializing
            List<TokenUsageInfo> snapshot;
            TokenUsageStatistics statistics = GetStatistics();

            lock (_lock)
            {
                snapshot = _usageHistory.ToList();
            }

            string json = JsonConvert.SerializeObject(new
            {
                Statistics = statistics,
                DetailedHistory = snapshot
            }, Formatting.Indented);

            File.WriteAllText(filePath, json);
        }

        public IReadOnlyList<TokenUsageInfo> GetUsageHistory()
        {
            lock (_lock)
            {
                return _usageHistory.ToList().AsReadOnly();
            }
        }
    }
}
