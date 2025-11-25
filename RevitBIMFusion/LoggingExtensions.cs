using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging; // bring logging extensions into scope
using NLog.Config;
using NLog.Extensions.Logging; // For AddNLog + NLogProviderOptions
using NLog.Targets;

using MSILogger = Microsoft.Extensions.Logging.ILogger;

namespace RevitBIMFusion
{
    /// <summary>
    /// Extension methods for configuring NLog with Microsoft.Extensions.Logging.
    /// </summary>
    public static class LoggingExtensions
    {
        /// <summary>
        /// Adds NLog logging to the service collection with default file configuration.
        /// Logs are written to {BaseDirectory}/Logs/{ModuleName}.log
        /// </summary>
        /// <param name="services">Service collection.</param>
        /// <param name="logDirectory">Optional custom log directory. Default: {BaseDirectory}/Logs</param>
        /// <returns>Service collection for chaining.</returns>
        public static IServiceCollection AddNLogLogging(this IServiceCollection services, string? logDirectory = null)
        {
            if (services == null)
            {
                throw new ArgumentNullException(nameof(services));
            }

            string logDir = logDirectory ?? System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Logs");

            // Ensure directory exists
            try
            {
                if (!System.IO.Directory.Exists(logDir))
                {
                    _ = System.IO.Directory.CreateDirectory(logDir);
                }
            }
            catch (Exception ex)
            {
                // If directory cannot be created, fallback to base directory
                logDir = AppDomain.CurrentDomain.BaseDirectory;
                InternalFallbackLog(ex, logDir);
            }

            try
            {
                ConfigureNLog(logDir);
                NLog.LogManager.ReconfigExistingLoggers();
            }
            catch (Exception ex)
            {
                InternalFallbackLog(ex, logDir);
            }

            _ = services.AddLogging(builder =>
            {
                // Avoid ClearProviders/SetMinimumLevel to prevent ambiguity across Microsoft.Extensions packages
                _ = builder.AddNLog(new NLogProviderOptions
                {
                    CaptureMessageTemplates = true,
                    CaptureMessageProperties = true,
                    ShutdownOnDispose = true
                });
            });

            return services;
        }

        /// <summary>
        /// Adds NLog logging with custom configuration action.
        /// </summary>
        /// <param name="services">Service collection.</param>
        /// <param name="configureNLog">Action to configure NLog.</param>
        /// <returns>Service collection for chaining.</returns>
        public static IServiceCollection AddNLogLogging(this IServiceCollection services, Action<LoggingConfiguration> configureNLog)
        {
            if (services == null)
            {
                throw new ArgumentNullException(nameof(services));
            }

            if (configureNLog == null)
            {
                throw new ArgumentNullException(nameof(configureNLog));
            }

            LoggingConfiguration config = new();
            configureNLog(config);
            NLog.LogManager.Configuration = config;
            NLog.LogManager.ReconfigExistingLoggers();

            _ = services.AddLogging(builder =>
            {
                // Avoid ClearProviders/SetMinimumLevel to prevent ambiguity across Microsoft.Extensions packages
                _ = builder.AddNLog();
            });

            return services;
        }

        /// <summary>
        /// Creates a timed scope that logs operation start and duration on dispose.
        /// </summary>
        /// <param name="logger">Logger instance.</param>
        /// <param name="operationName">Name of the operation.</param>
        /// <returns>Disposable scope.</returns>
        public static IDisposable BeginTimedScope(this MSILogger logger, string operationName)
        {
            return logger == null
                ? throw new ArgumentNullException(nameof(logger))
                : string.IsNullOrWhiteSpace(operationName)
                ? throw new ArgumentException("Operation name cannot be empty", nameof(operationName))
                : (IDisposable)new TimedScope(logger, operationName);
        }

        private static void ConfigureNLog(string logDirectory)
        {
            LoggingConfiguration config = new();

            FileTarget fileTarget = new("allfile")
            {
                FileName = System.IO.Path.Combine(logDirectory, "${logger:shortName=true}.log"),
                Layout = "${longdate} | ${level:uppercase=true:padding=-5} | ${message} ${exception:format=tostring}",
                ArchiveFileName = System.IO.Path.Combine(logDirectory, "${logger:shortName=true}_${{#}}.log"),
                ArchiveEvery = FileArchivePeriod.Day,
                ArchiveSuffixFormat = "yyyy-MM-dd",
                MaxArchiveFiles = 7,
                ArchiveAboveSize = 10 * 1024 * 1024, // 10 MB
                Encoding = System.Text.Encoding.UTF8,
                AutoFlush = true
            };

            config.AddTarget(fileTarget);
            config.AddRule(NLog.LogLevel.Debug, NLog.LogLevel.Fatal, fileTarget);

            NLog.LogManager.Configuration = config;
        }

        private static void InternalFallbackLog(Exception ex, string directory)
        {
            try
            {
                string path = System.IO.Path.Combine(directory, "LoggingInitializationErrors.log");
                System.IO.File.AppendAllText(path, $"{DateTime.UtcNow:O} INIT_ERROR {ex}\n");
            }
            catch
            {
                // swallow: last resort, avoid throwing during DI setup
            }
        }

        private sealed class TimedScope : IDisposable
        {
            private readonly MSILogger _logger;
            private readonly string _operationName;
            private readonly System.Diagnostics.Stopwatch _stopwatch;
            private bool _disposed;

            public TimedScope(MSILogger logger, string operationName)
            {
                _logger = logger;
                _operationName = operationName;
                _stopwatch = System.Diagnostics.Stopwatch.StartNew();
                _logger.LogInformation("Begin: {OperationName}", operationName);
            }

            public void Dispose()
            {
                if (!_disposed)
                {
                    _stopwatch.Stop();
                    string msg = $"End: {_operationName} (Duration: {_stopwatch.ElapsedMilliseconds}ms)";
                    _logger.LogInformation(msg);
                    _disposed = true;
                }
            }
        }
    }
}
