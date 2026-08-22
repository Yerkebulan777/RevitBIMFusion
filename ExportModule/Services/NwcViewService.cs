using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;

namespace DrawingExpor
if (Test-Path (Join-Path $root $old)) { Rename-Item (Join-Path $root $old) (Join-Path $root $new) }
tModule.Services;

/// <summary>3D-вид для NWC.</summary>
public sealed class NwcViewService(ILogger Logger)
{

    private static readonly BuiltInCategory[] CategoriesToHide =
    [
        BuiltInCategory.OST_MassForm,
        BuiltInCategory.OST_Lines
    ];

    private const string ViewName = "3DNavisView";

    private static bool MatchesViewName(string? name) => string.Equals(name, ViewName, StringComparison.Ordinal);

    /// <summary>Готовит 3D-вид.</summary>
    public (View3D? View, bool WasCreated) PrepareForExport(Document doc)
    {
        (View3D? view, bool wasCreated) = FindOrCreateView(doc);

        if (view is not null)
        {
            ConfigureView(doc, view);
        }

        return (view, wasCreated);
    }

    /// <summary>Удаляет временный вид.</summary>
    public void CleanupFailedExport(Document doc, View3D view, bool wasCreated)
    {
        if (!wasCreated || !view.IsValidObject)
        {
            return;
        }

        try
        {
            using Transaction tx = new(doc, "Clean up NWC export view");
            _ = tx.Start();
            _ = doc.Delete(view.Id);
            _ = tx.Commit();
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex)
        {
            Logger.LogError(ex, "3D view cleanup failed");
        }
    }

    private (View3D? view, bool wasCreated) FindOrCreateView(Document doc)
    {
        using FilteredElementCollector allViews = doc.CollectElements();
        View3D? existing = allViews.OfClass<View3D>().Cast<View3D>()
            .LastOrDefault(v => !v.IsTemplate && MatchesViewName(v.Name));

        if (existing != null)
        {
            Logger.LogDebug("3D view reused: {ViewId}", existing.Id);
            return (existing, false);
        }

        try
        {
            View3D created = ViewHelper.Create3DView(doc, ViewName, Logger);
            Logger.LogDebug("3D view created: {ViewId}", created.Id);
            return (created, true);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex)
        {
            Logger.LogWarning(ex, "3D view create failed");
            return (null, false);
        }
    }

    private void ConfigureView(Document doc, View3D view)
    {
        using Transaction transaction = new(doc, "Configure 3D view for NWC export");
        _ = transaction.Start();

        try
        {
            view.DetailLevel = ViewDetailLevel.Fine;
            view.DisplayStyle = DisplayStyle.ShadingWithEdges;

            foreach (BuiltInCategory category in CategoriesToHide)
            {
                ElementId categoryId = new(category);
                if (view.CanCategoryBeHidden(categoryId))
                {
                    view.SetCategoryHidden(categoryId, true);
                }
            }

            HideElementsWithPrefix(doc, view, "#");

            _ = transaction.Commit();
            Logger.LogDebug("3D view configured: {ViewId}", view.Id);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex)
        {
            _ = transaction.RollBack();
            Logger.LogWarning(ex, "3D view config failed: {ViewId}", view.Id);
        }
    }

    private void HideElementsWithPrefix(Document doc, View view, string prefix)
    {
        try
        {
            using FilteredElementCollector viewCollector = doc.CollectElements(view.Id);
            // HideElements требует List.
            var elementsToHide = viewCollector
                .WhereElementIsNotElementType()
                .Where(e => e.Name is not null && e.Name.StartsWith(prefix, System.StringComparison.Ordinal))
                .Select(e => e.Id)
                .ToList();

            if (elementsToHide.Count == 0)
            {
                return;
            }

            // Настройка вида важнее скрытия.
            try
            {
                view.HideElements(elementsToHide);
                Logger.LogDebug("Hidden by prefix {Prefix}: {Count}", prefix, elementsToHide.Count);
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException ex)
            {
                Logger.LogWarning(ex, "HideElements failed: {Prefix}, {Count}", prefix, elementsToHide.Count);
            }
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex)
        {
            Logger.LogWarning(ex, "Prefix scan failed: {Prefix}", prefix);
        }
    }
}
