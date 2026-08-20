using System.Diagnostics;
using System.Runtime.InteropServices;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using Autodesk.Revit.UI;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using Color = Autodesk.Revit.DB.Color;
using Level = Autodesk.Revit.DB.Level;
using View = Autodesk.Revit.DB.View;

namespace RevitUtils.Helpers;

public static class ViewHelper
{

    public static View3D Create3DView(Document doc, string viewName, ILogger? logger = null)
    {
        View3D? view3D = null;

        ViewFamilyType viewFamly = doc.CollectElements()
            .OfClass<ViewFamilyType>()
            .Cast<ViewFamilyType>()
            .First(vft => vft.ViewFamily == ViewFamily.ThreeDimensional);

        using (Transaction trx = new(doc, "Create3DView"))
        {
            TransactionStatus status = trx.Start();

            if (status == TransactionStatus.Started)
            {
                try
                {
                    view3D = View3D.CreateIsometric(doc, viewFamly.Id);
                    view3D.Name = viewName;
                    status = trx.Commit();
                }
                catch (Exception ex)
                {
                    logger?.LogError(ex, "Failed to create 3D view {ViewId} in document", view3D?.Id);

                    if (!trx.HasEnded())
                    {
                        status = trx.RollBack();
                    }
                }
            }
        }

        return view3D!;
    }


    public static View3D Get3DView(Document doc, string viewName = "3DView")
    {
        foreach (View3D view3D in doc.CollectElements().OfClass<View3D>())
        {
            if (!view3D.IsTemplate && view3D.Name.Equals(viewName))
            {
                return view3D;
            }
        }
        return Create3DView(doc, viewName);
    }



    public static ViewPlan? GetPlanByLevel(UIDocument uidoc, Level level, string prefix = "Preview")
    {
        if (level == null || uidoc == null || !uidoc.IsValidObject)
        {
            return null;
        }
        Document doc = uidoc.Document;
        string viewName = prefix + level.Name.Trim();
        foreach (ViewPlan plan in doc.CollectElements().OfClass<ViewPlan>())
        {
            if (!plan.IsTemplate && level.Id.Equals(plan.GenLevel.Id))
            {
                return plan;
            }
        }
        return CreatePlanView(doc, level, viewName);
    }


    public static ViewPlan CreatePlanView(Document doc, Level level, string name)
    {
        ViewPlan? floorPlan = null;

        _ = TransactionHelper.CreateTransaction(doc, "CreateFloorPlan", () =>
        {
            ViewFamilyType vft = doc.CollectElements()
            .OfClass<ViewFamilyType>()
            .Cast<ViewFamilyType>()
            .First(x => ViewFamily.FloorPlan == x.ViewFamily);
            floorPlan = ViewPlan.Create(doc, vft.Id, level.Id);
            floorPlan.DisplayStyle = DisplayStyle.ShadingWithEdges;
            floorPlan.Discipline = ViewDiscipline.Coordination;
            floorPlan.DetailLevel = ViewDetailLevel.Fine;
            floorPlan.Name = name;
        });

        return floorPlan!;
    }



    public static void SetViewSettings(Document doc, View view, ViewDiscipline discipline, DisplayStyle style, ViewDetailLevel detail, ILogger? logger = null)
    {
        using Transaction trans = new(doc);
        try
        {
            TransactionStatus status = trans.Start("SetViewSettings");
            if (status == TransactionStatus.Started && view is View3D view3D)
            {

                view3D.ViewTemplateId = ElementId.InvalidElementId;
                view3D.IsSectionBoxActive = false;
                view3D.Discipline = discipline;
                view3D.DisplayStyle = style;
                view3D.DetailLevel = detail;

                _ = trans.Commit();
            }
        }
        catch (Exception ex)
        {
            if (!trans.HasEnded())
            {
                _ = trans.RollBack();
            }
            logger?.LogError(ex, "SetViewSettings failed for view {ViewId}", view.Id);
            throw;
        }

    }



    public static bool TryZoomToRectangle(UIDocument uidoc, View view, BoundingBoxXYZ box, ILogger? logger = null)
    {
        if (box is not { Enabled: true })
        {
            return false;
        }

        UIView? uiView = uidoc.GetOpenUIViews().FirstOrDefault(v => v.ViewId.Equals(view.Id));
        if (uiView is null)
        {
            logger?.LogWarning("Zoom failed: no UIView {ViewId}", view.Id);
            return false;
        }

        uiView.ZoomAndCenterRectangle(box.Min, box.Max);
        return true;
    }

