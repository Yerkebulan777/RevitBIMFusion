using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
#if REVIT2019 || REVIT2023
using System.Reflection;
#endif

namespace RevitUtils.Helpers;

public static class PurgeHelper
{
    // Deleting a family or type releases nested ones; the cap stops a headless run from looping forever.
    private const int MaxPasses = 10;

#if REVIT2019 || REVIT2023
    // Built-in PerformanceAdviser rule "Project contains unused families and types".
    private static readonly Guid UnusedElementsRuleGuid = new("e8c63650-70b7-435a-9010-ec97660c1bda");

    // Internal Document methods: before Revit 2024 there is no public API for unused materials and assets.
    private static readonly string[] UnusedAssetMethodNames = ["GetUnusedMaterials", "GetUnusedAppearances", "GetUnusedStructures", "GetUnusedThermals"];
#endif

    public static void DeleteUnusedElements(Document doc, ILogger logger)
    {
        int total = 0;
        int passes = 0;
        HashSet<ElementId> skippedIds = [];

        while (passes < MaxPasses)
        {
            // A skipped id would reject the next batch again.
            List<ElementId> unusedIds = CollectUnusedIds(doc)
                .Where(id => !skippedIds.Contains(id) && !GroupHelper.IsAttachedDetailGroupType(doc.GetElement(id)))
                .ToList();

            if (unusedIds.Count == 0)
            {
                break;
            }

            // The only record of what a pass destroys; elements removed along with these are not listed.
            foreach (ElementId id in unusedIds)
            {
                Element? element = doc.GetElement(id);
                logger.LogInformation("Purging {Id}: {Class} {Category} '{Name}'", id, element?.GetType().Name, element?.Category?.Name, element?.Name);
            }

            int deleted = TransactionHelper.CreateTransaction(doc, "PurgeUnused", () => Delete(doc, unusedIds, skippedIds, logger), logger, rollbackOnError: true);

            if (deleted == 0)
            {
                break;
            }

            total += deleted;
            passes++;
        }

        logger.LogInformation("Purged unused elements: {Count} in {Passes} of {MaxPasses} passes", total, passes, MaxPasses);
    }

    private static ICollection<ElementId> CollectUnusedIds(Document doc)
    {
#if REVIT2019 || REVIT2023
        PerformanceAdviser adviser = PerformanceAdviser.GetPerformanceAdviser();
        List<PerformanceAdviserRuleId> ruleIds = adviser.GetAllRuleIds().Where(id => id.Guid == UnusedElementsRuleGuid).ToList();

        // An empty rule list must not reach ExecuteRules.
        if (ruleIds.Count == 0)
        {
            throw new InvalidOperationException("PerformanceAdviser rule for unused elements not found");
        }

        IList<FailureMessage> messages = adviser.ExecuteRules(doc, ruleIds);

        HashSet<ElementId> unusedIds = [.. messages.SelectMany(message => message.GetFailingElements())];

        foreach (string methodName in UnusedAssetMethodNames)
        {
            MethodInfo method = typeof(Document).GetMethod(methodName, BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new MissingMethodException(nameof(Document), methodName);

            unusedIds.UnionWith((ICollection<ElementId>)method.Invoke(doc, null)!);
        }

        return unusedIds;
#else
        return doc.GetUnusedElements(new HashSet<ElementId>());
#endif
    }

    private static int Delete(Document doc, ICollection<ElementId> elementIds, HashSet<ElementId> skippedIds, ILogger logger)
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
            catch (Autodesk.Revit.Exceptions.ArgumentException ex)
            {
                _ = skippedIds.Add(elementId);
                logger.LogWarning("Not deleted {Id}: {Reason}", elementId, ex.Message);
            }
        }

        return deleted;
    }
}
