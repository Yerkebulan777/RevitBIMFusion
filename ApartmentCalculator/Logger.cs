using CommonUtils.Logger;
using System;

namespace ApartmentCalculator
{
    public static class Logger
    {
        private static IModuleLogger _logger;

        public static void Initialize(string revitFilePath)
        {
            if (_logger == null)
            {
                _logger = LoggerFactory.CreateLogger("ApartmentCalculator", revitFilePath);
            }
        }

        public static void Debug(string message, params object[] args) => _logger?.Debug(message, args);
        public static void Information(string message, params object[] args) => _logger?.Information(message, args);
        public static void Warning(string message, params object[] args) => _logger?.Warning(message, args);
        public static void Error(string message, params object[] args) => _logger?.Error(message, args);
        public static void Error(Exception exception, string message, params object[] args) => _logger?.Error(exception, message, args);
        public static void Fatal(Exception exception, string message, params object[] args) => _logger?.Fatal(exception, message, args);
    }
}
