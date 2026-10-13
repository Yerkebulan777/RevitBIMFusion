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
        internal const string CrossMerge = "09 DIM CrossMerge";

        internal const string Winner = "11 DIM Winner";

        internal const string SmallRoom = "07 DIM SmallRoom";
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

        internal Func<DimLine, PairTextPacking.Result>? PackingResult { get; init; }

        internal PairTextPacking.Result Packing(DimLine line, PairTextPacking scorer, IReadOnlyList<PairTextPacking.Segment> boundary)
        {
            if (PackingResult is not null)
            {
                return PackingResult(line);
            }

            if (line.ReferenceAlongFt.Count < 2)
            {
                return new(0, 1, 1);
            }

            var frame = new PairTextPacking.Frame(
                new(line.Direction.X, line.Direction.Y),
                new(line.ShiftNormal.X, line.ShiftNormal.Y),
                line.PerpOffset);
            var metrics = new LabelMetrics(0.1, 0.3) { TextOffset = 0.03 };
            int[] characters = Enumerable.Repeat(3, line.ReferenceAlongFt.Count - 1).ToArray();
            PairTextPacking.Result packing = scorer.Evaluate(line.ReferenceAlongFt, frame, metrics, [], characters);
            return packing.Rows == 0
                ? new(0, 1, 1)
                : packing with { WallBuffer = scorer.WallBuffer(frame, metrics, boundary, packing.Rows) };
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
