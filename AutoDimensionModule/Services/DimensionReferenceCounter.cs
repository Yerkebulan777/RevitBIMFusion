using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;
using GeometryUtils;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

// Те же грани, что уйдут в NewDimension.
internal sealed class DimensionReferenceCounter(View view, PlanLineDimensioner.GeometryCache cache, PlanHostSnapshot hosts)
{
    private readonly Dictionary<ElementId, PairTextPacking.Segment[]> _roomBoundaries = [];
    private readonly Dictionary<(ElementId Type, double Length), int> _formattedCharacters = [];
    private LabelMetrics? _horizontalMetrics;
    private LabelMetrics? _verticalMetrics;
    private int[] _textCharacters = [];

    // Плотность — по положениям граней вдоль линии, не по их числу.
    internal DimLine Scored(DimLine line)
    {
        using Line? geometry = line.TryToLine(PlanDimensionSettings.CutZ);
        if (geometry is null)
        {
            // Геометрии нет — коллизии неизвестны, считаем худшими: линия не получает лучший балл k.
            return line.WithScore([], DimLineScore.WorstCollisions) with { ReferenceAlongFt = [] };
        }

        XYZ origin = geometry.GetEndPoint(0);
        XYZ direction = geometry.Direction;
        int collisions = hosts.CollisionCount(origin, geometry.GetEndPoint(1));
        List<PlanLineDimensioner.PickedFace> faces = PlanLineDimensioner.CollectReferences(
            view, geometry, RoomLineDimensionIdCollector.CollectBoundElementIds(line), cache);
        var alongMm = new double[faces.Count];
        var alongFt = new double[faces.Count];
        for (int i = 0; i < faces.Count; i++)
        {
            // Углы грани (у Grid — концы оси) проецируются в одну опору.
            XYZ center = VectorHelper.CalculateCentroid(faces[i].Corners);
            XYZ delta = center - origin;
            double distance = delta.DotProduct(direction);
            alongMm[i] = UnitManager.FootToMm(distance);
            alongFt[i] = center.DotProduct(line.Direction);
        }

        Array.Sort(alongFt);
        return line.WithScore(alongMm, collisions) with { ReferenceAlongFt = alongFt };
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

    internal PairTextPacking.Result Packing(DimLine line, PairTextPacking scorer, IReadOnlyList<PairTextPacking.Segment> fallback)
    {
        if (line.ReferenceAlongFt.Count < 2)
        {
            return default;
        }

        DimensionType type = DimensionPlacement.ForDirection(line.Direction);
        bool horizontal = type.Id == PlanDimensionSettings.HorizontalType.Id;
        LabelMetrics metrics = horizontal
            ? (_horizontalMetrics ??= PackingMetrics(type))
            : (_verticalMetrics ??= PackingMetrics(type));
        var along = new LabelPoint(line.Direction.X, line.Direction.Y);
        var normal = new LabelPoint(line.ShiftNormal.X, line.ShiftNormal.Y);
        var frame = new PairTextPacking.Frame(along, normal, line.PerpOffset);
        PrepareCharacters(line.ReferenceAlongFt, type);
        // Ряды общие для всех помещений; их границы проверяются ниже.
        PairTextPacking.Result packing = scorer.Evaluate(line.ReferenceAlongFt, frame, metrics, [], _textCharacters);
        if (packing.Rows == 0)
        {
            return default;
        }

        double? buffer = null;
        foreach (RoomRef room in line.Rooms)
        {
            if (!_roomBoundaries.TryGetValue(room.Id, out PairTextPacking.Segment[]? boundary))
            {
                continue;
            }

            double current = scorer.WallBuffer(frame, metrics, boundary, packing.Rows);
            buffer = Math.Min(buffer ?? 1, current);
        }

        double wallBuffer = buffer ?? scorer.WallBuffer(frame, metrics, fallback, packing.Rows);
        return packing with { WallBuffer = wallBuffer };
    }

    internal List<PlanLineDimensioner.PickedFace> Faces(DimLine line)
        => Faces(line, RoomLineDimensionIdCollector.CollectBoundElementIds(line));

    // ids — уже собранные BoundElementId (DupRef не собирает их второй раз).
    internal List<PlanLineDimensioner.PickedFace> Faces(DimLine line, IReadOnlyList<long> ids)
    {
        using Line? geometry = line.TryToLine(PlanDimensionSettings.CutZ);
        return geometry is null ? [] : PlanLineDimensioner.CollectReferences(view, geometry, ids, cache);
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
