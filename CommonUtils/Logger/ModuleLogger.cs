using NLog;
using NLog.Config;
using NLog.Targets;
using System;
using System.Collections.Concurrent;
using System.IO;
using System.Linq;
using System.Threading;
using CommonUtils;
using CommonUtils.FileSystem;

namespace CommonUtils.Logger
{
    public sealed class ModuleLogger : IModuleLogger
    {
        private static readonly ConcurrentDictionary<string, WeakReference<Lazy<NLog.Logger>>> _loggerCache = new();
        private static readonly ConcurrentQueue<string> _evictionQueue = new();
        private static readonly ReaderWriterLockSlim _cacheLock = new(LockRecursionPolicy.NoRecursion);
        private static readonly object _configLock = new();
        private static readonly object _debugInitLock = new();
        private static readonly HashSet<string> _debugInitializedLogs = new();
        private static long _totalLoggersCreated;
        private static long _evictionsCount;
        private static readonly ConcurrentDictionary<Type, string> _typeNameCache = new();
        private static int _maxCacheSize = 100;
        private readonly NLog.Logger _logger;

        public string LogFilePath { get; }
        public string RevitFileName { get; }
        public string ProjectDirectory { get; }

        private ModuleLogger(NLog.Logger logger, string logFilePath, string revitFileName, string projectDirectory)
        {
            _logger = logger ?? throw new ArgumentNullException(nameof(logger));
            _logger.Info("Project targetDirectory: {0}", projectDirectory);

            ProjectDirectory = projectDirectory;
            RevitFileName = revitFileName;
            LogFilePath = logFilePath;
        }

        /// <summary>
        /// Создает логгер для указанного типа с привязкой к конкретному файлу Revit.
        /// </summary>
        public static IModuleLogger Create<T>(string? revitFilePath = null)
        {
            string moduleName = GetLoggerTypeName(typeof(T));
            return CreateLogger(moduleName, revitFilePath);
        }


        private static IModuleLogger CreateLogger(string moduleName, string? revitFilePath = null)
        {
            bool isService = string.IsNullOrEmpty(revitFilePath);

            string targetDirectory = Path.Combine(LoggerConfiguration.BaseDirectory, isService ? "Services" : "Modules");

            string fileName = isService ? moduleName : $"{moduleName}_{Path.GetFileNameWithoutExtension(revitFilePath!)}";

            string logFilePath = Path.Combine(targetDirectory, $"{fileName}.log");

            string revitFileName = isService ? "ServiceMode" : Path.GetFileNameWithoutExtension(revitFilePath!);

            string projectDir = isService ? targetDirectory : PathHelper.LocateDirectory(revitFilePath!, "*PROJECT*");

            Lazy<NLog.Logger> loggerEntry = GetOrCreateLoggerEntry(fileName, targetDirectory, logFilePath);
            NLog.Logger logger = loggerEntry.Value;

            return new ModuleLogger(logger, logFilePath, revitFileName, projectDir);
        }

        public static int MaxCacheSize
        {
            get => Volatile.Read(ref _maxCacheSize);
            set
            {
                int sanitized = Math.Max(1, value);
                _ = Interlocked.Exchange(ref _maxCacheSize, sanitized);
                TrimExcessLoggers();
            }
        }

        private static Lazy<NLog.Logger> GetOrCreateLoggerEntry(string cacheKey, string logDir, string logFilePath)
        {
            if (_loggerCache.TryGetValue(cacheKey, out WeakReference<Lazy<NLog.Logger>> weakRef) && weakRef is not null && weakRef.TryGetTarget(out Lazy<NLog.Logger> cachedLogger))
            {
                return cachedLogger;
            }

            var newLogger = new Lazy<NLog.Logger>(() => CreateNLogLogger(cacheKey, logDir, logFilePath), LazyThreadSafetyMode.ExecutionAndPublication);
            var newWeakRef = new WeakReference<Lazy<NLog.Logger>>(newLogger);

            _cacheLock.EnterWriteLock();
            try
            {
                if (_loggerCache.TryGetValue(cacheKey, out weakRef) && weakRef is not null && weakRef.TryGetTarget(out cachedLogger))
                {
                    return cachedLogger;
                }

                _loggerCache[cacheKey] = newWeakRef;
                _evictionQueue.Enqueue(cacheKey);
                TrimExcessLoggers();
            }
            finally
            {
                _cacheLock.ExitWriteLock();
            }

            return newLogger;
        }

