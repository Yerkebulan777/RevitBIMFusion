using System.IO;
using CommonUtils.Helpers;

namespace FamilyAutoValidator.Core;

/// <summary>Имена файлов отчётов: отчёт модели рядом с файлом, сводные файлы в корне папки.</summary>
public static class FmReportPaths
{
    public static string ModelReport(string? modelFilePath, string modelTitle)
    {
        string directory = Path.GetDirectoryName(modelFilePath) ?? Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
        string name = $"{modelTitle}_report_{DateTime.Now:yyyyMMdd_HHmm}.xlsx".GetSafeFileName();
        return Path.Combine(directory, name);
    }

    public static string BatchSummary(string folder) =>
        Path.Combine(folder, $"_validation_summary_{DateTime.Now:yyyyMMdd_HHmm}.xlsx".GetSafeFileName());

    public static string BatchLog(string folder) =>
        Path.Combine(folder, $"_validation_{DateTime.Now:yyyyMMdd_HHmm}.log".GetSafeFileName());
}
