using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;

namespace CommonUtils.FileSystem
{
    public static class ExplorerWindowService
    {
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        public static void OpenFolder(string directoryPath)
        {
            if (!Directory.Exists(directoryPath))
            {
                return;
            }

            string trimmedPath = directoryPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            string folderName = Path.GetFileName(trimmedPath);
            if (string.IsNullOrEmpty(folderName))
            {
                folderName = trimmedPath;
            }

            StringComparison comparison = StringComparison.OrdinalIgnoreCase;
            Process[] explorerProcesses = Process.GetProcessesByName("explorer");

            foreach (Process proc in explorerProcesses)
            {
                try
                {
                    if (proc.MainWindowHandle == IntPtr.Zero)
                    {
                        continue;
                    }

                    string title = proc.MainWindowTitle;
                    if (!string.IsNullOrEmpty(title) &&
                        folderName.EndsWith(title, comparison))
                    {
                        _ = SetForegroundWindow(proc.MainWindowHandle);
                        return;
                    }
                }
                finally
                {
                    proc.Dispose();
                }
            }

            try
            {
                _ = Process.Start("explorer.exe", directoryPath);
            }
            catch
            {
                // Открываем папку по принципу «делаем всё возможное» и игнорируем ошибки.
            }
        }
    }
}


