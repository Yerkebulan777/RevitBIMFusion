using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;

namespace AutoDimensionModule.Services;

internal sealed class DimensionTextLayoutSession
{
    internal DimensionTextMetrics Metrics { get; } = new(100);
}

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
