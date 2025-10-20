using AIAssistant.ApiClients;
using AIAssistant.Helpers;
using AIAssistant.Models;
using AIAssistant.Settings;
using AIFramework.Settings;
using AIFramework.Telemetry;
using CommonUtils.Logger;

namespace AIAssistant
{
    public class AIAssistant
    {
        private readonly IModuleLogger _logger;
        private readonly ResponseCache _responseCache;
        private readonly TokenUsageTracker _tokenTracker;
        private readonly Dictionary<Guid, Func<string, Task<string>>> _providerFuncCache = [];

        public AIAssistant()
        {
            _logger = ModuleLogger.Create<AIAssistant>();
            _tokenTracker = TokenUsageTracker.Instance;
            _responseCache = new ResponseCache(TimeSpan.FromHours(SettingsManager.Instance.Settings.CacheExpirationHours));
            _logger.Information("AI Assistant initialized.");
        }

        public async Task<string> GetResponseAsync(string input, AIModel model)
        {
            if (model == null)
            {
                return "Модель не выбрана.";
            }

            if (!model.IsEnabled)
            {
                return $"Модель '{model.Name}' отключена.";
            }

            _logger.Information("Запрос к модели: {ModelName}, Провайдер: {Provider}", model.Name, model.Provider);

            try
            {
                Func<string, Task<string>> providerFunc = GetProviderFuncForModel(model);
                return await providerFunc(input);
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Ошибка при работе с моделью {ModelName}", model.Name);
                return $"Ошибка: {ex.Message}";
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

            // Проверяем API ключ только для облачных моделей
            if (model.Type == ModelType.Cloud)
            {
                string? apiKey = ModelManager.Instance.GetDecryptedApiKey(model);
                if (string.IsNullOrEmpty(apiKey))
                {
                    throw new InvalidOperationException($"API ключ для модели '{model.Name}' не найден или не задан.");
                }
            }

            newFunc = model.Provider switch
            {
                ModelProvider.OpenAI => new OpenAIApiClient(model, settings).GenerateResponseAsync,
                ModelProvider.Gemini or ModelProvider.Qwen or ModelProvider.DeepSeek or ModelProvider.Local =>
                    new NotImplementedApiClient(model, settings).GenerateResponseAsync,
                _ => throw new NotSupportedException($"Провайдер {model.Provider} не поддерживается.")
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
    }
}