using AIAssistant.ApiClients;
using AIAssistant.Settings;
using AIFramework.Helpers;
using AIFramework.Models;
using AIFramework.Settings;
using AIFramework.Telemetry;
using AIManager.Views;
using Microsoft.Extensions.Logging;

namespace AIManager.Services
{
    public class ModelManagerService : IModelManagerService
    {
        private readonly ILogger<ModelManagerService> _logger;
        private readonly ResponseCache _responseCache;
        private readonly TokenUsageTracker _tokenTracker;
        private readonly Dictionary<Guid, Func<string, Task<string>>> _providerFuncCache = [];

        public ModelManagerService(ILogger<ModelManagerService> logger)
        {
            _tokenTracker = TokenUsageTracker.Instance;
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _responseCache = new ResponseCache(TimeSpan.FromHours(SettingsManager.Instance.Settings.CacheExpirationHours));
            _logger.LogInformation("Model Manager Service initialized.");
        }

        public IEnumerable<AIModel> GetAllModels()
        {
            return AIModelRepository.Instance.Models;
        }

        public IEnumerable<AIModel> GetAvailableModels()
        {
            return AIModelRepository.Instance.Models.Where(m => m.IsEnabled);
        }

        public AIModel? GetSelectedModel()
        {
            return AIModelRepository.Instance.Models.FirstOrDefault(m => m.IsEnabled);
        }

        public async Task<string> GetResponseAsync(string input, AIModel model)
        {
            if (model == null)
            {
                return "Model not selected.";
            }

            if (!model.IsEnabled)
            {
                return $"Model '{model.Name}' is disabled.";
            }

            _logger.LogInformation("Request to model: {ModelName}, Provider: {Provider}", model.Name, model.Provider);

            try
            {
                Func<string, Task<string>> providerFunc = GetProviderFuncForModel(model);
                return await providerFunc(input);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error working with model {ModelName}", model.Name);
                return $"Error: {ex.Message}";
            }
        }

        private Func<string, Task<string>> GetProviderFuncForModel(AIModel model)
        {
            if (_providerFuncCache.TryGetValue(model.Id, out Func<string, Task<string>>? cachedFunc))
            {
                return cachedFunc;
            }

            Func<string, Task<string>> newFunc;
            AppSettings settings = SettingsManager.Instance.Settings;

            // Check API key only for cloud models
            if (model.Type == ModelType.Cloud)
            {
                string? apiKey = AIModelRepository.Instance.GetDecryptedApiKey(model);

                if (string.IsNullOrEmpty(apiKey))
                {
                    throw new InvalidOperationException($"API key for model '{model.Name}' not found or not set.");
                }
            }

            newFunc = model.Provider switch
            {
                ModelProvider.OpenAI => new OpenAIApiClient(model, settings).GenerateResponseAsync,
                ModelProvider.Claude or ModelProvider.Gemini or ModelProvider.Qwen or ModelProvider.DeepSeek or ModelProvider.Local =>
                    new NotImplementedApiClient(model, settings).GenerateResponseAsync,
                _ => throw new NotSupportedException($"Provider {model.Provider} is not supported.")
            };

            Task<string> CachedCall(string input)
            {
                return _responseCache.GetOrAddAsync(
                    key: $"{model.Id}_{input}",
                    factory: () => RetryHelper.ExecuteWithRetryAsync(() => newFunc(input), settings.MaxRetryCount, settings.RetryDelayMs)
                );
            }

            Func<string, Task<string>> finalFunc = CachedCall;
            _providerFuncCache[model.Id] = finalFunc;
            return finalFunc;
        }

        public TokenUsageStatistics GetTokenUsageStatistics()
        {
            return _tokenTracker.GetStatistics();
        }

        public void ResetTokenUsageStatistics()
        {
            _tokenTracker.ResetStatistics();
        }

        public void SaveTokenUsageStatistics(string filePath)
        {
            _tokenTracker.SaveStatistics(filePath);
        }

        public void ShowModelManagementWindow()
        {
            ModelManagementWindow window = new();
            _ = window.ShowDialog();
        }
    }
}
