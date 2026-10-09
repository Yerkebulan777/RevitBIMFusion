using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

/// <summary>Подкатегории «Линии»: снимки DimLine и контур эталона текста.</summary>
public static class DimLineStyles
{
    public const string Contour = "01 DIM Contour";
    public const string Perim = "02 DIM Perim";
    public const string Finish = "03 DIM Finish";
    public const string Weight = "04 DIM Weight";
    public const string Offset = "05 DIM Offset";
    public const string RoomMerge = "06 DIM RoomMerge";
    public const string SmallRoom = "07 DIM SmallRoom";
    public const string Faces = "08 DIM Faces";
    public const string LongMerge = "09 DIM LongMerge";
    public const string CrossMerge = "10 DIM CrossMerge";
    public const string Extend = "11 DIM Extend";
    public const string Winner = "12 DIM Winner";
    public const string DupRef = "13 DIM DupRef";
    public const string Text = "15 DIM Text";

    internal static readonly string[] LineSnapshots =
    [
        Contour,
        Perim,
        Finish,
        Weight,
        Offset,
        RoomMerge,
        SmallRoom,
        Faces,
        LongMerge,
        CrossMerge,
        Extend,
        Winner,
        DupRef,
    ];

    public static readonly string[] All = [.. LineSnapshots, Text];

    // Старые имена слоёв. Previous снимает их вместе с All; повтор имени безвреден.
    private static readonly string[] _former =
    [
        "07 DIM Faces",
        "08 DIM LongMerge",
        "09 DIM Extend",
        "10 DIM Winner",
        "11 DIM DupRef",
        "13 DIM Text",
        "04 DIM Gap",
        "10 DIM Continue",
        "06 DIM Extend",
        "07 DIM Offset",
        "08 DIM Weight",
        "08 DIM CrossMerge",
        "09 DIM Continue",
        "10 DIM Nested",
        "10 DIM CrossMerge",
        "07 DIM Extend",
        "09 DIM CrossMerge",
        "07 DIM CrossMerge",
        "10 DIM Opposite",
        "08 DIM Extend",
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
        "11 DIM Extend",
        "12 DIM DupRef",
        "12 DIM Shared",
        "12 DIM Extra",
        "13 DIM Extra",
        "13 DIM Cull",
        "14 DIM Text",
        "09 DIM Winner",
        "10 DIM Extend",
        "11 DIM Winner",
        "12 DIM Extend",
        "13 DIM DupRef",
        "15 DIM Text",
        "08 DIM Faces",
        "09 DIM LongMerge",
        "16 DIM SmallWinner",
        "07 DIM SmallWinner",
        "05 DIM RoomMerge",
        "06 DIM Offset",
        "09 DIM Faces",
        "10 DIM LongMerge",
        "11 DIM CrossMerge",
    ];

    // Distinct: «15 DIM Text» и пр. уже в All; повтор в _former безвреден, но не раздувает Previous.
    internal static readonly string[] Previous = [.. All.Concat(_former).Distinct(StringComparer.Ordinal)];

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

            _ = DebugLineHelper.EnsureLineStyle(doc, style, ColorOf(style));
            doc.Settings.Categories
                .get_Item(BuiltInCategory.OST_Lines)
                .SubCategories
                .get_Item(style)
                .SetLineWeight(5, GraphicsStyleType.Projection);
        }
    }

    internal static string Of(DimStep step)
        => step switch
        {
            DimStep.Contour => Contour,
            DimStep.Perim => Perim,
            DimStep.Finish => Finish,
            DimStep.Weight => Weight,
            DimStep.RoomMerge => RoomMerge,
            DimStep.Offset => Offset,
            DimStep.SmallRoom => SmallRoom,
            DimStep.Faces => Faces,
            DimStep.LongMerge => LongMerge,
            DimStep.CrossMerge => CrossMerge,
            DimStep.Extend => Extend,
            DimStep.DupRef => DupRef,
            DimStep.Winner => Winner,
            DimStep.Text => Text,
            _ => throw new ArgumentOutOfRangeException(nameof(step), step, "Шаг без слоя."),
        };

    // Имя этапа в логе — подпись из Settings, без номера слоя. Не слой этапа («Размеры», «Веса») — как есть.
    internal static string StageName(string section)
    {
        foreach (DimStep step in Enum.GetValues(typeof(DimStep)).Cast<DimStep>())
        {
            // Dimensions и Analysis — без слоя, Of их не знает.
            if (step is DimStep.Dimensions or DimStep.Analysis)
            {
                continue;
            }

            if (Of(step) == section)
            {
                return DimensionSettingsCatalog.Title(step);
            }
        }

        return section;
    }

    internal static Color ColorOf(string style)
        => style switch
        {
            Contour => new Color(90, 90, 90),
            Perim => new Color(0, 0, 220),
            Finish => new Color(0, 170, 170),
            Weight => new Color(180, 40, 40),
            RoomMerge => new Color(0, 110, 0),
            Offset => new Color(230, 120, 0),
            Faces => new Color(80, 70, 170),
            LongMerge => new Color(210, 90, 40),
            Extend => new Color(140, 40, 190),
            DupRef => new Color(40, 90, 140),
            CrossMerge => new Color(190, 0, 120),
            Winner => new Color(140, 60, 20),
            SmallRoom => new Color(70, 130, 180),
            Text => new Color(0, 255, 0),
            _ => new Color(200, 0, 0),
        };

    // Снимок этапа задаёт слой. Цвет линии на всех снимках — вес.
    internal static Color ColorOf(BoundaryWeight weight)
        => weight switch
        {
            BoundaryWeight.Insulation => new Color(230, 120, 0),
            BoundaryWeight.RoomHole => new Color(0, 150, 70),
            BoundaryWeight.Brickwork => new Color(180, 40, 40),
            BoundaryWeight.Auxiliary => new Color(0, 90, 220),
            _ => new Color(150, 150, 150),
        };
}