    public static bool TryZoomSheetNative(UIDocument uidoc, ViewSheet sheet, ILogger? logger = null)
    {
        UIView? uiView = uidoc.GetOpenUIViews().FirstOrDefault(v => v.ViewId == sheet.Id);
        if (uiView is null)
        {
            logger?.LogWarning("Sheet {SheetNumber}: ZoomSheetSize failed — no UIView", sheet.SheetNumber);
            return false;
        }

        uiView.ZoomSheetSize();
        return true;
    }

    public static BoundingBoxXYZ CreateBoundingBox(XYZ centroid, double offset = 7)
    {
        BoundingBoxXYZ bbox = new();
        XYZ vector = new(offset, offset, offset);
        bbox.Min = centroid - vector;
        bbox.Max = centroid + vector;
        bbox.Enabled = true;
        return bbox;
    }


    public static BoundingBoxXYZ CreateBoundingBox(View view, Element element, XYZ? centroid, double offset = 7)
    {
        BoundingBoxXYZ bbox = element.get_BoundingBox(view);
        if (centroid != null && bbox != null && bbox.Enabled)
        {
            bbox.Min = new XYZ(centroid.X - offset, centroid.Y - offset, bbox.Min.Z);
            bbox.Max = new XYZ(centroid.X + offset, centroid.Y + offset, bbox.Max.Z);
        }
        else
        {
            bbox = CreateBoundingBox(centroid ?? XYZ.Zero, offset);
            bbox.Min = new XYZ(bbox.Min.X, bbox.Min.Y, view.Origin.Z);
            bbox.Max = new XYZ(bbox.Max.X, bbox.Max.Y, view.Origin.Z);
        }
        return bbox;
    }




    public static void SetCategoriesToVisible(Document doc, View view, IList<BuiltInCategory>? toHide = default, ILogger? logger = null)
    {
        using Transaction trx = new(doc, "CategoriesVisible");

        try
        {
            HashSet<ElementId> toHideIds = toHide != null
                ? [.. toHide.Select(bic => new ElementId(bic))]
                : [];

            if (TransactionStatus.Started == trx.Start())
            {
                foreach (ElementId catId in ParameterFilterUtilities.GetAllFilterableCategories())
                {
                    var cat = Category.GetCategory(doc, catId);

                    if (cat is Category category && view.CanCategoryBeHidden(category.Id))
                    {
                        if (toHide != null && toHideIds.Contains(catId))
                        {
                            view.SetCategoryHidden(catId, true);
                        }
                        else if (cat.SubCategories.Size > 0)
                        {
                            view.SetCategoryHidden(catId, false);
                        }
                    }
                }

                _ = trx.Commit();
            }
        }
        catch (Exception ex)
        {
            if (!trx.HasEnded())
            {
                _ = trx.RollBack();
            }
            logger?.LogError(ex, "SetCategoriesToVisible failed for view {ViewId}", view.Id);
            throw;
        }

    }


    public static void SetCategoryTransparency(Document doc, View3D view, Category category, int transparency = 15, bool halftone = false)
    {
        ElementId catId = category.Id;
        OverrideGraphicSettings graphics;
        if (view.IsCategoryOverridable(catId))
        {
            graphics = new OverrideGraphicSettings();
            graphics = graphics.SetHalftone(halftone);
            graphics = graphics.SetSurfaceTransparency(transparency);
            _ = TransactionHelper.CreateTransaction(doc, "Override", () => view.SetCategoryOverrides(catId, graphics));
        }
    }

    public static bool SetCategoryVisibleSafe(View view, BuiltInCategory category, ILogger? logger = null)
    {
        try
        {
            var cat = Category.GetCategory(view.Document, category);

            if (cat is null || !view.CanCategoryBeHidden(cat.Id))
            {
                return false;
            }

            if (view.GetCategoryHidden(cat.Id))
            {
                view.SetCategoryHidden(cat.Id, false);
                return true;
            }
        }
        catch (Autodesk.Revit.Exceptions.InvalidOperationException ex)
        {
            logger?.LogWarning(ex, "Cannot modify category visibility for {Category}", category);
        }

        return false;
    }



