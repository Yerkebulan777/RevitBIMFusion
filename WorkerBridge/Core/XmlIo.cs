using CommonUtils.FileSystem;
using Microsoft.Extensions.Logging;
using System.Globalization;
using System.Xml.Linq;

namespace WorkerBridge.Core;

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

        var document = XDocument.Load(taskFilePath, LoadOptions.None);
        XElement root = document.Root ?? throw new InvalidDataException($"Task file has no root element: {taskFilePath}");

        bool autoDimension = string.Equals(ReadString(root, "commandText"), "AUTODIM", StringComparison.OrdinalIgnoreCase);
        XElement? options = autoDimension ? FindElement(root, "options") : null;
        var task = new TaskFile
        {
            CommandText = ReadString(root, "commandText"),
            FilePath = ReadString(root, "filePath"),
            ResultFilePath = ReadString(root, "resultFilePath"),
            OutputDirectory = options is null ? string.Empty : ReadString(options, "outputDirectory"),
            ReplaceForeignDimensions = options is not null && ReadOptionalString(options, "replaceForeignDimensions") is { } replace
                && System.Xml.XmlConvert.ToBoolean(replace),
            LargestViewOnly = options is not null && ReadOptionalString(options, "largestViewOnly") is { } largest
                && System.Xml.XmlConvert.ToBoolean(largest),
        };

        EnsureRequiredFields(task);

        if (autoDimension)
        {
            string rootPath = Path.GetPathRoot(task.OutputDirectory) ?? string.Empty;
            if (string.IsNullOrWhiteSpace(task.OutputDirectory) || !Path.IsPathRooted(task.OutputDirectory)
                || !string.Equals(rootPath.Replace('/', '\\'),
                    (Path.GetPathRoot(Path.GetFullPath(task.OutputDirectory)) ?? string.Empty).Replace('/', '\\'),
                    StringComparison.OrdinalIgnoreCase))
            {
                throw new InvalidDataException("AUTODIM options.outputDirectory must be an absolute directory path.");
            }
        }
        return !CommonUtils.FileSystem.PathValidator.IsValidFilePath(task.ResultFilePath)
            ? throw new ArgumentException($"Invalid result file path: {task.ResultFilePath}")
            : task;
    }

    private static string ReadString(XElement root, string name) => ReadOptionalString(root, name) ?? string.Empty;

    private static string? ReadOptionalString(XElement root, string name)
    {
        XElement? element = FindElement(root, name);
        return element?.Value.Trim();
    }

    private static XElement? FindElement(XElement root, string name) => root.Elements().FirstOrDefault(element => element.Name.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase));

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

        if (!Path.IsPathRooted(task.FilePath))
        {
            throw new InvalidDataException("TaskFile.filePath must be an absolute path.");
        }

        if (!Path.IsPathRooted(task.ResultFilePath))
        {
            throw new InvalidDataException("TaskFile.resultFilePath must be an absolute path.");
        }
    }
}

public static class ResultFileWriter
{
    public static void Write(string resultFilePath, ResultFile result)
    {
        string directory = Path.GetDirectoryName(resultFilePath)
            ?? throw new InvalidDataException("ResultFile path must include a directory.");

        _ = DirectoryLocator.EnsureCreated(directory);

        string tmpPath = resultFilePath + ".tmp";
        XDocument document = CreateDocument(result);

        document.Save(tmpPath);

        FileCleaner.MoveOver(tmpPath, resultFilePath);
    }

    public static bool WriteSafe(string? resultFilePath, ResultFile result, ILogger logger)
    {
        if (string.IsNullOrWhiteSpace(resultFilePath))
        {
            return false;
        }

        try
        {
            Write(resultFilePath!, result);
            return true;
        }
        catch (Exception primaryEx) when (primaryEx is not OutOfMemoryException and not StackOverflowException)
        {
            logger.LogWarning(primaryEx, "Primary ResultFile write failed at {Path}", resultFilePath);
        }

        return false;
    }

    private static XDocument CreateDocument(ResultFile result)
    {
        var root = new XElement("resultFile", new XElement("status", ToContractStatus(result.Status)));

        AddOptionalElement(root, "errorMessage", result.ErrorMessage);
        AddOptionalElement(root, "warningMessage", result.WarningMessage);
        AddOptionalElement(root, "errorDetails", result.ErrorDetails);
        AddOptionalElement(root, "outputFiles", result.OutputFiles);
        AddOptionalElement(root, "temporaryDirectoryPath", result.TemporaryDirectoryPath);
        AddOptionalElement(root, "executionTimeMilliseconds", result.ExecutionTimeMilliseconds?.ToString(CultureInfo.InvariantCulture));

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
