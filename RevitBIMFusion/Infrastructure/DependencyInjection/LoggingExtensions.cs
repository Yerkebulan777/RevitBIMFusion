using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NLog;
using NLog.Config;
using NLog.Targets;
using NLog.Extensions.Logging;
using System.IO;

namespace RevitBIMFusion.Infrastructure.DependencyInjection;

/// <summary>
/// Extension methods for configuring NLog logging
/// </summary>
public static class LoggingExtensions
{
    private const string LogLayout = "${longdate} [${level:format=Truncate(3):uppercase=true}] ${logger}: ${message}${onexception:${newline}${exception:format=tostring}}";
    private static int _unhandledHooked;

    /// <summary>
    /// Configures NLog logging with per-module log files.
    /// Logs are saved to MyDocuments/RevitBIMFusion/{ModuleName}.log
    /// </summary>
    public static IServiceCollection AddNLogLogging(this IServiceCollection services)
    {
        if (services is null)
        {
            throw new ArgumentNullException(nameof(services));
        }

        string documentsPath = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string logDir = Path.Combine(documentsPath, "RevitBIMFusion");

        try
        {
            if (!Directory.Exists(logDir))
            {
                Directory.CreateDirectory(logDir);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine($"Failed to create log directory: {ex.Message}");
        }

        // Список модулей для создания отдельных файлов логов
        // Каждый модуль пишет в ~/Documents/RevitBIMFusion/{ModuleName}.log
        // Всё остальное (хост, CommonUtils, RevitUtils) → RevitBIMFusion.log
        string[] modules =
        [
            "ExportModule",
            "WorkerBridge"
        ];

        var config = new LoggingConfiguration();

        // M4: retention 31 день, размер одного файла до 10 MB
        const int retainedFileCount = 31;
        const int fileSizeLimit = 10 * 1024 * 1024; // 10 MB

#if DEBUG
        // Debug output target (attached debugger or Debug.WriteLine)
        var debugTarget = new DebugTarget("debug")
        {
            Layout = LogLayout
        };
        config.AddTarget(debugTarget);
#endif

        // Добавляем отдельный файл для каждого модуля
        foreach (string module in modules)
        {
            string moduleLogPath = Path.Combine(logDir, $"{module}.log");
            var fileTarget = new FileTarget($"file_{module}")
            {
                FileName = moduleLogPath,
                Layout = LogLayout,
                ArchiveEvery = FileArchivePeriod.Day,
                MaxArchiveFiles = retainedFileCount,
                ArchiveAboveSize = fileSizeLimit,
                ConcurrentWrites = true,
                KeepFileOpen = true,
            };
            config.AddTarget(fileTarget);

            // Rule: only loggers whose name starts with ModuleName.*
            var rule = new LoggingRule($"{module}.*", fileTarget);
            rule.EnableLoggingForLevels(NLog.LogLevel.Debug, NLog.LogLevel.Fatal);
            rule.Final = true; // Don't also write module logs to the main file
            config.LoggingRules.Add(rule);
        }

        // Добавляем общий файл для основного приложения (RevitBIMFusion и CommonUtils)
        string mainLogPath = Path.Combine(logDir, "RevitBIMFusion.log");
        var mainFileTarget = new FileTarget("file_main")
        {
            FileName = mainLogPath,
            Layout = LogLayout,
            ArchiveEvery = FileArchivePeriod.Day,
            MaxArchiveFiles = retainedFileCount,
            ArchiveAboveSize = fileSizeLimit,
            ConcurrentWrites = true,
            KeepFileOpen = true,
        };
        config.AddTarget(mainFileTarget);

        // Catch-all rule: everything that didn't match module rules (Final=true above)
        var mainRule = new LoggingRule("*", mainFileTarget);
        mainRule.EnableLoggingForLevels(NLog.LogLevel.Debug, NLog.LogLevel.Fatal);
        config.LoggingRules.Add(mainRule);

#if DEBUG
        // Debug target matches everything (no Final, so logs also go to files)
        var debugRule = new LoggingRule("*", debugTarget);
        debugRule.EnableLoggingForLevels(NLog.LogLevel.Debug, NLog.LogLevel.Fatal);
        config.LoggingRules.Add(debugRule);
#endif

        // Apply NLog configuration
        LogManager.Configuration = config;

        services.AddLogging(builder =>
        {
            builder.ClearProviders();
#if DEBUG
            builder.SetMinimumLevel(Microsoft.Extensions.Logging.LogLevel.Debug);
#else
            builder.SetMinimumLevel(Microsoft.Extensions.Logging.LogLevel.Information);
#endif
            builder.AddNLog();
        });

        HookUnhandledExceptions();

        return services;
    }

    private static void HookUnhandledExceptions()
    {
        if (Interlocked.Exchange(ref _unhandledHooked, 1) == 1)
        {
            return;
        }

        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
    }

    private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs args)
    {
        // LogManager.GetLogger may reinitialize NLog if already shut down.
        // Wrap in try-catch to avoid masking the original fatal with a
        // secondary exception from logging infrastructure.
        try
        {
            NLog.ILogger logger = LogManager.GetLogger("UnhandledException");
            if (args.ExceptionObject is Exception ex)
            {
                logger.Fatal(ex, "Domain unhandled exception");
            }
            else
            {
                logger.Fatal("Domain unhandled exception: {ExceptionObject}", args.ExceptionObject);
            }
        }
        catch
        {
            // Intentionally swallowed — see comment above.
        }

        // Idempotent shutdown: safe to call even if already shut down.
        try
        {
            LogManager.Shutdown();
        }
        catch
        {
            // Logger already shut down; nothing more to do.
        }
    }
}
