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
            .LastOrDefault(v => !v.IsTemplate && NwcViewName.Matches(v.Name));

        if (existing != null)
        {
            _logger.LogDebug("Using existing 3D view '{ViewName}'", NwcViewName.Value);
            return (existing, false);
        }

        try
        {
            View3D created = ViewHelper.Create3DView(doc, NwcViewName.Value, _logger);
            _logger.LogDebug("Created new 3D view '{ViewName}'", NwcViewName.Value);
            return (created, true);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex)
        {
            _logger.LogWarning(ex, "Failed to create 3D view '{ViewName}'", NwcViewName.Value);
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
            // HideElements требует материализованный список внутри транзакции.
            var elementsToHide = viewCollector
                .WhereElementIsNotElementType()
                .Where(e => e.Name is not null && e.Name.StartsWith(prefix, System.StringComparison.Ordinal))
                .Select(e => e.Id)
                .ToList();

            if (elementsToHide.Count == 0)
            {
                return;
            }

            // Ошибка скрытия элемента не должна прерывать настройку вида.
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

internal static class NwcViewName
{
    internal const string Value = "3DNavisView";
    private const double SimilarityThreshold = 0.5;

    // ponytail: нечёткое совпадение намеренно — имя задаёт пользователь и может написать его с опечаткой.
    internal static bool Matches(string? name) =>
        !string.IsNullOrEmpty(name) && name!.SimilarityTo(Value) > SimilarityThreshold;
}
