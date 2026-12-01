using Autodesk.Revit.DB;
using CommonUtils.Helpers;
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
            // A skipped id would fail the next pass again.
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

            int deleted = BatchSplitter.Apply(unusedIds, ids => TryDelete(doc, ids, logger), id =>
            {
                _ = skippedIds.Add(id);
                logger.LogWarning("Not deleted {Id}", id);
            });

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

    // Deletes in a transaction of its own; null means Revit refused and nothing changed.
    private static int? TryDelete(Document doc, IReadOnlyList<ElementId> elementIds, ILogger logger)
    {
        // An earlier batch may have removed some of them.
        List<ElementId> existingIds = elementIds.Where(id => doc.GetElement(id) is not null).ToList();

        if (existingIds.Count == 0)
        {
            return 0;
        }

        int? deleted = null;

        bool committed = TransactionHelper.CreateTransaction(doc, "PurgeUnused", () =>
        {
            try
            {
                deleted = doc.Delete(existingIds).Count;
            }
            catch (Autodesk.Revit.Exceptions.ArgumentException ex)
            {
                logger.LogWarning("Delete of {Count} elements rejected: {Reason}", existingIds.Count, ex.Message);
            }
        }, logger, rollbackOnError: true);

        return committed ? deleted : null;
    }
}
