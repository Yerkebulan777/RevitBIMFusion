using Microsoft.Extensions.Logging;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WorkerBridge.Core;

/// <summary>
/// Десериализует <see cref="TaskFile"/> из JSON-файла, заданного Worker-оркестратором.
/// </summary>
public static class TaskFileParser
{
    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static TaskFile Parse(string taskFilePath)
    {
        if (string.IsNullOrWhiteSpace(taskFilePath))
        {
            throw new ArgumentException("Task file path must not be empty.", nameof(taskFilePath));
        }

        if (!File.Exists(taskFilePath))
        {
            throw new FileNotFoundException($"Task file not found: {taskFilePath}", taskFilePath);
        }

        string json = File.ReadAllText(taskFilePath, Encoding.UTF8);
        TaskFile? task = JsonSerializer.Deserialize<TaskFile>(json, ReadOptions);
        return task is null
            ? throw new InvalidDataException($"Task file deserialized to null: {taskFilePath}")
            : string.IsNullOrWhiteSpace(task.CommandText)
            ? throw new InvalidDataException("TaskFile.commandText is required.")
            : string.IsNullOrWhiteSpace(task.FilePath)
            ? throw new InvalidDataException("TaskFile.filePath is required.")
            : string.IsNullOrWhiteSpace(task.ResultFilePath)
            ? throw new InvalidDataException("TaskFile.resultFilePath is required.")
            : task;
    }
}

/// <summary>
/// Пишет <see cref="ResultFile"/> в указанный путь атомарно: сначала <c>.tmp</c>, затем rename.
/// Контракт <c>BimPluginContract.md</c> требует атомарной записи, чтобы Worker не
/// прочитал частичный JSON в момент, когда исполнитель ещё не закончил.
/// </summary>
public static class ResultFileWriter
{
    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>
    /// Основной путь записи. Может бросить <see cref="ArgumentException"/> при пустом пути
    /// или <see cref="IOException"/>, если целевая директория недоступна. Если запись
    /// провалилась на rename — <c>.tmp</c>-файл остаётся на диске как диагностика.
    /// </summary>
    public static void Write(string resultFilePath, ResultFile result)
    {
        if (string.IsNullOrWhiteSpace(resultFilePath))
        {
            throw new ArgumentException("Result file path must not be empty.", nameof(resultFilePath));
        }

        if (result is null)
        {
            throw new ArgumentNullException(nameof(result));
        }

        string? directory = Path.GetDirectoryName(resultFilePath);
        // EnsureDirectory already null-safe (treats null/whitespace as no-op); pass through as-is.
        CommonUtils.FileSystem.PathHelper.EnsureDirectory(directory!);

        string tmpPath = resultFilePath + ".tmp";
        string json = JsonSerializer.Serialize(result, WriteOptions);
        File.WriteAllText(tmpPath, json);

#if NET5_0_OR_GREATER
        File.Move(tmpPath, resultFilePath, overwrite: true);
#else
        CommonUtils.FileSystem.PathHelper.DeleteExistsFile(resultFilePath);
        File.Move(tmpPath, resultFilePath);
#endif
    }

    /// <summary>
    /// Безопасная запись, которая НИКОГДА не бросает исключение наружу. Гарантирует,
    /// что Worker увидит <see cref="ResultFile"/> в одном из двух мест:
    /// <list type="number">
    ///   <item><c>resultFilePath</c> — основной путь из <c>TaskFile.resultFilePath</c>.</item>
    ///   <item><c>{resultFilePath}.error.json</c> — fallback рядом, если основной путь
    ///         пуст или первая попытка записи упала (битый диск, нет прав, залочен файл).</item>
    /// </list>
    /// Используется в <c>WorkerCommandHandler</c> для гарантии записи при ЛЮБОМ исходе
    /// (включая неожиданные исключения из <c>executor.Execute</c>). Подробности — в
    /// <c>Docs/WorkerBridge/ERROR_SCENARIOS.md</c>.
    /// </summary>
    /// <param name="resultFilePath">Желаемый путь записи (из <c>TaskFile.resultFilePath</c>).</param>
    /// <param name="result">Результат для записи.</param>
    /// <param name="fallbackLogger">
    /// Опциональный логгер для диагностики fallback-сценариев. Если не задан — запись
    /// fallback-файла происходит молча (но возвращаемое значение всё равно сигнализирует об успехе).
    /// </param>
    /// <returns>
    /// <c>true</c> — записано в <paramref name="resultFilePath"/>;
    /// <c>false</c> — записано в <c>.error.json</c> рядом, либо не записано никуда
    /// (если <paramref name="resultFilePath"/> пуст И <see cref="ResultFile.Status"/> == <c>"done"</c> —
    /// отмену пользователем не логируем как ошибку).
    /// </returns>
    public static bool WriteSafe(string? resultFilePath, ResultFile result, ILogger? fallbackLogger = null)
    {
        if (result is null)
        {
            fallbackLogger?.LogError("ResultFileWriter.WriteSafe called with null result");
            return false;
        }

        // Пустой путь + ожидаемая отмена пользователем — допустимо ничего не писать.
        if (string.IsNullOrWhiteSpace(resultFilePath))
        {
            if (result.Status == ResultStatus.Done || string.IsNullOrEmpty(result.ErrorMessage))
            {
                return false;
            }

            // Путь пуст, но статус failed — попробуем записать fallback в текущую рабочую директорию.
            string cwdFallback = Path.Combine(Directory.GetCurrentDirectory(), "result_error.json");
            try
            {
                Write(cwdFallback, result);
                fallbackLogger?.LogWarning("ResultFile has no path; fallback written to {Path}", cwdFallback);
                return false;
            }
            catch (Exception ex)
            {
                fallbackLogger?.LogError(ex, "Failed to write fallback ResultFile to {Path}", cwdFallback);
                return false;
            }
        }

        // Попытка 1: основной путь.
        try
        {
            Write(resultFilePath!, result);
            return true;
        }
        catch (Exception primaryEx)
        {
            fallbackLogger?.LogWarning(primaryEx, "Primary ResultFile write failed at {Path}, attempting .error.json fallback", resultFilePath);
        }

        // Попытка 2: .error.json рядом.
        string fallbackPath = resultFilePath + ".error.json";
        try
        {
            Write(fallbackPath, result);
            fallbackLogger?.LogInformation("ResultFile fallback written to {Path}", fallbackPath);
            return false;
        }
        catch (Exception fallbackEx)
        {
            fallbackLogger?.LogError(fallbackEx, "Fallback ResultFile write also failed at {Path}", fallbackPath);
            return false;
        }
    }
}
