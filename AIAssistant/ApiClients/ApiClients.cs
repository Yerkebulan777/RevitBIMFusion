using AIAssistant.Models;
using AIFramework.Api;
using AIFramework.Helpers;
using AIFramework.Models;
using AIFramework.Settings;
using AIFramework.Telemetry;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using System.Diagnostics;
using System.Net;
using System.Net.Http;

namespace AIAssistant.ApiClients
{
    public abstract class BaseApiClient : IDisposable
    {
        private static readonly Lazy<HttpClient> SharedHttpClient = new(() =>
        {
            var client = new HttpClient
            {
                Timeout = TimeSpan.FromSeconds(60)
            };
            return client;
        });

        protected readonly HttpClient _httpClient;
        protected readonly ILogger _logger;
        protected readonly string _providerName;
        protected readonly string? _apiKey;
        protected readonly AIModel _model;
        private readonly HttpClientHandler? _customHandler;
        private readonly bool _usesCustomClient;

        public BaseApiClient(AIModel model, AppSettings settings, ILogger? logger = null)
        {
            _model = model;
            _apiKey = GetDecryptedApiKey(model);
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _providerName = model.Provider.ToString();

            // Используем shared HttpClient если прокси не настроен
            if (settings?.ProxySettings?.UseProxy == true && !string.IsNullOrEmpty(settings.ProxySettings.Host))
            {
                _customHandler = new HttpClientHandler();
                string? proxyUrl = settings.ProxySettings.GetProxyUrl();
                if (!string.IsNullOrEmpty(proxyUrl))
                {
                    _customHandler.Proxy = new WebProxy(proxyUrl)
                    {
                        Credentials = new NetworkCredential(settings.ProxySettings.Username, settings.ProxySettings.Password)
                    };
                    _customHandler.UseProxy = true;
                }

                _httpClient = new HttpClient(_customHandler, disposeHandler: true)
                {
                    Timeout = TimeSpan.FromSeconds(settings?.RequestTimeoutSeconds ?? 60)
                };
                _usesCustomClient = true;
            }
            else
            {
                _httpClient = SharedHttpClient.Value;
                _usesCustomClient = false;

                // Применяем timeout через CancellationToken в SendRequestAsync
                if (settings?.RequestTimeoutSeconds != null && settings.RequestTimeoutSeconds != 60)
                {
                    _logger.LogWarning("Custom timeout ignored when using shared HttpClient. Use CancellationToken for custom timeouts.");
                }
            }
        }

        protected async Task<string> SendRequestAsync(HttpRequestMessage request)
        {
            HttpResponseMessage response = await _httpClient.SendAsync(request);
            string responseBody = await response.Content.ReadAsStringAsync();

            if (!response.IsSuccessStatusCode)
            {
                throw new HttpRequestException($"API error ({request.RequestUri}): {(int)response.StatusCode} - {responseBody}");
            }

            Debug.WriteLine($"Response from {request.RequestUri}: {responseBody}");
            return responseBody;
        }

        private string? GetDecryptedApiKey(AIModel model)
        {
            return ModelManager.Instance.GetDecryptedApiKey(model);
        }

        protected void TrackTokenUsageFromResponse(string responseJson, string input, string output)
        {
            try
            {
                TokenUsageResponse? usage = TryExtractUsageFromResponse(responseJson);

                if (usage != null)
                {
                    AddTokenUsage(usage.PromptTokens, usage.CompletionTokens);
                }
                else
                {
                    // Fallback к оценке токенов если usage блок отсутствует
                    int promptTokens = TokenCounters.EstimateTokenCount(input, _providerName);
                    int completionTokens = TokenCounters.EstimateTokenCount(output, _providerName);
                    AddTokenUsage(promptTokens, completionTokens);
                }
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error tracking token usage from API response.");
            }
        }

        private TokenUsageResponse? TryExtractUsageFromResponse(string responseJson)
        {
            // Пытаемся десериализовать как OpenAI ответ
            try
            {
                OpenAIResponse? openAIResponse = JsonConvert.DeserializeObject<OpenAIResponse>(responseJson);
                if (openAIResponse?.Usage != null)
                {
                    return openAIResponse.Usage;
                }
            }
            catch (JsonException) { /* Игнорируем ошибки парсинга */ }


            // Можно добавить другие форматы ответов здесь
            // например, для Gemini, Qwen, DeepSeek когда они будут реализованы

            return null;
        }

        private void AddTokenUsage(int promptTokens, int completionTokens)
        {
            TokenUsageTracker.Instance.AddUsage(new TokenUsageInfo
            {
                Provider = _providerName,
                ModelName = _model.ModelIdentifier,
                PromptTokens = promptTokens,
                CompletionTokens = completionTokens
            });
        }

        public void Dispose()
        {
            Dispose(true);
            GC.SuppressFinalize(this);
        }

        protected virtual void Dispose(bool disposing)
        {
            if (disposing)
            {
                // Dispose только если используется кастомный HttpClient (с прокси)
                if (_usesCustomClient)
                {
                    _httpClient?.Dispose();
                    _customHandler?.Dispose();
                }
            }
        }
    }


}
