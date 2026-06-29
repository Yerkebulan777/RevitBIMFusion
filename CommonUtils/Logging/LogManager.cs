using System.IO;

namespace CommonUtils.Logging;

/// <summary>Facade for managing the single log file lifecycle.</summary>
public static class LogManager
{
    private static readonly object _initLock = new();
    private static BimLogger? _logger;
    private static int _initialized;

    /// <summary>Configures the manager. Safe to call multiple times. All output goes to RevitBIMFusion.log.</summary>
    public static void Configure(string logDirectory)
    {
        if (string.IsNullOrWhiteSpace(logDirectory))
        {
            throw new ArgumentException("Log directory must not be empty.", nameof(logDirectory));
        }

        lock (_initLock)
        {
            Shutdown();

            try
            {
                _ = Directory.CreateDirectory(logDirectory);
            }
            catch (IOException ex)
            {
                Console.WriteLine($"[BimLog] Failed to create log directory '{logDirectory}': {ex.Message}");
            }

            string path = Path.Combine(logDirectory, "RevitBIMFusion.log");
            _logger = new BimLogger(path);

            _ = Interlocked.Exchange(ref _initialized, 1);
        }
    }

    public static BimLogger ResolveLogger(string categoryName)
    {
        if (_logger is null)
        {
            // Defensive: callers may invoke before Configure (e.g. static constructors).
            // Fall back to a temp file under the user's documents folder.
            string fallback = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "RevitBIMFusion",
                "RevitBIMFusion.log");
            _logger = new BimLogger(fallback);
        }

        return _logger;
    }

    /// <summary>Disposes the logger. Idempotent.</summary>
    public static void Shutdown()
    {
        if (Interlocked.Exchange(ref _initialized, 0) == 0 && _logger is null)
        {
            return;
        }

        lock (_initLock)
        {
            _logger = null;
        }
    }
}
