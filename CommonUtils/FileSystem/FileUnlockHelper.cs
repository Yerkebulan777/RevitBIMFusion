using Microsoft.Extensions.Logging;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.AccessControl;
using System.Security.Principal;

namespace CommonUtils.FileSystem
{
    public static class FileUnlockHelper
    {
        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetProcessId(IntPtr processHandle);

        /// <summary>
        ///  Попытка разблокировки файла.
        /// </summary>
        public static bool TryUnlockFile(string filePath, out string message)
        {
            try
            {
                using FileStream fs = new(filePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
                // Пытаемся прочитать байт, чтобы удостовериться в доступности файла
                message = "File unlocked successfully.";
                int read = fs.ReadByte();

                return true;
            }
            catch (Exception ex)
            {
                message = $"Error while trying to unlock a file '{filePath}': {ex.Message}";
                return false;
            }
        }



    }

    public static class AccessUtils
    {
        /// <summary>
        /// Проверить, имеет ли текущий пользователь права на запись в указанный путь
        /// </summary>
        public static bool CheckWriteAccess(string path)
        {
            var identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            var accessControl = new DirectoryInfo(path).GetAccessControl();
            var accessRules = accessControl.GetAccessRules(true, true, typeof(NTAccount));
            var writeAccess = false;
            foreach (FileSystemAccessRule rule in accessRules)
            {
                if (principal.IsInRole(rule.IdentityReference.Value) && (rule.FileSystemRights & FileSystemRights.WriteData) == FileSystemRights.WriteData)
                {
                    writeAccess = true;
                    break;
                }
            }

            return writeAccess;
        }
    }
}

