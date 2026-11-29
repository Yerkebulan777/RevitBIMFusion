using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;
using GeometryUtils;
using RevitUtils.Helpers;
using System.Globalization;

namespace AutoDimensionModule.Services;

internal readonly record struct TextLayoutChainAxes(XYZ Along, XYZ ShiftNormal);

internal sealed record PreparedDimensionReferences(
    List<PlanLineDimensioner.PickedFace> Faces,
    Dictionary<long, string> Miss);

internal sealed record DimensionRunContext(DimensionTextLayoutSession TextLayout, PlanViewRun Run, DimLineContext Scoring, FaceTable Faces)
{
    internal List<PlanLineDimensioner.PickedFace> FacesOf(DimLine line) => Faces.Resolve(line.ReferenceKeys);

    internal PreparedDimensionReferences ReferencesOf(DimLine line)
        => new(FacesOf(line), line.ReferenceMiss.ToDictionary(static pair => pair.Key, static pair => pair.Value));

    internal PreparedDimensionReferences MergeReferences(DimLine left, DimLine right)
        => new(
            Faces.Resolve(left.ReferenceKeys.Union(right.ReferenceKeys, StringComparer.Ordinal)),
            left.ReferenceMiss.Concat(right.ReferenceMiss)
                .GroupBy(static item => item.Key).ToDictionary(static group => group.Key, static group => group.First().Value));

    internal Dictionary<LabelObstacles, PlanXyIndex> ObstacleIndexes { get; } = [];
    internal Dictionary<int, double> FineMovedAxes { get; } = [];
}

internal readonly record struct DimensionPlacementRequest(
    Line Line,
    DimensionType Type,
    TextLayoutChainAxes TextAxes,
    DimLine Source,
    PreparedDimensionReferences References);

internal static class DimensionChainRequests
{
    // Припуск за крайней сохранённой гранью укороченной линии.
    internal const double TrimTailMm = 100;

    internal static void RefreshPlacementScores(DimensionRunContext context, RunLines lines)
    {
        List<DimLine> all = lines.PerimeterFirst;
        for (int i = 0; i < all.Count; i++)
        {
            DimLine line = all[i];
            all[i] = CompleteRetainedSource(context, line, context.FacesOf(line));
        }

        all = context.Scoring.RefreshCrowding(all);
        for (int i = 0; i < lines.Perimeter.Count; i++)
        {
            lines.Perimeter[i] = all[i];
        }
        for (int i = 0; i < lines.Rooms.Count; i++)
        {
            lines.Rooms[i] = all[lines.Perimeter.Count + i];
        }
    }

    internal static DimLine? PrepareRetainedSource(DimensionPlacementRequest request, ChainFact fact, int[] references)
    {
        bool[] keep = [.. Enumerable.Range(0, fact.Witnesses.Count).Select(references.Contains)];
        if (TrimToRetainedReferences(request.Source, fact, keep) is not DimLine source)
        {
            return null;
        }

        PlanLineDimensioner.PickedFace[] faces = [.. references.Select(index => request.References.Faces[index])];
        HashSet<long> hosts = [.. faces.SelectMany(static face => new[] { face.HostId, ElementIdHelper.GetRaw(face.Reference.ElementId) })];
        HashSet<string> keys = [.. faces.Select(static face => face.StableKey)];
        double[] alongFt = [.. faces.Select(face => VectorHelper.CalculateCentroid(face.Corners).DotProduct(source.Direction))];
        FaceDuplicates.Owner[] owners = [.. faces.Select(static face => new FaceDuplicates.Owner(face.HostId, face.Weight))];
        Array.Sort(alongFt, owners);
        return source.KeepBoundaryIds(hosts.Contains) with
        {
            DimensionElementIds = [.. source.DimensionElementIds.Where(hosts.Contains)],
            CrossingFaceReferences = [.. source.CrossingFaceReferences.Where(keys.Contains)],
            CornerFaceReferences = [.. source.CornerFaceReferences.Where(keys.Contains)],
            ReferenceAlongFt = alongFt,
            ReferenceOwners = owners,
            ReferenceFaces = [],
            DuplicateFaces = 0,
            DuplicateWith = [],
        };
    }

