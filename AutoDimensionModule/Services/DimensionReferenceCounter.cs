using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;
using GeometryUtils;

namespace AutoDimensionModule.Services;

internal sealed class DimensionReferenceCounter(View view, PlanLineDimensioner.GeometryCache cache, PlanHostSnapshot hosts, PlanViewRun run, IReadOnlyList<TextOutline> foreignText) : IDimLineMeasurer
{
    private const double ForeignCellFt = 5;
    private readonly Dictionary<(ElementId Type, double Length), int> _formattedCharacters = [];
    private LabelMetrics? _horizontalMetrics;
    private LabelMetrics? _verticalMetrics;
    private readonly LabelQuad[] _foreignQuads = [.. foreignText.Select(static text => text.ToQuad())];
    private PlanXyIndex? _foreignIndex;
    private readonly Dictionary<LabelPoint, HostFrames> _hostFrames = [];
    private int[] _textCharacters = [];

    public DimLine MeasureAndScoreLine(DimLine line, IReadOnlyList<DimLineMeasurement.Face>? faces = null)
    {
        using Line? geometry = run.CreateLine(line);
        if (geometry is null)
        {
            return DimLineMeasurement.MeasureAndScoreLine(line, null, [], DimLineScore.WorstCollisions);
        }

        IReadOnlyList<long> bound = RoomLineDimensionIdCollector.CollectBoundElementIds(line);
        IReadOnlyList<DimLineMeasurement.Face> measuredFaces = faces
            ?? [.. PlanLineDimensioner.CollectReferences(view, geometry, bound, cache).Select(static face => face.ToMeasurementFace())];
        XYZ start = geometry.GetEndPoint(0);
        XYZ end = geometry.GetEndPoint(1);
        double height = 0;
        int collisions = 0;
        if (!line.ShiftNormal.IsZeroLength())
        {
            height = GetPackingMetrics(run.GetDimensionType(line.Direction)).Height;
            LabelQuad outline = DimLineCrowding.Outline(
                new LabelPoint(start.X, start.Y),
                new LabelPoint(end.X, end.Y),
                new LabelPoint(line.ShiftNormal.X, line.ShiftNormal.Y),
                height);
            collisions = CountHostHits(outline, line.Direction, [.. bound]) + CountForeignTextHits(outline);
        }

        DimLine measured = DimLineMeasurement.MeasureAndScoreLine(line, geometry, measuredFaces, collisions);
        return measured with { Score = measured.Score!.Value with { OutlineHeightFt = height } };
    }

    // Wall and column footprints the outline overlaps; the measured hosts and a host with several footprints count once.
    private int CountHostHits(LabelQuad outline, XYZ direction, HashSet<long> bound)
    {
        XYZ axis = VectorHelper.CanonicalPlanAxis(direction);
        var key = new LabelPoint(axis.X, axis.Y);
        if (!_hostFrames.TryGetValue(key, out HostFrames? frames))
        {
            List<(long HostId, LabelQuad Frame)> collected = hosts.CollectHostFrames(axis);
            LabelQuad[] quads = [.. collected.Select(static item => item.Frame)];
            frames = new([.. collected.Select(static item => item.HostId)], quads, PlanXyIndex.FromQuads(quads, ForeignCellFt));
            _hostFrames.Add(key, frames);
        }

        return DimLineCrowding.CountOutlineHits(outline, frames.Quads, frames.Index, i => bound.Contains(frames.Ids[i]) ? null : frames.Ids[i]);
    }

    private int CountForeignTextHits(LabelQuad outline)
    {
        PlanXyIndex index = _foreignIndex ??= PlanXyIndex.FromQuads(_foreignQuads, ForeignCellFt);
        return DimLineCrowding.CountOutlineHits(outline, _foreignQuads, index);
    }

    private sealed record HostFrames(long[] Ids, LabelQuad[] Quads, PlanXyIndex Index);

    public PairTextPacking.Result EvaluateTextPacking(DimLine line, PairTextPacking scorer)
    {
        if (line.ReferenceAlongFt.Count < 2)
        {
            return default;
        }

        DimensionType type = run.GetDimensionType(line.Direction);
        LabelMetrics metrics = GetPackingMetrics(type);
        PrepareTextCharacterCounts(line.ReferenceAlongFt, type);
        var frame = new PairTextPacking.Frame(
            new(line.Direction.X, line.Direction.Y),
            new(line.ShiftNormal.X, line.ShiftNormal.Y),
            line.PerpOffset);
        return scorer.PackTextRows(line.ReferenceAlongFt, frame, metrics, _textCharacters);
    }

    private LabelMetrics GetPackingMetrics(DimensionType type) => type.Id == run.HorizontalType.Id
        ? (_horizontalMetrics ??= CreatePackingMetrics(type))
        : (_verticalMetrics ??= CreatePackingMetrics(type));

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
