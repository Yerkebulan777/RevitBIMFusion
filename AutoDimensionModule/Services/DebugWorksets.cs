using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal sealed record DebugWorksets(
    ElementId Perimeter,
    ElementId Finish,
    ElementId Merge,
    ElementId Offset,
    ElementId BeforeCull,
    ElementId AfterCull,
    ElementId Final)
{
    // 01–07: ведущий ноль — иначе Revit сортирует лексикографически, и «10 …» встал бы перед «2 …».
    public const string PerimeterName = "01 DIM Perim";
    public const string FinishName = "02 DIM Finish";
    public const string MergeName = "03 DIM Merge";
    public const string OffsetName = "04 DIM Offset";
    public const string BeforeCullName = "05 DIM BeforeCull";
    public const string AfterCullName = "06 DIM AfterCull";
    public const string FinalName = "07 DIM Final";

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

    // До ведущего нуля: иначе RemovePrevious не находит DetailLine прошлого плагина.
    public static readonly string[] PreviousStyleNames =
    [
        "1 DIM Perim",
        "2 DIM Finish",
        "3 DIM Merge",
        "4 DIM Offset",
        "5 DIM BeforeCull",
        "6 DIM AfterCull",
        "7 DIM Final",
    ];

    public static readonly Color PerimeterColor = new(0, 0, 0);
    public static readonly Color PerimeterHangColor = new(255, 0, 0);
    public static readonly Color FinishColor = FinishColorForWeight(BoundaryWeight.Finish);
    public static readonly Color MergeColor = new(0, 90, 200);
    public static readonly Color OffsetColor = new(0, 180, 180);
    public static readonly Color BeforeCullColor = new(255, 140, 0);
    public static readonly Color AfterCullColor = new(180, 0, 160);
    public static readonly Color FinalColor = new(0, 170, 50);

    public static Color FinishColorForWeight(BoundaryWeight weight) => weight switch
    {
        BoundaryWeight.RoomHole => new(40, 40, 40),
        BoundaryWeight.Insulation => new(80, 80, 80),
        BoundaryWeight.Wall => new(120, 120, 120),
        BoundaryWeight.Finish => new(160, 160, 160),
        BoundaryWeight.Auxiliary => new(200, 200, 200),
        _ => new(240, 240, 240),
    };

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
