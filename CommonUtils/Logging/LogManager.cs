namespace CommonUtils.Logging;

/// <summary>Facade for managing the single log file lifecycle.</summary>
public static class LogManager
{
    private static readonly string _documentsPath = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    private static readonly string _logPath = Path.Combine(_documentsPath,"RevitBIMFusion", "RevitBIMFusion.log");
    private static readonly object _lockObj = new();
    private static AppLogger? _logger;

    public static AppLogger ResolveLogger()
    {
        lock (_lockObj)
        {
            _logger ??= new AppLogger(_logPath);
            return new AppLogger(_logPath);
        }
    }

    public static void Shutdown()
    {
        lock (_lockObj)
        {
            _logger = null;
        }
    }
}
