using AIManager.Helpers;
using AIManager.Models;
using AIManager.Settings;
using AIManager.Telemetry;
using Microsoft.Extensions.Logging;

namespace AIManager.ApiClients
{
    public sealed class NotImplementedApiClient(AIModel model, AppSettings settings, ILogger? logger = null) : BaseApiClient(model, settings, logger)
    {
        public Task<string> GenerateResponseAsync(string input)
        {
            int promptTokens = TokenCounters.EstimateTokenCount(input, _providerName);
            string response = $"[{_providerName}] Provider not implemented.";
            int completionTokens = TokenCounters.EstimateTokenCount(response, _providerName);

            TokenUsageTracker.Instance.AddUsage(new TokenUsageInfo
            {
                Provider = _providerName,
                ModelName = _model.ModelIdentifier,
                PromptTokens = promptTokens,
                CompletionTokens = completionTokens
            });

            return Task.FromResult(response);
        }
    }
}
