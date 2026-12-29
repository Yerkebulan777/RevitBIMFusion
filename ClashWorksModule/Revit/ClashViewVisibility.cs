using Autodesk.Revit.DB;
using ClashWorksModule.Core;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace ClashWorksModule.Revit;

internal readonly record struct ClashVisibilityResult(bool BlockedByView, string[] ClosedWorksets);

// What an isolated view keeps of one zoom: the local elements within the radius of the clash point, and the links.
internal readonly record struct ClashIsolationScope(Box3D? ClashPoint, double RadiusFeet, IReadOnlyList<ElementId> LinkIds, bool LinkDrawn);

internal static class ClashViewVisibility
{
    private static readonly ILogger _logger = LoggerFactory.CreateLogger(nameof(ClashViewVisibility));

    public static ClashVisibilityResult EnsureVisible(string clash, Document document, View3D view, IReadOnlyList<Element> localElements, IReadOnlyList<RevitLinkInstance> linkInstances, IReadOnlyList<Element> linkedElements)
    {
        bool blockedByView = false;
        int unhiddenCategories = 0;
        int unhiddenElements = 0;

        DisableTemporaryHideIsolate(view);

        if (view.AreModelCategoriesHidden)
        {
            try
            {
                view.AreModelCategoriesHidden = false;
            }
            catch (Autodesk.Revit.Exceptions.InvalidOperationException ex)
            {
                blockedByView = true;
                _logger.LogWarning(ex, "Model categories are hidden and locked on view {ViewName}", view.Name);
            }

            if (view.AreModelCategoriesHidden)
            {
                blockedByView = true;
            }
        }

        blockedByView |= UnhideCategories(view, localElements, linkInstances, linkedElements, ref unhiddenCategories);
        blockedByView |= UnhideElements(document, view, localElements, linkInstances, ref unhiddenElements);
        (string[] closedWorksets, bool worksetBlocked, int visibleWorksets) = EnsureWorksetsVisible(document, view, localElements, linkInstances);
        blockedByView |= worksetBlocked;

        if (unhiddenCategories > 0 || unhiddenElements > 0 || visibleWorksets > 0 || blockedByView || closedWorksets.Length > 0)
        {
            _logger.LogInformation(
                "Clash {Clash}: view {ViewName} visibility: unhiddenCategories={Categories}, unhiddenElements={Elements}, visibleWorksets={Worksets}, blockedByView={Blocked}, closedWorksets={ClosedCount}",
                clash, view.Name,unhiddenCategories, unhiddenElements, visibleWorksets, blockedByView, closedWorksets.Length);
        }

        return new ClashVisibilityResult(blockedByView, closedWorksets);
    }

