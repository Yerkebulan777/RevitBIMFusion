using Microsoft.Extensions.Logging;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace WorkerBridge.Core;

/// <summary>Десериализует TaskFile из JSON-файла, заданного Worker-оркестратором.</summary>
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

        if (task is null)
        {
            throw new InvalidDataException($"Task file deserialized to null: {taskFilePath}");
        }

        EnsureRequiredFields(task);

        if (!CommonUtils.FileSystem.PathHelper.IsValidFilePath(task.ResultFilePath))
        {
            throw new ArgumentException($"Invalid result file path: {task.ResultFilePath}");
        }

        return task;
    }

    private static void EnsureRequiredFields(TaskFile task)
    {
        if (string.IsNullOrWhiteSpace(task.CommandText))
        {
            throw new InvalidDataException("TaskFile.commandText is required.");
        }

        if (string.IsNullOrWhiteSpace(task.FilePath))
        {
            throw new InvalidDataException("TaskFile.filePath is required.");
        }

        if (string.IsNullOrWhiteSpace(task.ResultFilePath))
        {
            throw new InvalidDataException("TaskFile.resultFilePath is required.");
        }
    }
}

/// <summary>Пишет ResultFile атомарно: сначала .tmp, затем rename.</summary>
public static class ResultFileWriter
{
    private static readonly JsonSerializerOptions WriteOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) },
    };

    /// <summary>Основной путь записи. При ошибке .tmp остаётся на диске для диагностики.</summary>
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
        CommonUtils.FileSystem.PathHelper.EnsureDirectory(directory);

        string tmpPath = resultFilePath + ".tmp";
        string json = JsonSerializer.Serialize(result, WriteOptions);
        File.WriteAllText(tmpPath, json);

        // ponytail: Delete+Move works on all TFs; overwrite:true is .NET 5+ only.
        CommonUtils.FileSystem.PathHelper.DeleteExistsFile(resultFilePath);
        File.Move(tmpPath, resultFilePath);
    }

    /// <summary>Безопасная запись: основной путь, иначе .error.json, иначе cwd. Никогда не бросает наружу.</summary>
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
