using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Serilog;
using System;
using System.IO;
using System.Threading;

namespace RevitBIMFusion.Infrastructure.DependencyInjection;

/// <summary>
/// Extension methods for configuring Serilog logging
/// </summary>
public static class LoggingExtensions
{
    private const string LogTemplate = "{Timestamp:yyyy-MM-dd HH:mm:ss} [{Level:u3}]: {Message:lj}{NewLine}{Exception}";
    private static int _unhandledHooked;

    /// <summary>
    /// Configures simple Serilog logging. Logs are saved to MyDocuments/RevitBIMFusion/RevitBIMFusion.log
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

        string logFilePath = Path.Combine(logDir, "RevitBIMFusion.log");
        Serilog.ILogger logger = new LoggerConfiguration()
            .MinimumLevel.Debug()
            .WriteTo.Debug(outputTemplate: LogTemplate)
            .WriteTo.File(logFilePath, outputTemplate: LogTemplate, rollingInterval: RollingInterval.Day, shared: true)
            .CreateLogger();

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
