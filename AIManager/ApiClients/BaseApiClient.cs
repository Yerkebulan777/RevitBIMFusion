using AIManager.Api;
using AIManager.Helpers;
using AIManager.Models;
using AIManager.Services;
using AIManager.Settings;
using AIManager.Telemetry;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using System.Diagnostics;
using System.Net;
using System.Net.Http;

namespace AIManager.ApiClients
{
    public abstract class BaseApiClient : IDisposable
    {
        private static readonly Lazy<HttpClient> SharedHttpClient = new(() => new HttpClient { Timeout = TimeSpan.FromSeconds(60) });

        protected readonly HttpClient _httpClient;
        protected readonly ILogger? _logger;
        protected readonly string _providerName;
        protected readonly string? _apiKey;
        protected readonly AIModel _model;
        private readonly HttpClientHandler? _customHandler;
        private readonly bool _usesCustomClient;

        protected BaseApiClient(AIModel model, AppSettings settings, ILogger? logger = null)
        {
            _model = model;
            _apiKey = ModelRepository.Instance.GetDecryptedApiKey(model);
            _logger = logger;
            _providerName = model.Provider.ToString();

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
                    int promptTokens = TokenCounters.EstimateTokenCount(input, _providerName);
                    int completionTokens = TokenCounters.EstimateTokenCount(output, _providerName);
                    AddTokenUsage(promptTokens, completionTokens);
                }
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Error tracking token usage from API response.");
            }
        }

        private static TokenUsageResponse? TryExtractUsageFromResponse(string responseJson)
        {
            try
            {
                OpenAIResponse? openAIResponse = JsonConvert.DeserializeObject<OpenAIResponse>(responseJson);
                return openAIResponse?.Usage;
            }
            catch (JsonException) { return null; }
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
            if (disposing && _usesCustomClient)
            {
                _httpClient?.Dispose();
                _customHandler?.Dispose();
            }
        }
    }
}
