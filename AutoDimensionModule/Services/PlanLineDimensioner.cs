using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Failures;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

internal static class PlanLineDimensioner
{
    private const double Epsilon = 1e-9;
    private const int RejectZ = 1;
    private const int RejectClip = 2;
    private const int RejectCoplanar = 4;

    private static readonly ILogger _logger = CommonUtils.Logging.LoggerFactory.CreateLogger(nameof(PlanLineDimensioner));

    internal readonly record struct CachedFace(
        Reference Reference,
        XYZ Normal,
        XYZ Center,
        double ThicknessMm,
        double LengthMm,
        double ZMin,
        double ZMax,
        XYZ[] Corners,
        long HostId);

    internal readonly record struct PickedFace(Reference Reference, XYZ[] Corners, long HostId, WitnessHost Host)
    {
        internal string StableKey { get; init; } = string.Empty;

        // Толщина стены-хоста, мм (0 у оси Grid).
        internal double ThicknessMm { get; init; }

        // Вес грани: важнее из веса хоста и элемента Reference (Grid = Auxiliary); задаётся при сборе граней.
        internal BoundaryWeight Weight { get; init; } = BoundaryWeight.Invisible;

        internal DimLineMeasurement.Face ToMeasurementFace() => new(Corners, HostId, Host, Weight);
    }

    internal readonly record struct FaceCandidate(PickedFace Face, DimensionFacePick Pick, long RawId);

    /// <param name="wallMerge">Short walls merged into longer ones (<see cref="WallStubMerge"/>).</param>
    internal sealed class GeometryCache(double cutZ, WallStubMerge.Plan wallMerge) : IDisposable
    {
        private readonly Options _options = new() { ComputeReferences = true, DetailLevel = ViewDetailLevel.Fine };
        private readonly Dictionary<ElementId, IReadOnlyList<CachedFace>> _sideFaces = [];
        private readonly Dictionary<ElementId, IReadOnlyList<CachedFace>> _solidFaces = [];
        private readonly Dictionary<ElementId, IReadOnlyList<CachedFace>> _columnFaces = [];
        private readonly Dictionary<ElementId, Reference?> _gridReferences = [];
        private readonly Dictionary<Reference, string> _stableKeys = [];
        private readonly Dictionary<long, string> _gridNotes = [];
        private readonly Dictionary<long, BoundaryWeight> _weights = [];
        internal WallStubMerge.Plan WallMerge { get; } = wallMerge;

        // The merged wall counts as one: the end faces where its walls meet are not references.
        private bool IsJointFace(CachedFace face)
            => WallMerge.Keepers.TryGetValue(WallMerge.KeeperOf(face.HostId), out WallStubMerge.Keeper keeper)
                && WallStubMerge.IsJointFace(face.Normal, face.Center, keeper, WallMerge.ToleranceFt);

        internal BoundaryWeight GetWeight(PickedFace face, View view) => BoundaryWeightResolver.ResolveFaceCached(face.HostId, face.Reference, view, _weights);

        internal IReadOnlyDictionary<long, string> GridNotes => _gridNotes;
        internal int WallCount => _sideFaces.Count;
        internal int SideFaceCount => _sideFaces.Values.Sum(static f => f.Count);
        internal int SolidFaceCount => _solidFaces.Values.Sum(static f => f.Count);

        internal double CutZ { get; } = cutZ;

        internal string GetStableReferenceKey(Reference reference, Document doc)
        {
            if (!_stableKeys.TryGetValue(reference, out string? key))
            {
                key = reference.ConvertToStableRepresentation(doc);
                _stableKeys.Add(reference, key);
            }

            return key;
        }

        internal Reference? GetGridReference(Grid grid, View view)
        {
            if (!_gridReferences.TryGetValue(grid.Id, out Reference? reference))
            {
                (reference, string note) = ReadGridReference(grid, view);
                _gridReferences[grid.Id] = reference;
                _gridNotes[ElementIdHelper.GetRaw(grid.Id)] = note;
            }

            return reference;
        }

