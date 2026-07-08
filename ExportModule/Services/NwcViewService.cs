using Autodesk.Revit.DB;
using CommonUtils.Helpers;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;

namespace ExportModule.Services;

/// <summary>3D-вид для NWC.</summary>
public sealed class NwcViewService(ILogger logger)
{
    private readonly ILogger _logger = logger ?? throw new ArgumentNullException(nameof(logger));

    private static readonly BuiltInCategory[] _categoriesToHide =
    [
        BuiltInCategory.OST_MassForm,
        BuiltInCategory.OST_Lines
    ];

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
            _logger.LogError(ex, "3D view cleanup failed");
        }
    }

    private (View3D? view, bool wasCreated) FindOrCreateView(Document doc)
    {
        using FilteredElementCollector allViews = doc.CollectElements();
        View3D? existing = allViews.OfClass<View3D>().Cast<View3D>()
            .LastOrDefault(v => !v.IsTemplate && NwcViewName.Matches(v.Name));

        if (existing != null)
        {
            _logger.LogDebug("3D view reused: {ViewName}", NwcViewName.Value);
            return (existing, false);
        }

        try
        {
            View3D created = ViewHelper.Create3DView(doc, NwcViewName.Value, _logger);
            _logger.LogDebug("3D view created: {ViewName}", NwcViewName.Value);
            return (created, true);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex)
        {
            _logger.LogWarning(ex, "3D view create failed: {ViewName}", NwcViewName.Value);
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

            foreach (BuiltInCategory category in _categoriesToHide)
            {
                ElementId categoryId = new(category);
                if (view.CanCategoryBeHidden(categoryId))
                {
                    view.SetCategoryHidden(categoryId, true);
                }
            }

            HideElementsWithPrefix(doc, view, "#");

            _ = transaction.Commit();
            _logger.LogDebug("3D view configured: {ViewName}", view.Name);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex)
        {
            _ = transaction.RollBack();
            _logger.LogWarning(ex, "3D view config failed: {ViewName}", view.Name);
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
                _logger.LogDebug("Hidden by prefix {Prefix}: {Count}", prefix, elementsToHide.Count);
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException ex)
            {
                _logger.LogWarning(ex, "HideElements failed: {Prefix}, {Count}", prefix, elementsToHide.Count);
            }
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex)
        {
            _logger.LogWarning(ex, "Prefix scan failed: {Prefix}", prefix);
        }
    }
}

internal static class NwcViewName
{
    internal const string Value = "3DNavisView";
    private const double SimilarityThreshold = 0.5;

    // Имя вида может быть с опечаткой.
    internal static bool Matches(string? name) => !string.IsNullOrEmpty(name) && name!.SimilarityTo(Value) > SimilarityThreshold;
}
