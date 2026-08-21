using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal sealed record DebugWorksets(
    ElementId Perimeter,
    ElementId Finish,
    ElementId Merge,
    ElementId Offset,
    ElementId Extend,
    ElementId CrossMerge,
    ElementId Final,
    ElementId Normal)
{
    // 01–07: ведущий ноль — иначе Revit сортирует лексикографически, и «10 …» встал бы перед «2 …».
    // Нумерация = порядок выполнения: 05 — дотяг/отсев (бывший 08), 07 — финал (бывший 08).
    public const string PerimeterName = "01 DIM Perim";
    public const string FinishName = "02 DIM Finish";
    public const string MergeName = "03 DIM Merge";
    public const string OffsetName = "04 DIM Offset";
    public const string ExtendName = "05 DIM Extend";
    public const string CrossMergeName = "06 DIM CrossMerge";
    public const string FinalName = "07 DIM Final";

    // Не стадия конвейера, а индикатор к 07: красный штрих нормали у финальных линий.
    public const string NormalName = "07 DIM Normal";

    public static readonly string[] StyleNames =
    [
        PerimeterName,
        FinishName,
        MergeName,
        OffsetName,
        ExtendName,
        CrossMergeName,
        FinalName,
        NormalName,
    ];

    // До ведущего нуля: иначе RemovePrevious не находит DetailLine прошлого плагина. Плюс имена
    // прежних версий стадий (BeforeCull/AfterCull, 05 CrossMerge до сдвига, 06 Cull / 07 Final
    // до появления Invisible и переноса общего merge, 05 Invisible после снятия раннего отсева,
    // 07 Cull / 08 Final / 08 Normal до перенумерации — дотяг стал 05, финал 07) —
    // иначе их линии остаются на виде.
    public static readonly string[] PreviousStyleNames =
    [
        "1 DIM Perim",
        "2 DIM Finish",
        "3 DIM Merge",
        "4 DIM Offset",
        "5 DIM BeforeCull",
        "6 DIM AfterCull",
        "7 DIM Final",
        "05 DIM Invisible",
        "05 DIM BeforeCull",
        "05 DIM CrossMerge",
        "06 DIM AfterCull",
        "06 DIM Cull",
        "07 DIM Cull",
        "08 DIM Final",
        "08 DIM Normal",
    ];

    public static readonly Color PerimeterColor = new(0, 0, 0);
    public static readonly Color PerimeterHangColor = new(255, 0, 0);
    public static readonly Color FinishColor = FinishColorForWeight(BoundaryWeight.Finish);
    // 03→07: один синий тон, светлее → темнее. 02 остаётся серым по весу; 01 — чёрный/красный.
    public static readonly Color MergeColor = new(200, 228, 255);
    public static readonly Color OffsetColor = new(150, 198, 248);
    public static readonly Color ExtendColor = new(100, 157, 226);
    public static readonly Color CrossMergeColor = new(50, 115, 205);
    public static readonly Color FinalColor = new(8, 25, 80);
    public static readonly Color NormalColor = new(255, 0, 0);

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
            PlanDebugLineHelper.EnsureLineStyle(doc, ExtendName, ExtendColor),
            PlanDebugLineHelper.EnsureLineStyle(doc, CrossMergeName, CrossMergeColor),
            PlanDebugLineHelper.EnsureLineStyle(doc, FinalName, FinalColor),
            PlanDebugLineHelper.EnsureLineStyle(doc, NormalName, NormalColor));
    }
}
