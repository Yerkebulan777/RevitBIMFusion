using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

public static class DimStyleToggle
{
    public static Result ApplySavedVisibility(Document doc, View view, out string message)
    {
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.Load(DimensionAlgorithmSettings.FilePath);
        bool committed = TransactionHelper.CreateTransaction(doc, "DIM visibility", () =>
        {
            ShowLayers(doc, view, settings.Shown);
            SetDimensionsAndRooms(doc, view, settings.Shown);
        });
        message = committed ? string.Empty : "Не удалось переключить видимость слоя.";
        return committed ? Result.Succeeded : Result.Failed;
    }

    internal static void ShowLayers(Document doc, View view, IReadOnlyDictionary<DimStep, bool> shown)
    {
        DimLineStyles.EnsureAll(doc);
        bool any = false;
        foreach (KeyValuePair<DimStep, bool> pair in shown)
        {
            if (pair.Key is DimStep.Dimensions or DimStep.Analysis)
            {
                continue;
            }

            // 03: слой снимка и категория «Помещения» — одна галочка.
            if (pair.Key == DimStep.Finish)
            {
                SetTree(view, Rooms(doc), pair.Value);
            }

            Category? category = LineStyle(doc, DimLineStyles.Of(pair.Key));
            if (category is null)
            {
                continue;
            }

            SetShown(view, category, pair.Value);
            any |= pair.Value;
        }

        if (any)
        {
            SetShown(view, Lines(doc), true);
        }
    }

    // Размеры и помещения (этап 03) из Shown — после прогона и при «Применить» только видимость.
    internal static void SetDimensionsAndRooms(Document doc, View view, IReadOnlyDictionary<DimStep, bool> shown)
    {
        SetShown(view, Dimensions(doc), shown[DimStep.Dimensions]);
        SetTree(view, Rooms(doc), shown[DimStep.Finish]);
    }

    public static Category Dimensions(Document doc)
        => doc.Settings.Categories.get_Item(BuiltInCategory.OST_Dimensions);

    internal static void SetShown(View view, Category category, bool shown)
        => TrySet(VisibilityOwner(view, category.Id), category.Id, hide: !shown);

    internal static void Hide(View view, Category category)
    {
        TrySet(view, category.Id, hide: true);
        if (view.Document.GetElement(view.ViewTemplateId) is View template)
        {
            TrySet(template, category.Id, hide: true);
        }
    }

    private static Category? LineStyle(Document doc, string styleName)
    {
        Category lines = Lines(doc);
        CategoryNameMap subCategories = lines.SubCategories;
        return subCategories.Contains(styleName) ? subCategories.get_Item(styleName) : null;
    }

    private static Category Lines(Document doc)
        => doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines);

    private static Category Rooms(Document doc)
        => doc.Settings.Categories.get_Item(BuiltInCategory.OST_Rooms);

    private static void SetTree(View view, Category category, bool shown)
    {
        SetShown(view, category, shown);
        // WHY: флаг родителя не записывается в подкатегории.
        foreach (Category sub in category.SubCategories)
        {
            SetShown(view, sub, shown);
        }
    }

    private static View VisibilityOwner(View view, ElementId categoryId)
    {
        if (CanToggle(view, categoryId))
        {
            return view;
        }

        if (view.Document.GetElement(view.ViewTemplateId) is View template && CanToggle(template, categoryId))
        {
            return template;
        }

        return view;
    }

    private static bool CanToggle(View view, ElementId categoryId)
    {
        if (!view.CanCategoryBeHidden(categoryId))
        {
            return false;
        }

        try
        {
            _ = view.GetCategoryHidden(categoryId);
            return true;
        }
        catch (Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            // WHY: шаблон вида владеет категорией — чтение скрытия на этом виде недоступно.
            return false;
        }
    }

    private static void TrySet(View view, ElementId id, bool hide)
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
            // WHY: шаблон вида владеет этой категорией — скрытие на самом виде недоступно.
        }
    }
}
