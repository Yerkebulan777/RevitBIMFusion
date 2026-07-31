using AutoDimensionModule.Core;
using GeometryUtils;
using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

public static class PerimeterElementFinder
{
    private static readonly double _margin = UnitManager.MmToFoot(1000);
    private static readonly double _gridCellSize = UnitManager.MmToFoot(PlanDimensionThresholds.PerimeterGridCellMm);
    private static readonly double _minFacadeLength = UnitManager.MmToFoot(PlanDimensionThresholds.PerimeterMinFacadeLengthMm);
    private const double _minFacadeRatio = PlanDimensionThresholds.PerimeterFacadeRatio;

    /// <summary>
    /// След элемента. Для стен/кривых — отрезок оси + полу-толщина, штампуется капсулой.
    /// Для колонны (IsColumnBox=true) — сторона BBox (Start..End), BoxMin/BoxMax задают тело колонны
    /// (штампуется заполненным квадратом), HalfWidth = половина перпендикулярного размера сечения
    /// (чтобы проба MeasureOutsideLength уходила за реальную грань, а не в собственный штамп).
    /// </summary>
    private sealed record Footprint(
        Element Element,
        XYZ Start,
        XYZ End,
        double HalfWidth,
        bool IsColumnBox = false,
        XYZ? BoxMin = null,
        XYZ? BoxMax = null);

    private sealed record FacadeEvidence(double Plus, double Minus, double Axis, int Samples);

    private sealed record FloodClassificationResult(
        HashSet<ElementId> Candidates,
        HashSet<ElementId> AnyOutside);

    private sealed record StraightWall(ElementId Id, XYZ Start, XYZ End);

    private sealed record RejectedWallGraph(List<int>[] Adjacency, int[,] EndpointConnections);

    private sealed record WallEndpoint(int WallIndex, int EndpointIndex);

    /// <summary>Отбирает элементы по outside-grid и подтверждает спорные стены внешним topology-контуром.</summary>
    public static PerimeterFindResult FindPerimeterElements(IList<Element> elements, bool buildTopology, ILogger? logger)
    {
        if (!TryCollectGeometry(elements, out List<Footprint> footprints))
        {
            logger?.LogInformation("Perimeter collector: 0 (no geometry collected)");
            return new PerimeterFindResult([], null, null);
        }

        GridFloodFill grid = BuildGrid(footprints, _gridCellSize);
        FloodClassificationResult flood = CollectFloodCandidates(footprints, grid, logger);
        HashSet<ElementId> candidates = flood.Candidates;
        List<TopologyInputSegment> topologyInputs = buildTopology
            ? BuildTopologyInputs(footprints, candidates)
            : [];
        TopologyBuildResult? topology = buildTopology ? BuildTopology(topologyInputs, grid) : null;
        var anyOutsideByRawId = flood.AnyOutside.ToDictionary(GetRawElementId);
        var topologyConfirmedIds = new List<long>();

        foreach (long sourceId in topology?.ExteriorCycle?.Edges
                     .Select(static edge => edge.Segment.SourceId)
                     .Distinct() ?? [])
        {
            if (anyOutsideByRawId.TryGetValue(sourceId, out ElementId elementId) && candidates.Add(elementId))
            {
                topologyConfirmedIds.Add(sourceId);
            }
        }

        topologyConfirmedIds.Sort();
        long[] cornerChainConfirmedIds = ConfirmCornerChains(elements, candidates, flood.AnyOutside);
        List<Element> perimeter = [.. elements.Where(element => candidates.Contains(element.Id))];
        int sourceWalls = topologyInputs
            .Select(static input => input.Segment.SourceId)
            .Distinct()
            .Count();
        int exteriorWalls = topology?.ExteriorCycle?.Edges
            .Select(static edge => edge.Segment.SourceId)
            .Distinct()
            .Count() ?? 0;

        if (logger is not null)
        {
            var selectedIdSet = new HashSet<long>(candidates.Select(GetRawElementId));
            long[] selectedIds = [.. selectedIdSet.OrderBy(static id => id)];
            long[] topologyMissingIds = topology?.ExteriorCycle?.Edges
                .Select(static edge => edge.Segment.SourceId)
                .Distinct()
                .Where(id => !selectedIdSet.Contains(id))
                .OrderBy(static id => id)
                .ToArray() ?? [];

            logger.LogDebug(
                "Perimeter ids: selected=[{SelectedIds}], topologyConfirmed=[{TopologyConfirmedIds}], cornerChainConfirmed=[{CornerChainConfirmedIds}], topologyMissing=[{TopologyMissingIds}]",
                string.Join(", ", selectedIds),
                string.Join(", ", topologyConfirmedIds),
                string.Join(", ", cornerChainConfirmedIds),
                string.Join(", ", topologyMissingIds));
        }

        // sourceWalls ≈ perimeter → flood протёк внутрь через незамкнутую модель;
        // расхождение perimeter и exteriorWalls — насколько topology-цикл разошёлся с растром.
        logger?.LogInformation(
            "Perimeter collector: elements={MatchedCount}, sourceWalls={SourceWalls}, exteriorWalls={ExteriorWalls}, segments={Segments}, grid={Cols}x{Rows}",
            perimeter.Count,
            sourceWalls,
            exteriorWalls,
            topologyInputs.Count,
            grid.Cols,
            grid.Rows);

        return new PerimeterFindResult(perimeter, grid, topology);
    }

