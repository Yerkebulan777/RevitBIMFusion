using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

public static class GroupHelper
{
    public static Dictionary<string, List<string>> UngroupAllAndSaveInfo(Document doc, ILogger? logger = null)
    {
        Dictionary<string, List<string>> groupInfos = [];

        _ = TransactionHelper.CreateTransaction(doc, "UngroupAllGroups", () =>
        {
            var groups = new FilteredElementCollector(doc).OfClass(typeof(Group)).OfType<Group>().ToList();

            foreach (Group group in groups.Where(el => el.IsValidObject))
            {
                List<string> memberUniqueIds = [];

                foreach (ElementId memberId in group.UngroupMembers())
                {
                    Element element = doc.GetElement(memberId);

                    if (element?.IsValidObject == true)
                    {
                        memberUniqueIds.Add(element.UniqueId);
                    }
                }

                groupInfos[group.GroupType.Name] = memberUniqueIds;
            }
        });

        CleanupUnusedGroupTypes(doc);

        return groupInfos;
    }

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

    public static void RestoreGroups(Document doc, Dictionary<string, List<string>> groupInfos, ILogger? logger = null)
    {
        if (groupInfos == null || groupInfos.Count == 0)
        {
            logger?.LogDebug("No groups to restore.");
            return;
        }

        _ = TransactionHelper.CreateTransaction(doc, "RestoreGroups", () =>
        {
            foreach (KeyValuePair<string, List<string>> kvp in groupInfos)
            {
                try
                {
                    List<ElementId> memberIds = [];

                    foreach (string uniqueId in kvp.Value)
                    {
                        if (doc.GetElement(uniqueId) is Element element)
                        {
                            memberIds.Add(element.Id);
                        }
                    }

                    Group newGroup = doc.Create.NewGroup(memberIds);
                    newGroup.GroupType.Name = kvp.Key;
                }
                catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
                {
                    logger?.LogError(ex, "Failed to restore group '{GroupName}'", kvp.Key);
                }
            }
        });
    }
}
