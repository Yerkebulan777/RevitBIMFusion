using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

public static class DimStyleToggle
{
    public static Result Flip(Document doc, View view, Func<Document, Category?> resolve, out string message)
        => InTransaction(doc, "DIM visibility", () =>
        {
            DimLineStyles.EnsureAll(doc);
            if (resolve(doc) is Category category)
            {
                bool shown = !IsShown(view, category);
                Apply(view, category, shown);
                // WHY: подкатегория не видна, пока скрыта категория «Линии» или стиль в шаблоне вида.
                if (shown)
                {
                    Apply(view, Lines(doc), true);
                }
            }
        }, out message);

    public static Result FlipDimensions(Document doc, View view, out string message)
        => InTransaction(doc, "DIM visibility", () =>
        {
            DimLineStyles.EnsureAll(doc);
            Category dimensions = Dimensions(doc);
            Category text = Lines(doc).SubCategories.get_Item(DimLineStyles.Text);
            // WHY: после прогона размеры уже видны, а контур скрыт. Первое нажатие показывает оба.
            bool shown = !(IsShown(view, dimensions) && IsShown(view, text));
            Apply(view, dimensions, shown);
            Apply(view, text, shown);

            if (shown)
            {
                Apply(view, Lines(doc), true);
            }
        }, out message);

    public static Result FlipRooms(Document doc, View view, out string message)
        => InTransaction(doc, "DIM rooms", () => FlipTree(view, Rooms(doc)), out message);

    public static Result ApplySavedVisibility(Document doc, View view, out string message)
    {
        DimensionAlgorithmSettings settings = DimensionAlgorithmSettings.Load(DimensionAlgorithmSettings.FilePath);
        return InTransaction(doc, "DIM visibility", () =>
        {
            ShowLayers(doc, view, settings.Shown);
            SetDimensionsAndRooms(doc, view, settings.DimensionsShown, settings.RoomsShown);
        }, out message);
    }

    internal static void ShowLayers(Document doc, View view, IReadOnlyDictionary<DimStep, bool> shown)
    {
        DimLineStyles.EnsureAll(doc);
        bool any = false;
        foreach (KeyValuePair<DimStep, bool> pair in shown)
        {
            if (pair.Key == DimStep.Dimensions)
            {
                continue;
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

    internal static void SetDimensionsAndRooms(Document doc, View view, bool dimensionsShown, bool roomsShown)
    {
        SetShown(view, Dimensions(doc), dimensionsShown);
        SetTree(view, Rooms(doc), roomsShown);
    }

    private static Result InTransaction(Document doc, string name, Action body, out string message)
    {
        bool committed = TransactionHelper.CreateTransaction(doc, name, body);
        message = committed ? string.Empty : "Не удалось переключить видимость слоя.";
        return committed ? Result.Succeeded : Result.Failed;
    }

    public static Category Dimensions(Document doc)
        => doc.Settings.Categories.get_Item(BuiltInCategory.OST_Dimensions);

    internal static void SetShown(View view, Category category, bool shown)
        => TrySet(VisibilityOwner(view, category.Id), category.Id, hide: !shown);

    internal static void Hide(View view, Category category) => Apply(view, category, false);

    public static Category? LineStyle(Document doc, string styleName)
    {
        Category lines = Lines(doc);
        CategoryNameMap subCategories = lines.SubCategories;
        return subCategories.Contains(styleName) ? subCategories.get_Item(styleName) : null;
    }

    private static Category Lines(Document doc)
        => doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines);

    private static Category Rooms(Document doc)
        => doc.Settings.Categories.get_Item(BuiltInCategory.OST_Rooms);

    private static void FlipTree(View view, Category category) => SetTree(view, category, !IsShown(view, category));

    private static void SetTree(View view, Category category, bool shown)
    {
        SetShown(view, category, shown);
        // WHY: флаг родителя не записывается в подкатегории.
        foreach (Category sub in category.SubCategories)
        {
            SetShown(view, sub, shown);
        }
    }

    private static bool IsShown(View view, Category category)
    {
        if (IsHidden(view, category.Id))
        {
            return false;
        }

        return view.Document.GetElement(view.ViewTemplateId) is not View template
            || !IsHidden(template, category.Id);
    }

    private static bool IsHidden(View view, ElementId categoryId)
        => CanToggle(view, categoryId) && view.GetCategoryHidden(categoryId);

    private static void Apply(View view, Category category, bool shown)
    {
        TrySet(view, category.Id, hide: !shown);
        if (view.Document.GetElement(view.ViewTemplateId) is View template)
        {
            TrySet(template, category.Id, hide: !shown);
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