        internal IReadOnlyList<CachedFace> GetWallSideFaces(Wall wall)
        {
            if (_sideFaces.TryGetValue(wall.Id, out IReadOnlyList<CachedFace>? cached))
            {
                return cached;
            }

            var faces = new List<CachedFace>();
            foreach (Reference reference in CollectSideFaceReferences(wall))
            {
                if (wall.GetGeometryObjectFromReference(reference) is PlanarFace planar)
                {
                    faces.Add(CachePlanarFace(reference, planar, wall));
                }
            }

            _ = faces.RemoveAll(IsJointFace);
            _sideFaces[wall.Id] = faces;
            return faces;
        }

        internal IReadOnlyList<CachedFace> GetWallSolidFaces(Wall wall)
        {
            if (_solidFaces.TryGetValue(wall.Id, out IReadOnlyList<CachedFace>? cached))
            {
                return cached;
            }

            var faces = new List<CachedFace>();
            // Fine-detail wall solids are large native objects; CachedFace keeps only Reference and corner copies.
            using GeometryElement? geometry = wall.get_Geometry(_options);
            if (geometry is not null)
            {
                CollectSolidFaces(geometry, wall, faces);
            }

            _ = faces.RemoveAll(IsJointFace);
            _solidFaces[wall.Id] = faces;
            return faces;
        }

        internal void LoadWalls(Document doc, PlanHostSnapshot hosts)
        {
            foreach (PlanHostSnapshot.Host host in hosts.Hosts)
            {
                if (host.IsWall && doc.GetElement(host.Id) is Wall wall)
                {
                    _ = GetWallSideFaces(wall);
                    _ = GetWallSolidFaces(wall);
                }
            }
        }

        internal IReadOnlyList<CachedFace> GetColumnFaces(FamilyInstance column)
        {
            if (_columnFaces.TryGetValue(column.Id, out IReadOnlyList<CachedFace>? cached))
            {
                return cached;
            }

            var faces = new List<CachedFace>();
            using GeometryElement? geometry = column.get_Geometry(_options);
            if (geometry is not null)
            {
                Collect(geometry, Transform.Identity);
            }

            _columnFaces.Add(column.Id, faces);
            return faces;

            void Collect(GeometryElement elements, Transform transform)
            {
                foreach (GeometryObject element in elements)
                {
                    if (element is GeometryInstance instance)
                    {
                        // Transform the points, keeping references from the original symbol geometry.
                        using GeometryElement symbol = instance.GetSymbolGeometry();
                        Collect(symbol, transform.Multiply(instance.Transform));
                    }
                    else if (element is Solid solid)
                    {
                        foreach (Face face in solid.Faces)
                        {
                            if (face is not PlanarFace { Reference: { } reference } planar || reference.ElementId != column.Id)
                            {
                                continue;
                            }

                            XYZ normal = transform.OfVector(planar.FaceNormal);
                            if (Math.Abs(normal.Z) > Epsilon)
                            {
                                continue;
                            }

                            XYZ[] corners = GetFaceCorners(planar);
                            for (int i = 0; i < corners.Length; i++)
                            {
                                corners[i] = transform.OfPoint(corners[i]);
                            }

                            faces.Add(new CachedFace(
                                reference, normal, transform.OfPoint(GetFaceCenter(planar)), 0,
                                CalculateFaceLengthMm(planar), corners.Min(static point => point.Z),
                                corners.Max(static point => point.Z), corners, ElementIdHelper.GetRaw(column.Id)));
                        }
                    }
                }
            }
        }

        public void Dispose()
        {
            _sideFaces.Clear();
            _solidFaces.Clear();
            _columnFaces.Clear();
            _gridReferences.Clear();
            _weights.Clear();
            _stableKeys.Clear();
            _options.Dispose();
        }
    }

