namespace WorkerBridge.Core;

/// <summary>Статус выполнения BIM-команды в result-файле.</summary>
public enum ResultStatus
{
    Done,
    Failed,
    Cancelled,
}

/// <summary>Входной task-файл XML-контракта.</summary>
public sealed record TaskFile
{
    /// <summary>Уникальный ID команды.</summary>
    public int CommandId { get; init; }

    /// <summary>Код команды (PDF, DWG, IFC, BIMDOC, NWC, CLASHREP, AUTORES, ...).</summary>
    public string CommandText { get; init; } = string.Empty;

    /// <summary>Полный путь к исходному BIM-файлу (.rvt).</summary>
    public string FilePath { get; init; } = string.Empty;

    /// <summary>Путь, по которому исполнитель обязан записать ResultFile.</summary>
    public string ResultFilePath { get; init; } = string.Empty;

    /// <summary>Расширяемые параметры команды.</summary>
    public IReadOnlyDictionary<string, string> Options { get; init; } = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
}

/// <summary>Выходной result-файл BIM-Worker контракта. Пишется атомарно в TaskFile.ResultFilePath.</summary>
public sealed record ResultFile
{
    /// <summary>Статус выполнения команды.</summary>
    public ResultStatus Status { get; init; } = ResultStatus.Failed;

    /// <summary>Сообщение об ошибке при Status = Failed.</summary>
    public string? ErrorMessage { get; init; }

    /// <summary>Полный стек вызовов при неожиданных исключениях.</summary>
    public string? ErrorDetails { get; init; }

    /// <summary>Список созданных файлов при Status = Done.</summary>
    public string? OutputFiles { get; init; }

    /// <summary>Время выполнения успешной команды в миллисекундах.</summary>
    public long? ExecutionTimeMilliseconds { get; init; }

    public static ResultFile Done(string outputFiles) => new() { Status = ResultStatus.Done, OutputFiles = outputFiles };

    public static ResultFile Failed(string errorMessage) => new() { Status = ResultStatus.Failed, ErrorMessage = errorMessage };

    public static ResultFile Failed(string errorMessage, string errorDetails) => new() { Status = ResultStatus.Failed, ErrorMessage = errorMessage, ErrorDetails = errorDetails };

}