    public static ElementId GetSolidFillPatternId(Document doc)
    {
        ElementId solidFillPatternId = ElementId.InvalidElementId;

        FilteredElementCollector fillPatterns = doc.CollectElements().OfClass<FillPatternElement>();

        foreach (FillPatternElement fp in fillPatterns)
        {
            FillPattern pattern = fp.GetFillPattern();
            if (pattern != null && pattern.IsSolidFill)
            {
                solidFillPatternId = fp.Id;
                break;
            }
        }
        return solidFillPatternId;
    }


    public static void CreateViewFilter(Document doc, View view, Element elem, ElementFilter filter)
    {
        string filterName = "Filter" + elem.Name;
        OverrideGraphicSettings ogSettings = new();
        IList<ElementId> categories = CheckFilterableCategoryByElement(elem);
        var prmFilter = ParameterFilterElement.Create(doc, filterName, categories, filter);

        // Переопределения применяются только к добавленному фильтру.
        ICollection<ElementId> existingFilters = view.GetFilters();
        if (!existingFilters.Contains(prmFilter.Id))
        {
            view.AddFilter(prmFilter.Id);
        }

        ogSettings = ogSettings.SetProjectionLineColor(new Color(255, 0, 0));

        view.SetFilterOverrides(prmFilter.Id, ogSettings);
    }


    private static IList<ElementId> CheckFilterableCategoryByElement(Element elem)
    {
        ICollection<ElementId> catIds = ParameterFilterUtilities.GetAllFilterableCategories();
        IList<ElementId> categories = [];
        foreach (ElementId catId in catIds)
        {
            if (elem.Category.Id == catId)
            {
                categories.Add(catId);
                break;
            }
        }
        return categories;
    }



    /// <summary>Уникальные печатаемые виды, размещённые на листе через viewport.</summary>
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

    /// <summary>Контуры viewport'ов на листе.</summary>
    public static IEnumerable<Outline> GetViewportOutlines(ViewSheet sheet)
    {
        Document doc = sheet.Document;

        foreach (ElementId vpId in sheet.GetAllViewports())
        {
            if (doc.GetElement(vpId) is Viewport vp)
            {
                yield return vp.GetBoxOutline();
            }
        }
    }

    /// <summary>Диагностика листа перед PDF-печатью: только аномалии (пустой лист и т.п.).</summary>
    public static void LogSheetViewportDiagnostics(ViewSheet sheet, ILogger? logger)
    {
        if (logger is null)
        {
            return;
        }

        Document doc = sheet.Document;
        int viewportCount = sheet.GetAllViewports().Count;
        int scheduleCount = new FilteredElementCollector(doc, sheet.Id)
            .OfClass(typeof(ScheduleSheetInstance))
            .GetElementCount();

        if (viewportCount == 0 && scheduleCount == 0)
        {
            logger.LogWarning("Sheet {SheetNumber}: empty — PDF page may be blank", sheet.SheetNumber);
        }
    }

    /// <summary>
    /// Hide за рамкой штампа, открытие листа, native ZoomSheetSize и синхронное обновление графики.
    /// Один GetOpenUIViews на open/zoom: закрыть чужие вкладки и взять UIView листа.
    /// </summary>
    public static bool TryOpenZoomAndRefreshSheet(UIDocument uidoc, ViewSheet sheet, out string? failureReason, ILogger? logger = null)
    {
        failureReason = null;

        if (!TitleBlockHelper.TryPrepareSheetLayout(uidoc.Document, sheet, logger, out failureReason))
        {
            return false;
        }

        try
        {
            uidoc.ActiveView = sheet;

            IList<UIView> openViews = uidoc.GetOpenUIViews();
            UIView? sheetUiView = null;

            foreach (UIView uv in openViews)
            {
                if (uv.ViewId == sheet.Id)
                {
                    sheetUiView = uv;
                    continue;
                }

                if (openViews.Count > 1)
                {
                    uv.Close();
                    uv.Dispose();
                }
            }

            if (sheetUiView is null)
            {
                failureReason = "sheet zoom failed";
                logger?.LogWarning("Sheet {SheetNumber}: ZoomSheetSize failed — no UIView", sheet.SheetNumber);
                return false;
            }

            sheetUiView.ZoomSheetSize();
            uidoc.RefreshActiveView();

            // WHY: 5 пауз — политика печати (дождаться отложенной инвалидации перед SubmitPrint).
            IntPtr hwnd = uidoc.Application.MainWindowHandle;
            Stopwatch settleWatch = Stopwatch.StartNew();
            PumpNativeUi(hwnd);
            for (int i = 0; i < SettleCycles; i++)
            {
                Thread.Sleep(SettleCycleDelayMs);
                PumpNativeUi(hwnd);
            }

            settleWatch.Stop();

            logger?.LogInformation(
                "Sheet {SheetNumber}: UI settle {ElapsedMs} ms ({Cycles}x{DelayMs}ms native HWND), ActiveView={ActiveViewId}",
                sheet.SheetNumber,
                settleWatch.ElapsedMilliseconds,
                SettleCycles,
                SettleCycleDelayMs,
                uidoc.ActiveView?.Id);
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            failureReason = "sheet activate failed";
            logger?.LogError(ex, "Open/zoom/refresh sheet failed: {ViewId}", sheet.Id);
            return false;
        }
    }

