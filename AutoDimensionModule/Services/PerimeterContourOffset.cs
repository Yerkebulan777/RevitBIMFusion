using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class PerimeterContourOffset
{
    // Знак «наружу» уже в ShiftNormal: отступ — рост PerpOffset; Id сняты с грани до отступа.
    internal static IReadOnlyList<DimLine> Apply(IReadOnlyList<DimLine> contourLines)
    {
        double offset = UnitManager.MmToFoot(DimensionThresholds.PerimeterOffsetMm);
        return [.. contourLines.Select(line => line with { PerpOffset = line.PerpOffset + offset })];
    }
}
