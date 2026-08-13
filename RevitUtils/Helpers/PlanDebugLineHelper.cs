using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

/// <summary>Отладочные DetailLine на плане (общий helper — без дублирования в сервисах).</summary>
public static class PlanDebugLineHelper
{
    public const int DefaultWeight = 5;

    /// <summary>Имя подкатегории «Линии», которой помечается каждая отладочная линия плагина.
    /// Без метки повторный запуск не отличал свои линии от пользовательских и наслаивал дубликаты.</summary>
    private const string DebugLineStyleName = "RevitBIMFusion Debug";

    private static readonly string[] LegacyDebugStyleNames =
    [
        "RevitBIMFusion 1 finish",
        "RevitBIMFusion 2 merge",
        "RevitBIMFusion 3 до отсева",
    ];

    /// <summary>Стиль-метка отладочных линий (подкатегория создаётся при первом запуске).
    /// Требует открытой транзакции.</summary>
    public static ElementId EnsureDebugLineStyle(Document doc)
    {
        Category lines = doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines);
        CategoryNameMap subCategories = lines.SubCategories;

        Category debugCategory = subCategories.Contains(DebugLineStyleName)
            ? subCategories.get_Item(DebugLineStyleName)
            : doc.Settings.Categories.NewSubcategory(lines, DebugLineStyleName);

        return debugCategory.GetGraphicsStyle(GraphicsStyleType.Projection).Id;
    }


    /// <summary>Удаляет отладочные линии прежнего запуска на этом виде — только помеченные
    /// своими подкатегориями, пользовательские detail-линии не трогает.
    /// Требует открытой транзакции.</summary>
    public static int RemovePreviousDebugLines(Document doc, View view, ILogger? logger = null)
    {
        var styleIds = new HashSet<ElementId> { EnsureDebugLineStyle(doc) };
        Category lines = doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines);
        CategoryNameMap subCategories = lines.SubCategories;
        foreach (string styleName in LegacyDebugStyleNames)
        {
            if (!subCategories.Contains(styleName))
            {
                continue;
            }

            _ = styleIds.Add(subCategories.get_Item(styleName).GetGraphicsStyle(GraphicsStyleType.Projection).Id);
        }

        ICollection<ElementId> stale =
        [
            .. new FilteredElementCollector(doc, view.Id)
                .OfClass(typeof(CurveElement))
                .Cast<CurveElement>()
                .Where(curve => curve.LineStyle is not null && styleIds.Contains(curve.LineStyle.Id))
                .Select(static curve => curve.Id),
        ];

        if (stale.Count > 0)
        {
            _ = doc.Delete(stale);
        }

        logger?.LogDebug("debug-линии: удалено с прошлого запуска {Count}", stale.Count);

        return stale.Count;
    }


    public static bool TryDraw(
        Document doc,
        View view,
        Line line,
        Color color,
        int weight,
        ILogger? logger,
        out ElementId detailLineId,
        string? context = null,
        Workset? workset = null)
    {
        detailLineId = ElementId.InvalidElementId;
        Line viewLine = ProjectToViewPlane(line, view);

        if (viewLine.Length < 1e-9)
        {
            return false;
        }

        try
        {
            DetailCurve detailCurve = doc.Create.NewDetailCurve(view, viewLine);

            // Метка «своя линия» — по ней следующий запуск удалит эту линию (RemovePreviousDebugLines).
            // Стиль ищется на каждой линии, а не протаскивается параметром через оба сервиса:
            // это поиск подкатегории по имени, сотня вызовов за прогон ничего не стоит.
            detailCurve.LineStyle = doc.GetElement(EnsureDebugLineStyle(doc));
            AssignWorkset(detailCurve, workset);

            OverrideGraphicSettings overrides = new OverrideGraphicSettings()
                .SetProjectionLineColor(color)
                .SetProjectionLineWeight(weight);

            view.SetElementOverrides(detailCurve.Id, overrides);
            detailLineId = detailCurve.Id;
            return true;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
        {
            logger?.LogWarning(ex, "{Context}: DetailLine failed", context ?? "Debug line");
            return false;
        }
    }


    private static void AssignWorkset(Element element, Workset? workset)
    {
        if (workset is null)
        {
            return;
        }

        Parameter? param = element.get_Parameter(BuiltInParameter.ELEM_PARTITION_PARAM);
        if (param is null || param.IsReadOnly)
        {
            return;
        }

        _ = param.Set(workset.Id.IntegerValue);
    }


    private static Line ProjectToViewPlane(Line line, View view)
    {
        double elevation = view.Origin.Z;
        XYZ start = line.GetEndPoint(0);
        XYZ end = line.GetEndPoint(1);

        return Line.CreateBound(
            new XYZ(start.X, start.Y, elevation),
            new XYZ(end.X, end.Y, elevation));
    }
}
