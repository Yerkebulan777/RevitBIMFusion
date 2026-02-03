using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using RevitBIMFusion.Infrastructure.Logging;
using System;
using System.IO;

namespace RevitBIMFusion.Infrastructure.DependencyInjection;

/// <summary>
/// Extension methods for configuring Serilog logging
/// </summary>
public static class LoggingExtensions
{
    /// <summary>
    /// Configures simple file logging. Logs are saved to MyDocuments/RevitBIMFusion/Logs/
    /// </summary>
    public static IServiceCollection AddSerilogLogging(this IServiceCollection services)
    {
        if (services is null)
        {
            throw new ArgumentNullException(nameof(services));
        }

        string documentsPath = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string logDir = Path.Combine(documentsPath, "RevitBIMFusion", "Logs");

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

        string logFilePath = Path.Combine(logDir, "RevitBIMFusion_.log");

        services.AddLogging(builder =>
        {
            builder.ClearProviders();
            builder.SetMinimumLevel(LogLevel.Information);
            builder.AddProvider(new SimpleFileLoggerProvider(logFilePath, LogLevel.Information));
        });

        return services;
    }
}
