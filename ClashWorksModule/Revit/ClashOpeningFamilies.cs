using System.IO;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace ClashWorksModule.Revit;

/// <summary>Families shipped next to the plugin assembly in <c>Families\</c>.</summary>
internal static class ClashOpeningFamilies
{
    private const string StampField = "Stamp";
    private static readonly Guid _schemaId = new("b7d0c3a2-5e41-4f6b-9c2d-8a1e3f7b6d54");
    private static readonly ILogger _logger = LoggerFactory.CreateLogger(nameof(ClashOpeningFamilies));

    public static bool IsBundled(string familyName) => File.Exists(BundledPath(familyName));

    public static Family? FindFamily(Document document, string name)
    {
        using var collector = new FilteredElementCollector(document);
        return collector.OfClass(typeof(Family)).Cast<Family>().FirstOrDefault(family => family.Name == name);
    }

    /// <summary>
    /// Loads the bundled file over a same-name family unless this exact file is already in the model.
    /// Call inside the caller's transaction, so a failed placement rolls the replacement back too.
    /// </summary>
    /// <returns>The family in the model after the load, or null when neither the model nor the plugin has it.</returns>
    public static Family? EnsureLoaded(Document document, string familyName)
    {
        string path = BundledPath(familyName);
        Family? current = FindFamily(document, familyName);
        if (!File.Exists(path))
        {
            return current;
        }

        var file = new FileInfo(path);
        string stamp = $"{file.Length}:{file.LastWriteTimeUtc.Ticks}";
        using Schema schema = Schema.Lookup(_schemaId) ?? CreateSchema();
        if (current is not null && ReadStamp(current, schema) == stamp)
        {
            return current;
        }

        _ = document.LoadFamily(path, new FamilyLoadOptions(), out Family? loaded);
        Family family = loaded ?? FindFamily(document, familyName)
            ?? throw new ClashOpeningException($"Revit не загрузил семейство «{familyName}» из папки плагина.");
        using var entity = new Entity(schema);
        entity.Set(StampField, stamp);
        family.SetEntity(entity);
        _logger.LogInformation("Loaded bundled family {Family} into {Model}", familyName, document.Title);
        return family;
    }

    private static string ReadStamp(Family family, Schema schema)
    {
        using Entity entity = family.GetEntity(schema);
        return entity.IsValid() ? entity.Get<string>(StampField) : "";
    }

    private static Schema CreateSchema()
    {
        using SchemaBuilder builder = ClashStorage.CreatePublicSchemaBuilder(_schemaId, "RevitBIMFusionBundledFamily");
        using FieldBuilder stamp = builder.AddSimpleField(StampField, typeof(string));
        return builder.Finish();
    }

    private static string BundledPath(string familyName) =>
        Path.Combine(Path.GetDirectoryName(typeof(ClashOpeningFamilies).Assembly.Location)!, "Families", familyName + ".rfa");
}