    private static long[] ConfirmCornerChains(IList<Element> elements, HashSet<ElementId> candidates, HashSet<ElementId> anyOutside)
    {
        List<StraightWall> walls = CollectStraightWalls(elements);
        List<StraightWall> selectedWalls = [.. walls.Where(wall => candidates.Contains(wall.Id))];
        List<StraightWall> rejectedWalls = [.. walls.Where(wall => !candidates.Contains(wall.Id))];
        double toleranceSquared = Math.Pow(UnitManager.MmToFoot(PlanDimensionThresholds.ContourVertexMergeMm), 2);
        RejectedWallGraph graph = BuildRejectedWallGraph(rejectedWalls, toleranceSquared);
        var confirmedIds = new List<long>();
        var visited = new bool[rejectedWalls.Count];

        for (int wallIndex = 0; wallIndex < rejectedWalls.Count; wallIndex++)
        {
            if (visited[wallIndex]) continue;

            List<int> component = CollectComponent(wallIndex, graph.Adjacency, visited);
            if (!IsRecoverableChain(component, rejectedWalls, graph, selectedWalls, anyOutside, toleranceSquared)) continue;

            foreach (int componentWallIndex in component)
            {
                StraightWall wall = rejectedWalls[componentWallIndex];
                if (candidates.Add(wall.Id)) confirmedIds.Add(GetRawElementId(wall.Id));
            }
        }

        confirmedIds.Sort();
        return [.. confirmedIds];
    }

    private static List<StraightWall> CollectStraightWalls(IList<Element> elements)
    {
        var walls = new List<StraightWall>();

        foreach (Element element in elements)
        {
            if (element is not Wall { Location: LocationCurve { Curve: Line axis } } wall) continue;
            walls.Add(new StraightWall(wall.Id, axis.GetEndPoint(0), axis.GetEndPoint(1)));
        }

        return walls;
    }

    private static RejectedWallGraph BuildRejectedWallGraph(IReadOnlyList<StraightWall> walls, double toleranceSquared)
    {
        List<int>[] adjacency = [.. Enumerable.Range(0, walls.Count).Select(static _ => new List<int>())];
        var endpointConnections = new int[walls.Count, 2];

        for (int leftIndex = 0; leftIndex < walls.Count; leftIndex++)
        {
            for (int rightIndex = leftIndex + 1; rightIndex < walls.Count; rightIndex++)
            {
                if (!TryFindEndpointContact(walls[leftIndex], walls[rightIndex], toleranceSquared, out int leftEndpoint, out int rightEndpoint)) continue;
                adjacency[leftIndex].Add(rightIndex);
                adjacency[rightIndex].Add(leftIndex);
                endpointConnections[leftIndex, leftEndpoint]++;
                endpointConnections[rightIndex, rightEndpoint]++;
            }
        }

        return new RejectedWallGraph(adjacency, endpointConnections);
    }

