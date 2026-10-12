using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;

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
        internal const string LongMerge = "09 DIM LongMerge";

        internal const string CrossMerge = "10 DIM CrossMerge";

        internal const string Winner = "12 DIM Winner";

        internal const string SmallRoom = "07 DIM SmallRoom";
    }

    internal static class DimLineJournal
    {
        internal static List<string> Lines { get; } = [];

        internal static void Note(string section, string line) => Lines.Add(section + " " + line);

        internal static int NextId(params int[] from) => 0;
    }
}

namespace AutoDimensionModule.Services
{
    // Граней размера в тесте нет. Пустой список — тот же WithScore, что у счётчика без граней.
    internal sealed class DimensionReferenceCounter
    {
        private readonly bool _noFaces = true;

        internal DimLine Scored(DimLine line) => line.WithScore(_noFaces ? [] : [], 0);

        internal Func<DimLine, PairTextPacking.Result>? PackingResult { get; init; }

        internal PairTextPacking.Result Packing(DimLine line, PairTextPacking scorer, IReadOnlyList<PairTextPacking.Segment> boundary)
        {
            PairTextPacking.Result result = PackingResult?.Invoke(line) ?? new(0, 1, 1);
            return result;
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
