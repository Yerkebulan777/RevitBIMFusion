using Autodesk.Revit.DB;

namespace AutoDimensionModule.Services;

internal static class DebugWorksets
{
    public const string PlacedOutlineName = "11 DIM Place";

    public static readonly Color PlacedOutlineColor = new(0, 200, 0);

    public static readonly string[] DebugStyleNames = [PlacedOutlineName];
}