    private static List<int> CollectComponent(int startIndex, IReadOnlyList<List<int>> adjacency, bool[] visited)
    {
        var component = new List<int>();
        var queue = new Queue<int>();
        queue.Enqueue(startIndex);
        visited[startIndex] = true;

        while (queue.Count > 0)
        {
            int wallIndex = queue.Dequeue();
            component.Add(wallIndex);

            foreach (int neighbourIndex in adjacency[wallIndex])
            {
                if (visited[neighbourIndex]) continue;
                visited[neighbourIndex] = true;
                queue.Enqueue(neighbourIndex);
            }
        }

        return component;
    }

    private static bool IsRecoverableChain(List<int> component, IReadOnlyList<StraightWall> rejectedWalls, RejectedWallGraph graph, IReadOnlyList<StraightWall> selectedWalls, HashSet<ElementId> anyOutside, double toleranceSquared)
    {
        int edgeCount = component.Sum(index => graph.Adjacency[index].Count) / 2;
        if (edgeCount != component.Count - 1) return false;
        if (component.Any(index => graph.EndpointConnections[index, 0] > 1 || graph.EndpointConnections[index, 1] > 1)) return false;
        if (!component.Any(index => anyOutside.Contains(rejectedWalls[index].Id))) return false;

        List<WallEndpoint> freeEndpoints = CollectFreeEndpoints(component, graph.EndpointConnections);
        return freeEndpoints.Count == 2
               && HaveDistinctSelectedContacts(freeEndpoints, rejectedWalls, selectedWalls, toleranceSquared);
    }

    private static List<WallEndpoint> CollectFreeEndpoints(IEnumerable<int> component, int[,] endpointConnections)
    {
        var freeEndpoints = new List<WallEndpoint>();

        foreach (int wallIndex in component)
        {
            for (int endpointIndex = 0; endpointIndex < 2; endpointIndex++)
            {
                if (endpointConnections[wallIndex, endpointIndex] == 0)
                    freeEndpoints.Add(new WallEndpoint(wallIndex, endpointIndex));
            }
        }

        return freeEndpoints;
    }

    private static bool HaveDistinctSelectedContacts(IReadOnlyList<WallEndpoint> freeEndpoints, IReadOnlyList<StraightWall> rejectedWalls, IReadOnlyList<StraightWall> selectedWalls, double toleranceSquared)
    {
        HashSet<ElementId> firstContacts = FindSelectedContacts(GetEndpoint(rejectedWalls[freeEndpoints[0].WallIndex], freeEndpoints[0].EndpointIndex), selectedWalls, toleranceSquared);
        HashSet<ElementId> secondContacts = FindSelectedContacts(GetEndpoint(rejectedWalls[freeEndpoints[1].WallIndex], freeEndpoints[1].EndpointIndex), selectedWalls, toleranceSquared);

        return firstContacts.Any(first => secondContacts.Any(second => !first.Equals(second)));
    }

    private static HashSet<ElementId> FindSelectedContacts(XYZ endpoint, IReadOnlyList<StraightWall> selectedWalls, double toleranceSquared)
    {
        var contacts = new HashSet<ElementId>();

        foreach (StraightWall selectedWall in selectedWalls)
        {
            if (Distance2DSquared(endpoint, selectedWall.Start) <= toleranceSquared
                || Distance2DSquared(endpoint, selectedWall.End) <= toleranceSquared)
            {
                contacts.Add(selectedWall.Id);
            }
        }

        return contacts;
    }

    private static bool TryFindEndpointContact(StraightWall left, StraightWall right, double toleranceSquared, out int leftEndpoint, out int rightEndpoint)
    {
        double closestDistance = double.MaxValue;
        leftEndpoint = 0;
        rightEndpoint = 0;

        for (int leftIndex = 0; leftIndex < 2; leftIndex++)
        {
            for (int rightIndex = 0; rightIndex < 2; rightIndex++)
            {
                double distance = Distance2DSquared(GetEndpoint(left, leftIndex), GetEndpoint(right, rightIndex));
                if (distance >= closestDistance) continue;
                closestDistance = distance;
                leftEndpoint = leftIndex;
                rightEndpoint = rightIndex;
            }
        }

        return closestDistance <= toleranceSquared;
    }

