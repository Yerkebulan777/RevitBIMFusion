using System.IO;
using CommonUtils.Helpers;

namespace FamilyAutoValidator.Core;

/// <summary>Имена отчётов проверки семейств.</summary>
public static class FmReportPaths
{
    public static string ModelReport(string? modelFilePath, string modelTitle, string? outputDirectory = null)
    {
        string directory = outputDirectory is { Length: > 0 }
            ? outputDirectory
            : Path.GetDirectoryName(modelFilePath) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string name = $"{modelTitle}_report_{DateTime.Now:yyyyMMdd_HHmmss}.xlsx".GetSafeFileName();
        return Path.Combine(directory, name);
    }
}
