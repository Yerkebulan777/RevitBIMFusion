using CommonUtils.Logger;
using Microsoft.Win32.SafeHandles;
using System.Diagnostics;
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
        private static readonly IModuleLogger Logger = LoggerFactory.CreateLogger<FileUnlockHelperClass>();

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
                Logger.Error($"Error while trying to unlock a file '{filePath}': {ex.Message}");
                return false;
            } 
        }


    }
}

