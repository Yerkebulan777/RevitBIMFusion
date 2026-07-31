using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using RevitUtils.Helpers;

namespace ExportModule.Services;

/// <summary>3D-вид для NWC.</summary>
public sealed class NwcViewService(ILogger Logger)
{

    private static readonly BuiltInCategory[] CategoriesToHide =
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
            Logger.LogError(ex, "3D view cleanup failed");
        }
    }

    private (View3D? view, bool wasCreated) FindOrCreateView(Document doc)
    {
        using FilteredElementCollector allViews = doc.CollectElements();
        View3D? existing = allViews.OfClass<View3D>().Cast<View3D>()
            .LastOrDefault(v => !v.IsTemplate && NwcViewName.Matches(v.Name));

        if (existing != null)
        {
            Logger.LogDebug("3D view reused: {ViewName}", NwcViewName.Value);
            return (existing, false);
        }

        try
        {
            View3D created = ViewHelper.Create3DView(doc, NwcViewName.Value, Logger);
            Logger.LogDebug("3D view created: {ViewName}", NwcViewName.Value);
            return (created, true);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex)
        {
            Logger.LogWarning(ex, "3D view create failed: {ViewName}", NwcViewName.Value);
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
            Logger.LogDebug("3D view configured: {ViewName}", view.Name);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex)
        {
            _ = transaction.RollBack();
            Logger.LogWarning(ex, "3D view config failed: {ViewName}", view.Name);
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

internal static class NwcViewName
{
    internal const string Value = "3DNavisView";
    private const double SimilarityThreshold = 0.5;

    internal static bool Matches(string? name)
    {
        if (string.IsNullOrEmpty(name))
        {
            return false;
        }

        return SimilarityTo(name!, Value) > SimilarityThreshold;
    }

    private static double SimilarityTo(string a, string b)
    {
        a = a.ToUpperInvariant();
        b = b.ToUpperInvariant();
        int maxLen = Math.Max(a.Length, b.Length);
        return 1.0 - ((double)LevenshteinDistance(a, b) / maxLen);
    }

    private static int LevenshteinDistance(string s, string t)
    {
        if (s.Length > t.Length)
        {
            (s, t) = (t, s);
        }

        int n = s.Length;
        int m = t.Length;
        int[] prev = new int[n + 1];
        int[] curr = new int[n + 1];

        for (int idx = 0; idx <= n; idx++)
        {
            prev[idx] = idx;
        }

        for (int jux = 1; jux <= m; jux++)
        {
            curr[0] = jux;
            char tj = t[jux - 1];

            for (int i = 1; i <= n; i++)
            {
                int cost = s[i - 1] == tj ? 0 : 1;
                curr[i] = Math.Min(Math.Min(curr[i - 1] + 1, prev[i] + 1), prev[i - 1] + cost);
            }

            (prev, curr) = (curr, prev);
        }

        return prev[n];
    }
}
