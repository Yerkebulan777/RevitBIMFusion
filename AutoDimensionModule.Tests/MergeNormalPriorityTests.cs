using Autodesk.Revit.DB;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services;
using RevitUtils.Helpers;
using Xunit;

namespace AutoDimensionModule.Tests;

[Collection("DimLineJournal")]
public sealed class MergeNormalPriorityTests
{
    [Theory]
    [InlineData(1499, 4000, false)]
    [InlineData(1500, 4000, false)]
    [InlineData(1501, 4000, true)]
    [InlineData(1501, 1501, true)]
    [InlineData(1499, 1000, true)]
    [InlineData(1500, 1500, true)]
    [InlineData(0, 0, true)]
    // Вверх/влево глубже 1500 мм — туда; иначе больший зазор, равенство — нормаль рамы. Стен нет — глубина ∞, вверх/влево.
    public void OpposingMergePrefersUpLeftWhenDeepElseLargerMidpointGap(int preferredDepthMm, int otherDepthMm, bool prefers)
    {
        using var pairMin = new PairMinScoreScope();
        foreach (bool vertical in new[] { false, true })
        {
            foreach (bool reverse in new[] { false, true })
            {
                XYZ direction = vertical ? XYZ.BasisY : XYZ.BasisX;
                XYZ preferred = vertical ? XYZ.BasisX.Negate() : XYZ.BasisY;
                DimLine first = Line(1, direction, preferred, 0, 1000);
                DimLine second = Line(2, direction, preferred.Negate(), 1000, 2000);
                PlanWallAxes.Axis[] walls = preferredDepthMm == 0 ? [] :
                [
                    new(direction * Mm(-1000) + preferred * Mm(preferredDepthMm), direction, Mm(4000), 0, 100),
                    new(direction * Mm(-1000) - preferred * Mm(otherDepthMm), direction, Mm(4000), 0, 101),
                ];
                var context = new DimLineContext(new View(), new DimensionReferenceCounter(), [], walls, new TraceIds());

                DimLine merged = Assert.Single(RoomLineMerger.Merge(reverse ? [second, first] : [first, second], context));

                bool priority = preferredDepthMm == 0 || preferredDepthMm > 1500;
                bool tied = !priority && preferredDepthMm == otherDepthMm;
                Assert.Equal(tied ? (reverse ? -1 : 1) : prefers ? 1 : -1, merged.ShiftNormal.DotProduct(preferred), 6);
                Assert.Equal(0, merged.PerpOffset, 6);
                Assert.Equal(2000, UnitManager.FootToWholeMm(merged.Length));
            }
        }
    }

    // Общая грань двух линий (SharedFaces = 1), как у отрезков одной стены: без неё пара не набирает минимум 5.
    private static DimLine Line(int trace, XYZ direction, XYZ normal, int fromMm, int toMm)
        => new(direction, normal, Mm(fromMm), Mm(toMm), 0, [])
        {
            TraceId = trace,
            Weight = BoundaryWeight.Brickwork,
            OwnBoundaryElementIds = [new ElementId(trace)],
            ReferenceFaces = [new FaceKey(900, 0, 0, 0)],
        };

    private static double Mm(double value) => UnitManager.MmToFoot(value);
}