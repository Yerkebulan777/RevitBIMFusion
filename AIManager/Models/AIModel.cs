using Newtonsoft.Json;

namespace AIManager.Models
{
    /// <summary>
    /// Represents the type of AI model (Cloud-based or Local)
    /// </summary>
    public enum ModelType
    {
        Cloud,
        Local
    }

    /// <summary>
    /// Represents supported AI model providers
    /// </summary>
    public enum ModelProvider
    {
        OpenAI,
        Claude,
        Gemini,
        DeepSeek,
        Qwen,
        Local
    }

    /// <summary>
    /// Universal AI model configuration record
    /// </summary>
    public record AIModel
    {
        /// <summary>
        /// Unique identifier for the model
        /// </summary>
        public Guid Id { get; set; } = Guid.NewGuid();

        /// <summary>
        /// Display name of the model
        /// </summary>
        public string Name { get; set; } = string.Empty;

        /// <summary>
        /// Model identifier used in API calls (e.g., "gpt-4o", "claude-3-5-sonnet")
        /// </summary>
        public string ModelIdentifier { get; set; } = string.Empty;

        /// <summary>
        /// Provider of the model
        /// </summary>
        public ModelProvider Provider { get; set; }

        /// <summary>
        /// Type of the model (Cloud or Local) determined by provider
        /// </summary>
        public ModelType Type => Provider == ModelProvider.Local ? ModelType.Local : ModelType.Cloud;

        /// <summary>
        /// Encrypted API key for cloud models
        /// </summary>
        public string EncryptedApiKey { get; set; } = string.Empty;

        /// <summary>
        /// File path for local models
        /// </summary>
        public string ModelPath { get; set; } = string.Empty;

        /// <summary>
        /// Indicates whether the model is enabled and can be used
        /// </summary>
        public bool IsEnabled { get; set; } = true;
    }
}
