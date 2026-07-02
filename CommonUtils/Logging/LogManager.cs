namespace CommonUtils.Logging;

/// <summary>Управляет жизненным циклом единого файла журнала.</summary>
public static class LogManager
{
    private static readonly string _documentsPath = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
    private static readonly string _logPath = Path.Combine(_documentsPath, "RevitBIMFusion", "RevitBIMFusion.log");
    private static readonly object _lockObj = new();
    private static AppLogger? _logger;

    public static AppLogger ResolveLogger()
    {
        lock (_lockObj)
        {
            return _logger ??= new AppLogger(_logPath);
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
