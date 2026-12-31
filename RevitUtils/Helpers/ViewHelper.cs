using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Microsoft.Extensions.Logging;
using View = Autodesk.Revit.DB.View;

namespace RevitUtils.Helpers;

public static class ViewHelper
{
    /// <summary>Returns the view's phase ID, or null when the view has no phase.</summary>
    public static ElementId? GetPhaseId(View? view) =>
        view?.get_Parameter(BuiltInParameter.VIEW_PHASE)?.AsElementId() is { } phaseId && phaseId != ElementId.InvalidElementId
            ? phaseId
            : null;

    /// <summary>The model's 3D views, or only its 3D view templates when <paramref name="templates"/> is set.</summary>
    public static IReadOnlyList<View3D> Get3DViews(Document document, bool templates = false)
    {
        using FilteredElementCollector views = document.CollectElements().OfClass<View3D>();
        return views.Cast<View3D>().Where(view => view.IsTemplate == templates).ToArray();
    }

    public static View3D? Find3DView(Document document, string viewName) =>
        Get3DViews(document).LastOrDefault(view => string.Equals(view.Name, viewName, StringComparison.Ordinal));

    public static void ZoomToFit(UIDocument uiDocument, ElementId viewId)
    {
        using var windows = new OpenViewWindows(uiDocument);
        windows.Find(viewId)?.ZoomToFit();
    }

    /// <summary>
    /// Fits a box into the open orthographic view. Unlike UIView.ZoomToFit it does not depend on
    /// the view's cached extents, which lag behind a section box changed in the same call.
    /// </summary>
    /// <returns><see langword="false"/> when the view has no open window and nothing was zoomed.</returns>
    public static bool ZoomToBox(UIDocument uiDocument, View view, BoundingBoxXYZ box)
    {
        using var windows = new OpenViewWindows(uiDocument);
        if (windows.Find(view.Id) is not { } window)
        {
            return false;
        }

        using Transform transform = box.Transform;
        XYZ min = box.Min;
        XYZ max = box.Max;
        XYZ center = transform.OfPoint((min + max) / 2);
        double minRight = double.MaxValue;
        double maxRight = double.MinValue;
        double minUp = double.MaxValue;
        double maxUp = double.MinValue;
        for (int corner = 0; corner < 8; corner++)
        {
            XYZ offset = transform.OfPoint(new XYZ(
                (corner & 1) == 0 ? min.X : max.X,
                (corner & 2) == 0 ? min.Y : max.Y,
                (corner & 4) == 0 ? min.Z : max.Z)) - center;
            double right = offset.DotProduct(view.RightDirection);
            double up = offset.DotProduct(view.UpDirection);
            minRight = Math.Min(minRight, right);
            maxRight = Math.Max(maxRight, right);
            minUp = Math.Min(minUp, up);
            maxUp = Math.Max(maxUp, up);
        }

        window.ZoomAndCenterRectangle(
            center + view.RightDirection * minRight + view.UpDirection * minUp,
            center + view.RightDirection * maxRight + view.UpDirection * maxUp);
        return true;
    }

    /// <summary>Creates and names an isometric view in the caller's active transaction.</summary>
    public static View3D CreateIsometric3DView(Document document, string viewName)
    {
        using FilteredElementCollector viewTypes = document.CollectElements().OfClass<ViewFamilyType>();
        ViewFamilyType type = viewTypes.Cast<ViewFamilyType>().First(candidate => candidate.ViewFamily == ViewFamily.ThreeDimensional);
        View3D view = View3D.CreateIsometric(document, type.Id);
        view.Name = viewName;
        return view;
    }

    /// <summary>The user's Navisworks view that the 3D exports use and the ClashWorks review view is copied from.</summary>
    public static View3D? FindNavisworksView(Document document) =>
        NavisworksViewSelector.Select(Get3DViews(document).Where(view => !view.IsPerspective), view => view.Name);

    /// <summary>The 3D view template with Navisworks in its name that the 3D exports assign to the Navisworks view.</summary>
    public static View3D? FindNavisworksViewTemplate(Document document) =>
        NavisworksViewSelector.Select(Get3DViews(document, templates: true), view => view.Name);

