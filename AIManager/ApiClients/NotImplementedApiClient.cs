using AIFramework.Settings;
using AIFramework.Telemetry;
using AIModelManager.ApiClients;
using AIModelManager.Helpers;
using AIModelManager.Models;

namespace AIlManager.ApiClients
{
    /// <summary>
    /// Generic API client for all not-yet-implemented providers
    /// </summary>
    public sealed class NotImplementedApiClient(AIModel model, AppSettings settings) : BaseApiClient(model, settings)
    {
        public Task<string> GenerateResponseAsync(string input)
        {
            int promptTokens = TokenCounters.EstimateTokenCount(input, _providerName);
            string response = $"[{_providerName}] Provider not implemented yet.";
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
