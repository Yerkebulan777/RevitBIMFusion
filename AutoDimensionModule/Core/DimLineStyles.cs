using Autodesk.Revit.DB;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Core;

/// <summary>Подкатегории «Линии»: снимки DimLine и контур эталона текста.</summary>
public static class DimLineStyles
{
    public const string Contour = "01 DIM Contour";
    public const string Perim = "02 DIM Perim";
    public const string Finish = "03 DIM Finish";
    public const string Gap = "04 DIM Gap";
    public const string RoomMerge = "05 DIM RoomMerge";
    public const string Offset = "06 DIM Offset";
    public const string CrossMerge = "07 DIM CrossMerge";
    public const string Nested = "08 DIM Nested";
    public const string Extend = "09 DIM Extend";
    public const string Holes = "10 DIM Holes";
    public const string Shared = "11 DIM Shared";
    public const string Extra = "12 DIM Extra";
    public const string Text = "15 DIM Text";

    internal static readonly string[] LineSnapshots =
    [
        Contour,
        Perim,
        Finish,
        Gap,
        RoomMerge,
        Offset,
        CrossMerge,
        Nested,
        Extend,
        Holes,
        Shared,
        Extra,
    ];

    public static readonly string[] All = [.. LineSnapshots, Text];

    // Старые имена слоёв. Следующий прогон снимает их линии.
    internal static readonly string[] Retired =
    [
        "07 DIM Extend",
        "08 DIM CrossMerge",
        "08 DIM Extend",
        "09 DIM Nested",
        "09 DIM Holes",
        "10 DIM Shared",
        "11 DIM Nested",
        "11 DIM Stage",
        "11 DIM Place",
        "11 DIM Proxy",
        "11 DIM Reject",
        "11 DIM Obstacle",
        "11 DIM Leader",
        "13 DIM Cull",
    ];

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

    internal static Color ColorOf(string style)
        => style switch
        {
            Contour => new Color(90, 90, 90),
            Perim => new Color(0, 0, 220),
            Finish => new Color(0, 170, 170),
            Gap => new Color(0, 150, 70),
            RoomMerge => new Color(0, 110, 0),
            Offset => new Color(230, 120, 0),
            Extend => new Color(140, 40, 190),
            CrossMerge => new Color(190, 0, 120),
            Holes => new Color(220, 80, 0),
            Shared => new Color(160, 150, 0),
            Nested => new Color(0, 70, 170),
            Extra => new Color(120, 80, 40),
            Text => new Color(0, 255, 0),
            _ => new Color(200, 0, 0),
        };
}
