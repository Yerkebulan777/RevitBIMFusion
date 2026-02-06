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
        string[] modules =
        [
            "SiteLayout",
            "Apartography",
            "AIAssistant",
            "AIManager",
            "ResaveGuard",
            "LevelAssignment",
            "LintelMaster",
            "PdfTableExtractor",
            "ExportModule"
        ];

        LoggerConfiguration loggerConfig = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .WriteTo.Debug(outputTemplate: LogTemplate);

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
                shared: true));

        Serilog.ILogger logger = loggerConfig.CreateLogger();

        Log.Logger = logger;

        services.AddLogging(builder =>
        {
            builder.ClearProviders();
            builder.SetMinimumLevel(LogLevel.Debug);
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
        if (args.ExceptionObject is Exception ex)
        {
            Log.Fatal(ex, "Domain unhandled exception");
        }
        else
        {
            Log.Fatal("Domain unhandled exception: {ExceptionObject}", args.ExceptionObject);
        }

        Log.CloseAndFlush();
    }
}
