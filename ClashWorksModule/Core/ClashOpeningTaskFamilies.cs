namespace ClashWorksModule.Core;

/// <summary>
/// The level-based task families whose placed instances ClashWorks recognizes before placing a new task:
/// the one shipped with the plugin and GloryHole's.
/// </summary>
internal static class ClashOpeningTaskFamilies
{
    /// <summary>Shipped with the plugin and loaded on placement (Revit 2023 and newer); one family for walls and slabs.</summary>
    public const string BundledName = "Задание на отверстие";

    private const string WallRectangular = "Пересечение_Стена_Прямоугольное";
    private const string WallRound = "Пересечение_Стена_Круглое";
    private const string SlabRectangular = "Пересечение_Плита_Прямоугольное";
    private const string SlabRound = "Пересечение_Плита_Круглое";

    private static readonly string[] Wall = [BundledName, WallRectangular, WallRound];
    private static readonly string[] Slab = [BundledName, SlabRectangular, SlabRound];

    /// <summary>GloryHole's rectangular family for this host kind: what is placed when the bundled family is unavailable.</summary>
    public static string LegacyName(bool isWall) => isWall ? WallRectangular : SlabRectangular;

    /// <summary>Family names to look for in the model among the tasks of this host kind (wall or slab).</summary>
    public static string[] Names(bool isWall) => isWall ? Wall : Slab;

    public static bool IsRound(string familyName) => familyName == WallRound || familyName == SlabRound;
}