    internal static DimLine ScoreRetainedSource(DimensionRunContext context, DimLine source, IReadOnlyList<PlanLineDimensioner.PickedFace> faces, IReadOnlyList<DimLine> neighbours)
    {
        DimLine completed = CompleteRetainedSource(context, source, faces);
        return DimLineCrowding.RecalculateCrowdingAndCrossings(completed, neighbours, context.Scoring.GapObstacles);
    }

    // No ResolveBoundarySources: a retained source keeps the sticky weight of its chain, trimming faces must not re-elect it (Docs/AutoDimension-Model.md, "Липкий" вес).
    internal static DimLine CompleteRetainedSource(DimensionRunContext context, DimLine source, IReadOnlyList<PlanLineDimensioner.PickedFace> faces)
    {
        return context.Scoring.ScoreWithKnownFaces(source, [.. faces.Select(static face => face.ToMeasurementFace())], resolveBoundarySources: false);
    }

    internal static (List<DimensionPlacementRequest> Requests, ChainFact[] Facts) PrepareRequestsAndFacts(DimensionRunContext context, RunLines lines)
    {
        List<DimensionPlacementRequest> requests = BuildRequests(context, lines);
        return (requests, [.. requests.Select((request, index) => CreateChainFact(context, request, index))]);
    }

    private static List<DimensionPlacementRequest> BuildRequests(DimensionRunContext context, RunLines lines)
    {
        var requests = new List<DimensionPlacementRequest>(lines.Perimeter.Count + lines.Rooms.Count);

        foreach (DimLine line in lines.PerimeterFirst)
        {
            if (context.Run.CreateLine(line) is not Line geometry)
            {
                DimLineJournal.LogStageMessage(DimLineJournal.Dimensions, "#" + line.TraceId + " no request: line too short");
                continue;
            }

            PreparedDimensionReferences selected = context.ReferencesOf(line);
            XYZ direction = geometry.Direction;
            requests.Add(new DimensionPlacementRequest(
                geometry,
                context.Run.GetDimensionType(direction),
                new TextLayoutChainAxes(direction, line.ShiftNormal),
                line,
                selected));
        }

        return requests;
    }

    internal static ChainFact? CreateRetainedChainFact(DimensionRunContext context, DimLine source, PreparedDimensionReferences references)
    {
        using Line? geometry = context.Run.CreateLine(source);
        if (geometry is null)
        {
            return null;
        }

        var request = new DimensionPlacementRequest(geometry, context.Run.GetDimensionType(source.Direction), new(source.Direction, source.ShiftNormal), source, references);
        return CreateChainFact(context, request, 0);
    }

    internal static DimensionPlacementRequest? PrepareGridRemovalRequest(DimensionRunContext context, DimensionPlacementRequest original, ChainFact fact, int[] references, IReadOnlyList<DimLine> neighbours)
    {
        if (PrepareRetainedSource(original, fact, references) is not DimLine source)
        {
            return null;
        }
        PlanLineDimensioner.PickedFace[] faces = [.. references.Select(i => original.References.Faces[i])];
        source = ScoreRetainedSource(context, source, faces, neighbours);
        if (context.Run.CreateLine(source) is not Line geometry)
        {
            return null;
        }
        return original with { Line = geometry, Source = source, References = original.References with { Faces = [.. faces] } };
    }

