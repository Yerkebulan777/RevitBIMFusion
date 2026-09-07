using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

public static class GroupHelper
{
    /// <summary>Разгруппировывает все группы и возвращает информацию для восстановления.</summary>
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

    /// <summary>Удаляет неиспользуемые типы групп.</summary>
    private static void CleanupUnusedGroupTypes(Document doc, ILogger? logger = null)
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
                    if (grt.Groups.IsEmpty)
                    {
                        _ = doc.Delete(grt.Id);
                    }
                }
                catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
                {
                    logger?.LogWarning(ex, "Failed to delete group type {GroupTypeName}", grt.Name);
                }
            }

        });
    }

    /// <summary>Восстанавливает группы по сохранённой информации.</summary>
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