    public static bool OpenView(UIDocument uidoc, View view, ILogger? logger = null)
    {
        if (!ActivateAndRefresh(uidoc, view, logger))
        {
            return false;
        }

        if (!view.IsValidObject)
        {
            return false;
        }

        IList<UIView> allviews = uidoc.GetOpenUIViews();

        foreach (UIView uv in allviews)
        {
            try
            {
                if (view.Id == uv.ViewId)
                {
                    if (view is not ViewSheet)
                    {
                        uv.ZoomSheetSize();
                    }
                }
                else if (allviews.Count > 1)
                {
                    uv.Close();
                    uv.Dispose();
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                logger?.LogError(ex, "Close view failed: {ClosedViewId} → {ViewId}", uv.ViewId, view.Id);
                return false;
            }
        }

        return true;
    }


    /// <summary>Активирует вид и принудительно обновляет его графику в UI.</summary>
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

    private const int SettleCycles = 5;
    private const int SettleCycleDelayMs = 100;
    private const uint RdwForcePaint = 0x0183; // INVALIDATE | INTERNALPAINT | ALLCHILDREN | UPDATENOW

    // WHY: canvas листа — Win32/DirectX. Dispatcher качает WPF, не WM_PAINT.
    // HWND как IntPtr: окно принадлежит Revit, SafeHandle закрыл бы чужой handle.
    private static void PumpNativeUi(IntPtr hwnd)
    {
        if (hwnd != IntPtr.Zero)
        {
            _ = RedrawWindow(hwnd, IntPtr.Zero, IntPtr.Zero, RdwForcePaint);
        }
    }

    [DllImport("user32.dll")]
    private static extern int RedrawWindow(IntPtr hWnd, IntPtr updateRect, IntPtr updateRgn, uint flags);



    public static void CropAroundRoom(Room room, View view)
    {
        if (view != null)
        {
            IList<IList<BoundarySegment>> segments = room.GetBoundarySegments(new SpatialElementBoundaryOptions());

            if (segments != null)  // Помещение может не иметь замкнутой границы
            {
                foreach (IList<BoundarySegment> segmentList in segments)
                {
                    CurveLoop loop = new();

                    foreach (BoundarySegment boundarySegment in segmentList)
                    {
                        loop.Append(boundarySegment.GetCurve());
                    }

                    ViewCropRegionShapeManager vcrShapeMgr = view.GetCropRegionShapeManager();

                    vcrShapeMgr.SetCropShape(loop);

                    break;  // Если найдено несколько контуров, используем первый для обрезки
                }
            }
        }
    }


    public static void HideElementsInView(Document doc, IList<Element> elements, View activeView, ILogger? logger = null)
    {
        List<ElementId> hideIds = [];

        using Transaction trx = new(doc, "HideElements");

        foreach (Element instance in elements.Where(e => e.CanBeHidden(activeView)))
        {
            if (instance is null)
            {
                continue;
            }

            if (!instance.IsHidden(activeView))
            {
                hideIds.Add(instance.Id);
            }
        }

        if (hideIds.Count > 0 && TransactionStatus.Started == trx.Start())
        {
            try
            {
                activeView.HideElements(hideIds);
                _ = trx.Commit();
            }
            finally
            {
                logger?.LogDebug("Hidden {Count} elements in view {ViewId}", hideIds.Count, activeView.Id);

                if (!trx.HasEnded())
                {
                    _ = trx.RollBack();
                }
            }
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

    /// <summary>Временно снимает crop box/шаблон и раскрывает категории, чтобы собрать элементы вида; изменения откатываются.</summary>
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

        IList<Element> collected = doc.CollectElements(view.Id)
            .WherePasses(new ElementMulticategoryFilter(categories))
            .ToElements();

        _ = trx.RollBack();
        return collected;
    }

}