        private static void TrimExcessLoggers()
        {
            while (_evictionQueue.Count > MaxCacheSize)
            {
                if (_evictionQueue.TryDequeue(out string oldestKey))
                {
                    if (_loggerCache.TryRemove(oldestKey, out WeakReference<Lazy<NLog.Logger>> weakRef) && weakRef is not null && weakRef.TryGetTarget(out Lazy<NLog.Logger> removed) && removed is not null && removed.IsValueCreated)
                    {
                        var loggerName = oldestKey;
                        var target = LogManager.Configuration.FindTargetByName<FileTarget>(loggerName);
                        if (target != null)
                        {
                            LogManager.Configuration.RemoveTarget(loggerName);
                            LogManager.ReconfigExistingLoggers();
                        }
                        _ = Interlocked.Increment(ref _evictionsCount);
                    }
                }
            }
        }


        private static NLog.Logger CreateNLogLogger(string loggerKey, string logDir, string logFilePath)
        {
            if (GlobalConfig.IsDebugMode)
            {
                lock (_debugInitLock)
                {
                    if (_debugInitializedLogs.Add(logFilePath))
                    {
                        PathHelper.DeleteExistsFile(logFilePath);
                    }
                }
            }

            PathHelper.EnsureDirectory(logDir);
            lock (_configLock)
            {
                LoggingConfiguration config = LogManager.Configuration ?? new LoggingConfiguration();

                // Добавляем файловую цель только при отсутствии настроек, чтобы не перезаписать общую конфигурацию.
                if (!config.AllTargets.Any(t => t.Name == loggerKey))
                {
                    FileTarget fileTarget = new(loggerKey)
                    {
                        ArchiveEvery = FileArchivePeriod.Day,
                        FileName = logFilePath,
                        KeepFileOpen = false,
                        MaxArchiveFiles = 7,
                        Layout = "${longdate}|${level:uppercase=true}|${logger}|${message}${onexception:inner=${newline}${exception:format=tostring}}"
                    };

                    config.AddTarget(fileTarget);
                    config.AddRule(LogLevel.Debug, LogLevel.Fatal, fileTarget, loggerKey);

                    LogManager.Configuration = config;
                    LogManager.ReconfigExistingLoggers();
                }
            }

            NLog.Logger logger = LogManager.GetLogger(loggerKey);
            _ = Interlocked.Increment(ref _totalLoggersCreated);
            return logger;
        }


        private static string GetLoggerTypeName(Type type)
        {
            if (_typeNameCache.TryGetValue(type, out string cachedName))
            {
                return cachedName;
            }

            string typeName = type.Name;
            string[] suffixes = { "Command", "Handler", "Service", "Manager" };
            string? matchedSuffix = suffixes.FirstOrDefault(typeName.EndsWith);
            string finalName;
            if (matchedSuffix is not null)
            {
                finalName = typeName[..^matchedSuffix.Length];
            }
            else
            {
                finalName = typeName;
            }
            _typeNameCache[type] = finalName;
            return finalName;
        }


        public static void ClearCache()
        {
            _cacheLock.EnterWriteLock();
            try
            {
                foreach (var key in _loggerCache.Keys)
                {
                    if (_loggerCache.TryRemove(key, out WeakReference<Lazy<NLog.Logger>> weakRef) && weakRef is not null && weakRef.TryGetTarget(out Lazy<NLog.Logger> logger) && logger is not null && logger.IsValueCreated)
                    {
                        var target = LogManager.Configuration.FindTargetByName<FileTarget>(key);
                        if (target != null)
                        {
                            LogManager.Configuration.RemoveTarget(key);
                        }
                    }
                }
                while (_evictionQueue.TryDequeue(out _))
                {
                }

                _loggerCache.Clear();
                LogManager.ReconfigExistingLoggers();
            }
            finally
            {
                _cacheLock.ExitWriteLock();
            }

            LogManager.Shutdown();
        }

        public static long TotalLoggersCreated => Volatile.Read(ref _totalLoggersCreated);

        public static long EvictionsCount => Volatile.Read(ref _evictionsCount);

        public static int CurrentCacheSize => _loggerCache.Count;


        #region Methods

        public void Debug(string message, params object[] args)
        {
            _logger.Debug(message, args);
        }

        public void Information(string message, params object[] args)
        {
            _logger.Info(message, args);
        }

        public void Warning(string message, params object[] args)
        {
            _logger.Warn(message, args);
        }

        public void Error(string message, params object[] args)
        {
            _logger.Error(message, args);
        }

        public void Error(Exception exception, string message, params object[] args)
        {
            _logger.Error(exception, message, args);
        }

        public void Fatal(Exception exception, string message, params object[] args)
        {
            _logger.Fatal(exception, message, args);
        }

        public IDisposable BeginScope(string module)
        {
            _logger.Info("Begin scope: {0}", module);
            return new ScopeDisposable(module);
        }

        #endregion


        #region Dispose

        private sealed class ScopeDisposable : IDisposable
        {
            private readonly string _module;
            private bool _disposed = false;

            public ScopeDisposable(string module)
            {
                _module = module;
            }

            public void Dispose()
            {
                if (!_disposed)
                {
                    _disposed = true;
                }
            }
        }

        #endregion


    }
}
