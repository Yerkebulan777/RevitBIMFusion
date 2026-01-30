using AIManager.ApiClients;
using AIManager.Helpers;
using AIManager.Models;
using AIManager.Settings;
using AIManager.Telemetry;
using AIManager.ViewModels;
using AIManager.Views;
using Microsoft.Extensions.DependencyInjection;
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
            CommonUtils.Guards.ArgumentNullException.ThrowIfNull(logger, nameof(logger));
            _logger = logger;
            _responseCache = new ResponseCache(TimeSpan.FromHours(SettingsManager.Instance.Settings.CacheExpirationHours));
            _logger.LogInformation("Model Manager Service initialized.");
        }

        public IEnumerable<AIModel> GetAllModels()
        {
            return ModelRepository.Instance.Models;
        }

        public IEnumerable<AIModel> GetAvailableModels()
        {
            return ModelRepository.Instance.Models.Where(m => m.IsEnabled);
        }

        public AIModel? GetSelectedModel()
        {
            return ModelRepository.Instance.Models.FirstOrDefault(m => m.IsEnabled);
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

            AppSettings settings = SettingsManager.Instance.Settings;

            if (model.Type == ModelType.Cloud)
            {
                string? apiKey = ModelRepository.Instance.GetDecryptedApiKey(model);
                if (string.IsNullOrEmpty(apiKey))
                {
                    throw new InvalidOperationException($"API key for model '{model.Name}' not found.");
                }
            }

            Func<string, Task<string>> newFunc = model.Provider switch
            {
                ModelProvider.OpenAI => new OpenAIApiClient(model, settings).GenerateResponseAsync,
                _ => new NotImplementedApiClient(model, settings).GenerateResponseAsync
            };

            Task<string> CachedCall(string input)
            {
                return _responseCache.GetOrAddAsync(
                key: $"{model.Id}_{input}",
                factory: () => RetryHelper.ExecuteWithRetryAsync(() => newFunc(input), settings.MaxRetryCount, settings.RetryDelayMs)
            );
            }

            _providerFuncCache[model.Id] = CachedCall;
            return CachedCall;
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
            IServiceProvider services = CommonUtils.Commands.ServiceProviderAccessor.Services
                ?? throw new InvalidOperationException("ServiceProviderAccessor.Services not initialized.");
            ModelManagementViewModel viewModel = services.GetRequiredService<ModelManagementViewModel>();

            ModelManagementWindow window = new(viewModel);
            _ = window.ShowDialog();
        }
    }
}
