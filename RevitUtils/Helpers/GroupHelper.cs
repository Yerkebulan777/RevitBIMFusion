using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

public static class GroupHelper
{
    public static void CleanupUnusedGroupTypes(Document doc, ILogger? logger = null)
    {
        _ = TransactionHelper.CreateTransaction(doc, "DeleteUnusedGroupTypes", () =>
        {
            var unusedGroupTypes =
                new FilteredElementCollector(doc)
                .OfClass(typeof(GroupType)).OfType<GroupType>()
                .Where(gt => gt.IsValidObject).ToList();

            foreach (GroupType grt in unusedGroupTypes)
            {
                try
                {
                    // Deleting one group type can remove another (attached detail groups).
                    if (grt.IsValidObject && grt.Groups.IsEmpty && !IsAttachedDetailGroupType(grt))
                    {
                        logger?.LogInformation("Deleting group type {GroupTypeName}", grt.Name);
                        _ = doc.Delete(grt.Id);
                    }
                }
                catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
                {
                    logger?.LogWarning(ex, "Failed to delete group type {GroupTypeName}", grt.Name);
                }
            }

        }, logger, rollbackOnError: true);
    }

    // An unplaced attached detail group is prepared annotation of a model group, not garbage.
    public static bool IsAttachedDetailGroupType(Element? element) =>
        element is GroupType { Category: { } category } && category.Id.Equals(new ElementId(BuiltInCategory.OST_IOSAttachedDetailGroups));
}
