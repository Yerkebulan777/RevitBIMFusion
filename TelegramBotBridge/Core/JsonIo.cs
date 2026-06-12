using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace TelegramBotBridge.Core;

public static class TaskFileParser
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    public static TaskFile Parse(string taskFilePath)
    {
        if (string.IsNullOrWhiteSpace(taskFilePath))
            throw new ArgumentException("Task file path must not be empty.", nameof(taskFilePath));
        if (!File.Exists(taskFilePath))
            throw new FileNotFoundException($"Task file not found: {taskFilePath}", taskFilePath);

        string json = File.ReadAllText(taskFilePath);
        TaskFile? task = JsonSerializer.Deserialize<TaskFile>(json, Options);
        if (task is null)
            throw new InvalidDataException($"Task file deserialized to null: {taskFilePath}");
        if (string.IsNullOrWhiteSpace(task.CommandText))
            throw new InvalidDataException("TaskFile.commandText is required.");
        if (string.IsNullOrWhiteSpace(task.FilePath))
            throw new InvalidDataException("TaskFile.filePath is required.");
        if (string.IsNullOrWhiteSpace(task.ResultFilePath))
            throw new InvalidDataException("TaskFile.resultFilePath is required.");

        return task;
    }
}

public static class ResultFileWriter
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static void Write(string resultFilePath, ResultFile result)
    {
        if (string.IsNullOrWhiteSpace(resultFilePath))
            throw new ArgumentException("Result file path must not be empty.", nameof(resultFilePath));
        if (result is null)
            throw new ArgumentNullException(nameof(result));

        string? directory = Path.GetDirectoryName(resultFilePath);
        if (!string.IsNullOrEmpty(directory) && !Directory.Exists(directory))
            Directory.CreateDirectory(directory);

        string tmpPath = resultFilePath + ".tmp";
        string json = JsonSerializer.Serialize(result, Options);
        File.WriteAllText(tmpPath, json);

#if NET5_0_OR_GREATER
        File.Move(tmpPath, resultFilePath, overwrite: true);
#else
        if (File.Exists(resultFilePath))
            File.Delete(resultFilePath);
        File.Move(tmpPath, resultFilePath);
#endif
    }
}
