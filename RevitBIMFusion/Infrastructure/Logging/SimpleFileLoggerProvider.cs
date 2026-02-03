using Microsoft.Extensions.Logging;
using System;
using System.Globalization;
using System.IO;

namespace RevitBIMFusion.Infrastructure.Logging;

public sealed class SimpleFileLoggerProvider : ILoggerProvider
{
    private readonly string _filePath;
    private readonly LogLevel _minLevel;
    private readonly object _sync = new();

    public SimpleFileLoggerProvider(string filePath, LogLevel minLevel)
    {
        _filePath = filePath ?? throw new ArgumentNullException(nameof(filePath));
        _minLevel = minLevel;

        try
        {
            string? dir = Path.GetDirectoryName(_filePath);
            if (!string.IsNullOrWhiteSpace(dir) && !Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
        }
        catch
        {
            // Swallow directory creation errors to avoid breaking startup.
        }
    }

    public ILogger CreateLogger(string categoryName)
    {
        return new SimpleFileLogger(categoryName, _filePath, _minLevel, _sync);
    }

    public void Dispose()
    {
        // No resources to dispose
    }

    private sealed class SimpleFileLogger : ILogger
    {
        private readonly string _categoryName;
        private readonly string _filePath;
        private readonly LogLevel _minLevel;
        private readonly object _sync;

        public SimpleFileLogger(string categoryName, string filePath, LogLevel minLevel, object sync)
        {
            _categoryName = categoryName ?? "(none)";
            _filePath = filePath;
            _minLevel = minLevel;
            _sync = sync;
        }

        public IDisposable BeginScope<TState>(TState state) where TState : notnull
        {
            return NoopScope.Instance;
        }

        public bool IsEnabled(LogLevel logLevel)
        {
            return logLevel >= _minLevel && logLevel != LogLevel.None;
        }

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel))
            {
                return;
            }

            if (formatter is null)
            {
                throw new ArgumentNullException(nameof(formatter));
            }

            string message = formatter(state, exception);
            if (string.IsNullOrWhiteSpace(message) && exception is null)
            {
                return;
            }

            string timestamp = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture);
            string line = string.Format(CultureInfo.InvariantCulture, "{0} | {1,-5} | {2} | {3}", timestamp, logLevel, _categoryName, message);

            if (exception is not null)
            {
                line = line + Environment.NewLine + exception;
            }

            try
            {
                lock (_sync)
                {
                    using StreamWriter writer = new(_filePath, append: true);
                    writer.WriteLine(line);
                }
            }
            catch
            {
                // Never throw from logger
            }
        }

        private sealed class NoopScope : IDisposable
        {
            public static readonly NoopScope Instance = new();
            public void Dispose() { }
        }
    }
}
