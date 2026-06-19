using System.Collections.Concurrent;
using System.IO;

namespace CommonUtils.Logging;

/// <summary>
/// Static facade that owns the lifetime of every <see cref="BimLogger"/>
/// instance and exposes a small subset of NLog's <c>LogManager</c> API.
/// </summary>
/// <remarks>
/// <para>
/// Callers (typically the unhandled-exception hook in
/// <c>Application.OnStartup</c> / <c>OnShutdown</c>) use
/// <see cref="GetLogger"/> and <see cref="Shutdown"/> to interact with the
/// logging infrastructure without going through MEL.
/// </para>
/// <para>
/// <see cref="Configure"/> is called once by
/// <c>LoggingExtensions.AddNLogLogging</c> during DI setup. Subsequent calls
/// re-initialize the manager — the same idempotent behaviour NLog
/// provided with <c>LogManager.Configuration = config</c>.
/// </para>
/// </remarks>
public static class BimLogManager
{
    private static readonly object InitLock = new();
    private static BimLogger? _mainLogger;
    private static readonly ConcurrentDictionary<string, BimLogger> ModuleLoggers = new(StringComparer.Ordinal);
    private static readonly ConcurrentDictionary<string, IBimLegacyLogger> LegacyLoggers = new(StringComparer.Ordinal);
    private static int _initialized;

    /// <summary>Per-module log file names. Names match NLog's catch-all routing.</summary>
    public static IReadOnlyList<string> Modules { get; private set; } = Array.Empty<string>();

    /// <summary>Root directory all log files are written to.</summary>
    public static string LogDirectory { get; private set; } = string.Empty;

    /// <summary>
    /// (Re)configures the manager. Safe to call multiple times — the
    /// previous loggers are flushed and disposed first.
    /// </summary>
    /// <remarks>
    /// As part of (re)configuration, every <c>*.log</c> file in
    /// <paramref name="logDirectory"/> whose
    /// <c>File.GetCreationTime</c> is older than
    /// <see cref="BimLoggerOptions.RetentionDays"/> is deleted before
    /// the new per-module loggers are created. This bounds the total
    /// number of stale log files left behind by previous runs.
    /// </remarks>
    /// <param name="logDirectory">Directory all log files are written to. Created if missing.</param>
    /// <param name="modules">List of module names that get their own log file (e.g. <c>ExportModule</c>).</param>
    public static void Configure(string logDirectory, IReadOnlyList<string> modules)
    {
        if (string.IsNullOrWhiteSpace(logDirectory))
        {
            throw new ArgumentException("Log directory must not be empty.", nameof(logDirectory));
        }

        if (modules is null)
        {
            throw new ArgumentNullException(nameof(modules));
        }

        lock (InitLock)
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

            LogDirectory = logDirectory;
            Modules = [.. modules];
            ModuleLoggers.Clear();
            LegacyLoggers.Clear();

            BimLoggerOptions options = BimLoggerOptions.Default;

            // Sweep stale *.log before opening new writers so files about to
            // be overwritten still go through the age check.
            ApplyRetention(logDirectory, options.RetentionDays);

            foreach (string module in modules)
            {
                string path = Path.Combine(logDirectory, $"{module}.log");
                ModuleLoggers[module] = new BimLogger(path, options);
            }

            string mainPath = Path.Combine(logDirectory, "RevitBIMFusion.log");
            _mainLogger = new BimLogger(mainPath, options);

            _ = Interlocked.Exchange(ref _initialized, 1);
        }
    }

    /// <summary>
    /// Deletes every <c>*.log</c> file in <paramref name="logDirectory"/>
    /// whose <c>File.GetCreationTime</c> is older than
    /// <paramref name="retentionDays"/> days from now. Files that fail
    /// to open (locked by a reader) or fail to delete are skipped — the
    /// goal is best-effort cleanup, not strict accounting.
    /// </summary>
    /// <param name="logDirectory">Absolute path to the log directory.</param>
    /// <param name="retentionDays">Maximum age in days. <c>0</c> disables the cleanup.</param>
    private static void ApplyRetention(string logDirectory, int retentionDays)
    {
        if (retentionDays <= 0 || string.IsNullOrWhiteSpace(logDirectory))
        {
            return;
        }

        DateTime cutoff = DateTime.Now.AddDays(-retentionDays);

        string[] candidates;
        try
        {
            candidates = Directory.GetFiles(logDirectory, "*.log", SearchOption.TopDirectoryOnly);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"[BimLog] Retention scan failed for '{logDirectory}': {ex.Message}");
            return;
        }

        foreach (string file in candidates)
        {
            DateTime createdUtc;
            try
            {
                createdUtc = File.GetCreationTime(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Skip locked / unreadable files. Better to leave one stale
                // log on disk than to crash the host during configuration.
                Console.WriteLine($"[BimLog] Retention: cannot stat '{Path.GetFileName(file)}': {ex.Message}");
                continue;
            }

            if (createdUtc >= cutoff)
            {
                continue;
            }

            try
            {
                File.Delete(file);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // File in use by another process — leave it for next run.
                Console.WriteLine($"[BimLog] Retention: cannot delete stale '{Path.GetFileName(file)}': {ex.Message}");
            }
        }
    }

    /// <summary>
    /// Returns the <see cref="BimLogger"/> that should receive records for
    /// the given category name. <c>ExportModule.Foo</c> → the
    /// <c>ExportModule</c> logger; everything else → the main logger.
    /// </summary>
    public static BimLogger ResolveLogger(string categoryName)
    {
        foreach (string module in Modules)
        {
            if (categoryName.StartsWith(module + ".", StringComparison.Ordinal) ||
                string.Equals(categoryName, module, StringComparison.Ordinal))
            {
                if (ModuleLoggers.TryGetValue(module, out BimLogger? logger))
                {
                    return logger;
                }
            }
        }

        return GetMain();
    }

    private static BimLogger GetMain()
    {
        if (_mainLogger is null)
        {
            // Defensive: callers may invoke GetLogger before Configure (e.g.
            // static constructors). Fall back to a temp file under the
            // user's documents folder so we never throw from a logger.
            string fallback = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
                "RevitBIMFusion",
                "RevitBIMFusion.log");
            _mainLogger = new BimLogger(fallback);
        }

        return _mainLogger;
    }

    /// <summary>
    /// Returns a logger facade compatible with NLog's <c>ILogger</c> shape.
    /// Use this from places that don't go through MEL (e.g. the unhandled
    /// exception hook in <c>Application</c>).
    /// </summary>
    public static IBimLegacyLogger GetLogger(string name) => name is null ? throw new ArgumentNullException(nameof(name)) : LegacyLoggers.GetOrAdd(name, key => new BimLegacyLogger(key));

    /// <summary>
    /// Flushes and disposes all managed <see cref="BimLogger"/> instances.
    /// Idempotent.
    /// </summary>
    public static void Shutdown()
    {
        if (Interlocked.Exchange(ref _initialized, 0) == 0 && _mainLogger is null && ModuleLoggers.IsEmpty)
        {
            return;
        }

        lock (InitLock)
        {
            foreach (BimLogger logger in ModuleLoggers.Values)
            {
                try
                {
                    logger.Dispose();
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[BimLog] Dispose failed for module logger: {ex.Message}");
                }
            }
            ModuleLoggers.Clear();

            try
            {
                _mainLogger?.Dispose();
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[BimLog] Dispose failed for main logger: {ex.Message}");
            }

            _mainLogger = null;
            LegacyLoggers.Clear();
        }
    }
}

