using Microsoft.Extensions.Logging;
using Newtonsoft.Json;
using SiteLayout.Models;
using System.IO;

namespace SiteLayout.Services;

public class SettingsService(ILogger<SettingsService> logger)
{
    private static readonly string AppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
    private static readonly string SettingsPath = Path.Combine(AppData, "RevitBIMFusion", "settings.json");

    private static SiteLayoutParameters DefaultParameters => new()
    {
        TotalFloorsCount = 9,
        ParapetHeightMm = 1200,
        FirstFloorHeightMm = 4200,
        TypicalFloorHeightMm = 3300
    };

    public SiteLayoutParameters LoadLastParameters()
    {
        if (!File.Exists(SettingsPath))
        {
            logger.LogDebug("Settings file not found at '{Path}', using defaults", SettingsPath);
            return DefaultParameters;
        }

        try
        {
            string json = File.ReadAllText(SettingsPath);
            SiteLayoutParameters? parameters = JsonConvert.DeserializeObject<SiteLayoutParameters>(json);

            if (parameters is null)
            {
                logger.LogWarning("Failed to deserialize settings from '{Path}', using defaults", SettingsPath);
                return DefaultParameters;
            }

            logger.LogDebug("Loaded settings: {Floors} floors, H1={FirstFloor}mm, Ht={Typical}mm",
                parameters.TotalFloorsCount, parameters.FirstFloorHeightMm, parameters.TypicalFloorHeightMm);
            return parameters;
        }
        catch (JsonException ex)
        {
            logger.LogError(ex, "Invalid JSON in settings file '{Path}'", SettingsPath);
            return DefaultParameters;
        }
        catch (IOException ex)
        {
            logger.LogError(ex, "Failed to read settings file '{Path}'", SettingsPath);
            return DefaultParameters;
        }
    }

    public void SaveParameters(SiteLayoutParameters parameters)
    {
        string? directory = Path.GetDirectoryName(SettingsPath);

        if (string.IsNullOrWhiteSpace(directory))
        {
            logger.LogWarning("Cannot determine directory for settings path '{Path}'", SettingsPath);
            return;
        }

        try
        {
            if (!Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
                logger.LogDebug("Created settings directory '{Directory}'", directory);
            }

            string json = JsonConvert.SerializeObject(parameters, Formatting.Indented);

            File.WriteAllText(SettingsPath, json);

            logger.LogDebug("Saved settings to '{Path}'", SettingsPath);
        }
        catch (IOException ex)
        {
            logger.LogError(ex, "Failed to save settings to '{Path}'", SettingsPath);
        }
    }
}