    private static XYZ GetEndpoint(StraightWall wall, int endpointIndex) => endpointIndex == 0 ? wall.Start : wall.End;

    private static double Distance2DSquared(XYZ left, XYZ right)
    {
        double dx = left.X - right.X;
        double dy = left.Y - right.Y;
        return dx * dx + dy * dy;
    }


    private static GridFloodFill BuildGrid(List<Footprint> footprints, double cellSize)
    {
        double minX = double.MaxValue;
        double minY = double.MaxValue;
        double maxX = double.MinValue;
        double maxY = double.MinValue;

        foreach (Footprint fp in footprints)
        {
            minX = Math.Min(minX, Math.Min(fp.Start.X, fp.End.X) - fp.HalfWidth);
            minY = Math.Min(minY, Math.Min(fp.Start.Y, fp.End.Y) - fp.HalfWidth);
            maxX = Math.Max(maxX, Math.Max(fp.Start.X, fp.End.X) + fp.HalfWidth);
            maxY = Math.Max(maxY, Math.Max(fp.Start.Y, fp.End.Y) + fp.HalfWidth);
        }

        var grid = GridFloodFill.Build(new XYZ(minX, minY, 0), new XYZ(maxX, maxY, 0), cellSize, _margin);

        foreach (Footprint fp in footprints)
        {
            if (fp.IsColumnBox && fp.BoxMin is not null && fp.BoxMax is not null)
            {
                grid.MarkFilledRect(fp.BoxMin, fp.BoxMax);
            }
            else
            {
                grid.MarkRectOccupied(fp.Start, fp.End, fp.HalfWidth);
            }
        }

        grid.RunFloodFill();
        return grid;
    }

    /// <summary>
    /// Периметр по flood-fill: растр не зависит от формы плана (дуги, диагональ, U/П, ниши, балконы)
    /// и не требует замкнутого кольца осей, в отличие от topology-цикла.
    /// </summary>
    private static FloodClassificationResult CollectFloodCandidates(IReadOnlyList<Footprint> footprints, GridFloodFill grid, ILogger? logger)
    {
        var candidates = new HashSet<ElementId>();
        var anyOutside = new HashSet<ElementId>();
        var evidence = new Dictionary<ElementId, FacadeEvidence>();
        var columnIds = new HashSet<long>();

        foreach (Footprint footprint in footprints)
        {
            double dx = footprint.End.X - footprint.Start.X;
            double dy = footprint.End.Y - footprint.Start.Y;
            double lengthSq = (dx * dx) + (dy * dy);
            double axis = Math.Sqrt(lengthSq);

            (double plus, double minus, int samples) = grid.MeasureOutsideLength(footprint.Start, footprint.End, footprint.HalfWidth);
            double sideOutside = Math.Max(plus, minus);

            // Колонна (замкнутый контур BBox): стороны смотрят в РАЗНЫЕ стороны света, их нельзя
            // суммировать. Колонна фасадная/угловая, если хотя бы ОДНА сторона открыта наружу целиком.
            if (footprint.IsColumnBox)
            {
                columnIds.Add(GetRawElementId(footprint.Element.Id));

                if (axis > 1e-9 && IsExposedEnough(sideOutside, axis))
                {
                    candidates.Add(footprint.Element.Id);
                }

                continue;
            }

            // Стена / тесселированная дуга: стороны дополняют друг друга, длины складываются по элементу.
            evidence.TryGetValue(footprint.Element.Id, out FacadeEvidence? total);
            evidence[footprint.Element.Id] = new FacadeEvidence(
                (total?.Plus ?? 0) + plus,
                (total?.Minus ?? 0) + minus,
                (total?.Axis ?? 0) + axis,
                (total?.Samples ?? 0) + samples);
        }

        int curveAccepted = 0;
        int absoluteRejected = 0;
        int ratioRejected = 0;
        var absoluteRejectedIds = new List<long>();
        var ratioRejectedIds = new List<long>();
        var rejectedEvidence = new List<string>();

        foreach (KeyValuePair<ElementId, FacadeEvidence> pair in evidence)
        {
            // Наружу должна смотреть ОДНА сторона (у внутренней стены обе стороны внутри) и на
            // заметной длине. У хорд тесселированной дуги сторона общая, длины складываются.
            double outside = Math.Max(pair.Value.Plus, pair.Value.Minus);

            if (outside > 0)
            {
                anyOutside.Add(pair.Key);
            }

            if (IsExposedEnough(outside, pair.Value.Axis))
            {
                candidates.Add(pair.Key);
                curveAccepted++;
            }
            else if (outside < Math.Min(_minFacadeLength, pair.Value.Axis))
            {
                absoluteRejected++;
                absoluteRejectedIds.Add(GetRawElementId(pair.Key));
                rejectedEvidence.Add(FormatEvidence(pair.Key, pair.Value));
            }
            else
            {
                ratioRejected++;
                ratioRejectedIds.Add(GetRawElementId(pair.Key));
                rejectedEvidence.Add(FormatEvidence(pair.Key, pair.Value));
            }
        }

        absoluteRejectedIds.Sort();
        ratioRejectedIds.Sort();
        var selectedRawIds = new HashSet<long>(candidates.Select(GetRawElementId));
        long[] columnRejectedIds = [.. columnIds.Where(id => !selectedRawIds.Contains(id)).OrderBy(static id => id)];

        logger?.LogDebug(
            "Perimeter classification: curveAccepted={CurveAccepted}, absoluteRejected={AbsoluteRejected}, ratioRejected={RatioRejected}, candidates={Candidates}",
            curveAccepted,
            absoluteRejected,
            ratioRejected,
            candidates.Count);
        logger?.LogDebug(
            "Perimeter rejected ids: absolute=[{AbsoluteIds}], ratio=[{RatioIds}], columns=[{ColumnIds}]",
            string.Join(", ", absoluteRejectedIds),
            string.Join(", ", ratioRejectedIds),
            string.Join(", ", columnRejectedIds));
        logger?.LogDebug("Perimeter rejected evidence: [{Evidence}]", string.Join("; ", rejectedEvidence));

        return new FloodClassificationResult(candidates, anyOutside);
    }