/// <summary>
/// Minimal NLog-style logger surface used by the unhandled-exception hook.
/// </summary>
/// <remarks>
/// We deliberately keep the surface small (<c>Trace/Debug/Info/Warn/Error/Fatal</c>
/// + an <c>Error/Fatal(Exception, ...)</c> overload) so callers don't need
/// to depend on NLog types. The class is thread-safe.
/// </remarks>
public interface IBimLegacyLogger
{
    public void Trace(string message, params object?[] args);
    public void Debug(string message, params object?[] args);
    public void Info(string message, params object?[] args);
    public void Warn(string message, params object?[] args);
    public void Warn(Exception exception, string message, params object?[] args);
    public void Error(string message, params object?[] args);
    public void Error(Exception exception, string message, params object?[] args);
    public void Fatal(string message, params object?[] args);
    public void Fatal(Exception exception, string message, params object?[] args);
}

internal sealed class BimLegacyLogger : IBimLegacyLogger
{
    private readonly string _name;

    internal BimLegacyLogger(string name)
    {
        _name = name;
    }

    public void Trace(string message, params object?[] args) => Write(BimLogLevel.Trace, message, args, null);
    public void Debug(string message, params object?[] args) => Write(BimLogLevel.Debug, message, args, null);
    public void Info(string message, params object?[] args) => Write(BimLogLevel.Info, message, args, null);
    public void Warn(string message, params object?[] args) => Write(BimLogLevel.Warn, message, args, null);
    public void Warn(Exception exception, string message, params object?[] args) => Write(BimLogLevel.Warn, message, args, exception);
    public void Error(string message, params object?[] args) => Write(BimLogLevel.Error, message, args, null);
    public void Error(Exception exception, string message, params object?[] args) => Write(BimLogLevel.Error, message, args, exception);
    public void Fatal(string message, params object?[] args) => Write(BimLogLevel.Fatal, message, args, null);
    public void Fatal(Exception exception, string message, params object?[] args) => Write(BimLogLevel.Fatal, message, args, exception);

    private void Write(BimLogLevel level, string message, object?[] args, Exception? exception)
    {
        try
        {
            BimLogger logger = BimLogManager.ResolveLogger(_name);
            string formatted = FormatMessage(message, args);
            logger.Write(DateTime.Now, level, _name, formatted, exception);
        }
        catch (Exception ex)
        {
            // Never throw from a logger — the logging system itself is the
            // last thing we want to crash the host over.
            Console.WriteLine($"[BimLog] Write failed for '{_name}': {ex.Message}");
        }
    }

    private static string FormatMessage(string message, object?[] args)
    {
        if (args is null || args.Length == 0)
        {
            return message ?? string.Empty;
        }

        try
        {
            return string.Format(System.Globalization.CultureInfo.InvariantCulture, message ?? string.Empty, args);
        }
        catch
        {
            return message ?? string.Empty;
        }
    }
}