    /// <summary>Temporarily isolates the clash on the review view. Call inside a transaction, after the elements are painted.</summary>
    /// <returns>True when the view was isolated.</returns>
    public static bool Isolate(View3D view, ClashIsolationScope scope)
    {
        Document document = view.Document;
        IList<ElementId> highlighted = ClashReviewView.GetHighlightedElements(view);
        // A fix may have deleted a painted element, and one stale id fails the whole isolation.
        ElementId[] paintedIds = highlighted.Where(id => id.ToElementOrDefault(document) is not null).ToArray();
        List<ElementId> clash = ChooseIsolated(paintedIds, scope.LinkIds, scope.LinkDrawn);
        try
        {
            // The search runs with the isolation call: its failure degrades to no isolation, not to a failed zoom.
            List<ElementId> around = scope.ClashPoint is { } point
                ? [.. ClashNeighbourSearch.ModelElementsNear(document, point, scope.RadiusFeet).Select(item => item.Element.Id).Except(clash)]
                : [];
            // With neither painted nor nearby local elements, isolating the link alone would not show the clash.
            if (paintedIds.Length == 0 && around.Count == 0)
            {
                return false;
            }
            view.IsolateElementsTemporary([.. around, .. clash]);
            return true;
        }
        catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.InvalidOperationException or Autodesk.Revit.Exceptions.ArgumentException)
        {
            _logger.LogWarning(ex, "Could not isolate the clash on view {ViewName}", view.Name);
            return false;
        }
    }

    public static void DisableTemporaryHideIsolate(View3D view)
    {
        if (!view.IsTemporaryHideIsolateActive())
        {
            return;
        }

        try
        {
            view.DisableTemporaryViewMode(TemporaryViewMode.TemporaryHideIsolate);
        }
        catch (Autodesk.Revit.Exceptions.InvalidOperationException ex)
        {
            _logger.LogDebug(ex, "Could not disable temporary hide/isolate on view {ViewName}", view.Name);
        }
    }

    // The clash itself. A linked element cannot be isolated alone, only its whole link.
    private static List<ElementId> ChooseIsolated(IReadOnlyList<ElementId> paintedIds, IReadOnlyList<ElementId> linkIds, bool linkDrawnByOverlay)
    {
        List<ElementId> visible = [.. paintedIds];
        // The overlay stands in for the linked element; without it the link has to stay, or that side of the clash is lost.
        if (!linkDrawnByOverlay)
        {
            visible.AddRange(linkIds);
        }
        return visible;
    }

    private static bool UnhideCategories(View3D view, IReadOnlyList<Element> localElements, IReadOnlyList<RevitLinkInstance> linkInstances, IReadOnlyList<Element> linkedElements, ref int unhiddenCount)
    {
        var categoryIds = new HashSet<ElementId>();
        if (linkInstances.Count > 0)
        {
            _ = categoryIds.Add(BuiltInCategory.OST_RvtLinks.ToElementId());
        }

        AddElementCategories(localElements, categoryIds, builtInOnly: false);
        AddElementCategories(linkedElements, categoryIds, builtInOnly: true);

        bool blocked = false;
        foreach (ElementId categoryId in categoryIds)
        {
            if (!view.GetCategoryHidden(categoryId))
            {
                continue;
            }

            if (!view.CanCategoryBeHidden(categoryId))
            {
                blocked = true;
                continue;
            }

            try
            {
                view.SetCategoryHidden(categoryId, false);
                if (view.GetCategoryHidden(categoryId))
                {
                    blocked = true;
                }
                else
                {
                    unhiddenCount++;
                }
            }
            catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.InvalidOperationException or Autodesk.Revit.Exceptions.ArgumentException)
            {
                blocked = true;
                _logger.LogWarning(ex, "Could not unhide category {CategoryId} on view {ViewName}", ElementIdHelper.GetRaw(categoryId), view.Name);
            }
        }

        return blocked;
    }

    private static void AddElementCategories(IReadOnlyList<Element> elements, HashSet<ElementId> categoryIds, bool builtInOnly)
    {
        foreach (Element element in elements)
        {
            if (element.Category is not { } category)
            {
                continue;
            }

            if (!builtInOnly || ElementIdHelper.GetRaw(category.Id) < 0)
            {
                _ = categoryIds.Add(category.Id);
            }
        }
    }

    private static bool UnhideElements(Document document, View3D view, IReadOnlyList<Element> localElements, IReadOnlyList<RevitLinkInstance> linkInstances, ref int unhiddenCount)
    {
        var candidates = new List<Element>();
        var seenIds = new HashSet<ElementId>();

        foreach (RevitLinkInstance instance in linkInstances)
        {
            if (seenIds.Add(instance.Id))
            {
                candidates.Add(instance);
            }

            if (instance.GetTypeId().ToElementOrDefault(document) is RevitLinkType linkType && seenIds.Add(linkType.Id))
            {
                candidates.Add(linkType);
            }
        }

        foreach (Element element in localElements)
        {
            if (seenIds.Add(element.Id))
            {
                candidates.Add(element);
            }
        }

        bool blocked = false;
        ElementId[] singleId = new ElementId[1];
        foreach (Element element in candidates)
        {
            if (!element.IsHidden(view))
            {
                continue;
            }

            singleId[0] = element.Id;
            try
            {
                view.UnhideElements(singleId);
                if (element.IsHidden(view))
                {
                    blocked = true;
                }
                else
                {
                    unhiddenCount++;
                }
            }
            catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.InvalidOperationException or Autodesk.Revit.Exceptions.ArgumentException)
            {
                blocked = true;
                _logger.LogWarning(ex, "Could not unhide element {ElementId} on view {ViewName}", ElementIdHelper.GetRaw(element.Id), view.Name);
            }
        }

        return blocked;
    }

    private static (string[] ClosedWorksets, bool Blocked, int VisibleCount) EnsureWorksetsVisible(Document document, View3D view, IReadOnlyList<Element> localElements, IReadOnlyList<RevitLinkInstance> linkInstances)
    {
        if (!document.IsWorkshared)
        {
            return ([], false, 0);
        }

        var worksetIds = new HashSet<WorksetId>();
        CollectWorksetIds(linkInstances, worksetIds);
        CollectWorksetIds(localElements, worksetIds);
        if (worksetIds.Count == 0)
        {
            return ([], false, 0);
        }

        bool blocked = false;
        int visibleCount = 0;
        var closedNames = new List<string>();
        var seenClosed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        using WorksetTable worksetTable = document.GetWorksetTable();

        foreach (WorksetId worksetId in worksetIds)
        {
            using Workset? workset = worksetTable.GetWorkset(worksetId);
            if (workset is not { Kind: WorksetKind.UserWorkset })
            {
                continue;
            }

            if (!workset.IsOpen && seenClosed.Add(workset.Name))
            {
                closedNames.Add(workset.Name);
            }

            WorksetVisibility visibility = view.GetWorksetVisibility(worksetId);
            bool hiddenOnView = visibility == WorksetVisibility.Hidden
                || (visibility == WorksetVisibility.UseGlobalSetting && !workset.IsVisibleByDefault);
            if (!hiddenOnView)
            {
                continue;
            }

            try
            {
                view.SetWorksetVisibility(worksetId, WorksetVisibility.Visible);
                if (view.GetWorksetVisibility(worksetId) != WorksetVisibility.Visible)
                {
                    blocked = true;
                }
                else
                {
                    visibleCount++;
                }
            }
            catch (Exception ex) when (ex is Autodesk.Revit.Exceptions.InvalidOperationException or Autodesk.Revit.Exceptions.ArgumentException)
            {
                blocked = true;
                _logger.LogWarning(ex, "Could not show workset {Workset} on view {ViewName}", workset.Name, view.Name);
            }
        }

        return ([.. closedNames], blocked, visibleCount);
    }

    private static void CollectWorksetIds(IEnumerable<Element> elements, HashSet<WorksetId> worksetIds)
    {
        foreach (Element element in elements)
        {
            WorksetId worksetId = element.WorksetId;
            if (worksetId != WorksetId.InvalidWorksetId)
            {
                _ = worksetIds.Add(worksetId);
            }
        }
    }
}
