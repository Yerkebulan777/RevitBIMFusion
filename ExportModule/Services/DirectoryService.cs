using Microsoft.Extensions.Logging;
using System.IO;

namespace ExportModule.Services;

/// <summary>
/// Service for directory operations with consistent logging.
/// </summary>
public sealed class DirectoryService(ILogger<DirectoryService> logger)
{
    /// <summary>
    /// Ensures a directory exists, creating it if necessary.
    /// Returns the same path for chaining.
    /// </summary>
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
