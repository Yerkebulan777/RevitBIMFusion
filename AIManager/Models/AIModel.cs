namespace AIModelManager.Models
{
    public enum ModelType
    {
        Cloud,
        Local
    }

    public enum ModelProvider
    {
        OpenAI,
        Claude,
        Gemini,
        DeepSeek,
        Qwen,
        Local
    }

    public record AIModel
    {
        public Guid Id { get; set; } = Guid.NewGuid();
        public string Name { get; set; } = string.Empty;
        public string ModelIdentifier { get; set; } = string.Empty;
        public ModelProvider Provider { get; set; }
        public ModelType Type => Provider == ModelProvider.Local ? ModelType.Local : ModelType.Cloud;

        public string EncryptedApiKey { get; set; } = string.Empty;

        public string ModelPath { get; set; } = string.Empty;

        public bool IsEnabled { get; set; } = true;
    }
}