    internal static ChainFact CreateChainFact(DimensionRunContext context, DimensionPlacementRequest request, int index)
    {
        DimensionTextLayoutSession textLayout = context.TextLayout;
        XYZ direction = request.Line.Direction;
        XYZ along = VectorHelper.CanonicalPlanAxis(new XYZ(direction.X, direction.Y, 0));
        XYZ normal = XYZ.BasisZ.CrossProduct(along);
        List<WitnessFact> witnesses = [.. request.References.Faces.Select(face =>
        {
            WitnessFact fact = DimLineMeasurement.CreateWitnessFact(face.Corners, along, normal, face.HostId, face.Host);
            string key = face.StableKey;
            return fact with
            {
                ReferenceKey = key,
                CrossesLine = request.Source.CrossingFaceReferences.Contains(key),
                IsCorner = request.Source.CornerFaceReferences.Contains(key),
                Weight = face.Weight,
                ThicknessMm = face.ThicknessMm,
            };
        })];
        LabelMetrics typeMetrics = textLayout.Metrics.GetForType(request.Type);
        List<LabelFact> labels = BuildSegmentLabels(
            witnesses,
            chars => UnitManager.FootToMm(typeMetrics.WithVisibleTextWidth(new VisibleText(chars, Overridden: false)).Width),
            UnitManager.FootToMm(typeMetrics.Height));
        return new ChainFact(
            index,
            request.Source.IsPerimeter,
            along.X,
            along.Y,
            UnitManager.FootToMm(request.Line.Origin.DotProduct(normal), 9),
            witnesses,
            labels,
            request.Source.WallAxisGapMm,
            Room: string.Empty,
            RoomAreaM2: 0)
        {
            TraceId = request.Source.TraceId,
            Weight = request.Source.Weight,
            RoomCount = request.Source.Rooms.Count,
            ReferenceElementIds = [.. request.References.Faces.Select(static face => face.HostId).Distinct()],
            RoomIds = CollectRoomIds(request.Source),
            Score = request.Source.Score,
            ShiftNormal = new LabelPoint(request.Source.ShiftNormal.X, request.Source.ShiftNormal.Y),
            ShiftScore = request.Source.ShiftScore,
        };
    }

    internal static DimLine? TrimToRetainedReferences(DimLine source, ChainFact fact, bool[] keep)
    {
        bool reversed = source.Direction.X * fact.Dx + source.Direction.Y * fact.Dy < 0;
        double min = UnitManager.FootToMm(reversed ? -source.AlongMax : source.AlongMin);
        double max = UnitManager.FootToMm(reversed ? -source.AlongMin : source.AlongMax);
        if (FindRetainedExtent(fact, keep, min, max) is not { } span)
        {
            return null;
        }

        double newMin = reversed ? -span.MaxMm : span.MinMm;
        double newMax = reversed ? -span.MinMm : span.MaxMm;
        double oldMin = reversed ? -max : min;
        double oldMax = reversed ? -min : max;
        double start = newMin == oldMin ? source.AlongMin : UnitManager.MmToFoot(newMin);
        double end = newMax == oldMax ? source.AlongMax : UnitManager.MmToFoot(newMax);
        return source with { AlongMin = start, AlongMax = end };
    }

    internal static IReadOnlyList<long> CollectRoomIds(DimLine line)
    {
        var ids = new HashSet<long>();
        for (int i = 0; i < line.Rooms.Count; i++)
        {
            ids.Add(ElementIdHelper.GetRaw(line.Rooms[i].Id));
        }

        for (int i = 0; i < line.EnteredRooms.Count; i++)
        {
            ids.Add(ElementIdHelper.GetRaw(line.EnteredRooms[i].Id));
        }

        return [.. ids];
    }

    internal static (double MinMm, double MaxMm)? FindRetainedExtent(ChainFact chain, bool[] keep, double minMm, double maxMm)
    {
        double min = double.PositiveInfinity;
        double max = double.NegativeInfinity;
        for (int k = 0; k < keep.Length; k++)
        {
            if (keep[k])
            {
                min = Math.Min(min, chain.Witnesses[k].AlongMm);
                max = Math.Max(max, chain.Witnesses[k].AlongMm);
            }
        }

        if (double.IsPositiveInfinity(min))
        {
            return null;
        }

        double start = min - chain.AlongMinMm > DimensionThresholds.CornerJoinMm ? min - TrimTailMm : minMm;
        double end = chain.AlongMaxMm - max > DimensionThresholds.CornerJoinMm ? max + TrimTailMm : maxMm;
        return (start, end);
    }

    internal static List<LabelFact> BuildSegmentLabels(IReadOnlyList<WitnessFact> witnesses, Func<int, double> widthMm, double heightMm)
    {
        double[] along = [.. witnesses.Select(static witness => witness.AlongMm).OrderBy(static value => value)];
        var labels = new List<LabelFact>(Math.Max(0, along.Length - 1));
        for (int k = 1; k < along.Length; k++)
        {
            long value = (long)Math.Round(along[k] - along[k - 1]);
            if (value > 0)
            {
                labels.Add(new LabelFact(widthMm(value.ToString(CultureInfo.InvariantCulture).Length), heightMm, false));
            }
        }

        return labels;
    }
}
