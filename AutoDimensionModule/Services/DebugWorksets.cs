using Autodesk.Revit.DB;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>Стили линий стадий (подкатегории OST_Lines). DetailLine нельзя посадить на пользовательский рабочий набор — аннотация вида.</summary>
internal sealed record DebugWorksets(
    ElementId Perimeter,
    ElementId Finish,
    ElementId Merge,
    ElementId Offset,
    ElementId BeforeCull,
    ElementId AfterCull,
    ElementId Final)
{
    public const string PerimeterName = "1 DIM Perim";
    public const string FinishName = "2 DIM Finish";
    public const string MergeName = "3 DIM Merge";
    public const string OffsetName = "4 DIM Offset";
    public const string BeforeCullName = "5 DIM BeforeCull";
    public const string AfterCullName = "6 DIM AfterCull";
    public const string FinalName = "7 DIM Final";

    public static readonly string[] StyleNames =
    [
        PerimeterName,
        FinishName,
        MergeName,
        OffsetName,
        BeforeCullName,
        AfterCullName,
        FinalName,
    ];

    public static readonly Color PerimeterColor = new(0, 0, 0);
    public static readonly Color PerimeterHangColor = new(255, 0, 0);
    public static readonly Color FinishColor = new(160, 160, 160);
    public static readonly Color MergeColor = new(0, 90, 200);
    public static readonly Color OffsetColor = new(0, 180, 180);
    public static readonly Color BeforeCullColor = new(255, 140, 0);
    public static readonly Color AfterCullColor = new(180, 0, 160);
    public static readonly Color FinalColor = new(0, 170, 50);

    public static DebugWorksets Ensure(Document doc)
    {
        return new DebugWorksets(
            PlanDebugLineHelper.EnsureLineStyle(doc, PerimeterName, PerimeterColor),
            PlanDebugLineHelper.EnsureLineStyle(doc, FinishName, FinishColor),
            PlanDebugLineHelper.EnsureLineStyle(doc, MergeName, MergeColor),
            PlanDebugLineHelper.EnsureLineStyle(doc, OffsetName, OffsetColor),
            PlanDebugLineHelper.EnsureLineStyle(doc, BeforeCullName, BeforeCullColor),
            PlanDebugLineHelper.EnsureLineStyle(doc, AfterCullName, AfterCullColor),
            PlanDebugLineHelper.EnsureLineStyle(doc, FinalName, FinalColor));
    }
}