    /// <summary>
    /// Returns the ClashWorks review view, building it in the caller's active transaction:
    /// a copy of a Navisworks view without its view template and with every hidden 3D element shown, else a new isometric view.
    /// </summary>
    /// <returns>Origin says how the view was built; <see langword="null"/> when it already existed.</returns>
    public static (View3D View, string? Origin) GetOrCreateNavisworksView(Document document)
    {
        const string name = NavisworksViewSelector.ServiceViewName;
        if (Find3DView(document, name) is { } existing)
        {
            return (existing, null);
        }

        View3D? source = FindNavisworksView(document);
        View3D created;
        string origin;
        if (source is not null && source.CanViewBeDuplicated(ViewDuplicateOption.Duplicate))
        {
            created = source.Duplicate(ViewDuplicateOption.Duplicate).ToElement<View3D>(document);
            created.Name = name;
            // Elements hidden on the source view come with the copy; the review needs all the 3D ones.
            int shown = UnhideModelElements(created);
            origin = $"duplicated view '{source.Name}' (id={ElementIdHelper.GetRaw(source.Id)}), hidden 3D elements shown: {shown}";
        }
        else
        {
            created = CreateIsometric3DView(document, name);
            origin = source is null
                ? "created as a new isometric view (no eligible Navisworks view found)"
                : $"created as a new isometric view (view '{source.Name}' with id={ElementIdHelper.GetRaw(source.Id)} cannot be duplicated)";
        }

        // A view template would lock the visibility settings that clash display changes.
        created.ViewTemplateId = ElementId.InvalidElementId;
        created.DetailLevel = ViewDetailLevel.Fine;
        return (created, origin);
    }

    // The API does not list a view's hidden elements, and its collector leaves them out: every 3D element is asked.
    private static int UnhideModelElements(View view)
    {
        using ElementMulticategoryFilter modelCategories = new(ModelCategoryIds(view.Document));
        using FilteredElementCollector elements = view.Document.CollectElements();
        IEnumerable<Element> instances = elements
            .WherePasses(modelCategories)
            .WhereElementIsNotElementType()
            .WhereElementIsViewIndependent();
        List<ElementId> hidden = instances
            .Where(element => element.IsHidden(view))
            .Select(element => element.Id)
            .ToList();
        if (hidden.Count > 0)
        {
            view.UnhideElements(hidden);
        }

        return hidden.Count;
    }

    private static List<ElementId> ModelCategoryIds(Document document)
    {
        using Settings settings = document.Settings;
        using Categories categories = settings.Categories;
        IEnumerable<Category> model = categories.Cast<Category>().Where(category => category.CategoryType == CategoryType.Model);
        return model.Select(category => category.Id).ToList();
    }


    public static IEnumerable<View> GetPrintableSheetViews(ViewSheet sheet)
    {
        Document doc = sheet.Document;
        HashSet<ElementId> seenViewIds = [];

        foreach (ElementId vpId in sheet.GetAllViewports())
        {
            if (doc.GetElement(vpId) is not Viewport vp || !seenViewIds.Add(vp.ViewId))
            {
                continue;
            }

            if (doc.GetElement(vp.ViewId) is View { CanBePrinted: true } view && view is not ViewSheet)
            {
                yield return view;
            }
        }
    }


    public static bool TryOpenZoomAndRefreshSheet(
        UIDocument uidoc,
        ViewSheet sheet,
        out string? failureReason,
        out IReadOnlyList<ElementId> hiddenIds,
        ILogger? logger = null)
    {
        if (!TitleBlockHelper.TryPrepareSheetLayout(uidoc.Document, sheet, logger, out failureReason, out hiddenIds))
        {
            return false;
        }

        return TryActivateZoomAndRefreshSheet(uidoc, sheet, out failureReason, logger);
    }

    public static bool TryOpenZoomAndRefreshTitleBlocks(UIDocument uidoc, ViewSheet sheet, out string? failureReason, out IReadOnlyList<ElementId> hiddenIds, ILogger? logger = null)
    {
        if (!TitleBlockHelper.TryIsolateTitleBlocks(uidoc.Document, sheet, logger, out failureReason, out hiddenIds))
        {
            return false;
        }

        return TryActivateZoomAndRefreshSheet(uidoc, sheet, out failureReason, logger);
    }

