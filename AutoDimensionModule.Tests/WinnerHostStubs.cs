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
        internal const string CrossMerge = "10 DIM CrossMerge";

        internal const string SmallRoom = "09 DIM SmallRoom";
    }

    internal static class DimLineJournal
    {
        internal static List<string> Lines { get; } = [];

        internal static void Note(string section, string line) => Lines.Add(section + " " + line);
    }
}

namespace AutoDimensionModule.Services
{
    // Граней размера в тесте нет, поэтому опоры — концы отрезка: упаковке текста есть что считать.
    // Вес и плотность — тот же WithScore, что у счётчика без граней.
    internal sealed class DimensionReferenceCounter
    {
        private readonly bool _noFaces = true;

        internal DimLine Scored(DimLine line)
            => line.WithScore(_noFaces ? [] : [], 0) with
            {
                ReferenceAlongFt = line.AlongMax - line.AlongMin > PairTextPacking.Tolerance
                    ? [line.AlongMin, line.AlongMax]
                    : [],
            };

        internal Dictionary<ElementId, PairTextPacking.Segment[]> RoomBoundaries { get; } = [];

        internal Func<DimLine, PairTextPacking.Result>? PackingResult { get; init; }

        internal PairTextPacking.Result Packing(DimLine line, PairTextPacking scorer, IReadOnlyList<PairTextPacking.Segment> boundary, IReadOnlyList<PairTextPacking.Segment> dimensionLines)
        {
            if (PackingResult is not null)
            {
                return PackingResult(line);
            }

            var metrics = new LabelMetrics(0.1, 0.3) { TextOffset = 0.03 };
            int[] characters = Enumerable.Repeat(3, Math.Max(0, line.ReferenceAlongFt.Count - 1)).ToArray();
            return scorer.Evaluate(line, metrics, RoomBoundaries, boundary, dimensionLines, characters);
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
