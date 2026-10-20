using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;

namespace AutoDimensionModule.Services;

// Те же грани, что уйдут в NewDimension.
internal sealed class DimensionReferenceCounter(View view, PlanLineDimensioner.GeometryCache cache, PlanHostSnapshot hosts, PlanViewRun run)
{
    private readonly Dictionary<ElementId, PairTextPacking.Segment[]> _roomBoundaries = [];
    private readonly Dictionary<(ElementId Type, double Length), int> _formattedCharacters = [];
    private LabelMetrics? _horizontalMetrics;
    private LabelMetrics? _verticalMetrics;
    private int[] _textCharacters = [];

    // Плотность — по положениям граней вдоль линии, не по их числу.
    internal DimLine Scored(DimLine line, IReadOnlyList<PlanLineDimensioner.PickedFace>? faces = null)
    {
        using Line? geometry = run.ToLine(line);
        if (geometry is null)
        {
            return DimLineMeasurement.Scored(line, null, [], DimLineScore.WorstCollisions);
        }

        faces ??= PlanLineDimensioner.CollectReferences(
            view, geometry, RoomLineDimensionIdCollector.CollectBoundElementIds(line), cache);
        DimLineMeasurement.Face[] measuredFaces = [.. faces.Select(static face => new DimLineMeasurement.Face(face.Corners, face.HostId, face.Host))];
        return DimLineMeasurement.Scored(line, geometry, measuredFaces, hosts.CollisionCount(geometry.GetEndPoint(0), geometry.GetEndPoint(1)));
    }

    internal void RegisterRoomBoundary(ElementId room, IReadOnlyList<List<XYZ>> loops)
    {
        var boundary = new List<PairTextPacking.Segment>();
        foreach (List<XYZ> loop in loops)
        {
            for (int i = 0; i < loop.Count; i++)
            {
                XYZ start = loop[i];
                XYZ end = loop[(i + 1) % loop.Count];
                var flatStart = new LabelPoint(start.X, start.Y);
                var flatEnd = new LabelPoint(end.X, end.Y);
                boundary.Add(new(flatStart, flatEnd));
            }
        }

        _roomBoundaries[room] = [.. boundary];
    }

    internal PairTextPacking.Result Packing(DimLine line, PairTextPacking scorer, IReadOnlyList<PairTextPacking.Segment> fallback, IReadOnlyList<PairTextPacking.Segment> dimensionLines, bool includeForecast = false)
    {
        if (line.ReferenceAlongFt.Count < 2)
        {
            return default;
        }

        DimensionType type = run.TypeFor(line.Direction);
        bool horizontal = type.Id == run.HorizontalType.Id;
        LabelMetrics metrics = horizontal
            ? (_horizontalMetrics ??= PackingMetrics(type))
            : (_verticalMetrics ??= PackingMetrics(type));
        PrepareCharacters(line.ReferenceAlongFt, type);
        return scorer.Evaluate(line, metrics, _roomBoundaries, fallback, dimensionLines, _textCharacters, includeForecast);
    }

    private LabelMetrics PackingMetrics(DimensionType type)
    {
        LabelMetrics metrics = DimensionTextMetrics.FromDimensionType(type, view.Scale);
        using Parameter? parameter = type.get_Parameter(BuiltInParameter.TEXT_DIST_TO_LINE);
        double offset = (parameter?.AsDouble() ?? 0) * view.Scale;
        return metrics.WithTextOffset(offset);
    }

    private void PrepareCharacters(IReadOnlyList<double> references, DimensionType type)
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

            _textCharacters[i - 1] = FormattedCharacters(type, length);
            left = right;
        }
    }

    private int FormattedCharacters(DimensionType type, double length)
    {
        var key = (type.Id, length);
        if (_formattedCharacters.TryGetValue(key, out int characters))
        {
            return characters;
        }

        // Форматируется только новая длина; упаковка читает готовые числа символов.
        using Units units = view.Document.GetUnits();
        using FormatOptions format = type.GetUnitsFormatOptions();
        using var options = new FormatValueOptions();
        options.SetFormatOptions(format);
#if REVIT2019
        string text = UnitFormatUtils.Format(units, UnitType.UT_Length, length, false, false, options);
        // Префикс и суффикс типа появились в API Revit 2022.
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
