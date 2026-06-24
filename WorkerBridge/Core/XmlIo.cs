using Microsoft.Extensions.Logging;
using System.Globalization;
using System.IO;
using System.Xml.Linq;

namespace WorkerBridge.Core;

/// <summary>Десериализует TaskFile из XML-файла, заданного Worker-оркестратором.</summary>
public static class TaskFileParser
{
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

        XDocument document = XDocument.Load(taskFilePath, LoadOptions.None);
        XElement root = document.Root ?? throw new InvalidDataException($"Task file has no root element: {taskFilePath}");

        var task = new TaskFile
        {
            CommandId = ReadInt(root, "commandId"),
            CommandText = ReadString(root, "commandText"),
            FilePath = ReadString(root, "filePath"),
            ResultFilePath = ReadString(root, "resultFilePath"),
            Options = ReadOptions(root),
        };

        EnsureRequiredFields(task);

        return !CommonUtils.FileSystem.PathHelper.IsValidFilePath(task.ResultFilePath)
            ? throw new ArgumentException($"Invalid result file path: {task.ResultFilePath}")
            : task;
    }

    private static int ReadInt(XElement root, string name)
    {
        string value = ReadOptionalString(root, name) ?? "0";
        return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int result)
            ? result
            : throw new InvalidDataException($"TaskFile.{name} must be an integer.");
    }

    private static string ReadString(XElement root, string name) => ReadOptionalString(root, name) ?? string.Empty;

    private static string? ReadOptionalString(XElement root, string name)
    {
        XElement? element = FindElement(root, name);
        return element?.Value.Trim();
    }

    private static IReadOnlyDictionary<string, string> ReadOptions(XElement root)
    {
        XElement? options = FindElement(root, "options");
        var values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        if (options is null)
        {
            return values;
        }

        foreach (XElement option in options.Elements())
        {
            values[option.Name.LocalName] = option.Value.Trim();
        }

        return values;
    }

    private static XElement? FindElement(XElement root, string name) =>
        root.Elements().FirstOrDefault(element => element.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase));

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
        CommonUtils.FileSystem.PathHelper.EnsureDirectory(directory ?? string.Empty);

        string tmpPath = resultFilePath + ".tmp";
        XDocument document = CreateDocument(result);
        document.Save(tmpPath);

        // ponytail: Delete+Move работает на всех TFM; overwrite:true есть только в .NET 5+.
        CommonUtils.FileSystem.PathHelper.DeleteExistsFile(resultFilePath);
        File.Move(tmpPath, resultFilePath);
    }

    /// <summary>
    /// Безопасная запись: основной путь → fallback в <c>{resultFilePath}.error.xml</c> рядом.
    /// Никогда не бросает наружу. Никогда не вычисляет путь сам (cwd/temp) —
    /// контракт BimPluginContract.md §TaskFile Location запрещает add-in'у
    /// выводить путь к ResultFile самостоятельно. Если <paramref name="resultFilePath"/>
    /// пустой — write не производится (вызывающий код уже решил, что result не нужен,
    /// например при ручной отмене через OpenFileDialog).
    /// </summary>
    public static bool WriteSafe(string? resultFilePath, ResultFile result, ILogger? fallbackLogger = null)
    {
        if (result is null)
        {
            fallbackLogger?.LogError("ResultFileWriter.WriteSafe called with null result");
            return false;
        }

        if (string.IsNullOrWhiteSpace(resultFilePath))
        {
            // Контракт §Cases, п.2: resultFilePath пуст → result не пишется.
            return false;
        }

        try
        {
            Write(resultFilePath!, result);
            return true;
        }
        catch (Exception primaryEx) when (primaryEx is not OutOfMemoryException and not StackOverflowException)
        {
            fallbackLogger?.LogWarning(
                primaryEx,
                "Primary ResultFile write failed at {Path}, attempting .error.xml fallback",
                resultFilePath);
        }

        string fallbackPath = resultFilePath + ".error.xml";
        try
        {
            Write(fallbackPath, result);
            fallbackLogger?.LogInformation("ResultFile fallback written to {Path}", fallbackPath);
            return false;
        }
        catch (Exception fallbackEx) when (fallbackEx is not OutOfMemoryException and not StackOverflowException)
        {
            fallbackLogger?.LogError(
                fallbackEx,
                "Fallback ResultFile write also failed at {Path}",
                fallbackPath);
            return false;
        }
    }

    private static XDocument CreateDocument(ResultFile result)
    {
        var root = new XElement(
            "resultFile",
            new XElement("status", ToContractStatus(result.Status)));

        AddOptionalElement(root, "errorMessage", result.ErrorMessage);
        AddOptionalElement(root, "errorDetails", result.ErrorDetails);
        AddOptionalElement(root, "outputFiles", result.OutputFiles);

        return new XDocument(new XDeclaration("1.0", "utf-8", null), root);
    }

    private static string ToContractStatus(ResultStatus status) => status switch
    {
        ResultStatus.Done => "done",
        ResultStatus.Cancelled => "cancelled",
        _ => "failed",
    };

    private static void AddOptionalElement(XElement root, string name, string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            root.Add(new XElement(name, value));
        }
    }
}
