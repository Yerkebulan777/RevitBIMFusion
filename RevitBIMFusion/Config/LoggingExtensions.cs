using Microsoft.Extensions.DependencyInjection;
using NLog.Config;
using NLog.Extensions.Logging;
using NLog.Targets;

namespace RevitBIMFusion.Config
{
    public static class LoggingExtensions
    {
        /// <summary>
        /// Добавляет логирование NLog. Логи записываются в .../Logs/{ModuleName}.log
        /// </summary>
        public static IServiceCollection AddNLogLogging(this IServiceCollection services, string? logDirectory = null)
        {
            string logDir = logDirectory ?? System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Logs");

            if (services == null)
            {
                throw new ArgumentNullException(nameof(services));
            }

            try
            {
                // Убедитесь, что каталог существует
                if (!System.IO.Directory.Exists(logDir))
                {
                    System.IO.Directory.CreateDirectory(logDir);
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
                FileName = System.IO.Path.Combine(logDirectory, "RevitBIMFusion_${shortdate}.log"),
                Layout = "${longdate} | ${level:uppercase=true:padding=-5} | ${logger} | ${message} ${exception:format=tostring}",
                ArchiveFileName = System.IO.Path.Combine(logDirectory, "RevitBIMFusion_${shortdate}_{#}.log"),
                ArchiveAboveSize = 10 * 1024 * 1024, // 10 МБ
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
}
