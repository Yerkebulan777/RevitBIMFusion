namespace CommonUtils.FileSystem;

public static class PathNormalizer
{
    /// <summary>Маскирует пользовательскую часть пути для логов.</summary>
    public static string SanitizeForLog(string path)
    {
        try
        {
            string? directoryName = Path.GetDirectoryName(path);
            string fileName = Path.GetFileName(path);

            if (string.IsNullOrEmpty(directoryName))
            {
                return fileName;
            }

            // Пути UNC ("  общий доступ к серверу ...") имеют ведущий пустой элемент после
            // разделить, а первые два непустых сегмента - сервер + общий доступ, которые
            // должен быть сохранен (они идентифицируют фактический ресурс).
            // Маскировать только tail beyond share.

            bool isUnc = directoryName.StartsWith(@"\\", StringComparison.Ordinal) || directoryName.StartsWith("//", StringComparison.Ordinal);

            // Разбиваем на компоненты и берём последние 2
            // TakeLast() не доступен на .NET Framework 4.7/4.8, используем Skip
            string[] parts = directoryName.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            int skipCount = Math.Max(0, parts.Length - 2);
            List<string> tail = [.. parts.Skip(skipCount)];
            tail.Add(fileName);

            string joined = string.Join(Path.DirectorySeparatorChar.ToString(), tail);

            return isUnc
                ? @"\\" + @"..." + Path.DirectorySeparatorChar + joined
                : "..." + Path.DirectorySeparatorChar + joined;
        }
        catch
        {
            return string.Empty;
        }
    }

}

