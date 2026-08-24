using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

/// <summary>Отладочные DetailLine на плане (общий helper — без дублирования в сервисах).</summary>
public static class PlanDebugLineHelper
{
    public const int DefaultWeight = 5;
    public const int ThinWeight = 1;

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
    public static ElementId EnsureDebugLineStyle(Document doc) =>
        // WHY: публичный контракт RevitUtils — вызывающий код не тащит имя метки.
        EnsureLineStyle(doc, DebugLineStyleName);

    /// <summary>Подкатегория «Линии» по имени (создаётся при первом вызове). Требует открытой транзакции.</summary>
    public static ElementId EnsureLineStyle(Document doc, string styleName, Color? color = null)
    {
        Category lines = doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines);
        CategoryNameMap subCategories = lines.SubCategories;
        Category category = subCategories.Contains(styleName)
            ? subCategories.get_Item(styleName)
            : doc.Settings.Categories.NewSubcategory(lines, styleName);

        if (color is not null)
        {
            category.LineColor = color;
        }

        return category.GetGraphicsStyle(GraphicsStyleType.Projection).Id;
    }

    /// <summary>Прячет подкатегории «Линии» в графике вида (вернуть — вручную в ВГ).
    /// Настройки, заблокированные шаблоном вида, пропускаются молча — без ошибки пользователю.
    /// Требует открытой транзакции.</summary>
    public static void TryHideLineStyles(
        Document doc, View view, IReadOnlyCollection<string> styleNames, ILogger? logger = null)
    {
        CategoryNameMap subCategories = doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines).SubCategories;
        int hidden = 0;
        int locked = 0;

        foreach (string styleName in styleNames)
        {
            if (!subCategories.Contains(styleName))
            {
                continue;
            }

            try
            {
                Category category = subCategories.get_Item(styleName);

                if (!view.GetCategoryHidden(category.Id))
                {
                    view.SetCategoryHidden(category.Id, true);
                    hidden++;
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                // Видимость подкатегории контролирует шаблон вида — пропускаем, не роняя транзакцию.
                locked++;
            }
        }

        logger?.LogDebug("debug-стили: скрыто {Hidden}, заблокировано шаблоном {Locked}", hidden, locked);
    }


    /// <summary>Пытается удалить все пользовательские подкатегории «Линии».
    /// Встроенные (отрицательный Id) не трогает; занятые Revit не отдаёт — пропускаем.
    /// Требует открытой транзакции.</summary>
    public static void TryDeleteNonBuiltInLineStyles(Document doc, ILogger? logger = null)
    {
        Category lines = doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines);
        var pending = new List<ElementId>();

        foreach (Category sub in lines.SubCategories)
        {
            if (GetRawId(sub.Id) < 0)
            {
                continue;
            }

            pending.Add(sub.Id);
        }

        int deleted = 0;
        int busy = 0;

        foreach (ElementId id in pending)
        {
            try
            {
                _ = doc.Delete(id);
                deleted++;
            }
            catch (Autodesk.Revit.Exceptions.ApplicationException)
            {
                busy++;
            }
        }

        if (deleted > 0 || busy > 0)
        {
            logger?.LogDebug("debug-стили: удалено {Deleted}, занято {Busy}", deleted, busy);
        }
    }


    /// <summary>Удаляет отладочные линии прежнего запуска на этом виде — только помеченные
    /// своими подкатегориями, пользовательские detail-линии не трогает.
    /// Требует открытой транзакции.</summary>
    public static int RemovePreviousDebugLines(
        Document doc, View view, ILogger? logger = null, IReadOnlyCollection<string>? extraStyleNames = null)
    {
        var styleIds = new HashSet<ElementId>();
        Category lines = doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines);
        CategoryNameMap subCategories = lines.SubCategories;
        AddStyleIdIfExists(subCategories, styleIds, DebugLineStyleName);
        foreach (string styleName in LegacyDebugStyleNames)
        {
            AddStyleIdIfExists(subCategories, styleIds, styleName);
        }

        if (extraStyleNames is not null)
        {
            foreach (string styleName in extraStyleNames)
            {
                AddStyleIdIfExists(subCategories, styleIds, styleName);
            }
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
        ElementId? lineStyleId = null)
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
            detailCurve.LineStyle = doc.GetElement(lineStyleId ?? EnsureDebugLineStyle(doc));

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


    private static void AddStyleIdIfExists(CategoryNameMap subCategories, HashSet<ElementId> styleIds, string styleName)
    {
        if (!subCategories.Contains(styleName))
        {
            return;
        }

        _ = styleIds.Add(subCategories.get_Item(styleName).GetGraphicsStyle(GraphicsStyleType.Projection).Id);
    }


    private static long GetRawId(ElementId id) =>
#if NET5_0_OR_GREATER || REVIT2024
        id.Value;
#else
        id.IntegerValue;
#endif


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
