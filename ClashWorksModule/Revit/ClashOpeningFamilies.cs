using System.IO;
using System.Xml.Linq;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;
using ClashWorksModule.Core;
using CommonUtils.FileSystem;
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
    // The types read from each bundled family file (empty array = the read failed), kept per file stamp for the session.
    private static readonly Dictionary<string, (string Stamp, string[] Names)> _typeNames = new(StringComparer.OrdinalIgnoreCase);

    public static bool IsBundled(string familyName) => File.Exists(BundledPath(familyName));

    /// <summary>
    /// Loads the bundled file over a same-name family unless this exact file is already in the model.
    /// Call inside the caller's transaction, so a failed placement rolls the replacement back too.
    /// </summary>
    /// <returns>The family in the model after the load, or null when neither the model nor the plugin has it.</returns>
    public static Family? EnsureLoaded(Document document, string familyName)
    {
        string path = BundledPath(familyName);
        Family? current = FamilyHelper.FindFamily(document, familyName);
        if (!File.Exists(path))
        {
            return current;
        }

        var file = new FileInfo(path);
        string stamp = $"{file.Length}:{file.LastWriteTimeUtc.Ticks}";
        using Schema schema = Schema.Lookup(_schemaId) ?? CreateSchema();
        if (current is not null && ReadStamp(current, schema) == stamp)
        {
            _logger.LogInformation("Bundled family {Family} is already in {Model} from {Path}", familyName, document.Title, path);
            return current;
        }

        bool fileLoaded = document.LoadFamily(path, new FamilyLoadOptions(), out Family? loaded);
        Family family = loaded ?? FamilyHelper.FindFamily(document, familyName)
            ?? throw new ClashOpeningException($"Revit не загрузил семейство «{familyName}» из папки плагина.");
        using var entity = new Entity(schema);
        entity.Set(StampField, stamp);
        family.SetEntity(entity);
        _logger.LogInformation("Loaded bundled family {Family} into {Model} from {Path}: symbols={Symbols}, fileLoaded={FileLoaded}",
            familyName, document.Title, path, FamilyHelper.GetSymbols(family).Count(), fileLoaded);
        return family;
    }

    /// <summary>
    /// The types of a bundled family file, read from its PartAtom: the family itself stays out of the model until execution.
    /// Read once per file version: a failed read is remembered by the file stamp, and a replaced or fixed file is read again.
    /// Call outside a transaction: Revit opens the file to extract the PartAtom.
    /// </summary>
    public static string[] ReadTypeNames(Document document, string familyName)
    {
        string path = BundledPath(familyName);
        // No file gives no types.
        if (!File.Exists(path))
        {
            return [];
        }

        var file = new FileInfo(path);
        string stamp = $"{file.Length}:{file.LastWriteTimeUtc.Ticks}";
        if (_typeNames.TryGetValue(path, out (string Stamp, string[] Names) cached) && cached.Stamp == stamp)
        {
            return cached.Names;
        }

        string xmlPath = Path.Combine(Path.GetTempPath(), $"RevitBIMFusion-{Guid.NewGuid():N}.partatom.xml");
        string[] names;
        try
        {
            document.Application.ExtractPartAtomFromFamilyFile(path, xmlPath);
            names = ClashOpeningPartAtom.ReadTypeNames(XDocument.Load(xmlPath));
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            // The family still loads on execution; the panel just cannot offer its types before that.
            _logger.LogWarning(ex, "Could not read the types of the bundled family {Family}", familyName);
            names = [];
        }
        finally
        {
            FileCleaner.DeleteExistsFile(xmlPath, _logger, LogLevel.Debug);
        }

        if (names.Length == 0)
        {
            _logger.LogWarning("Bundled family {Family}: no types read from {Path}", familyName, path);
        }
        else
        {
            // Once per file version: the file the panel's types come from.
            _logger.LogInformation("Bundled family {Family}: types read from {Path}: {Types}", familyName, path, string.Join(", ", names));
        }

        _typeNames[path] = (stamp, names);
        return names;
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