    internal static List<PickedFace> CollectReferences(
        View view,
        Line line,
        IReadOnlyList<long> elementIds,
        GeometryCache cache,
        Dictionary<long, string>? miss = null)
    {
        List<FaceCandidate> candidates = CollectCandidates(view, line, elementIds, cache, miss);
        // Угол и перекрёстная стена известны только после выбора по линии (DimensionReferenceSelection), здесь их нет.
        IReadOnlyList<DimensionFacePick> picks = [.. candidates.Select(item => item.Pick with
        {
            Rank = DimensionFacePick.RankOf(item.Face.Host, false, false),
        })];
        string?[]? dropped = miss is null ? null : new string?[candidates.Count];
        IReadOnlyList<int> kept = DimensionFacePick.SelectUsableFaces(picks, DimensionThresholds.FacePickMm, dropped);
        if (miss is not null)
        {
            DimensionReferenceSelection.UpdateMissing(candidates, kept, dropped, miss, static candidate => candidate.RawId);
        }

        return [.. kept.Select(index => candidates[index].Face)];
    }

    internal static List<FaceCandidate> CollectCandidates(
        View view, Line line, IReadOnlyList<long> elementIds, GeometryCache cache, Dictionary<long, string>? miss = null)
    {
        if (elementIds is null || elementIds.Count == 0)
        {
            return [];
        }

        var faces = new List<(PickedFace Face, DimensionFacePick Pick)>();
        var candidates = new List<FaceCandidate>();

        // A merged wall is one witness under the kept wall's id; its faces come from whichever real wall the line meets.
        foreach (long rawId in elementIds.Select(cache.WallMerge.KeeperOf).Distinct())
        {
            if (rawId == 0)
            {
                continue;
            }

            int before = faces.Count;
            string? skip = null;
            IReadOnlyList<long> members = cache.WallMerge.Members(rawId);
            foreach (long member in members)
            {
                // Every member is tried: the line may meet only a dropped wall.
                string? reason = GetWitnessRejectionReason(view, line, cache, member, faces);
                skip ??= reason;
            }

            if (members.Count > 1)
            {
                KeepNearestCoplanar(faces, before);
            }

            if (faces.Count == before)
            {
                if (miss is not null && skip is not null)
                {
                    miss[rawId] = skip;
                }
            }
            else
            {
                for (int index = before; index < faces.Count; index++)
                {
                    // Reference stays on the real wall; the host id is the merged wall's, so "same wall" checks see one wall.
                    PickedFace face = faces[index].Face with { Weight = cache.GetWeight(faces[index].Face, view), HostId = rawId };
                    candidates.Add(new FaceCandidate(face, faces[index].Pick with { Weight = face.Weight, HostId = rawId }, rawId));
                }
            }
        }

        return candidates;
    }

    // Walls of one merged wall share face planes: only the face nearest the line stays, so the other is not logged as a lost face.
    private static void KeepNearestCoplanar(List<(PickedFace Face, DimensionFacePick Pick)> faces, int from)
    {
        for (int i = faces.Count - 1; i >= from; i--)
        {
            DimensionFacePick pick = faces[i].Pick;
            for (int j = from; j < faces.Count; j++)
            {
                DimensionFacePick other = faces[j].Pick;
                if (j != i && Math.Abs(other.Along - pick.Along) <= 1
                    && (other.LineDistance < pick.LineDistance || (other.LineDistance == pick.LineDistance && j < i)))
                {
                    faces.RemoveAt(i);
                    break;
                }
            }
        }
    }

    private static string? GetWitnessRejectionReason(
        View view,
        Line line,
        GeometryCache cache,
        long rawId,
        List<(PickedFace Face, DimensionFacePick Pick)> faces)
    {
        Element? element = view.Document.GetElement(ElementIdHelper.Create(rawId));
        if (element is null)
        {
            return "gone";
        }

        if (element is Wall wall)
        {
            if (BoundaryWeightResolver.IsThinWall(wall))
            {
                return "thin";
            }

            return IsOnPlanLevel(wall, view) ? AppendWitnesses(wall, line, cache, faces) : "level";
        }

        if (element is Grid grid)
        {
            return AppendGrid(grid, line, view, cache, faces) ? null : "grid";
        }

        if (element is FamilyInstance column
            && column.Category is { } category
            && (category.Id == new ElementId(BuiltInCategory.OST_StructuralColumns)
                || category.Id == new ElementId(BuiltInCategory.OST_Columns)))
        {
            return AppendColumnWitnesses(column, line, cache, faces);
        }

        return "skip";
    }

