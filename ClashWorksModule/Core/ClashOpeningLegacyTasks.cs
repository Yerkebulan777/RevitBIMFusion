namespace ClashWorksModule.Core;

/// <summary>
/// The GloryHole task families that earlier plugin builds placed. The bundled family replaced them
/// (Revit 2023+); the names are kept only so a placed legacy task is recognized instead of placing a second,
/// overlapping task. Legacy tasks are never updated or merged.
/// </summary>
internal static class ClashOpeningLegacyTasks
{
    public const string WallRectangular = "Пересечение_Стена_Прямоугольное";
    public const string WallRound = "Пересечение_Стена_Круглое";
    public const string SlabRectangular = "Пересечение_Плита_Прямоугольное";
    public const string SlabRound = "Пересечение_Плита_Круглое";

    public static bool IsLegacyFamilyName(string familyName) =>
        familyName is WallRectangular or WallRound or SlabRectangular or SlabRound;
}
