using AIManager.Api;
using AIManager.Models;
using AIManager.Settings;
using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using System.Net.Http;
using System.Text;

namespace AIManager.ApiClients
{
    public class OpenAIApiClient(AIModel model, AppSettings settings, ILogger? logger = null) : BaseApiClient(model, settings, logger)
    {
        public async Task<string> GenerateResponseAsync(string input)
        {
            string requestUri = "https://api.openai.com/v1/chat/completions";
            HttpRequestMessage request = new(HttpMethod.Post, requestUri);
            request.Headers.Add("Authorization", $"Bearer {_apiKey}");

            ChatMessage chatMessage = new("user", input);
            OpenAIRequest requestData = new(_model.ModelIdentifier, [chatMessage]);

            request.Content = new StringContent(JsonConvert.SerializeObject(requestData), Encoding.UTF8, "application/json");

            string responseBody = await SendRequestAsync(request);
            OpenAIResponse? result = JsonConvert.DeserializeObject<OpenAIResponse>(responseBody);
            string responseText = result?.Choices?.FirstOrDefault()?.Message?.Content ?? "[OpenAI] API failed!";

            TrackTokenUsageFromResponse(responseBody, input, responseText);

            return responseText;
        }
    }
}