    private static string? AppendColumnWitnesses(
        FamilyInstance column,
        Line line,
        GeometryCache cache,
        List<(PickedFace Face, DimensionFacePick Pick)> faces)
    {
        XYZ direction = line.Direction;
        XYZ start = line.GetEndPoint(0);
        XYZ end = line.GetEndPoint(1);
        double margin = UnitManager.MmToFoot(DimensionThresholds.FaceMatchMm);
        CachedFace[] sides = [.. cache.GetColumnFaces(column)
            .Where(face => face.ZMin <= cache.CutZ + Epsilon && face.ZMax >= cache.CutZ - Epsilon
                && VectorHelper.IsParallel(face.Normal, direction))];
        if (sides.Length == 0)
        {
            return "noface";
        }

        double min = sides.Min(face => face.Center.DotProduct(direction));
        double max = sides.Max(face => face.Center.DotProduct(direction));
        double startAlong = start.DotProduct(direction);
        double endAlong = end.DotProduct(direction);
        int before = faces.Count;
        int flags = 0;
        var planes = new List<(XYZ Origin, XYZ Normal)>();
        foreach (CachedFace side in sides)
        {
            bool atStart = side.Normal.DotProduct(direction) > 0;
            double endPosition = atStart ? startAlong : endAlong;
            double outerFace = atStart ? max : min;
            if (endPosition >= min - margin && endPosition <= max + margin
                && Math.Abs(side.Center.DotProduct(direction) - outerFace) <= Epsilon)
            {
                TryAddCachedFace(side, WitnessHost.Crossing, direction, line, cache.CutZ, planes, faces, ref flags);
            }
        }

        return faces.Count > before ? null : "clip";
    }

    internal static Dimension? TryCreateDimension(
        View view,
        Line dimensionLine,
        List<Reference> references,
        DimensionType type,
        int traceId,
        out bool? gridRetryHelped)
    {
        gridRetryHelped = null;
        if (references.Count < 2)
        {
            return null;
        }

        Document doc = view.Document;
        Dimension? made = TryCreateWithReferenceFallback(view, dimensionLine, references, type);
        HashSet<ElementId> landed = made is null ? [] : [.. made.References.Cast<Reference>().Select(static reference => reference.ElementId)];
        if (!references.Any(reference => doc.GetElement(reference.ElementId) is Grid && !landed.Contains(reference.ElementId)))
        {
            return made ?? LogCreationFailure(view, references, traceId);
        }

        List<Reference> byElement = [.. references.Select(reference => doc.GetElement(reference.ElementId) is Grid grid ? new Reference(grid) : reference)];
        Dimension? retry = TryCreateInSubTransaction(view, dimensionLine, byElement, type, failureLogger: null);
        gridRetryHelped = retry is not null && retry.References.Size > landed.Count;
        if (gridRetryHelped == true)
        {
            if (made is not null)
            {
                _ = doc.Delete(made.Id);
            }

            return retry;
        }

        if (retry is not null)
        {
            _ = doc.Delete(retry.Id);
        }

        return made ?? LogCreationFailure(view, references, traceId);
    }

    // Пишется после повтора со ссылкой элемента оси: размер, который спас повтор, создан.
    private static Dimension? LogCreationFailure(View view, List<Reference> references, int traceId)
    {
        _logger.LogWarning(
            "Chain #{Trace} not created: dropping each reference did not help. References: {Count} ({Hosts}).",
            traceId,
            references.Count,
            FailureService.DescribeReferences(view.Document, references));
        return null;
    }

    private static Dimension? TryCreateWithReferenceFallback(View view, Line dimensionLine, List<Reference> references, DimensionType type)
    {
        if (TryCreateInSubTransaction(view, dimensionLine, references, type, _logger) is Dimension accepted)
        {
            return accepted;
        }

        var without = new List<Reference>(Math.Max(0, references.Count - 1));
        for (int drop = 0; drop < references.Count; drop++)
        {
            without.Clear();
            for (int i = 0; i < references.Count; i++)
            {
                if (i != drop)
                {
                    without.Add(references[i]);
                }
            }

            if (TryCreateInSubTransaction(view, dimensionLine, without, type, failureLogger: null) is Dimension kept)
            {
                return kept;
            }
        }

        return null;
    }

