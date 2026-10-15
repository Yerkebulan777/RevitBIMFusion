using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Microsoft.Extensions.Logging;
using Nice3point.Revit.Extensions;
using View = Autodesk.Revit.DB.View;

namespace RevitUtils.Helpers;

public static class ViewHelper
{

    public static View3D Create3DView(Document doc, string viewName, ILogger? logger = null)
    {
        try
        {
            return TransactionHelper.CreateTransaction(doc, "Create3DView", () =>
            {
                ViewFamilyType viewFamly = doc.CollectElements()
                    .OfClass<ViewFamilyType>().Cast<ViewFamilyType>()
                    .First(vft => vft.ViewFamily == ViewFamily.ThreeDimensional);

                View3D view3D = View3D.CreateIsometric(doc, viewFamly.Id);
                view3D.Name = viewName;
                return view3D;
            }, logger: null);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger?.LogError(ex, "Failed to create 3D view {ViewName} in document", viewName);
            return null!;
        }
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

            // политика печати (дождаться отложенной инвалидации перед SubmitPrint).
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

    private const int SettleCycles = 100;
    private const int SettleCycleDelayMs = 100;
    private const uint RdwForcePaint = 0x0183; // INVALIDATE | INTERNALPAINT | ALLCHILDREN | UPDATENOW

    // WHY: canvas листа — Win32/DirectX. Dispatcher качает WPF, не WM_PAINT.
    // HWND как IntPtr: окно принадлежит Revit, SafeHandle закрыл бы чужой handle.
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

    /// <summary>Временно снимает crop box/шаблон и раскрывает категории, чтобы собрать элементы вида; изменения откатываются.</summary>
    public static IList<Element> CollectVisibleElements(Document doc, ViewPlan view, ICollection<BuiltInCategory> categories)
    {
        if (!TransactionHelper.CanCreateTransaction(doc))
        {
            return [];
        }

        using Transaction trx = new(doc);

        // WHY: временная транзакция только для чтения — хаб всегда делает Commit, здесь нужен RollBack.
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

    /// <summary>Элементы, принадлежащие виду, независимо от видимости: сборщик вида (<c>CollectElements(view.Id)</c>)
    /// не возвращает скрытые категории и подкатегории. Для очистки следов прошлого прогона.</summary>
    public static FilteredElementCollector CollectOwnedByView(this Document doc, View view)
        => new FilteredElementCollector(doc).OwnedByView(view.Id);

    /// <summary>Элементы вида по категориям (не типы). Без изменения crop/template.</summary>
    public static IList<Element> CollectInView(View view, ICollection<BuiltInCategory> categories)
    {
        using FilteredElementCollector collector = view.Document.CollectElements(view.Id);
        return collector
            .WherePasses(new ElementMulticategoryFilter(categories))
            .WhereElementIsNotElementType()
            .ToElements();
    }

}
