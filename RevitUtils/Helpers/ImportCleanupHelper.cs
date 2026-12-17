using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

public static class ImportCleanupHelper
{
    // The list of the Building Coder sample CmdRemoveImportedJpgs.
    private static readonly string[] ImageExtensions = [".jpg", ".jpeg", ".bmp"];

    // Deleting a type removes all its instances; imports inside loaded families are not touched.
    public static void DeleteImports(Document doc, ILogger logger)
    {
        Func<CADLinkType, bool> isImportedDwg = ImportedDwgFilter(doc);
        DeleteTypes(doc, isImportedDwg, logger);
        DeleteTypes<ImageType>(doc, IsImportedImage, logger);
    }

    public static bool HasImportedDwg(Document doc)
    {
        Func<CADLinkType, bool> isImportedDwg = ImportedDwgFilter(doc);
        using FilteredElementCollector collector = doc.CollectElements().OfClass<CADLinkType>();
        return collector.Cast<CADLinkType>().Any(isImportedDwg);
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

            try
            {
                // A transaction per type: a Revit error rolls back only this deletion.
                int elementCount = 0;

                if (TransactionHelper.CreateTransaction(doc, "DeleteImport", () => { elementCount = doc.Delete(typeId).Count; }, logger, rollbackOnError: true))
                {
                    deletedTypes++;
                    // The count includes the type itself and everything Revit removed with it.
                    logger.LogInformation("Deleted '{Name}': {Count} elements", name, elementCount);
                }
            }
            catch (Autodesk.Revit.Exceptions.ArgumentException ex)
            {
                logger.LogWarning("Not deleted '{Name}': {Reason}", name, ex.Message);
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
