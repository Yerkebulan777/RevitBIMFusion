using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

public static class DimStyleToggle
{
    public static Result Flip(Document doc, View view, Func<Document, Category?> resolve, out string message)
    {
        bool committed = TransactionHelper.CreateTransaction(doc, "DIM visibility", () =>
        {
            DimLineStyles.EnsureAll(doc);
            if (resolve(doc) is Category category)
            {
                SetShown(view, category, !IsShown(view, category));
            }
        });
        message = committed ? string.Empty : "Не удалось переключить видимость слоя.";
        return committed ? Result.Succeeded : Result.Failed;
    }

    public static Category Dimensions(Document doc)
        => doc.Settings.Categories.get_Item(BuiltInCategory.OST_Dimensions);

    internal static void SetShown(View view, Category category, bool shown)
        => TrySet(VisibilityOwner(view, category.Id), category.Id, hide: !shown);

    public static Category? LineStyle(Document doc, string styleName)
    {
        Category lines = doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines);
        CategoryNameMap subCategories = lines.SubCategories;
        return subCategories.Contains(styleName) ? subCategories.get_Item(styleName) : null;
    }

    private static bool IsShown(View view, Category category)
    {
        View owner = VisibilityOwner(view, category.Id);
        return !CanToggle(owner, category.Id) || !owner.GetCategoryHidden(category.Id);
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