    public static bool TryActivateZoomAndRefreshSheet(UIDocument uidoc, ViewSheet sheet, out string? failureReason, ILogger? logger)
    {
        failureReason = null;

        try
        {
            if (uidoc.ActiveView?.Id != sheet.Id)
            {
                uidoc.ActiveView = sheet;
            }

            using var windows = new OpenViewWindows(uidoc);
            if (windows.Find(sheet.Id) is not { } sheetUiView)
            {
                failureReason = "sheet zoom failed";
                logger?.LogWarning("Sheet {SheetNumber}: ZoomSheetSize failed — no UIView", sheet.SheetNumber);
                return false;
            }

            foreach (UIView uv in windows.All)
            {
                if (uv != sheetUiView)
                {
                    uv.Close();
                }
            }

            sheetUiView.ZoomSheetSize();
            uidoc.RefreshActiveView();

            PumpNativeUi(uidoc.Application.MainWindowHandle);

            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            failureReason = "sheet activate failed";
            logger?.LogError(ex, "Open/zoom/refresh sheet failed: {ViewId}", sheet.Id);
            return false;
        }
    }


    public static bool ActivateAndRefresh(UIDocument uidoc, View view, ILogger? logger = null)
    {
        try
        {
            uidoc.ActiveView = view;
            uidoc.RefreshActiveView();
            PumpNativeUi(uidoc.Application.MainWindowHandle);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger?.LogError(ex, "Activate view failed: {ViewId}", view.Id);
            return false;
        }
    }

    private const int SettleCycles = 100;
    private const int SettleCycleDelayMs = 100;
    private const uint RdwForcePaint = 0x0183;

    private static void PumpNativeUi(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        for (int i = 0; i < SettleCycles; i++)
        {
            if (NativeMethods.RedrawWindow(hwnd, IntPtr.Zero, IntPtr.Zero, RdwForcePaint) > 0)
            {
                Thread.Sleep(SettleCycleDelayMs);
                return;
            }

            Thread.Sleep(SettleCycleDelayMs);
        }
    }


    public static bool IsElementVisibleInView(this View view, Element element)
    {
        if (element.Category is null)
        {
            return false;
        }

        FilterRule idRule = ParameterFilterRuleFactory.CreateEqualsRule(new ElementId(BuiltInParameter.ID_PARAM), element.Id);
        return element.Document.CollectElements(view.Id)
            .WherePasses(new ElementCategoryFilter(element.Category.Id))
            .WherePasses(new ElementParameterFilter(idRule))
            .WhereElementIsNotElementType()
            .Any();
    }

    public static IList<Element> CollectVisibleElements(Document doc, ViewPlan view, ICollection<BuiltInCategory> categories)
    {
        if (!TransactionHelper.CanCreateTransaction(doc))
        {
            return [];
        }

        using Transaction trx = new(doc);

        _ = trx.Start("Temporarily expose view for element collection");

        if (view.CropBoxActive)
        {
            view.CropBoxActive = false;
        }

        if (view.ViewTemplateId != ElementId.InvalidElementId)
        {
            view.ViewTemplateId = ElementId.InvalidElementId;
        }

        foreach (BuiltInCategory category in categories)
        {
            var categoryId = category.ToElementId();

            if (view.CanCategoryBeHidden(categoryId) && view.GetCategoryHidden(categoryId))
            {
                view.SetCategoryHidden(categoryId, false);
            }
        }

        doc.Regenerate();

        PreparePlanVisibility(view, categories);
        IList<Element> collected = CollectInView(view, categories);

        _ = trx.RollBack();
        PreparePlanVisibility(view, categories);
        return collected;
    }

    // До отрисовки плана и после смены шаблона Revit уточняет видимость при запросе габаритов.
    public static void PreparePlanVisibility(ViewPlan view, ICollection<BuiltInCategory> categories)
    {
        foreach (Element element in CollectInView(view, categories))
        {
            using BoundingBoxXYZ? box = element.get_BoundingBox(view);
        }
    }

    public static FilteredElementCollector CollectOwnedByView(this Document doc, View view)
        => new FilteredElementCollector(doc).OwnedByView(view.Id);

    public static IList<Element> CollectInView(View view, ICollection<BuiltInCategory> categories)
    {
        using FilteredElementCollector collector = view.Document.CollectElements(view.Id);
        return collector
            .WherePasses(new ElementMulticategoryFilter(categories))
            .WhereElementIsNotElementType()
            .ToElements();
    }

}
