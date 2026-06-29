using System.Diagnostics;
using System.IO;

namespace CommonUtils.FileSystem;

public static class ExplorerService
{
    public static void OpenFolder(string directoryPath)
    {
        if (!Directory.Exists(directoryPath))
        {
            return;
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
