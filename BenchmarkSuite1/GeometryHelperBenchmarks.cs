using Autodesk.Revit.DB;
using BenchmarkDotNet.Attributes;
using Microsoft.VSDiagnostics;
using RevitUtils.Helpers;

namespace RevitUtils.Benchmarks;

[CPUUsageDiagnoser]
public class GeometryHelperBenchmarks
{
    private IList<Curve> _curves = [];

    [GlobalSetup]
    public void Setup()
    {
        XYZ p1 = new(0, 0, 0);
        XYZ p2 = new(10, 0, 0);
        XYZ p3 = new(10, 5, 0);
        XYZ p4 = new(0, 5, 0);

        _curves = new List<Curve>
        {
            Line.CreateBound(p1, p2),
            Line.CreateBound(p2, p3),
            Line.CreateBound(p3, p4),
            Line.CreateBound(p4, p1)
        };
    }

    [Benchmark]
    public IList<Curve> SortCurvesContiguous()
    {
        return GeometryHelper.SortCurvesContiguous(_curves);
    }
}