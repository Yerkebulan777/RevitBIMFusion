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
        bool familyValidation = string.Equals(ReadString(root, "commandText"), "FAMVAL", StringComparison.OrdinalIgnoreCase);
        XElement? options = autoDimension || familyValidation ? FindElement(root, "options") : null;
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
            PackageNumber = options is not null
                && int.TryParse(ReadOptionalString(options, "packageNumber"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int packageNumber)
                ? packageNumber
                : 0,
        };

        EnsureRequiredFields(task);

        if (autoDimension)
        {
            EnsureAbsoluteDirectory(task.OutputDirectory, "AUTODIM options.outputDirectory must be an absolute directory path.");
        }
        else if (familyValidation && task.OutputDirectory.Length > 0)
        {
            EnsureAbsoluteDirectory(task.OutputDirectory, "FAMVAL options.outputDirectory must be an absolute directory path.");
        }
        return !CommonUtils.FileSystem.PathValidator.IsValidFilePath(task.ResultFilePath)
            ? throw new ArgumentException($"Invalid result file path: {task.ResultFilePath}")
            : task;
    }

    // Used when Parse failed: returns the resultFilePath so the failure can still be written, or null if it cannot be read.
    public static string? TryReadResultFilePath(string taskFilePath)
    {
        try
        {
            // Only the result path is read here, so a bad option value cannot hide it.
            XElement? root = XDocument.Load(taskFilePath, LoadOptions.None).Root;
            string? resultFilePath = root is null ? null : ReadOptionalString(root, "resultFilePath");

            // "is null" narrows the type on every target; string.IsNullOrWhiteSpace does not on net48.
            if (resultFilePath is null || !Path.IsPathRooted(resultFilePath)
                || !CommonUtils.FileSystem.PathValidator.IsValidFilePath(resultFilePath))
            {
                return null;
            }

            return resultFilePath;
        }
        catch (Exception ex) when (ex is System.Xml.XmlException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void EnsureAbsoluteDirectory(string value, string error)
    {
        string rootPath = Path.GetPathRoot(value) ?? string.Empty;
        if (string.IsNullOrWhiteSpace(value) || !Path.IsPathRooted(value)
            || !string.Equals(rootPath.Replace('/', '\\'),
                (Path.GetPathRoot(Path.GetFullPath(value)) ?? string.Empty).Replace('/', '\\'),
                StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException(error);
        }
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

        _ = Directory.CreateDirectory(directory);

        string tmpPath = $"{resultFilePath}.{Guid.NewGuid():N}.tmp";
        try
        {
            XDocument document = CreateDocument(result);
            document.Save(tmpPath);
            FileCleaner.MoveOver(tmpPath, resultFilePath);
        }
        finally
        {
            FileCleaner.DeleteExistsFile(tmpPath);
        }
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
        AddOptionalElement(root, "executionTimeMilliseconds", result.ExecutionTimeMilliseconds?.ToString(CultureInfo.InvariantCulture));

        return new XDocument(new XDeclaration("1.0", "utf-8", null), root);
    }

    private static string ToContractStatus(ResultStatus status) => status switch
    {
        ResultStatus.Done => "done",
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