    private static string FormatEvidence(ElementId id, FacadeEvidence evidence) =>
        $"{GetRawElementId(id)}:axis={UnitManager.FootToMm(evidence.Axis):F0},plus={UnitManager.FootToMm(evidence.Plus):F0},minus={UnitManager.FootToMm(evidence.Minus):F0},samples={evidence.Samples}";

    /// <summary>
    /// Единое решающее правило для ЛЮБОГО следа, заданного отрезком (стена, тесселированная дуга,
    /// сторона BBox колонны). Наружу должна смотреть одна сторона: целиком, если ось короче 500 мм;
    /// иначе ≥500 мм И ≥PerimeterFacadeRatio доли оси. У внутренней стены/колонны у протечки
    /// наружная длина набирается малой долей длинной оси — и отсекается.
    /// </summary>
    private static bool IsExposedEnough(double outside, double extent)
    {
        if (extent <= _minFacadeLength)
        {
            return outside >= extent;
        }

        return outside >= _minFacadeLength && outside >= extent * _minFacadeRatio;
    }

    private static List<TopologyInputSegment> BuildTopologyInputs(IReadOnlyList<Footprint> footprints, HashSet<ElementId> floodCandidates)
    {
        var inputs = new List<TopologyInputSegment>();

        foreach (Footprint footprint in footprints)
        {
            if (footprint.Element is not Wall wall)
            {
                continue;
            }

            double dx = footprint.End.X - footprint.Start.X;
            double dy = footprint.End.Y - footprint.Start.Y;

            if ((dx * dx) + (dy * dy) < 1e-18)
            {
                continue;
            }

            var segment = new TopologySegment(
                GetRawElementId(wall.Id),
                new TopologyPoint(footprint.Start.X, footprint.Start.Y),
                new TopologyPoint(footprint.End.X, footprint.End.Y),
                new TopologyPoint(-dy, dx),
                footprint.HalfWidth);
            inputs.Add(new TopologyInputSegment(segment, floodCandidates.Contains(wall.Id)));
        }

        return inputs;
    }

