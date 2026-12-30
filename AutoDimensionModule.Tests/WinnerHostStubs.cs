using Autodesk.Revit.DB;
using AutoDimensionModule.Lines;
using AutoDimensionModule.Planning;
using AutoDimensionModule.Rooms;
using AutoDimensionModule.Settings;
using AutoDimensionModule.TextLayout;

namespace AutoDimensionModule.Tests
{
    // Tests that change static DimensionThresholds (also through PairMinScoreScope) or read DimLineJournal.Lines belong here: nothing runs beside them.
    [Xunit.CollectionDefinition("DimLineJournal", DisableParallelization = true)]
    public sealed class DimLineJournalCollection;
}

namespace AutoDimensionModule.Journal
{
    internal static class DimLineJournal
    {
        internal static readonly string Dimensions = DimensionSettingsCatalog.GetStageLogTitle(DimStep.Dimensions);

        internal static List<string> Lines { get; } = [];

        internal static bool LogEnabled { get; set; } = true;

        internal static bool IsStageLogEnabled(string section) => LogEnabled;

        internal static void LogStageMessage(string section, string line)
        {
            if (IsStageLogEnabled(section))
            {
                Lines.Add(section + " " + line);
            }
        }

        internal static void LogStageMessageOnce(string section, string line) => LogStageMessage(section, line);

        internal static bool CornerJoinDebugEnabled { get; set; }

        internal static bool IsDebugEnabled(DimStep step) => step == DimStep.Rooms && CornerJoinDebugEnabled;
    }
}

namespace AutoDimensionModule.Selection
{
    internal sealed class DimensionReferenceCounter : IDimLineMeasurer
    {
        internal Func<DimLine, IReadOnlyList<DimLineMeasurement.Face>>? Faces { get; init; }

        internal static DimLineMeasurement.Face[] MergedEndFaces(DimLine line) => line.OwnBoundaryElementIds.Count == 1 ? [] :
        [
            new([RoomLineCornerJoin.GetPointAt(line.Span, line.AlongMin)], 901, WitnessHost.Crossing),
            new([RoomLineCornerJoin.GetPointAt(line.Span, line.AlongMax)], 902, WitnessHost.Crossing),
        ];

        internal int CollisionCount { get; init; }

        /// <summary>Face lists the caller supplied, one entry per call that did not leave collection to the measurer.</summary>
        internal List<IReadOnlyList<DimLineMeasurement.Face>> SuppliedFaces { get; } = [];

        public DimLine MeasureAndScoreLine(DimLine line, IReadOnlyList<DimLineMeasurement.Face>? faces = null)
        {
            Line? geometry = line.TryToLine(0, 1e-6);
            if (geometry is null)
            {
                return DimLineMeasurement.MeasureAndScoreLine(line, null, [], CollisionCount);
            }

            if (faces is not null)
            {
                SuppliedFaces.Add(faces);
                return DimLineMeasurement.MeasureAndScoreLine(line, geometry, faces, CollisionCount);
            }

            if (Faces is { } collect)
            {
                return DimLineMeasurement.MeasureAndScoreLine(line, geometry, collect(line), CollisionCount);
            }

            return line.WithScore([0, RevitUtils.Helpers.UnitManager.FootToMm(line.Length)], CollisionCount) with
            {
                ReferenceFaces = [.. line.ReferenceFaces.Distinct()],
                ReferenceAlongFt = [line.AlongMin, line.AlongMax],
            };
        }

        internal Func<DimLine, PairTextPacking.Result>? PackingResult { get; init; }

        public PairTextPacking.Result EvaluateTextPacking(DimLine line)
        {
            if (PackingResult is not null)
            {
                return PackingResult(line);
            }

            var metrics = new LabelMetrics(0.1, 0.3) { GlyphLift = 0.03 };
            int[] characters = Enumerable.Repeat(3, Math.Max(0, line.ReferenceAlongFt.Count - 1)).ToArray();
            var frame = new PairTextPacking.Frame(
                new(line.Direction.X, line.Direction.Y),
                new(line.ShiftNormal.X, line.ShiftNormal.Y));
            return PairTextPacking.PackTextRows(line.ReferenceAlongFt, frame, metrics, characters);
        }
    }
}

namespace AutoDimensionModule.Lines
{
    internal static class BoundaryWeightResolver
    {
        public static (BoundaryWeight Weight, string Why) ResolveWeightWithReason(Element? element, View view)
            => element switch
            {
                WeightedBoundaryElement weighted => (weighted.Weight, weighted.Why),
                null => (BoundaryWeight.Invisible, "hidden in view"),
                _ => (BoundaryWeight.Auxiliary, "not a wall: " + element.GetType().Name),
            };
    }

    internal sealed class WeightedBoundaryElement(BoundaryWeight weight, string why) : Element
    {
        internal BoundaryWeight Weight { get; } = weight;

        internal string Why { get; } = why;
    }
}
