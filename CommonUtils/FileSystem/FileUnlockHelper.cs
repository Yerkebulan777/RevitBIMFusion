using Microsoft.Extensions.Logging;
using System.IO;
using System.Runtime.InteropServices;

namespace CommonUtils.FileSystem
{
    /// <summary>
    /// Вспомогательный класс для логгера (обход ограничения статических классов).
    /// </summary>
    internal sealed class FileUnlockHelperClass { }

    public static class FileUnlockHelper
    {
        // Note: For static class, consider using a factory pattern or service locator to get logger
        // For now, making it nullable to allow initialization from outside
        private static ILogger? _logger;

        /// <summary>
        /// Initialize logger for FileUnlockHelper
        /// </summary>
        public static void Initialize(ILogger logger)
        {
            _logger = logger;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetProcessId(IntPtr processHandle);

        /// <summary>
        ///  Попытка разблокировки файла.
        /// </summary>
        public static bool TryUnlockFile(string filePath)
        {
            try
            {
                using FileStream fs = new(filePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                // Пытаемся прочитать байт, чтобы удостовериться в доступности файла
                int read = fs.ReadByte();
                return true; // Файл разблокирован/был не заблокирован
            }
            catch (Exception ex)
            {
                _logger?.LogError(ex, "Error while trying to unlock a file '{FilePath}': {Message}", filePath, ex.Message);
                return false;
            }
        }
    }
}

