using System;
using System.IO;
using System.Threading;

namespace CommonUtils.Logger
{
    public static class LoggerConfiguration
    {
        private static readonly string _defaultBaseDirectory = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "RevitBoost");
        private static readonly ReaderWriterLockSlim _lock = new(LockRecursionPolicy.NoRecursion);

        private static string _baseDirectory = _defaultBaseDirectory;

        public static string BaseDirectory
        {
            get
            {
                _lock.EnterReadLock();
                try
                {
                    return _baseDirectory;
                }
                finally
                {
                    _lock.ExitReadLock();
                }
            }
            set
            {
                if (string.IsNullOrWhiteSpace(value))
                {
                    throw new ArgumentException("Base directory cannot be null or whitespace.", nameof(value));
                }

                string normalizedPath = Path.GetFullPath(value);

                _lock.EnterWriteLock();
                try
                {
                    _baseDirectory = normalizedPath;
                }
                finally
                {
                    _lock.ExitWriteLock();
                }
            }
        }
    }
}