    private static TopologyBuildResult? BuildTopology(IReadOnlyList<TopologyInputSegment> inputs, GridFloodFill grid)
    {
        if (inputs.Count < 3)
        {
            return null;
        }

        var options = new TopologyBuildOptions(
            UnitManager.MmToFoot(PlanDimensionThresholds.ContourVertexMergeMm),
            UnitManager.MmToFoot(PlanDimensionThresholds.ContourGapBridgeMm),
            grid.CellSize);
        return TopologyBuilder.Build(
            inputs,
            options,
            (point, normal, halfWidth) =>
            {
                double offset = grid.ProbeOffset(halfWidth);
                double x = point.X + (normal.X * offset);
                double y = point.Y + (normal.Y * offset);
                return grid.IsOutside(x, y);
            });
    }

    private static bool TryCollectGeometry(IList<Element> elements, out List<Footprint> footprints)
    {
        footprints = [];

        foreach (Element element in elements)
        {
            switch (element)
            {
                case Wall wall:
                    AddWallFootprints(wall, footprints);
                    break;

                case Element { Location: LocationCurve { Curve: Curve curve } } curveElement:
                    AddTessellated(curveElement, curve, halfWidth: 0, footprints);
                    break;

                case FamilyInstance { SuperComponent: null, Location: LocationPoint } familyInstance:
                    AddFamilyInstanceBoxFootprint(familyInstance, footprints);
                    break;
            }
        }

        return footprints.Count > 0;
    }

    private static void AddWallFootprints(Wall wall, List<Footprint> footprints)
    {
        if (wall.Location is LocationCurve { Curve: Curve curve })
        {
            AddTessellated(wall, curve, wall.Width * 0.5, footprints);
        }
    }

    private static void AddTessellated(Element element, Curve curve, double halfWidth, List<Footprint> footprints)
    {
        IList<XYZ> points = curve.Tessellate();

        for (int idx = 0; idx < points.Count - 1; idx++)
        {
            footprints.Add(new Footprint(element, points[idx], points[idx + 1], halfWidth));
        }
    }

    /// <summary>
    /// Колонна → 4 стороны её BoundingBox (для классификации: каждая — отрезок с реальной
    /// полу-толщиной сечения, чтобы проба уходила за грань, а не в собственный штамп) + тело колонны
    /// (BoxMin/BoxMax) штампуется заполненным квадратом (без зазоров и без растеризации капсулой).
    /// План 2D, Z игнорируется. BBox null (скрытые/повреждённые) → колонна пропускается.
    /// </summary>
    private static void AddFamilyInstanceBoxFootprint(FamilyInstance familyInstance, List<Footprint> footprints)
    {
        BoundingBoxXYZ? bbox = familyInstance.get_BoundingBox(null);
        if (bbox is null)
        {
            return;
        }

        XYZ min = bbox.Min;
        XYZ max = bbox.Max;
        XYZ a = new(min.X, min.Y, min.Z);
        XYZ b = new(max.X, min.Y, min.Z);
        XYZ c = new(max.X, max.Y, min.Z);
        XYZ d = new(min.X, max.Y, min.Z);

        // Полу-толщина перпендикулярного размера сечения: горизонтальные стороны (ab, da) «толстеют»
        // по Y, вертикальные (bc, cd) — по X. Нужно, чтобы ProbeOffset(halfWidth) ушёл за грань.
        double halfY = (max.Y - min.Y) * 0.5;
        double halfX = (max.X - min.X) * 0.5;

        footprints.Add(new Footprint(familyInstance, a, b, halfY, IsColumnBox: true, BoxMin: min, BoxMax: max));
        footprints.Add(new Footprint(familyInstance, b, c, halfX, IsColumnBox: true, BoxMin: min, BoxMax: max));
        footprints.Add(new Footprint(familyInstance, c, d, halfY, IsColumnBox: true, BoxMin: min, BoxMax: max));
        footprints.Add(new Footprint(familyInstance, d, a, halfX, IsColumnBox: true, BoxMin: min, BoxMax: max));
    }

    private static long GetRawElementId(ElementId id) =>
#if NET5_0_OR_GREATER || REVIT2024
        id.Value;
#else
        id.IntegerValue;
#endif

}
