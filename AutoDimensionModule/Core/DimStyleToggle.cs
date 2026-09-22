using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

public static class DimStyleToggle
{
    public static Result FlipLine(Document doc, View view, string styleName, out string message)
    {
        bool committed = TransactionHelper.CreateTransaction(doc, "DIM visibility", () =>
        {
            DimLineStyles.EnsureAll(doc);
            Category? category = FindLineStyle(doc, styleName);
            if (category is not null)
            {
                SetShown(view, category, !IsShown(view, category));
            }
        });
        message = committed ? string.Empty : "Не удалось переключить видимость линий.";
        return committed ? Result.Succeeded : Result.Failed;
    }

    public static Result FlipDimensions(Document doc, View view, out string message)
    {
        List<ElementId> ids = AutoDimChainMark.Collect(doc, view);
        if (ids.Count == 0)
        {
            message = "Нет размеров AUTODIM на виде.";
            return Result.Failed;
        }

        bool committed = TransactionHelper.CreateTransaction(doc, "DIM dimensions", () => FlipMarked(doc, view, ids));
        message = committed ? string.Empty : "Не удалось переключить видимость размеров.";
        return committed ? Result.Succeeded : Result.Failed;
    }

    internal static void SetShown(View view, Category category, bool shown)
        => TrySet(VisibilityOwner(view, category.Id), category.Id, hide: !shown);

    private static void FlipMarked(Document doc, View view, List<ElementId> ids)
    {
        var show = new List<ElementId>();
        var hide = new List<ElementId>();
        foreach (ElementId id in ids)
        {
            Element? element = doc.GetElement(id);
            if (element is null || !element.CanBeHidden(view))
            {
                continue;
            }

            if (element.IsHidden(view))
            {
                show.Add(id);
            }
            else
            {
                hide.Add(id);
            }
        }

        if (hide.Count > 0)
        {
            view.HideElements(hide);
            return;
        }

        if (show.Count > 0)
        {
            view.UnhideElements(show);
        }
    }

    private static Category? FindLineStyle(Document doc, string styleName)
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
