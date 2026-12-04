using CommonUtils.Logging;

namespace ClashWorksModule.Core;

/// <summary>
/// Routes every logger of the add-in to this module's own log, as the other commands do:
/// <c>Documents\RevitBIMFusion\Logs\CLASH\&lt;model&gt; CLASH pid-N.log</c>.
/// The panel works through many short requests, so the log is opened once per model and reopened only after another
/// command has switched the shared logger away; closing it after each request would start a file per request.
/// </summary>
internal static class ClashLog
{
    public const string CommandText = "CLASH";

    private static (string Model, string Path)? _opened;

    /// <returns>The active ClashWorks log. Like the other commands, it lets a logger that cannot open throw.</returns>
    public static string Activate(string modelName)
    {
        string current = LogManager.ResolveLogger().FilePath;
        if (_opened is { } opened && opened.Model == modelName
            && string.Equals(opened.Path, current, StringComparison.OrdinalIgnoreCase))
        {
            return opened.Path;
        }

        LogManager.Initialize(modelName, CommandText);
        string path = LogManager.ResolveLogger().FilePath;
        _opened = (modelName, path);
        return path;
    }
}
