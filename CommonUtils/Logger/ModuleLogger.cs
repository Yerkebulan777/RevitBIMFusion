using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using System.IO;

namespace CommonUtils.Logger
{
    public interface IModuleLogger
    {
        string LogFilePath { get; }
        void Information(string message, params object[] args);
        void Warning(string message, params object[] args);
        void Debug(string message, params object[] args);
        void Error(Exception ex, string message, params object[] args);
    }

    public static class ModuleLogger
    {
        public static IModuleLogger Create<T>() => new ModuleLoggerAdapter(NullLogger<T>.Instance);

        public static void ClearCache() { /* no-op for compatibility */ }
    }

    internal sealed class ModuleLoggerAdapter(ILogger logger) : IModuleLogger
    {
        private readonly ILogger _logger = logger ?? NullLogger.Instance;

        public string LogFilePath { get; } = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "logs", "module.log");
        public void Information(string message, params object[] args) => _logger.LogInformation(message, args);
        public void Warning(string message, params object[] args) => _logger.LogWarning(message, args);
        public void Debug(string message, params object[] args) => _logger.LogDebug(message, args);
        public void Error(Exception ex, string message, params object[] args) => _logger.LogError(ex, message, args);
    }
}
