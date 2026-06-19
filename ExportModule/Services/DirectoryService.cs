using Microsoft.Extensions.Logging;
using System.IO;

namespace ExportModule.Services;

/// <summary>Сервис операций с директориями с единообразным логированием.</summary>
public sealed class DirectoryService(ILogger<DirectoryService> logger)
{
    /// <summary>Создаёт директорию, если её нет, и возвращает путь для цепочки вызовов.</summary>
    public string EnsureCreated(string path)
    {
        if (!Directory.Exists(path))
        {
            logger.LogDebug("Creating directory: {Path}", path);
            _ = Directory.CreateDirectory(path);
        }

        return path;
    }
}