    private static Dimension? TryCreateInSubTransaction(
        View view,
        Line dimensionLine,
        List<Reference> references,
        DimensionType type,
        ILogger? failureLogger)
    {
        if (references.Count < 2)
        {
            return null;
        }

        using SubTransaction sub = new(view.Document);
        if (sub.Start() != TransactionStatus.Started)
        {
            return null;
        }

        Dimension? created = DimensionHelper.CreateDimension(
            view,
            dimensionLine,
            references,
            type,
            failureLogger);
        if (created is null)
        {
            return null;
        }

        if (HasNonPositiveValue(created))
        {
            if (DimLineJournal.IsDebugEnabled(DimStep.Creation))
            {
                failureLogger?.LogDebug("Attempt rejected: zero or negative size. References: {Count}.", references.Count);
            }

            return null;
        }

        return sub.Commit() == TransactionStatus.Committed ? created : null;
    }

    private static bool HasNonPositiveValue(Dimension dimension)
    {
        bool anySegment = false;
        foreach (DimensionSegment segment in dimension.Segments)
        {
            anySegment = true;
            if (segment.Value is double length && length <= 0)
            {
                return true;
            }
        }

        if (anySegment)
        {
            return false;
        }

        try
        {
            return dimension.Value is double whole && whole <= 0;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            return false;
        }
    }

    private static string? AppendWitnesses(
        Wall wall,
        Line line,
        GeometryCache cache,
        List<(PickedFace Face, DimensionFacePick Pick)> faces)
    {
        if (BoundaryWeightResolver.IsCurtain(wall))
        {
            return "curtain";
        }

        WitnessHost host = WitnessHost.Other;
        if (wall.Location is LocationCurve { Curve: Line locationLine })
        {
            host = LineDimensionWitness.ClassifyHostDirection(line.Direction, locationLine.Direction);
            if (host == WitnessHost.Other)
            {
                return "skew";
            }
        }

        int flags = 0;
        int before = faces.Count;
        AppendWallFaces(wall, host, line.Direction, line, cache, faces, ref flags);
        if (faces.Count > before)
        {
            return null;
        }

        if ((flags & RejectCoplanar) != 0)
        {
            return "coplanar";
        }

        if ((flags & RejectClip) != 0)
        {
            return "clip";
        }

        return (flags & RejectZ) != 0 ? "z" : "noface";
    }

    private static bool AppendGrid(
        Grid grid,
        Line line,
        View view,
        GeometryCache cache,
        List<(PickedFace Face, DimensionFacePick Pick)> faces)
    {
        if (grid.Curve is not Line axis
            || !axis.IsBound
            || line.Direction.IsZeroLength()
            || LineDimensionWitness.ClassifyHostDirection(line.Direction, axis.Direction) != WitnessHost.Crossing
            || cache.GetGridReference(grid, view) is not Reference reference)
        {
            return false;
        }

        XYZ origin = line.GetEndPoint(0);
        XYZ direction = line.Direction.Normalize();
        XYZ[] ends = [axis.GetEndPoint(0), axis.GetEndPoint(1)];
        DimensionFaceClip.ClipSpan span = DimensionFaceClip.ProjectFaceCorners(origin, direction, ends);
        double clipLength = line.IsBound ? line.Length : span.AlongMax;
        if (!DimensionFaceClip.IntersectsClip(span, clipLength))
        {
            return false;
        }

        long gridId = ElementIdHelper.GetRaw(grid.Id);
        faces.Add((
            new PickedFace(reference, ends, gridId, WitnessHost.Grid),
            new DimensionFacePick(
                Thickness: 0,
                FaceLength: UnitManager.FootToWholeMm(PlanarMath.DistanceXy(ends[0], ends[1])),
                Along: UnitManager.FootToWholeMm(DimensionFaceClip.GetPickPosition(span, clipLength)),
                HostId: gridId,
                IsGrid: true)));
        return true;
    }

