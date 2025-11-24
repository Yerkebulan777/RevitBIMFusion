using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using NLog;
using NLog.Config;
using NLog.Targets;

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
        public static IServiceCollection AddNLogLogging(
            this IServiceCollection services, 
            string? logDirectory = null)
        {
            var logDir = logDirectory ?? System.IO.Path.Combine(
                AppDomain.CurrentDomain.BaseDirectory, 
                "Logs");

            ConfigureNLog(logDir);

            services.AddLogging(builder =>
            {
                builder.ClearProviders();
                builder.SetMinimumLevel(Microsoft.Extensions.Logging.LogLevel.Debug);
                builder.AddNLog(new NLogProviderOptions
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
        public static IServiceCollection AddNLogLogging(
            this IServiceCollection services,
            Action<LoggingConfiguration> configureNLog)
        {
            if (configureNLog == null) throw new ArgumentNullException(nameof(configureNLog));

            var config = new LoggingConfiguration();
            configureNLog(config);
            LogManager.Configuration = config;

            services.AddLogging(builder =>
            {
                builder.ClearProviders();
                builder.SetMinimumLevel(Microsoft.Extensions.Logging.LogLevel.Debug);
                builder.AddNLog();
            });

            return services;
        }

        /// <summary>
        /// Creates a timed scope that logs operation start and duration on dispose.
        /// </summary>
        /// <param name="logger">Logger instance.</param>
        /// <param name="operationName">Name of the operation.</param>
        /// <returns>Disposable scope.</returns>
        public static IDisposable BeginTimedScope(this ILogger logger, string operationName)
        {
            if (logger == null) throw new ArgumentNullException(nameof(logger));
            if (string.IsNullOrWhiteSpace(operationName))
                throw new ArgumentException("Operation name cannot be empty", nameof(operationName));

            return new TimedScope(logger, operationName);
        }

        private static void ConfigureNLog(string logDirectory)
        {
            var config = new LoggingConfiguration();

            var fileTarget = new FileTarget("allfile")
            {
                FileName = System.IO.Path.Combine(logDirectory, "${logger:shortName=true}.log"),
                Layout = "${longdate} | ${level:uppercase=true:padding=-5} | ${message} ${exception:format=tostring}",
                ArchiveFileName = System.IO.Path.Combine(logDirectory, "${logger:shortName=true}_{#}.log"),
                ArchiveEvery = FileArchivePeriod.Day,
                ArchiveNumbering = ArchiveNumberingMode.Date,
                ArchiveDateFormat = "yyyy-MM-dd",
                MaxArchiveFiles = 7,
                ArchiveAboveSize = 10 * 1024 * 1024, // 10 MB
                Encoding = System.Text.Encoding.UTF8,
                ConcurrentWrites = true,
                KeepFileOpen = false,
                AutoFlush = true
            };

            config.AddTarget(fileTarget);
            config.AddRule(LogLevel.Debug, LogLevel.Fatal, fileTarget);

            LogManager.Configuration = config;
        }

        private sealed class TimedScope : IDisposable
        {
            private readonly ILogger _logger;
            private readonly string _operationName;
            private readonly System.Diagnostics.Stopwatch _stopwatch;
            private bool _disposed;

            public TimedScope(ILogger logger, string operationName)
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
                    _logger.LogInformation(
                        "End: {OperationName} (Duration: {DurationMs}ms)",
                        _operationName,
                        _stopwatch.ElapsedMilliseconds);
                    _disposed = true;
                }
            }
        }
    }
}
