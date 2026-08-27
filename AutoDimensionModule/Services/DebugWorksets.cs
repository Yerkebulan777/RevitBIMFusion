using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services;

internal static class DebugWorksets
{
    // 01–11: ведущий ноль — иначе Revit сортирует лексикографически, и «10 …» встал бы перед «2 …».
    public const string PerimeterName = "01 DIM Perim";
    public const string FinishName = "02 DIM Finish";
    public const string OffsetName = "03 DIM Offset";
    public const string CrossMergeName = "06 DIM CrossMerge";
    public const string FinalName = "07 DIM Finish";
    public const string TextOutlineName = "08 DIM Text";
    public const string ShortName = "09 DIM Short";
    public const string LongName = "10 DIM Long";
    public const string PlacedOutlineName = "11 DIM Place";

    // Стадии 01/02/03/06/07 на виде не рисуются. Итоговые debug — 08 locked, 09 short,
    // 10 long, 11 place (`PlanDebugLineHelper.ThinWeight`). Вид с шаблоном, блокирующим ВГ, пропускается молча.
    public static readonly string[] StyleNames =
    [
        PerimeterName,
        FinishName,
        OffsetName,
        CrossMergeName,
        FinalName,
        TextOutlineName,
        ShortName,
        LongName,
        PlacedOutlineName,
    ];

    // До ведущего нуля: иначе RemovePrevious не находит DetailLine прошлого плагина. Плюс имена
    // прежних версий стадий (Merge/Extend до слияния, BeforeCull/AfterCull, 05 CrossMerge до сдвига,
    // 06 Cull / 07 Final до появления Invisible и переноса общего merge, 05 Invisible после снятия
    // раннего отсева, 07 Cull / 08 Final / 08 Normal до перенумерации — дотяг стал 03, финал 07,
    // 07 Normal до слияния штрихов нормалей со стилем финала) — иначе их линии остаются на виде.
    public static readonly string[] PreviousStyleNames =
    [
        "1 DIM Perim",
        "2 DIM Finish",
        "3 DIM Merge",
        "4 DIM Offset",
        "5 DIM BeforeCull",
        "6 DIM AfterCull",
        "7 DIM Final",
        "03 DIM Merge",
        "04 DIM Offset",
        "05 DIM Invisible",
        "05 DIM BeforeCull",
        "05 DIM CrossMerge",
        "05 DIM Extend",
        "06 DIM AfterCull",
        "06 DIM Cull",
        "07 DIM Cull",
        "07 DIM Final",
        "07 DIM Normal",
        "08 DIM Final",
        "08 DIM Normal",
    ];

    public static readonly Color TextOutlineColor = new(0, 0, 255);
    public static readonly Color ShortColor = new(255, 0, 0);
    public static readonly Color LongColor = new(0, 0, 255);
    public static readonly Color PlacedOutlineColor = new(0, 200, 0);
}
