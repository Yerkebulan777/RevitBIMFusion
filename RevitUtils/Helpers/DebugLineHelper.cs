using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

namespace RevitUtils.Helpers;

/// <summary>Отладочные DetailLine на плане (общий helper — без дублирования в сервисах).</summary>
public static class DebugLineHelper
{
    public const int ThinWeight = 1;

    /// <summary>Имя подкатегории «Линии», которой помечается каждая отладочная линия плагина.
    /// Без метки повторный запуск не отличал свои линии от пользовательских и наслаивал дубликаты.</summary>
    private const string DebugLineStyleName = "RevitBIMFusion Debug";

    /// <summary>Стиль-метка отладочных линий (подкатегория создаётся при первом запуске).
    /// Требует открытой транзакции.</summary>
    public static ElementId EnsureDebugLineStyle(Document doc) => EnsureLineStyle(doc, DebugLineStyleName);

    /// <summary>Подкатегория «Линии» по имени (создаётся при первом вызове). Требует открытой транзакции.</summary>
    public static ElementId EnsureLineStyle(Document doc, string styleName, Color? color = null)
        => EnsureLineCategory(doc, styleName, color).GetGraphicsStyle(GraphicsStyleType.Projection).Id;

    /// <summary>Удаляет отладочные линии прежнего запуска на этом виде — только помеченные
    /// своими подкатегориями, в том числе скрытые. Пользовательские detail-линии не трогает.
    /// Требует открытой транзакции.</summary>
    public static void RemovePreviousDebugLines(Document doc, View view, ILogger? logger = null, IReadOnlyCollection<string>? extraStyleNames = null)
    {
        var styleIds = new HashSet<ElementId>();
        Category lines = doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines);
        CategoryNameMap subCategories = lines.SubCategories;

        if (extraStyleNames is not null)
        {
            foreach (string styleName in extraStyleNames)
            {
                AddStyleIdIfExists(subCategories, styleIds, styleName);
            }
        }

        ICollection<ElementId> stale;
        // WHY: сборщик вида не возвращает скрытую подкатегорию, и прошлый прогон остаётся под новым.
        using (FilteredElementCollector collector = new FilteredElementCollector(doc).OwnedByView(view.Id))
        {
            stale =
            [
                .. collector
                    .OfClass(typeof(CurveElement))
                    .Cast<CurveElement>()
                    .Where(curve => curve.LineStyle is not null && styleIds.Contains(curve.LineStyle.Id))
                    .Select(static curve => curve.Id),
            ];
        }

        if (stale.Count > 0)
        {
            _ = doc.Delete(stale);
        }

        logger?.LogDebug("debug-линии: удалено с прошлого запуска {Count}", stale.Count);
    }


    /// <summary>Стиль и переопределения графики для серии отладочных линий (создаётся один раз на прогон).</summary>
    public readonly struct PlanDebugLineAppearance
    {
        internal PlanDebugLineAppearance(Element lineStyle, OverrideGraphicSettings overrides)
        {
            LineStyle = lineStyle;
            Overrides = overrides;
        }

        public Element LineStyle { get; }

        public OverrideGraphicSettings Overrides { get; }
    }

    /// <summary>Подкатегория «Линии», цвет и толщина для <see cref="TryDraw(Document, View, Line, PlanDebugLineAppearance)"/>.
    /// Требует открытой транзакции.</summary>
    public static PlanDebugLineAppearance CreateAppearance(
        View view,
        string styleName,
        Color color,
        int lineWeight = ThinWeight,
        bool showCategory = true)
    {
        Category category = EnsureLineCategory(view.Document, styleName, color);
        // WHY: новый стиль в VG шаблона вида выключен — DetailLine создаётся, на кладочном плане не виден.
        if (showCategory)
        {
            ShowCategory(view, category);
        }
        return new PlanDebugLineAppearance(
            category.GetGraphicsStyle(GraphicsStyleType.Projection),
            new OverrideGraphicSettings()
                .SetProjectionLineColor(color)
                .SetProjectionLineWeight(lineWeight));
    }

    private static Category EnsureLineCategory(Document doc, string styleName, Color? color)
    {
        Category lines = doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines);
        CategoryNameMap subCategories = lines.SubCategories;
        bool exists = subCategories.Contains(styleName);
        Category category = exists
            ? subCategories.get_Item(styleName)
            : doc.Settings.Categories.NewSubcategory(lines, styleName);

        // WHY: цвет в списке «Линии» задаётся один раз. Повторный прогон не затирает уже стоящий.
        if (!exists && color is not null)
        {
            category.LineColor = color;
        }

        return category;
    }

    private static void ShowCategory(View view, Category category)
    {
        ElementId id = category.Id;
        if (view.CanCategoryBeHidden(id))
        {
            view.SetCategoryHidden(id, false);
        }

        if (view.Document.GetElement(view.ViewTemplateId) is View template
            && template.CanCategoryBeHidden(id))
        {
            template.SetCategoryHidden(id, false);
        }
    }

    public static ElementId? TryDraw(Document doc, View view, Line line, PlanDebugLineAppearance appearance) =>
        TryDraw(doc, view, line, appearance.Overrides, appearance.LineStyle);

    public static ElementId? TryDraw(Document doc, View view, Line line, OverrideGraphicSettings overrides, Element lineStyle)
    {
        Line viewLine = ProjectToViewPlane(line, view);

        if (viewLine.Length > 1e-9)
        {
            try
            {
                DetailCurve detailCurve = doc.Create.NewDetailCurve(view, viewLine);

                detailCurve.LineStyle = lineStyle;

                view.SetElementOverrides(detailCurve.Id, overrides);
                return detailCurve.Id;
            }
            catch (Exception ex) when (ex is not OutOfMemoryException and not StackOverflowException)
            {
                CommonUtils.Logging.LoggerFactory.CreateLogger(nameof(DebugLineHelper))
                    .LogWarning(ex, "Debug DetailLine draw failed on view {ViewId}", view.Id);
            }
        }

        return null;
    }

    private static void AddStyleIdIfExists(CategoryNameMap subCategories, HashSet<ElementId> styleIds, string styleName)
    {
        if (!subCategories.Contains(styleName))
        {
            return;
        }

        _ = styleIds.Add(subCategories.get_Item(styleName).GetGraphicsStyle(GraphicsStyleType.Projection).Id);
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
