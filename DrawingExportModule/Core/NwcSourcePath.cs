namespace DrawingExportModule.Core;

internal static class NwcSourcePath
{
    // Path.GetFullPath would silently resolve a detached title against Revit's working directory.
    internal static string RequireOriginal(string? path)
    {
        if (path is null || !(path.StartsWith(@"\\", StringComparison.Ordinal)
            || (path.Length >= 3 && char.IsLetter(path[0]) && path[1] == ':' && path[2] is '\\' or '/')))
        {
            throw new InvalidOperationException("Не удалось определить исходный путь RVT. Откройте исходную модель заново.");
        }

        return path;
    }
}
