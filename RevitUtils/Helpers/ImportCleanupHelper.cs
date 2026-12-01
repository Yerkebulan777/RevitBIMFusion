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
        DeleteTypes<CADLinkType>(doc, IsImportedDwg, logger);
        DeleteTypes<ImageType>(doc, IsImportedImage, logger);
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
                if (TransactionHelper.CreateTransaction(doc, "DeleteImport", () => { _ = doc.Delete(typeId); }, logger, rollbackOnError: true))
                {
                    deletedTypes++;
                }
            }
            catch (Autodesk.Revit.Exceptions.ArgumentException ex)
            {
                logger.LogWarning("Not deleted '{Name}': {Reason}", name, ex.Message);
            }
        }

        logger.LogInformation("Deleted {Class}: {Deleted} of {Found}", typeof(T).Name, deletedTypes, typeIds.Count);
    }

    // A linked CAD file is an external file reference; an imported one lives inside the model.
    private static bool IsImportedDwg(CADLinkType cadType) =>
        !cadType.IsExternalFileReference()
        && cadType.Name.EndsWith(".dwg", StringComparison.OrdinalIgnoreCase);

    private static bool IsImportedImage(ImageType imageType) =>
        Array.Exists(ImageExtensions, extension => imageType.Name.EndsWith(extension, StringComparison.OrdinalIgnoreCase));
}
