using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

public static class PurgeHelper
{
    // Deleting a family or type releases nested ones; the cap stops a headless run from looping forever.
    private const int MaxPasses = 10;

#if REVIT2019 || REVIT2023
    // Built-in PerformanceAdviser rule "Project contains unused families and types".
    private static readonly Guid UnusedElementsRuleGuid = new("e8c63650-70b7-435a-9010-ec97660c1bda");
#endif

    public static void DeleteUnusedElements(Document doc, ILogger logger)
    {
        int total = 0;

        for (int pass = 0; pass < MaxPasses; pass++)
        {
            ICollection<ElementId> unusedIds = CollectUnusedIds(doc);

            if (unusedIds.Count == 0)
            {
                break;
            }

            int deleted = TransactionHelper.CreateTransaction(doc, "PurgeUnused", () => Delete(doc, unusedIds, logger), logger);

            if (deleted == 0)
            {
                break;
            }

            total += deleted;
        }

        logger.LogInformation("Purged unused elements: {Count}", total);
    }

    private static ICollection<ElementId> CollectUnusedIds(Document doc)
    {
#if REVIT2019 || REVIT2023
        // shortcut: the rule covers families and types, not materials or assets; Revit 2024+ API covers them.
        PerformanceAdviser adviser = PerformanceAdviser.GetPerformanceAdviser();
        List<PerformanceAdviserRuleId> ruleIds = adviser.GetAllRuleIds().Where(id => id.Guid == UnusedElementsRuleGuid).ToList();

        // An empty rule list must not reach ExecuteRules.
        if (ruleIds.Count == 0)
        {
            throw new InvalidOperationException("PerformanceAdviser rule for unused elements not found");
        }

        IList<FailureMessage> messages = adviser.ExecuteRules(doc, ruleIds);

        return messages.SelectMany(message => message.GetFailingElements()).ToList();
#else
        return doc.GetUnusedElements(new HashSet<ElementId>());
#endif
    }

    private static int Delete(Document doc, ICollection<ElementId> elementIds, ILogger logger)
    {
        try
        {
            return doc.Delete(elementIds).Count;
        }
        catch (Autodesk.Revit.Exceptions.ArgumentException ex)
        {
            // One undeletable id rejects the whole batch.
            logger.LogWarning(ex, "Batch delete rejected -> deleting {Count} elements one by one", elementIds.Count);
        }

        int deleted = 0;
        List<ElementId> skippedIds = [];

        foreach (ElementId elementId in elementIds)
        {
            // Already removed together with an earlier element.
            if (doc.GetElement(elementId) is null)
            {
                continue;
            }

            try
            {
                deleted += doc.Delete(elementId).Count;
            }
            catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.ArgumentException or Autodesk.Revit.Exceptions.InvalidOperationException)
            {
                skippedIds.Add(elementId);
            }
        }

        if (skippedIds.Count > 0)
        {
            logger.LogWarning("Not deleted: {Ids}", string.Join(", ", skippedIds));
        }

        return deleted;
    }
}
