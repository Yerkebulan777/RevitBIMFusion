using System.IO;
using System.Xml.Serialization;
using ColumnDimensionModule.Models;
using Microsoft.Extensions.Logging;

namespace ColumnDimensionModule.Services;

/// <summary>Загрузка/сохранение настроек команды в XML рядом с каталогом логов (общий для всех версий Revit).</summary>
internal static class ColumnDimensionSettingsStore
{
    private static string SettingsPath
        => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "RevitBIMFusion",
            "ColumnDimension",
            "ColumnDimensionSettings.xml");

    /// <summary>Читает настройки; при отсутствии файла или ошибке чтения возвращает значения по умолчанию.</summary>
    public static ColumnDimensionSettings Load(ILogger logger)
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                using FileStream stream = File.OpenRead(SettingsPath);
                if (new XmlSerializer(typeof(ColumnDimensionSettings)).Deserialize(stream) is ColumnDimensionSettings settings)
                {
                    return settings;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            logger.LogWarning("Не удалось прочитать настройки {Path}: {Message}", SettingsPath, ex.Message);
        }

        return new ColumnDimensionSettings();
    }

    /// <summary>Сохраняет настройки; сбой записи не роняет команду (настройки некритичны).</summary>
    public static void Save(ColumnDimensionSettings settings, ILogger logger)
    {
        try
        {
            string? directory = Path.GetDirectoryName(SettingsPath);
            if (!string.IsNullOrEmpty(directory))
            {
                _ = Directory.CreateDirectory(directory);
            }

            using FileStream stream = File.Create(SettingsPath);
            new XmlSerializer(typeof(ColumnDimensionSettings)).Serialize(stream, settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Не удалось сохранить настройки {Path}: {Message}", SettingsPath, ex.Message);
        }
    }
}
