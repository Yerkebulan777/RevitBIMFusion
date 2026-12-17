using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

public static class ImportCleanupHelper
{
    // The list of the Building Coder sample CmdRemoveImportedJpgs.
    private static readonly string[] ImageExtensions = [".jpg", ".jpeg", ".bmp"];

    // Instances go first: Revit may refuse to delete a type together with its instances. Imports inside loaded families are not touched.
    public static void DeleteImports(Document doc, ILogger logger)
    {
        Func<CADLinkType, bool> isImportedDwg = ImportedDwgFilter(doc);
        DeleteInstances(doc, isImportedDwg, logger);
        DeleteTypes(doc, isImportedDwg, logger);
        DeleteTypes<ImageType>(doc, IsImportedImage, logger);
    }

    // Only instances matter for export: a type Revit refuses to delete ("ElementId cannot be deleted") exports nothing without them.
    public static bool HasImportedDwgInstances(Document doc) => ImportedDwgInstanceIds(doc, ImportedDwgFilter(doc)).Any();

    private static IEnumerable<ElementId> ImportedDwgInstanceIds(Document doc, Func<CADLinkType, bool> isImportedDwg) =>
        new FilteredElementCollector(doc)
            .OfClass(typeof(ImportInstance))
            .Cast<ImportInstance>()
            .Where(instance => doc.GetElement(instance.GetTypeId()) is CADLinkType type && isImportedDwg(type))
            .Select(instance => instance.Id);

    private static void DeleteInstances(Document doc, Func<CADLinkType, bool> isImportedDwg, ILogger logger)
    {
        // Materialized: the loop deletes the elements the collector enumerates.
        foreach (ElementId id in ImportedDwgInstanceIds(doc, isImportedDwg).ToList())
        {
            if (TryDelete(doc, id, logger) is null)
            {
                logger.LogWarning("Instance {Id} not deleted", id);
            }
        }
    }

    // A transaction per element: a Revit error rolls back only this deletion. Returns the deleted element count, or null.
    private static int? TryDelete(Document doc, ElementId id, ILogger logger)
    {
        int count = 0;

        try
        {
            return TransactionHelper.CreateTransaction(doc, "DeleteImport", () => { count = doc.Delete(id).Count; }, logger, rollbackOnError: true)
                ? count
                : null;
        }
        catch (Autodesk.Revit.Exceptions.ArgumentException ex)
        {
            logger.LogWarning("Not deleted {Id}: {Reason}", id, ex.Message);
            return null;
        }
    }

    private static Func<CADLinkType, bool> ImportedDwgFilter(Document doc)
    {
        // A link through an external resource is not an external file reference; its instances still say it is a link.
        HashSet<ElementId> linkedTypeIds =
        [
            .. new FilteredElementCollector(doc)
                .OfClass(typeof(ImportInstance))
                .Cast<ImportInstance>()
                .Where(instance => instance.IsLinked)
                .Select(instance => instance.GetTypeId()),
        ];

        return cadType => !linkedTypeIds.Contains(cadType.Id) && IsImportedDwg(cadType);
    }

    private static void DeleteTypes<T>(Document doc, Func<T, bool> isGarbage, ILogger logger)
        where T : ElementType
    {
        List<ElementId> typeIds = new FilteredElementCollector(doc)
            .OfClass(typeof(T))
            .Cast<T>()
            .Where(isGarbage)
            .Select(type => type.Id)
            .ToList();

        int deletedTypes = 0;

        foreach (ElementId typeId in typeIds)
        {
            if (doc.GetElement(typeId) is not T type)
            {
                continue;
            }

            string name = type.Name;
            logger.LogInformation("Deleting {Class} {Id}: '{Name}'", typeof(T).Name, typeId, name);

            if (TryDelete(doc, typeId, logger) is int elementCount)
            {
                deletedTypes++;
                // The count includes the type itself and everything Revit removed with it.
                logger.LogInformation("Deleted '{Name}': {Count} elements", name, elementCount);
            }
        }

        logger.LogInformation("Deleted {Class}: {Deleted} of {Found}", typeof(T).Name, deletedTypes, typeIds.Count);
    }

    // The reference check covers a link type left without instances.
    private static bool IsImportedDwg(CADLinkType cadType) =>
        !cadType.IsExternalFileReference()
        && cadType.Name.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase);

    private static bool IsImportedImage(ImageType imageType) =>
#if !REVIT2019
        // Skips linked images and renderings saved in the project; Revit 2019 has no image source.
        imageType.Source == ImageTypeSource.Import &&
#endif
        Array.Exists(ImageExtensions, extension => imageType.Name.EndsWith(extension, StringComparison.OrdinalIgnoreCase));
}
