using Autodesk.Revit.DB;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Tests;

/// <summary>Общие тестовые билдеры: мм → футы и ось стены в плане. Были копиями в каждом файле тестов.</summary>
internal static class TestUnits
{
    internal static double Mm(double millimeters) => UnitManager.MmToFoot(millimeters);

    internal static PlanWallAxes.Axis Wall(double y, long id) => new(new XYZ(0, Mm(y), 0), XYZ.BasisX, Mm(10000), 0, id);
}
