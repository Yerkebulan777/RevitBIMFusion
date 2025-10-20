#nullable enable

using Newtonsoft.Json;

namespace AIFramework.Api
{
    public class ChatMessage
    {
        [JsonProperty("role")]
        public string Role { get; set; } = string.Empty;

        [JsonProperty("content")]
        public string Content { get; set; } = string.Empty;

        public ChatMessage()
        {
        }

        public ChatMessage(string role, string content)
        {
            Role = role ?? throw new ArgumentNullException(nameof(role));
            Content = content ?? throw new ArgumentNullException(nameof(content));
        }
    }

    public class OpenAIRequest
    {
        [JsonProperty("model")]
        public string Model { get; set; } = string.Empty;

        [JsonProperty("messages")]
        public ChatMessage[] Messages { get; set; } = Array.Empty<ChatMessage>();

        [JsonProperty("max_tokens")]
        public int? MaxTokens { get; set; }

        [JsonProperty("temperature")]
        public double? Temperature { get; set; }

        public OpenAIRequest(string model, ChatMessage[] messages, int? maxTokens = null, double? temperature = null)
        {
            Model = model ?? throw new ArgumentNullException(nameof(model));
            Messages = messages ?? throw new ArgumentNullException(nameof(messages));

            if (string.IsNullOrWhiteSpace(model))
            {
                throw new ArgumentException("Model cannot be empty or whitespace.", nameof(model));
            }

            if (messages.Length == 0)
            {
                throw new ArgumentException("Messages array cannot be empty.", nameof(messages));
            }

            MaxTokens = maxTokens;
            Temperature = temperature;
        }
    }

    public class ChatChoice
    {
        [JsonProperty("message")]
        public ChatMessage? Message { get; set; }

        [JsonProperty("finish_reason")]
        public string FinishReason { get; set; } = string.Empty;
    }

    public class TokenUsageResponse
    {
        [JsonProperty("prompt_tokens")]
        public int PromptTokens { get; set; }

        [JsonProperty("completion_tokens")]
        public int CompletionTokens { get; set; }

        [JsonProperty("total_tokens")]
        public int TotalTokens { get; set; }
    }

    public class OpenAIResponse
    {
        [JsonProperty("id")]
        public string Id { get; set; } = string.Empty;

        [JsonProperty("choices")]
        public ChatChoice[] Choices { get; set; } = Array.Empty<ChatChoice>();

        [JsonProperty("usage")]
        public TokenUsageResponse? Usage { get; set; }

        [JsonProperty("model")]
        public string Model { get; set; } = string.Empty;
    }
}
