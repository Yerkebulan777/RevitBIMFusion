using AutoDimensionModule.Models;
using Microsoft.Extensions.Logging;
using System.IO;
using System.Xml.Serialization;

namespace AutoDimensionModule.Services;

internal static class PlanDimensionSettingsStore
{
    private static string SettingsPath
        => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "RevitBIMFusion",
            "AutoDimension",
            "PlanDimensionSettings.xml");

    public static PlanDimensionSettings Load(ILogger logger)
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                using FileStream stream = File.OpenRead(SettingsPath);
                if (new XmlSerializer(typeof(PlanDimensionSettings)).Deserialize(stream) is PlanDimensionSettings settings)
                {
                    return settings;
                }
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            logger.LogWarning("Не удалось прочитать настройки {Path}: {Message}", SettingsPath, ex.Message);
        }

        return new PlanDimensionSettings();
    }

    public static void Save(PlanDimensionSettings settings, ILogger logger)
    {
        try
        {
            string? directory = Path.GetDirectoryName(SettingsPath);
            if (!string.IsNullOrEmpty(directory))
            {
                _ = Directory.CreateDirectory(directory);
            }

            using FileStream stream = File.Create(SettingsPath);
            new XmlSerializer(typeof(PlanDimensionSettings)).Serialize(stream, settings);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("Не удалось сохранить настройки {Path}: {Message}", SettingsPath, ex.Message);
        }
    }
}
