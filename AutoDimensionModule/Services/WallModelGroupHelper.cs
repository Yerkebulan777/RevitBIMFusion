using Autodesk.Revit.DB;
using Nice3point.Revit.Extensions;

namespace AutoDimensionModule.Services;

/// <summary>
/// Классификация стен по типовому параметру «Группа модели» (<see cref="WallType"/>).
/// Заменяет прежнюю проверку <c>MaterialFunctionAssignment</c> по слою <c>CompoundStructure</c>.
/// </summary>
public static class WallModelGroupHelper
{
    private const string ParameterName = "Группа модели";

    public const string TemporaryStructuresGroup = "Временные конструкции";
    public const string InsulationGroup = "Утеплители";
    public const string CurtainWallGroup = "Витражи";

    public static bool IsInsulationWall(Wall wall) => HasModelGroup(wall, InsulationGroup);

    public static bool IsTemporaryStructureWall(Wall wall) => HasModelGroup(wall, TemporaryStructuresGroup);

    public static bool IsCurtainWall(Wall wall) => HasModelGroup(wall, CurtainWallGroup);

    /// <summary>Точное сравнение значения параметра «Группа модели» типа стены с заданной группой.</summary>
    private static bool HasModelGroup(Wall wall, string group) =>
        wall.WallType?.FindParameter(ParameterName)?.AsString() == group;
}
