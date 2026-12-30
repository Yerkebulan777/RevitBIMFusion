using Autodesk.Revit.DB;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Planning;

namespace AutoDimensionModule.TextLayout
{
    internal sealed class DimensionTextLayoutSession(LabelObstacles? obstacles = null)
    {
        private readonly LabelObstacles _obstacles = obstacles ?? new([]);
        private readonly TextLayoutPreparation<ElementId> _preparation = new(new RoomPointIndex<ElementId>());

        internal DimensionTextMetrics Metrics { get; } = new(100);

        internal LabelObstacles GetObstaclesForDirection(XYZ along) => _obstacles;

        internal TextLayoutPreparation<ElementId> GetPreparation() => _preparation;
    }
}

namespace AutoDimensionModule.Dimensions
{
    internal static class PlanLineDimensioner
    {
        internal readonly record struct PickedFace(TestReference Reference, XYZ[] Corners, long HostId, WitnessHost Host)
        {
            internal string StableKey { get; init; } = string.Empty;
            internal double ThicknessMm { get; init; }
            internal BoundaryWeight Weight { get; init; }
            internal DimLineMeasurement.Face ToMeasurementFace() => new(Corners, HostId, Host, Weight);
        }
    }

    internal sealed record TestReference(ElementId ElementId);
}
