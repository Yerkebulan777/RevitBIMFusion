using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

public static class DimStyleToggle
{
    // dimensionsVisible is the Settings checkbox of the Dimensions category; null leaves the category as it is.
    public static Result ApplySavedVisibility(Document doc, View view, bool? dimensionsVisible, out string message)
    {
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.Load(DimensionAlgorithmSettings.FilePath);
        bool committed = TransactionHelper.CreateTransaction(doc, "DIM visibility", () =>
        {
            ShowLayers(doc, view, settings);
            if (dimensionsVisible is bool shown)
            {
                SetShown(view, GetDimensionsCategory(doc), shown);
            }
        });
        message = committed ? string.Empty : "Не удалось переключить видимость слоя.";
        return committed ? Result.Succeeded : Result.Failed;
    }

    // Dimensions category state of the active view for the Settings checkbox; null without a document or view.
    internal static bool? IsDimensionsCategoryShown(Document? document, View? view)
        => document is null || view is null ? null : new DimensionCategoryVisibility(view, GetDimensionsCategory(document).Id).IsShown;

    internal static void ShowLayers(Document doc, View view, DimensionAlgorithmSettings settings)
    {
        DimLineStyles.EnsureAll(doc);
        bool any = false;
        foreach (KeyValuePair<DimStep, bool> pair in settings.Shown)
        {
            Category? category = FindLineStyleCategory(doc, DimLineStyles.GetLayerName(pair.Key));
            if (category is null)
            {
                continue;
            }

            SetShown(view, category, pair.Value);
            any |= pair.Value;
        }

        foreach ((DimStep step, string name) in DimLineStyles.RenumberedLayers)
        {
            if (settings.Shown.TryGetValue(step, out bool shown) && FindLineStyleCategory(doc, name) is { } category)
            {
                SetShown(view, category, shown);
                any |= shown;
            }
        }

        if (any)
        {
            SetShown(view, GetLinesCategory(doc), true);
        }
    }

    public static Category GetDimensionsCategory(Document doc)
        => doc.Settings.Categories.get_Item(BuiltInCategory.OST_Dimensions);

    internal static void SetShown(View view, Category category, bool shown)
    {
        TrySetCategoryVisibility(view, category.Id, hide: !shown);
        if (view.Document.GetElement(view.ViewTemplateId) is View template)
        {
            TrySetCategoryVisibility(template, category.Id, hide: !shown);
        }
    }

    private static Category? FindLineStyleCategory(Document doc, string styleName)
    {
        Category lines = GetLinesCategory(doc);
        CategoryNameMap subCategories = lines.SubCategories;
        return subCategories.Contains(styleName) ? subCategories.get_Item(styleName) : null;
    }

    private static Category GetLinesCategory(Document doc)
        => doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines);

    private static void TrySetCategoryVisibility(View view, ElementId id, bool hide)
    {
        if (!view.CanCategoryBeHidden(id))
        {
            return;
        }

        try
        {
            view.SetCategoryHidden(id, hide);
        }
        catch (Autodesk.Revit.Exceptions.InvalidOperationException)
        {
        }
    }
}
