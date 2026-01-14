using CommonUtils.Compatibility;
using Microsoft.Extensions.DependencyInjection;
using NLog.Config;
using NLog.Extensions.Logging;
using NLog.Targets;

namespace RevitBIMFusion.Infrastructure.DependencyInjection;

public static class LoggingExtensions
{
    /// <summary>
    /// Настраивает логирование NLog. По умолчанию логи пишутся в Мои документы/ RevitBIMFusion/Logs/{ModuleName}_{date}.log
    /// </summary>
    public static IServiceCollection AddNLogLogging(this IServiceCollection services)
    {
        string documentsPath = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string logDir = System.IO.Path.Combine(documentsPath, "RevitBIMFusion", "Logs");

        Guard.ThrowIfNull(services);

        try
        {
            // Ensure that log directory exists
            if (!System.IO.Directory.Exists(logDir))
            {
                _ = System.IO.Directory.CreateDirectory(logDir);
            }
        }
        catch (Exception ex)
        {
            Console.WriteLine(ex);
        }

        try
        {
            ConfigureNLog(logDir);
            NLog.LogManager.ReconfigExistingLoggers();
        }
        catch (Exception ex)
        {
            Console.WriteLine(ex);
        }

        _ = services.AddLogging(builder =>
        {
            _ = builder.AddNLog(new NLogProviderOptions
            {
                CaptureMessageTemplates = true,
                CaptureMessageProperties = true,
                ShutdownOnDispose = true
            });
        });

        return services;
    }


    private static void ConfigureNLog(string logDirectory)
    {
        LoggingConfiguration config = new();

        FileTarget fileTarget = new("allfile")
        {
            FileName = System.IO.Path.Combine(logDirectory, "${logger:shortName=true}_${shortdate}.log"),
            Layout = "${longdate} | ${level:uppercase=true:padding=-5} | ${logger} | ${message} ${exception:format=tostring}",
            ArchiveFileName = System.IO.Path.Combine(logDirectory, "${logger:shortName=true}_${shortdate}.{#}.log"),
            ArchiveAboveSize = 10 * 1024 * 1024, // 10 MB
            Encoding = System.Text.Encoding.UTF8,
            ArchiveEvery = FileArchivePeriod.Day,
            ArchiveSuffixFormat = "{#}",
            MaxArchiveFiles = 7,
            AutoFlush = true
        };

        config.AddTarget(fileTarget);
        config.AddRule(NLog.LogLevel.Debug, NLog.LogLevel.Fatal, fileTarget);

        NLog.LogManager.Configuration = config;
    }
}
