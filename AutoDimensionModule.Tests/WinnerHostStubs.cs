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
        internal const string LongMerge = "10 DIM LongMerge";

        internal const string CrossMerge = "11 DIM CrossMerge";

        internal const string Winner = "12 DIM Winner";

        internal const string SmallWinner = "07 DIM SmallWinner";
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

    internal DimLine Scored(DimLine line) => line.WithScore(_noFaces ? [] : []);
    }

    internal static class BoundaryWeightResolver
    {
        public static (BoundaryWeight Weight, string Why) ResolveWithWhy(Element? element, View view)
            => (BoundaryWeight.Invisible, "скрыт на виде");
    }
}