    private static (Reference? Reference, string Note) ReadGridReference(Grid grid, View view)
    {
        using Options options = new()
        {
            ComputeReferences = true,
            IncludeNonVisibleObjects = true,
            View = view,
        };

        string state = $"\"{grid.Name}\" ends {DescribeGridExtent(grid, DatumEnds.End0, view)}/{DescribeGridExtent(grid, DatumEnds.End1, view)} hidden {(grid.IsHidden(view) ? "yes" : "no")}";
        GeometryElement? geometry;
        try
        {
            geometry = grid.get_Geometry(options);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex)
        {
            _logger.LogWarning(ex, "Grid {GridId} skipped: geometry unavailable.", grid.Id);
            return (null, state + "; geometry unavailable");
        }

        if (geometry is null)
        {
            return (null, state + "; no geometry");
        }

        GeometryObject[] objects = [.. geometry];
        string kinds = string.Join(", ", objects.Select(static item => item.GetType().Name + ":" + item.Visibility + (item is Line { Reference: not null } ? "+ref" : string.Empty)));
        for (int i = 0; i < objects.Length; i++)
        {
            if (objects[i] is Line { Reference: { } lineReference })
            {
                return (lineReference, $"{state}; geometry [{kinds}], selected {i}, ref {lineReference.ConvertToStableRepresentation(grid.Document)}");
            }
        }

        return (null, $"{state}; geometry [{kinds}], no line with reference");
    }

    private static string DescribeGridExtent(Grid grid, DatumEnds end, View view)
    {
        try
        {
            return grid.GetDatumExtentTypeInView(end, view).ToString();
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            return "?";
        }
    }

    private static void AppendWallFaces(
        Wall wall,
        WitnessHost host,
        XYZ targetNormal,
        Line clipTo,
        GeometryCache cache,
        List<(PickedFace Face, DimensionFacePick Pick)> faces,
        ref int flags)
    {
        if (targetNormal.IsZeroLength())
        {
            return;
        }

        XYZ normal = targetNormal.Normalize();
        var planes = new List<(XYZ Origin, XYZ Normal)>();
        foreach (CachedFace face in cache.GetWallSideFaces(wall).Concat(cache.GetWallSolidFaces(wall)))
        {
            TryAddCachedFace(face, host, normal, clipTo, cache.CutZ, planes, faces, ref flags);
        }
    }

    private static void CollectSolidFaces(
        GeometryElement geometry,
        Wall wall,
        List<CachedFace> faces)
    {
        foreach (GeometryObject geometryObject in geometry)
        {
            if (geometryObject is not Solid solid || solid.Faces.Size == 0)
            {
                continue;
            }

            foreach (Face face in solid.Faces)
            {
                if (face is PlanarFace planar && planar.Reference is not null)
                {
                    faces.Add(CachePlanarFace(planar.Reference, planar, wall));
                }
            }
        }
    }

    private static CachedFace CachePlanarFace(Reference reference, PlanarFace planar, Wall wall)
    {
        Wall host = wall.Document.GetElement(reference.ElementId) is Wall fromRef ? fromRef : wall;
        if (host.Document.GetElement(host.StackedWallOwnerId) is Wall owner)
        {
            host = owner;
        }

        XYZ[] corners = GetFaceCorners(planar);
        return new CachedFace(
            reference,
            planar.FaceNormal,
            GetFaceCenter(planar),
            UnitManager.FootToWholeMm(host.Width),
            CalculateFaceLengthMm(planar),
            Math.Min(Math.Min(corners[0].Z, corners[1].Z), Math.Min(corners[2].Z, corners[3].Z)),
            Math.Max(Math.Max(corners[0].Z, corners[1].Z), Math.Max(corners[2].Z, corners[3].Z)),
            corners,
            ElementIdHelper.GetRaw(host.Id));
    }

