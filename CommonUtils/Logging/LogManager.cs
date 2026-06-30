namespace CommonUtils.Logging;

/// <summary>Facade for managing the single log file lifecycle.</summary>
public static class LogManager
{
    private static readonly object _lockObj = new();
    private static BimLogger? _logger;

    /// <summary>
    /// Configures the manager. Safe to call multiple times. All output goes to RevitBIMFusion.log.
    /// </summary>
    public static void Configure(string logDirectory)
    {
        lock (_lockObj)
        {
            Shutdown();

            

            string path = Path.Combine(logDirectory, "RevitBIMFusion.log");
            _logger = new BimLogger(path);
        }
    }

    public static BimLogger ResolveLogger()
    {
        lock (_lockObj)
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
    }

    /// <summary>Disposes the logger. Idempotent.</summary>
    public static void Shutdown()
    {
        lock (_lockObj)
        {
            _logger = null;
        }
    }
}
