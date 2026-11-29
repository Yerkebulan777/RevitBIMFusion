using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;
using GeometryUtils;
using RevitUtils.Helpers;
using System.Globalization;

namespace AutoDimensionModule.Services;

internal sealed record DimensionPlacementResult(
    List<(DimLine Source, Dimension Dimension)> Created,
    DimLine[] Lines,
    IReadOnlyDictionary<long, (int Requested, int Accepted)> Grids,
    (int Tried, int Helped) GridRetries)
{
    internal bool Complete { get; init; } = true;
    internal ChainFact[] Expected { get; init; } = [];
}

internal static class DimensionPlacement
{
    internal static DimensionPlacementResult CreateDimensionsInOrder(ViewPlan view, DimensionRunContext context, RunLines lines)
    {
        DimensionTextLayoutSession textLayout = context.TextLayout;
        PlanViewRun run = context.Run;
        DimLineJournal.LogStageMessage(DimLineJournal.CreateDimensions, "miss: gone=element gone, level=not on GenLevel, skip=not wall or grid, curtain=curtain wall, skew=grid not parallel/perpendicular, grid=grid off, z=face off CutZ, clip=projection off segment, coplanar=same plane, noface=no faces, near=hidden by nearby face (FacePickMm), ends=both ends, face-X=host kept but one of its faces lost for reason X");
        (List<DimensionPlacementRequest> requests, ChainFact[] facts) = DimensionChainRequests.PrepareRequestsAndFacts(context, lines);
        ChainFact[] expected = [.. facts.Select((fact, i) => fact with { TraceId = requests[i].Source.TraceId }).Where(static fact => fact.Witnesses.Count >= 2)];

        var created = new List<(DimLine Source, Dimension Dimension)>();
        bool complete = true;
        var survivors = new DimLine?[requests.Count];
        var changed = new List<DimLine>();
        var rejectedReferences = new List<string>();
        var grids = new SortedDictionary<long, (int Requested, int Accepted)>();
        (int Tried, int Helped) gridRetries = (0, 0);
        foreach (int index in DimensionAnalysis.PlacementOrder(facts))
        {
            DimensionPlacementRequest request = requests[index];
            PreparedDimensionReferences chainReferences = request.References;
            bool referencesChanged = false;
            var references = new List<Reference>(chainReferences.Faces.Count);
            for (int k = 0; k < chainReferences.Faces.Count; k++)
            {
                references.Add(chainReferences.Faces[k].Reference);
            }

            string miss = DescribeMissingReferences(chainReferences);
            DimLine source = request.Source;
            if (facts[index].Witnesses.Count == 0)
            {
                DimLineJournal.LogStageMessage(DimLineJournal.Dimensions, "#" + source.TraceId + " no retained faces" + miss);
                continue;
            }

            using Line? geometry = run.CreateLine(source);
            if (geometry is null)
            {
                continue;
            }

            using Line dimensionLine = WithOverhang(geometry);
            Dimension? made = PlanLineDimensioner.TryCreateDimension(view, dimensionLine, references, request.Type, source.TraceId, out bool? gridRetryHelped);
            if (references.Count >= 2 && made is null)
            {
                throw new InvalidOperationException($"Не удалось создать размер цепочки #{source.TraceId}. Изменения вида отменены.");
            }
            if (gridRetryHelped is bool helped)
            {
                gridRetries = (gridRetries.Tried + 1, gridRetries.Helped + (helped ? 1 : 0));
                DimLineJournal.LogStageMessage(DimLineJournal.CreateDimensions, "#" + request.Source.TraceId + " grid element reference: " + (helped ? "helped" : "did not help"));
            }

            complete &= references.Count < 2 || made is not null;
            HashSet<ElementId> accepted = made is null ? [] : [.. made.References.Cast<Reference>().Select(static reference => reference.ElementId)];
            // С одной ссылкой размер в Revit не отправляется — ось не запрошена и не отвергнута.
            if (references.Count >= 2)
            {
                UpdateGridStatistics(chainReferences.Faces, new GridStatistics(accepted, grids));
            }

            if (made is Dimension dimension)
            {
                ExistingLinearDimensionPolicy.MarkAsAutoDimension(dimension);
                bool[] landed = GetAcceptedReferences(view.Document, chainReferences.Faces, dimension, accepted);
                bool referencesRejected = landed.Contains(false);
                referencesChanged |= referencesRejected;
                complete &= !referencesRejected;
                if (referencesRejected)
                {
                    rejectedReferences.Add("#" + request.Source.TraceId + " NewDimension rejected " + FormatWitnesses(facts[index], k => !landed[k]));
                    DimLineJournal.LogStageMessage(DimLineJournal.CreateDimensions, "#" + request.Source.TraceId + " NewDimension rejected " + FormatWitnesses(facts[index], k => !landed[k]));
                }

                source = DimensionChainRequests.TrimToRetainedReferences(request.Source, facts[index], landed)!;
                textLayout.RegisterCreatedDimension(dimension, request.TextAxes, facts[index] with
                {
                    DimensionId = ElementIdHelper.GetRaw(dimension.Id),
                    TraceId = request.Source.TraceId,
                    Witnesses = [.. facts[index].Witnesses.Where((_, k) => landed[k])],
                });
                created.Add((source, dimension));
                DimLineJournal.LogCreatedDimension(request.Source, ElementIdHelper.GetRaw(dimension.Id), miss);
            }
            else if (request.Source.TraceId != 0)
            {
                DimLineJournal.LogStageMessage(DimLineJournal.CreateDimensions, "#" + request.Source.TraceId + " nodim" + miss);
            }

            survivors[index] = source;
            if (referencesChanged)
            {
                changed.Add(source);
            }
        }

        DimLineJournal.DrawReferences(view, changed, run);
        if (rejectedReferences.Count > 0)
        {
            string details = string.Join(Environment.NewLine, rejectedReferences);
            CommonUtils.Logging.LogManager.ResolveLogger().Write(DateTime.Now, Microsoft.Extensions.Logging.LogLevel.Warning, nameof(DimensionPlacement), "References rejected:" + Environment.NewLine + details, null);
        }

        return new DimensionPlacementResult(created, [.. survivors.OfType<DimLine>()], grids, gridRetries) { Complete = complete, Expected = expected };
    }

