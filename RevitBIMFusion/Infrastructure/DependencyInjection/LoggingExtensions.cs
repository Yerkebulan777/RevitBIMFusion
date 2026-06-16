using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;
using Serilog.Events;
using System.IO;

namespace RevitBIMFusion.Infrastructure.DependencyInjection;

/// <summary>
/// Extension methods for configuring Serilog logging
/// </summary>
public static class LoggingExtensions
{
    private const string LogTemplate = "{Timestamp:yyyy-MM-dd HH:mm:ss} [{Level:u3}] {SourceContext}: {Message:lj}{NewLine}{Exception}";
    private static int _unhandledHooked;

    /// <summary>
    /// Configures Serilog logging with per-module log files.
    /// Logs are saved to MyDocuments/RevitBIMFusion/{ModuleName}.log
    /// </summary>
    public static IServiceCollection AddSerilogLogging(this IServiceCollection services)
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

        LoggerConfiguration loggerConfig = new LoggerConfiguration()
#if DEBUG
            .MinimumLevel.Debug()
            .WriteTo.Debug(outputTemplate: LogTemplate)
#else
            .MinimumLevel.Information()
#endif
            ;

        // M4: retention 31 день, размер одного файла до 10 MB
        const int retainedFileCount = 31;
        const int fileSizeLimit = 10 * 1024 * 1024; // 10 MB

        // Добавляем отдельный файл для каждого модуля
        foreach (string module in modules)
        {
            string moduleLogPath = Path.Combine(logDir, $"{module}.log");
            loggerConfig.WriteTo.Logger(lc => lc
                .Filter.ByIncludingOnly(evt => IsModuleEvent(evt, module))
                .WriteTo.File(
                    moduleLogPath,
                    outputTemplate: LogTemplate,
                    rollingInterval: RollingInterval.Day,
                    retainedFileCountLimit: retainedFileCount,
                    fileSizeLimitBytes: fileSizeLimit,
                    shared: true));
        }

        // Добавляем общий файл для основного приложения (RevitBIMFusion и CommonUtils)
        string mainLogPath = Path.Combine(logDir, "RevitBIMFusion.log");
        loggerConfig.WriteTo.Logger(lc => lc
            .Filter.ByIncludingOnly(evt => IsMainAppEvent(evt, modules))
            .WriteTo.File(
                mainLogPath,
                outputTemplate: LogTemplate,
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: retainedFileCount,
                fileSizeLimitBytes: fileSizeLimit,
                shared: true));

        Serilog.ILogger logger = loggerConfig.CreateLogger();

        Log.Logger = logger;

        services.AddLogging(builder =>
        {
            builder.ClearProviders();
#if DEBUG
            builder.SetMinimumLevel(LogLevel.Debug);
#else
            builder.SetMinimumLevel(LogLevel.Information);
#endif
            builder.AddSerilog(logger, dispose: true);
        });

        services.AddSingleton(logger);
        HookUnhandledExceptions();

        return services;
    }

    /// <summary>
    /// Проверяет, относится ли событие логирования к указанному модулю
    /// </summary>
    private static bool IsModuleEvent(LogEvent evt, string moduleName)
    {
        if (evt.Properties.TryGetValue("SourceContext", out LogEventPropertyValue? sourceContextValue))
        {
            string sourceContext = sourceContextValue.ToString().Trim('"');
            return sourceContext.StartsWith(moduleName, StringComparison.OrdinalIgnoreCase);
        }

        return false;
    }

    /// <summary>
    /// Проверяет, относится ли событие к основному приложению (не к модулям)
    /// </summary>
    private static bool IsMainAppEvent(LogEvent evt, string[] modules)
    {
        if (evt.Properties.TryGetValue("SourceContext", out LogEventPropertyValue? sourceContextValue))
        {
            string sourceContext = sourceContextValue.ToString().Trim('"');

            // Проверяем, что событие не относится ни к одному из модулей
            foreach (string module in modules)
            {
                if (sourceContext.StartsWith(module, StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }
            }

            // Событие относится к основному приложению
            return true;
        }

        return true; // По умолчанию считаем событием основного приложения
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
        // Log.Fatal may throw if the Serilog pipeline is already disposed (e.g. a
        // previous fatal already triggered CloseAndFlush). Swallow the logging
        // exception — there is nothing useful to do from this handler and we don't
        // want to mask the original fatal with a NullReferenceException.
        try
        {
            if (args.ExceptionObject is Exception ex)
            {
                Log.Fatal(ex, "Domain unhandled exception");
            }
            else
            {
                Log.Fatal("Domain unhandled exception: {ExceptionObject}", args.ExceptionObject);
            }
        }
        catch
        {
            // Intentionally swallowed — see comment above.
        }

        // Idempotent close: Log.CloseAndFlush throws on an already-closed logger
        // (Serilog replaces it with SilentLogger after the first close). Catch to
        // keep the unhandled-exception handler crash-free.
        try
        {
            Log.CloseAndFlush();
        }
        catch
        {
            // Logger already closed; nothing more to do.
        }
    }
}
