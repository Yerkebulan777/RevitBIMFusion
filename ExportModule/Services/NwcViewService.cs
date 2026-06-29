using Autodesk.Revit.DB;
using CommonUtils.Helpers;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;

namespace ExportModule.Services;

/// <summary>Управляет временным 3D-видом для NWC-экспорта.</summary>
public sealed class NwcViewService
{
    private readonly ILogger _logger;
    private const string ViewName = "3DNavisView";
    private const double SimilarityThreshold = 0.5;

    private static readonly BuiltInCategory[] _categoriesToHide =
    [
        BuiltInCategory.OST_MassForm,
        BuiltInCategory.OST_Lines
    ];

    public NwcViewService(ILogger logger)
    {
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    /// <summary>Находит существующий 3D-вид или создаёт новый и настраивает его для NWC.</summary>
    public (View3D? View, bool WasCreated) PrepareForExport(Document doc)
    {
        (View3D? view, bool wasCreated) = FindOrCreateView(doc);

        if (view is not null)
        {
            ConfigureView(doc, view);
        }

        return (view, wasCreated);
    }

    /// <summary>Удаляет временный вид, если он был создан и экспорт не удался.</summary>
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
            _logger.LogError(ex, "Failed to clean up temporary 3D view (leak)");
        }
    }

    private (View3D? view, bool wasCreated) FindOrCreateView(Document doc)
    {
        using FilteredElementCollector allViews = doc.CollectElements();
        View3D? existing = allViews.OfClass<View3D>().Cast<View3D>()
            .LastOrDefault(v => !v.IsTemplate && v.Name.SimilarityTo(ViewName) > SimilarityThreshold);

        if (existing != null)
        {
            _logger.LogDebug("Using existing 3D view '{ViewName}'", ViewName);
            return (existing, false);
        }

        try
        {
            View3D created = ViewHelper.Create3DView(doc, ViewName, _logger);
            _logger.LogDebug("Created new 3D view '{ViewName}'", ViewName);
            return (created, true);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex)
        {
            _logger.LogWarning(ex, "Failed to create 3D view '{ViewName}', falling back to first available", ViewName);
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
            _logger.LogDebug("Configured 3D view '{ViewName}'", view.Name);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex)
        {
            _ = transaction.RollBack();
            _logger.LogWarning(ex, "Failed to configure 3D view '{ViewName}'", view.Name);
        }
    }

    private void HideElementsWithPrefix(Document doc, View view, string prefix)
    {
        try
        {
            using FilteredElementCollector viewCollector = doc.CollectElements(view.Id);
            // Материализуем в List: view.HideElements требует IList<ElementId>,
            // а ленивый коллектор может пересечь границу транзакции.
            var elementsToHide = viewCollector
                .WhereElementIsNotElementType()
                .Where(e => e.Name is not null && e.Name.StartsWith(prefix, System.StringComparison.Ordinal))
                .Select(e => e.Id)
                .ToList();

            if (elementsToHide.Count == 0)
            {
                return;
            }

            // view.HideElements может бросить "cannot modify document in read-only mode"
            // или "element already hidden" — узкий catch даёт точную диагностику
            // без прерывания внешней транзакции ConfigureView.
            try
            {
                view.HideElements(elementsToHide);
                _logger.LogDebug("Hidden {Count} elements with name prefix '{Prefix}'", elementsToHide.Count, prefix);
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException ex)
            {
                _logger.LogWarning(ex, "HideElements rejected {Count} elements with name prefix '{Prefix}'; continuing", elementsToHide.Count, prefix);
            }
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex)
        {
            _logger.LogWarning(ex, "Failed to enumerate elements for name prefix '{Prefix}'", prefix);
        }
    }
}