    private readonly record struct GridStatistics(HashSet<ElementId> Accepted, SortedDictionary<long, (int Requested, int Accepted)> Grids);

    private static void UpdateGridStatistics(IReadOnlyList<PlanLineDimensioner.PickedFace> faces, GridStatistics stats)
    {
        foreach (PlanLineDimensioner.PickedFace face in faces)
        {
            if (face.Host == WitnessHost.Grid)
            {
                (int requested, int taken) = stats.Grids.TryGetValue(face.HostId, out var count) ? count : (0, 0);
                stats.Grids[face.HostId] = (requested + 1, taken + (stats.Accepted.Contains(face.Reference.ElementId) ? 1 : 0));
            }
        }
    }

    private static string FormatWitnesses(ChainFact fact, Func<int, bool> pick, Func<int, string>? suffix = null) =>
        string.Join(", ", Enumerable.Range(0, fact.Witnesses.Count).Where(pick)
            .Select(k => fact.Witnesses[k].HostId + "@" + Math.Round(fact.Witnesses[k].AlongMm).ToString(CultureInfo.InvariantCulture) + (suffix?.Invoke(k) ?? string.Empty)));

    private static string DescribeMissingReferences(PreparedDimensionReferences prepared)
    {
        var parts = new SortedDictionary<long, string>(prepared.Miss);
        foreach (PlanLineDimensioner.PickedFace face in prepared.Faces)
        {
            // A host with a picked face is not missing, unless only part of its faces were lost.
            if (face.HostId != 0 && parts.TryGetValue(face.HostId, out string? why) && !why.StartsWith(DimensionReferenceSelection.PartialMissPrefix, StringComparison.Ordinal))
            {
                _ = parts.Remove(face.HostId);
            }
        }

        return parts.Count == 0
            ? string.Empty
            : " miss " + string.Join(" ", parts.Select(static pair => pair.Key + "=" + pair.Value));
    }

    private static bool[] GetAcceptedReferences(Document doc, List<PlanLineDimensioner.PickedFace> faces, Dimension dimension, HashSet<ElementId> accepted)
    {
        HashSet<string> references = [.. dimension.References.Cast<Reference>().Select(reference => reference.ConvertToStableRepresentation(doc))];
        return [.. faces.Select(face => references.Contains(face.StableKey) || (face.Host == WitnessHost.Grid && accepted.Contains(face.Reference.ElementId)))];
    }

    private static Line WithOverhang(Line line)
    {
        XYZ overhang = line.Direction * UnitManager.MmToFoot(DimensionThresholds.DimensionLineOverhangMm);
        return Line.CreateBound(line.GetEndPoint(0) - overhang, line.GetEndPoint(1) + overhang);
    }
}
