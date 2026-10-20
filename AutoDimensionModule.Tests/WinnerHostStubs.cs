using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;

namespace AutoDimensionModule.Tests
{
    // Журнал общий для всех тестов: классы, которые его читают, идут последовательно.
    [Xunit.CollectionDefinition("DimLineJournal", DisableParallelization = true)]
    public sealed class DimLineJournalCollection;
}

namespace AutoDimensionModule.Core
{
    internal static class DimLineStyles
    {
        internal const string CrossMerge = "11 DIM CrossMerge";

        internal const string SmallRoom = "10 DIM SmallRoom";

        internal const string RoomMerge = "08 DIM RoomMerge";

        internal const string CornerJoin = "05 DIM CornerJoin";
    }

    internal static class DimLineJournal
    {
        internal static List<string> Lines { get; } = [];

        internal static void Note(string section, string line) => Lines.Add(section + " " + line);

        internal static bool CornerJoinDebugEnabled { get; set; }

        internal static bool AnalysisDebugEnabled { get; set; }

        internal static bool IsDebugEnabled(DimStep step) => step == DimStep.CornerJoin && CornerJoinDebugEnabled || step == DimStep.Analysis && AnalysisDebugEnabled;
    }
}

namespace AutoDimensionModule.Services
{
    // Faces включает полный production-замер; без него — отдельные факты старых сценариев склейки.
    internal sealed class DimensionReferenceCounter
    {
        internal Func<DimLine, IReadOnlyList<DimLineMeasurement.Face>>? Faces { get; init; }

        internal int CollisionCount { get; init; }

        internal DimLine Scored(DimLine line)
        {
            Line? geometry = line.TryToLine(0, 1e-6);
            if (geometry is null)
            {
                return DimLineMeasurement.Scored(line, null, [], CollisionCount);
            }

            if (Faces is { } collect)
            {
                return DimLineMeasurement.Scored(line, geometry, collect(line), CollisionCount);
            }

            // Старые сценарии склейки задают ключи отдельно от плотности и упаковки.
            return line.WithScore([], CollisionCount) with
            {
                ReferenceFaces = [.. line.ReferenceFaces.Distinct()],
                ReferenceAlongFt = [line.AlongMin, line.AlongMax],
            };
        }

        internal Dictionary<ElementId, PairTextPacking.Segment[]> RoomBoundaries { get; } = [];

        internal Func<DimLine, PairTextPacking.Result>? PackingResult { get; init; }

        internal PairTextPacking.Result Packing(DimLine line, PairTextPacking scorer, IReadOnlyList<PairTextPacking.Segment> boundary, IReadOnlyList<PairTextPacking.Segment> dimensionLines, bool includeForecast = false)
        {
            if (PackingResult is not null)
            {
                return PackingResult(line);
            }

            var metrics = new LabelMetrics(0.1, 0.3) { TextOffset = 0.03 };
            int[] characters = Enumerable.Repeat(3, Math.Max(0, line.ReferenceAlongFt.Count - 1)).ToArray();
            return scorer.Evaluate(line, metrics, RoomBoundaries, boundary, dimensionLines, characters, includeForecast);
        }
    }

    internal static class BoundaryWeightResolver
    {
        // Видимый не-Wall попадает в Auxiliary, как в настоящем резолвере, даже если это Grid.
        public static (BoundaryWeight Weight, string Why) ResolveWithWhy(Element? element, View view)
            => element switch
            {
                WeightedBoundaryElement weighted => (weighted.Weight, weighted.Why),
                null => (BoundaryWeight.Invisible, "скрыт на виде"),
                _ => (BoundaryWeight.Auxiliary, "не стена: " + element.GetType().Name),
            };
    }

    internal sealed class WeightedBoundaryElement(BoundaryWeight weight, string why) : Element
    {
        internal BoundaryWeight Weight { get; } = weight;

        internal string Why { get; } = why;
    }
}