    private static void TryAddCachedFace(
        CachedFace face,
        WitnessHost host,
        XYZ normal,
        Line clipTo,
        double cutZ,
        List<(XYZ Origin, XYZ Normal)> planes,
        List<(PickedFace Face, DimensionFacePick Pick)> faces,
        ref int flags)
    {
        if (!VectorHelper.IsParallel(face.Normal, normal))
        {
            return;
        }

        if (face.ZMax < cutZ - Epsilon || face.ZMin > cutZ + Epsilon)
        {
            flags |= RejectZ;
            return;
        }

        XYZ origin = clipTo.GetEndPoint(0);
        DimensionFaceClip.ClipSpan span = DimensionFaceClip.ProjectFaceCorners(origin, clipTo.Direction, face.Corners);
        double clipLength = clipTo.IsBound ? clipTo.Length : span.AlongMax;
        if (!DimensionFaceClip.IntersectsClip(span, clipLength))
        {
            flags |= RejectClip;
            return;
        }

        if (IsPlaneAlreadyAdded(planes, face.Center))
        {
            flags |= RejectCoplanar;
            return;
        }

        planes.Add((face.Center, face.Normal));
        faces.Add((
            new PickedFace(face.Reference, face.Corners, face.HostId, host) { ThicknessMm = face.ThicknessMm },
            new DimensionFacePick(
                face.ThicknessMm,
                face.LengthMm,
                UnitManager.FootToWholeMm(DimensionFaceClip.GetPickPosition(span, clipLength)),
                face.HostId,
                LineDistance: UnitManager.FootToWholeMm(DimensionFaceClip.CalculateDistanceToClip(span.PerpMin, span.PerpMax)))));
    }

    internal static List<Reference> CollectSideFaceReferences(Wall wall)
    {
        var result = new List<Reference>();
        try
        {
            foreach (ShellLayerType layer in new[] { ShellLayerType.Exterior, ShellLayerType.Interior })
            {
                result.AddRange(HostObjectUtils.GetSideFaces(wall, layer)?.OfType<Reference>() ?? []);
            }
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException ex)
        {
            _logger.LogWarning(ex, "Wall {WallId}: faces read partially. References: {Count}.", wall.Id, result.Count);
        }

        return result;
    }

    internal static XYZ[] GetFaceCorners(PlanarFace face)
    {
        BoundingBoxUV box = face.GetBoundingBox();
        UV minUMaxV = new(box.Min.U, box.Max.V);
        UV maxUMinV = new(box.Max.U, box.Min.V);
        return
        [
            face.Evaluate(box.Min),
            face.Evaluate(box.Max),
            face.Evaluate(minUMaxV),
            face.Evaluate(maxUMinV),
        ];
    }

    private static XYZ GetFaceCenter(PlanarFace face)
    {
        BoundingBoxUV box = face.GetBoundingBox();
        UV mid = new((box.Min.U + box.Max.U) * 0.5, (box.Min.V + box.Max.V) * 0.5);
        return face.Evaluate(mid);
    }

    private static double CalculateFaceLengthMm(PlanarFace face)
    {
        BoundingBoxUV box = face.GetBoundingBox();
        XYZ u = face.XVector;
        XYZ v = face.YVector;
        double alongU = new XYZ(u.X, u.Y, 0).GetLength() * (box.Max.U - box.Min.U);
        double alongV = new XYZ(v.X, v.Y, 0).GetLength() * (box.Max.V - box.Min.V);
        return UnitManager.FootToWholeMm(Math.Max(alongU, alongV));
    }

    private static bool IsPlaneAlreadyAdded(List<(XYZ Origin, XYZ Normal)> planes, XYZ origin)
    {
        foreach ((XYZ addedOrigin, XYZ addedNormal) in planes)
        {
            XYZ offset = origin - addedOrigin;
            double distanceToPlane = Math.Abs(offset.DotProduct(addedNormal));
            if (distanceToPlane < Epsilon)
            {
                return true;
            }
        }

        return false;
    }

    private static bool IsOnPlanLevel(Element element, View view) =>
        view.GenLevel is not null && element.LevelId == view.GenLevel.Id;
}
