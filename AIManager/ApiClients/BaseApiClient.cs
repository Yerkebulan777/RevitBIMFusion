using AIFramework.Api;
using AIFramework.Settings;
using AIFramework.Telemetry;
using AIModelManager.Helpers;
using AIModelManager.Models;
using AIModelManager.Services;
using CommonUtils.Logger;
using Newtonsoft.Json;
using System.Diagnostics;
using System.Net;
using System.Net.Http;

namespace AIModelManager.ApiClients
{
    public abstract class BaseApiClient
    {
        protected readonly HttpClient _httpClient;
        protected readonly IModuleLogger _logger;
        protected readonly string _providerName;
        protected readonly string? _apiKey;
        protected readonly AIModel _model;

        public BaseApiClient(AIModel model, AppSettings settings)
        {
            _model = model;
            _apiKey = GetDecryptedApiKey(model);
            _logger = ModuleLogger.Create<BaseApiClient>();
            _providerName = model.Provider.ToString();

            HttpClientHandler handler = new();

            if (settings?.ProxySettings?.UseProxy == true && !string.IsNullOrEmpty(settings.ProxySettings.Host))
            {
                string? proxyUrl = settings.ProxySettings.GetProxyUrl();
                if (!string.IsNullOrEmpty(proxyUrl))
                {
                    handler.Proxy = new WebProxy(proxyUrl)
                    {
                        Credentials = new NetworkCredential(settings.ProxySettings.Username, settings.ProxySettings.Password)
                    };
                    handler.UseProxy = true;
                }
            }

            _httpClient = new HttpClient(handler)
            {
                Timeout = TimeSpan.FromSeconds(settings?.RequestTimeoutSeconds ?? 60)
            };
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
                    int promptTokens = TokenCounters.EstimateTokenCount(input, _providerName);
                    int completionTokens = TokenCounters.EstimateTokenCount(output, _providerName);
                    AddTokenUsage(promptTokens, completionTokens);
                }
            }
            catch (Exception ex)
            {
                _logger.Error(ex, "Error tracking token usage from API response.");
            }
        }

        private TokenUsageResponse? TryExtractUsageFromResponse(string responseJson)
        {
            try
            {
                OpenAIResponse? openAIResponse = JsonConvert.DeserializeObject<OpenAIResponse>(responseJson);

                if (openAIResponse?.Usage != null)
                {
                    return openAIResponse.Usage;
                }
            }
            catch (JsonException)
            {
                // Ignore parsing errors
            }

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
    }
}
