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

    public static string GetSafeFileName(string fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName))
        {
            throw new ArgumentNullException("fileName", "File name cannot be null or whitespace.");
        }

        char[] invalid = Path.GetInvalidFileNameChars();
        string safe = new([.. fileName.Where(c => !invalid.Contains(c))]);
        return safe;
    }

    /// <summary>Санитизирует имя файла до ASCII. Для temp-файлов виртуального принтера:
    /// не-ASCII (например кириллица в номере листа «1и») может рассогласоваться между
    /// PrintToFileName и фактическим именем, которое записывает драйвер, после чего
    /// ожидаемый файл так и не появляется. Уникальность имён обеспечивает счётчик в вызывающем коде.</summary>
    public static string GetAsciiSafeFileName(string fileName)
    {
        string safe = GetSafeFileName(fileName);
        string ascii = new(safe.Where(c => c < 128).ToArray());
        return string.IsNullOrWhiteSpace(ascii) ? "Sheet" : ascii;
    }
}
