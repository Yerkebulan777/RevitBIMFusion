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

    public static View3D? Find3DView(Document document, string viewName)
    {
        using FilteredElementCollector views = document.CollectElements().OfClass<View3D>();
        return views.Cast<View3D>().LastOrDefault(view => !view.IsTemplate && string.Equals(view.Name, viewName, StringComparison.Ordinal));
    }

    public static View3D? Find3DView(Document document, Func<IEnumerable<View3D>, View3D?> selector)
    {
        using FilteredElementCollector views = document.CollectElements().OfClass<View3D>();
        return selector(views.Cast<View3D>().Where(view => !view.IsTemplate));
    }

    public static IReadOnlyList<string> Get3DViewNames(Document document)
    {
        using FilteredElementCollector views = document.CollectElements().OfClass<View3D>();
        return views.Cast<View3D>().Select(view => view.Name).ToArray();
    }

    public static void ZoomToFit(UIDocument uiDocument, ElementId viewId)
    {
        IList<UIView> openViews = uiDocument.GetOpenUIViews();
        try
        {
            UIView? window = openViews.FirstOrDefault(openView => openView.ViewId == viewId);
            window?.ZoomToFit();
        }
        finally
        {
            foreach (UIView openView in openViews)
            {
                openView.Dispose();
            }
        }
    }

    /// <summary>
    /// Fits a box into the open orthographic view. Unlike UIView.ZoomToFit it does not depend on
    /// the view's cached extents, which lag behind a section box changed in the same call.
    /// </summary>
    /// <returns><see langword="false"/> when the view has no open window and nothing was zoomed.</returns>
    public static bool ZoomToBox(UIDocument uiDocument, View view, BoundingBoxXYZ box)
    {
        IList<UIView> openViews = uiDocument.GetOpenUIViews();
        try
        {
            UIView? window = openViews.FirstOrDefault(openView => openView.ViewId == view.Id);
            if (window is null)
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
        finally
        {
            foreach (UIView openView in openViews)
            {
                openView.Dispose();
            }
        }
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

    /// <summary>
    /// Returns the view shared by ClashWorks and the 3D exports, building it in the caller's active transaction:
    /// a copy of a Navisworks view without its view template, else a new isometric view.
    /// </summary>
    /// <returns>Origin says how the view was built; <see langword="null"/> when it already existed.</returns>
    public static (View3D View, string? Origin) GetOrCreateNavisworksView(Document document)
    {
        const string name = NavisworksViewSelector.ServiceViewName;
        if (Find3DView(document, name) is { } existing)
        {
            return (existing, null);
        }

        View3D? source = Find3DView(document, views => NavisworksViewSelector.Select(
            views.Where(view => !view.IsPerspective), view => view.Name));
        View3D created;
        string origin;
        if (source is not null && source.CanViewBeDuplicated(ViewDuplicateOption.Duplicate))
        {
            created = (View3D)document.GetElement(source.Duplicate(ViewDuplicateOption.Duplicate));
            created.Name = name;
            origin = $"duplicated view '{source.Name}' (id={ElementIdHelper.GetRaw(source.Id)})";
        }
        else
        {
            created = CreateIsometric3DView(document, name);
            origin = source is null
                ? "created as a new isometric view (no eligible Navisworks view found)"
                : $"created as a new isometric view (view '{source.Name}' with id={ElementIdHelper.GetRaw(source.Id)} cannot be duplicated)";
        }

        // A view template would lock the visibility settings that clash display and export change.
        created.ViewTemplateId = ElementId.InvalidElementId;
        return (created, origin);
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

            IList<UIView> openViews = uidoc.GetOpenUIViews();
            try
            {
                UIView? sheetUiView = null;
                foreach (UIView uv in openViews)
                {
                    if (uv.ViewId == sheet.Id)
                    {
                        sheetUiView = uv;
                        break;
                    }
                }

                if (sheetUiView is null)
                {
                    failureReason = "sheet zoom failed";
                    logger?.LogWarning("Sheet {SheetNumber}: ZoomSheetSize failed — no UIView", sheet.SheetNumber);
                    return false;
                }

                foreach (UIView uv in openViews)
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
            finally
            {
                foreach (UIView uv in openViews)
                {
                    uv.Dispose();
                }
            }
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

        IList<Element> collected = CollectInView(view, categories);

        _ = trx.RollBack();
        return collected;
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
