using System.Text.Json.Serialization;

namespace TelegramBotBridge.Core;

public sealed record TaskFile
{
    [JsonPropertyName("commandId")]
    public int CommandId { get; init; }

    [JsonPropertyName("commandText")]
    public string CommandText { get; init; } = string.Empty;

    [JsonPropertyName("filePath")]
    public string FilePath { get; init; } = string.Empty;

    [JsonPropertyName("resultFilePath")]
    public string ResultFilePath { get; init; } = string.Empty;

    [JsonPropertyName("options")]
    public string? Options { get; init; }
}

public sealed record ResultFile
{
    [JsonPropertyName("status")]
    public string Status { get; init; } = "failed";

    [JsonPropertyName("errorMessage")]
    public string? ErrorMessage { get; init; }

    [JsonPropertyName("outputFiles")]
    public IReadOnlyList<string> OutputFiles { get; init; } = Array.Empty<string>();

    public static ResultFile Done() =>
        new() { Status = "done", ErrorMessage = null, OutputFiles = Array.Empty<string>() };

    public static ResultFile Failed(string errorMessage) =>
        new() { Status = "failed", ErrorMessage = errorMessage, OutputFiles = Array.Empty<string>() };
}
