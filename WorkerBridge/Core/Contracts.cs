using System.Text.Json;
using System.Text.Json.Serialization;

namespace WorkerBridge.Core;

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
    /// <summary>ID команды в таблице <c>Commands</c> оркестратора.</summary>
    [JsonPropertyName("commandId")]
    public int CommandId { get; init; }

    /// <summary>Код команды (<c>PDF</c>, <c>DWG</c>, <c>IFC</c>, <c>BIMDOC</c>, <c>NWC</c>, <c>CLASHREP</c>, <c>AUTORES</c>, ...).</summary>
    [JsonPropertyName("commandText")]
    public string CommandText { get; init; } = string.Empty;

    /// <summary>Полный путь к исходному BIM-файлу.</summary>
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
/// Контракт (<c>BimPluginContract.md</c>): <see cref="Status"/> принимает только
/// <c>"done"</c> или <c>"failed"</c>. При <c>failed</c> заполняется <see cref="ErrorMessage"/>,
/// при <c>done</c> — <see cref="OutputFiles"/>.
/// </remarks>
public sealed record ResultFile
{
    /// <summary><c>"done"</c> или <c>"failed"</c>. Любое другое значение считается битым result-файлом.</summary>
    [JsonPropertyName("status")]
    public string Status { get; init; } = "failed";

    /// <summary>Сообщение об ошибке при <see cref="Status"/> = <c>"failed"</c>.</summary>
    [JsonPropertyName("errorMessage")]
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// Полный stack trace / диагностический дамп при <see cref="Status"/> = <c>"failed"</c>.
    /// Опционально: пишется, когда AddIn хочет передать Worker-у больше, чем короткое сообщение
    /// (например, неожиданное исключение из <c>executor.Execute</c>). <c>null</c> в обычных
    /// "ожидаемых" сбоях (<c>Unknown command</c>, <c>Document is not saved</c> и т.п.).
    /// </summary>
    [JsonPropertyName("errorDetails")]
    public string? ErrorDetails { get; init; }

    /// <summary>Список созданных файлов при <see cref="Status"/> = <c>"done"</c>.</summary>
    [JsonPropertyName("outputFiles")]
    public IReadOnlyList<string> OutputFiles { get; init; } = Array.Empty<string>();

    public static ResultFile Done() =>
        new() { Status = "done", ErrorMessage = null, OutputFiles = Array.Empty<string>() };

    public static ResultFile Failed(string errorMessage) =>
        new() { Status = "failed", ErrorMessage = errorMessage, OutputFiles = Array.Empty<string>() };

    public static ResultFile Failed(string errorMessage, string errorDetails) =>
        new() { Status = "failed", ErrorMessage = errorMessage, ErrorDetails = errorDetails, OutputFiles = Array.Empty<string>() };
}
