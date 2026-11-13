using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;

namespace AutoDimensionModule.Services;

internal sealed class DimensionReferenceCounter(View view, PlanLineDimensioner.GeometryCache cache, PlanHostSnapshot hosts, PlanViewRun run)
{
    private readonly Dictionary<(ElementId Type, double Length), int> _formattedCharacters = [];
    private LabelMetrics? _horizontalMetrics;
    private LabelMetrics? _verticalMetrics;
    private int[] _textCharacters = [];

    internal DimLine MeasureAndScoreLine(DimLine line, IReadOnlyList<PlanLineDimensioner.PickedFace>? faces = null, bool forMerge = false)
    {
        using Line? geometry = run.CreateLine(line);
        if (geometry is null)
        {
            return DimLineMeasurement.MeasureAndScoreLine(line, null, [], DimLineScore.WorstCollisions, forMerge);
        }

        IReadOnlyList<long> bound = RoomLineDimensionIdCollector.CollectBoundElementIds(line);
        faces ??= PlanLineDimensioner.CollectReferences(view, geometry, bound, cache);
        DimLineMeasurement.Face[] measuredFaces = [.. faces.Select(face => new DimLineMeasurement.Face(face.Corners, face.HostId, face.Host, face.Weight))];
        int collisions = hosts.CountCollisions(geometry.GetEndPoint(0), geometry.GetEndPoint(1), bound);
        return DimLineMeasurement.MeasureAndScoreLine(line, geometry, measuredFaces, collisions, forMerge);
    }

    internal PairTextPacking.Result EvaluateTextPacking(DimLine line, PairTextPacking scorer)
    {
        if (line.ReferenceAlongFt.Count < 2)
        {
            return default;
        }

        DimensionType type = run.GetDimensionType(line.Direction);
        bool horizontal = type.Id == run.HorizontalType.Id;
        LabelMetrics metrics = horizontal
            ? (_horizontalMetrics ??= CreatePackingMetrics(type))
            : (_verticalMetrics ??= CreatePackingMetrics(type));
        PrepareTextCharacterCounts(line.ReferenceAlongFt, type);
        var frame = new PairTextPacking.Frame(
            new(line.Direction.X, line.Direction.Y),
            new(line.ShiftNormal.X, line.ShiftNormal.Y),
            line.PerpOffset);
        return scorer.PackTextRows(line.ReferenceAlongFt, frame, metrics, _textCharacters);
    }

    private LabelMetrics CreatePackingMetrics(DimensionType type)
    {
        LabelMetrics metrics = DimensionTextMetrics.ReadFromDimensionType(type, view.Scale);
        return metrics.AnchoredAtLine(metrics.TextToLineDistance);
    }

    private void PrepareTextCharacterCounts(IReadOnlyList<double> references, DimensionType type)
    {
        int capacity = references.Count - 1;
        if (_textCharacters.Length < capacity)
        {
            int doubledSize = _textCharacters.Length * 2;
            int size = Math.Max(capacity, doubledSize);
            _textCharacters = new int[size];
        }

        double left = references[0];
        for (int i = 1; i < references.Count; i++)
        {
            double right = references[i];
            double length = right - left;
            if (length <= PairTextPacking.Tolerance)
            {
                continue;
            }

            _textCharacters[i - 1] = GetFormattedCharacterCount(type, length);
            left = right;
        }
    }

    private int GetFormattedCharacterCount(DimensionType type, double length)
    {
        var key = (type.Id, length);
        if (_formattedCharacters.TryGetValue(key, out int characters))
        {
            return characters;
        }

        using Units units = view.Document.GetUnits();
        using FormatOptions format = type.GetUnitsFormatOptions();
        using var options = new FormatValueOptions();
        options.SetFormatOptions(format);
#if REVIT2019
        string text = UnitFormatUtils.Format(units, UnitType.UT_Length, length, false, false, options);
        const int extraCharacters = 0;
#else
        string text = UnitFormatUtils.Format(units, SpecTypeId.Length, length, false, options);
        int extraCharacters = type.Prefix.Length + type.Suffix.Length;
#endif
        characters = text.Length + extraCharacters;
        _formattedCharacters[key] = characters;
        return characters;
    }

}
