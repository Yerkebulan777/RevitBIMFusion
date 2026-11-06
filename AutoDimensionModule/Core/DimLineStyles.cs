using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

public static class DimLineStyles
{
    public const string Contour = "01 DIM Contour";
    public const string Perim = "02 DIM Perim";
    public const string Finish = "04 DIM Finish";
    public const string CornerJoin = "05 DIM CornerJoin";
    public const string Weight = "06 DIM Weight";
    public const string Offset = "07 DIM Offset";
    public const string RoomMerge = "08 DIM RoomMerge";
    public const string Extend = "09 DIM Extend";
    public const string SmallRoom = "10 DIM SmallRoom";
    public const string Faces = "03 DIM Faces";
    public const string CrossMerge = "11 DIM CrossMerge";
    public const string DupRef = "12 DIM LineSelection";
    public const string Planning = "14 DIM Placement";
    public const string References = "13 DIM References";
    public const string Creation = "15 DIM Creation";
    public const string Text = "15 DIM Text";

    internal static readonly string[] LineSnapshots =
    [
        Contour,
        Perim,
        Faces,
        Finish,
        CornerJoin,
        Weight,
        Offset,
        RoomMerge,
        Extend,
        SmallRoom,
        CrossMerge,
        DupRef,
        References,
        Planning,
    ];

    public static readonly string[] All = [.. LineSnapshots, Text];

    private static readonly DimStep[] _allSteps = (DimStep[])Enum.GetValues(typeof(DimStep));

    private static readonly string[] _former =
    [
        "17 DIM Analysis",
        "13 DIM Placement",
        "14 DIM References",
        "16 DIM Text",
        Creation,
        "16 DIM Analysis",
        "05 DIM Weight",
        "06 DIM Offset",
        "07 DIM RoomMerge",
        "08 DIM Extend",
        "09 DIM SmallRoom",
        "10 DIM CrossMerge",
        "11 DIM LineSelection",
        "12 DIM References",
        "13 DIM Text",
        "14 DIM Analysis",
        "16 DIM Lines",
        "13 DIM Lines",
        "13 DIM References",
        "14 DIM Text",
        "15 DIM Analysis",
        "03 DIM Finish",
        "04 DIM Weight",
        "05 DIM Offset",
        "06 DIM RoomMerge",
        "07 DIM Extend",
        "08 DIM SmallRoom",
        "09 DIM Faces",
        "07 DIM SmallRoom",
        "08 DIM Faces",
        "09 DIM Extend",
        "11 DIM Winner",
        "12 DIM DupRef",
        "07 DIM Faces",
        "08 DIM LongMerge",
        "09 DIM LongMerge",
        "09 DIM CrossMerge",
        "11 DIM Extend",
        "12 DIM Winner",
        "13 DIM DupRef",
        "15 DIM ExtendAfterMerge",
        "10 DIM Extend",
        "10 DIM Winner",
        "11 DIM DupRef",
        "04 DIM Gap",
        "10 DIM Continue",
        "06 DIM Extend",
        "07 DIM Offset",
        "08 DIM Weight",
        "08 DIM CrossMerge",
        "09 DIM Continue",
        "10 DIM Nested",
        "07 DIM CrossMerge",
        "10 DIM Opposite",
        "09 DIM Nested",
        "11 DIM Opposite",
        "09 DIM Holes",
        "10 DIM Holes",
        "10 DIM Shared",
        "11 DIM Nested",
        "11 DIM Holes",
        "11 DIM Shared",
        "12 DIM Opposite",
        "11 DIM Stage",
        "11 DIM Place",
        "11 DIM Proxy",
        "11 DIM Reject",
        "11 DIM Obstacle",
        "11 DIM Leader",
        "08 DIM Nested",
        "09 DIM Opposite",
        "11 DIM Continue",
        "12 DIM Shared",
        "12 DIM Extra",
        "13 DIM Extra",
        "13 DIM Cull",
        "09 DIM Winner",
        "12 DIM Extend",
        "16 DIM SmallWinner",
        "07 DIM SmallWinner",
        "05 DIM RoomMerge",
        "10 DIM LongMerge",
        "11 DIM CrossMerge",
    ];

    internal static readonly string[] Previous = [.. All, .. _former];

    internal static void EnsureAll(Document doc)
    {
        CategoryNameMap subCategories = doc.Settings.Categories
            .get_Item(BuiltInCategory.OST_Lines)
            .SubCategories;
        foreach (string style in All)
        {
            if (subCategories.Contains(style))
            {
                continue;
            }

            _ = DebugLineHelper.EnsureLineStyle(doc, style, GetColor(style));
            doc.Settings.Categories
                .get_Item(BuiltInCategory.OST_Lines)
                .SubCategories
                .get_Item(style)
                .SetLineWeight(5, GraphicsStyleType.Projection);
        }
    }

    internal static string GetLayerName(DimStep step)
        => step switch
        {
            DimStep.Contour => Contour,
            DimStep.Perim => Perim,
            DimStep.Finish => Finish,
            DimStep.CornerJoin => CornerJoin,
            DimStep.Weight => Weight,
            DimStep.RoomMerge => RoomMerge,
            DimStep.Offset => Offset,
            DimStep.SmallRoom => SmallRoom,
            DimStep.Faces => Faces,
            DimStep.CrossMerge => CrossMerge,
            DimStep.Extend => Extend,
            DimStep.DupRef => DupRef,
            DimStep.Planning => Planning,
            DimStep.Dimensions => References,
            DimStep.Creation => Text,
            _ => throw new ArgumentOutOfRangeException(nameof(step), step, "Шаг без слоя."),
        };

    internal static bool TryGetStep(string style, out DimStep step)
    {
        foreach (DimStep candidate in _allSteps)
        {
            if (GetLayerName(candidate) == style
                || DimensionSettingsCatalog.GetStageLogTitle(candidate).Equals(style, StringComparison.OrdinalIgnoreCase))
            {
                step = candidate;
                return true;
            }
        }

        if (style == Creation)
        {
            step = DimStep.Creation;
            return true;
        }

        step = default;
        return false;
    }

    internal static string GetStageTitle(string section)
        => TryGetStep(section, out DimStep step)
            ? DimensionSettingsCatalog.GetStageNumber(step) + " " + DimensionSettingsCatalog.GetStageLogTitle(step)
            : section;

    internal static Color GetColor(string style)
        => style switch
        {
            Contour => new Color(90, 90, 90),
            Perim => new Color(0, 0, 220),
            Finish => new Color(0, 170, 170),
            CornerJoin => new Color(150, 120, 0),
            Weight => new Color(180, 40, 40),
            RoomMerge => new Color(0, 110, 0),
            Offset => new Color(230, 120, 0),
            Faces => new Color(80, 70, 170),
            Extend => new Color(140, 40, 190),
            DupRef => new Color(40, 90, 140),
            Planning => new Color(100, 70, 200),
            References => new Color(150, 80, 20),
            CrossMerge => new Color(190, 0, 120),
            SmallRoom => new Color(70, 130, 180),
            Text => new Color(0, 170, 220),
            _ => new Color(200, 0, 0),
        };

    internal static Color GetColor(BoundaryWeight weight)
        => weight switch
        {
            BoundaryWeight.Insulation => new Color(230, 120, 0),
            BoundaryWeight.RoomHole => new Color(0, 150, 70),
            BoundaryWeight.Brickwork => new Color(180, 40, 40),
            BoundaryWeight.Auxiliary => new Color(0, 90, 220),
            _ => new Color(150, 150, 150),
        };
}
