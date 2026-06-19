using System.Text.Json;
using System.Text.Json.Serialization;

namespace WorkerBridge.Core;

/// <summary>Статус выполнения BIM-команды в result-файле.</summary>
public enum ResultStatus
{
    Done,
    Failed,
    Cancelled,
}

/// <summary>Входной task-файл JSON-контракта.</summary>
public sealed record TaskFile
{
    /// <summary>Версия контракта. null — допустимо для старых task-файлов без поля.</summary>
    [JsonPropertyName("contractVersion")]
    public string? ContractVersion { get; init; }

    /// <summary>Уникальный ID команды.</summary>
    [JsonPropertyName("commandId")]
    public int CommandId { get; init; }

    /// <summary>Код команды (PDF, DWG, IFC, BIMDOC, NWC, CLASHREP, AUTORES, ...).</summary>
    [JsonPropertyName("commandText")]
    public string CommandText { get; init; } = string.Empty;

    /// <summary>Полный путь к исходному BIM-файлу (.rvt).</summary>
    [JsonPropertyName("filePath")]
    public string FilePath { get; init; } = string.Empty;

    /// <summary>Путь, по которому исполнитель обязан записать ResultFile.</summary>
    [JsonPropertyName("resultFilePath")]
    public string ResultFilePath { get; init; } = string.Empty;

    /// <summary>Расширяемые параметры команды.</summary>
    [JsonPropertyName("options")]
    public JsonElement? Options { get; init; }
}

/// <summary>Выходной result-файл BIM-Worker контракта. Пишется атомарно в TaskFile.ResultFilePath.</summary>
public sealed record ResultFile
{
    /// <summary>Версия контракта result-файла. Всегда "0.1".</summary>
    [JsonPropertyName("contractVersion")]
    public string ContractVersion { get; init; } = "0.1";

    /// <summary>Статус выполнения команды.</summary>
    [JsonPropertyName("status")]
    public ResultStatus Status { get; init; } = ResultStatus.Failed;

    /// <summary>Сообщение об ошибке при Status = Failed.</summary>
    [JsonPropertyName("errorMessage")]
    public string? ErrorMessage { get; init; }

    /// <summary>Полный stack trace при неожиданных исключениях.</summary>
    [JsonPropertyName("errorDetails")]
    public string? ErrorDetails { get; init; }

    /// <summary>Список созданных файлов при Status = Done.</summary>
    [JsonPropertyName("outputFiles")]
    public IReadOnlyList<string> OutputFiles { get; init; } = Array.Empty<string>();

    public static ResultFile Done() =>
        new() { Status = ResultStatus.Done };

    public static ResultFile Done(IReadOnlyList<string> outputFiles) =>
        new() { Status = ResultStatus.Done, OutputFiles = outputFiles };

    public static ResultFile Failed(string errorMessage) =>
        new() { Status = ResultStatus.Failed, ErrorMessage = errorMessage };

    public static ResultFile Failed(string errorMessage, string errorDetails) =>
        new() { Status = ResultStatus.Failed, ErrorMessage = errorMessage, ErrorDetails = errorDetails };
}
