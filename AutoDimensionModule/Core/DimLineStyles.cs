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
    public const string Weight = "08 DIM Weight";
    public const string Nested = "09 DIM Nested";
    public const string Extend = "10 DIM Extend";
    public const string Holes = "11 DIM Holes";
    public const string Shared = "12 DIM Shared";
    public const string Extra = "13 DIM Extra";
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
        Weight,
        Nested,
        Extend,
        Holes,
        Shared,
        Extra,
    ];

    public static readonly string[] All = [.. LineSnapshots, Text];

    // Имена слоёв прошлых прогонов. Текущий All вычитается: номер может вернуться
    // (09 Nested снова живой) и не должен попасть в снятие.
    private static readonly string[] _former =
    [
        "07 DIM Extend",
        "08 DIM CrossMerge",
        "08 DIM Extend",
        "08 DIM Nested",
        "09 DIM Nested",
        "09 DIM Extend",
        "09 DIM Holes",
        "10 DIM Holes",
        "10 DIM Shared",
        "11 DIM Nested",
        "11 DIM Shared",
        "11 DIM Stage",
        "11 DIM Place",
        "11 DIM Proxy",
        "11 DIM Reject",
        "11 DIM Obstacle",
        "11 DIM Leader",
        "12 DIM Extra",
        "13 DIM Cull",
    ];

    internal static readonly string[] Retired = ExceptLive(_former);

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
            DimStep.Gap => Gap,
            DimStep.RoomMerge => RoomMerge,
            DimStep.Offset => Offset,
            DimStep.CrossMerge => CrossMerge,
            DimStep.Weight => Weight,
            DimStep.Nested => Nested,
            DimStep.Extend => Extend,
            DimStep.Holes => Holes,
            DimStep.Shared => Shared,
            DimStep.Extra => Extra,
            _ => throw new ArgumentOutOfRangeException(nameof(step), step, "Шаг без слоя."),
        };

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
            Weight => new Color(180, 40, 40),
            Holes => new Color(220, 80, 0),
            Shared => new Color(160, 150, 0),
            Nested => new Color(0, 70, 170),
            Extra => new Color(120, 80, 40),
            Text => new Color(0, 255, 0),
            _ => new Color(200, 0, 0),
        };

    private static string[] ExceptLive(string[] former)
    {
        var live = new HashSet<string>(All);
        var retired = new List<string>(former.Length);
        foreach (string name in former)
        {
            if (!live.Contains(name))
            {
                retired.Add(name);
            }
        }

        return [.. retired];
    }
}
