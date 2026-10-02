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
    public const string RoomMerge = "05 DIM RoomMerge";
    public const string Offset = "06 DIM Offset";
    public const string Faces = "07 DIM Faces";
    public const string CrossMerge = "08 DIM CrossMerge";
    public const string Nested = "09 DIM Nested";
    public const string Opposite = "10 DIM Opposite";
    public const string Continue = "10 DIM Continue";
    public const string Winner = "11 DIM Winner";
    public const string Extend = "12 DIM Extend";
    public const string DupRef = "13 DIM DupRef";
    public const string Text = "15 DIM Text";

    internal static readonly string[] LineSnapshots =
    [
        Contour,
        Perim,
        Finish,
        Weight,
        RoomMerge,
        Offset,
        Faces,
        CrossMerge,
        Nested,
        Continue,
        Winner,
        Extend,
        DupRef,
    ];

    public static readonly string[] All = [.. LineSnapshots, Text];

    // Старые имена слоёв. Previous снимает их вместе с All; повтор имени безвреден.
    private static readonly string[] _former =
    [
        "04 DIM Gap",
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
        "10 DIM Extend",
        "10 DIM Opposite",
        "08 DIM Extend",
        "09 DIM Nested",
        "09 DIM Extend",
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
            DimStep.Faces => Faces,
            DimStep.CrossMerge => CrossMerge,
            DimStep.Nested => Nested,
            DimStep.Extend => Extend,
            DimStep.DupRef => DupRef,
            DimStep.Continue => Continue,
            DimStep.Opposite => Opposite,
            DimStep.Winner => Winner,
            DimStep.Text => Text,
            _ => throw new ArgumentOutOfRangeException(nameof(step), step, "Шаг без слоя."),
        };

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
            Extend => new Color(140, 40, 190),
            DupRef => new Color(40, 90, 140),
            Continue => new Color(110, 70, 20),
            CrossMerge => new Color(190, 0, 120),
            Winner => new Color(140, 60, 20),
            Nested => new Color(0, 120, 160),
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
