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

/// <summary>
/// Входной task-файл BIM-Worker контракта.
/// Сериализуется из JSON, который кладёт Worker-оркестратор
/// (<c>task_{CommandId}_{AttemptToken}.json</c>).
/// </summary>
/// <remarks>
/// Контракт задан в <c>TelegramBot/Docs/BimPluginContract.md</c>:
/// Worker — источник истины, исполнитель (AddIn) только читает
/// <see cref="ResultFilePath"/> и пишет туда result-файл.
/// </remarks>
public sealed record TaskFile
{
    /// <summary>Версия контракта. <c>null</c> — допустимо для старых task-файлов без поля.</summary>
    [JsonPropertyName("contractVersion")]
    public string? ContractVersion { get; init; }

    /// <summary>ID команды в таблице <c>Commands</c> оркестратора.</summary>
    [JsonPropertyName("commandId")]
    public int CommandId { get; init; }

    /// <summary>Код команды (<c>PDF</c>, <c>DWG</c>, <c>IFC</c>, <c>BIMDOC</c>, <c>NWC</c>, <c>CLASHREP</c>, <c>AUTORES</c>, ...).</summary>
    [JsonPropertyName("commandText")]
    public string CommandText { get; init; } = string.Empty;

    /// <summary>Полный путь к исходному BIM-файлу (.rvt).</summary>
    [JsonPropertyName("filePath")]
    public string FilePath { get; init; } = string.Empty;

    /// <summary>
    /// Полный путь, по которому исполнитель обязан записать <see cref="ResultFile"/>.
    /// Worker читает результат строго отсюда.
    /// </summary>
    [JsonPropertyName("resultFilePath")]
    public string ResultFilePath { get; init; } = string.Empty;

    /// <summary>
    /// Расширяемые параметры команды. Контракт резервирует поле под произвольный JSON
    /// (сейчас Worker пишет пустой <c>{}</c>); типизирован <see cref="JsonElement"/>,
    /// чтобы не терять форму при десериализации.
    /// </summary>
    [JsonPropertyName("options")]
    public JsonElement? Options { get; init; }
}

/// <summary>
/// Выходной result-файл BIM-Worker контракта.
/// Пишется исполнителем атомарно в <see cref="TaskFile.ResultFilePath"/>.
/// </summary>
/// <remarks>
/// Контракт (<c>BimPluginContract.md</c>): <see cref="Status"/> сериализуется как
/// <c>"done"</c> или <c>"failed"</c> (camelCase). При <c>Failed</c> заполняется
/// <see cref="ErrorMessage"/>; при <c>Done</c> — <see cref="OutputFiles"/>.
/// </remarks>
public sealed record ResultFile
{
    /// <summary>Версия контракта result-файла. Всегда <c>"0.1"</c>.</summary>
    [JsonPropertyName("contractVersion")]
    public string ContractVersion { get; init; } = "0.1";

    /// <summary>Статус выполнения команды. Сериализуется в JSON как <c>"done"</c>/<c>"failed"</c>/<c>"cancelled"</c>.</summary>
    [JsonPropertyName("status")]
    public ResultStatus Status { get; init; } = ResultStatus.Failed;

    /// <summary>Сообщение об ошибке при <see cref="Status"/> = <see cref="ResultStatus.Failed"/>.</summary>
    [JsonPropertyName("errorMessage")]
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// Полный stack trace / диагностический дамп при <see cref="Status"/> = <see cref="ResultStatus.Failed"/>.
    /// Опционально: пишется, когда AddIn хочет передать Worker-у больше, чем короткое сообщение.
    /// <c>null</c> в обычных "ожидаемых" сбоях (<c>Unknown command</c>, <c>Document is not saved</c> и т.п.).
    /// </summary>
    [JsonPropertyName("errorDetails")]
    public string? ErrorDetails { get; init; }

    /// <summary>Список созданных файлов при <see cref="Status"/> = <see cref="ResultStatus.Done"/>.</summary>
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
