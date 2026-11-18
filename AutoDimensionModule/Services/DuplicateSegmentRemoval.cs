using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;
using GeometryUtils;
using RevitUtils.Helpers;
using System.Globalization;

namespace AutoDimensionModule.Services;

internal static class DuplicateSegmentRemoval
{
    internal static RunLines RemoveDuplicateSegments(DimensionRunContext context, RunLines lines)
    {
        var hostWeights = new Dictionary<long, BoundaryWeight>();
        return UnifiedDuplicateMerge.Resolve(
            context,
            lines,
            faces => HasOnlyAuxiliaryFaces(faces, context.Scoring.View, hostWeights));
    }

    // Grid faces are ignored; a line with no non-Grid face is not "Auxiliary-only" and stays.
    private static bool HasOnlyAuxiliaryFaces(IEnumerable<PlanLineDimensioner.PickedFace> faces, View view, Dictionary<long, BoundaryWeight> hostWeights)
    {
        bool any = false;
        foreach (PlanLineDimensioner.PickedFace face in faces.Where(static face => face.Host != WitnessHost.Grid))
        {
            BoundaryWeight weight = BoundaryWeightResolver.ResolveCached(face.HostId, view, hostWeights);

            if (weight != BoundaryWeight.Auxiliary)
            {
                return false;
            }

            any = true;
        }

        return any;
    }

    internal static int RemoveShortAuxiliaryReferences(DimensionRunContext context, RunLines runLines)
    {
        int totalRemoved = 0;
        // Faces of one line share the row: "#id Grid 1, Grid 2 removed: <reason>" instead of a row per face.
        var removedByLine = new Dictionary<(int TraceId, string Reason), List<string>>();
        ProcessLines(runLines.Perimeter);
        ProcessLines(runLines.Rooms);
        foreach (KeyValuePair<(int TraceId, string Reason), List<string>> removed in removedByLine)
        {
            DimLineJournal.LogStageMessage(DimLineJournal.Dimensions, $"#{removed.Key.TraceId} {string.Join(", ", removed.Value)} removed: {removed.Key.Reason}");
        }

        return totalRemoved;

        void ProcessLines(List<DimLine> lines)
        {
            for (int index = 0; index < lines.Count; index++)
            {
                DimLine line = lines[index];
                PreparedDimensionReferences prepared = context.ReferencesOf(line);
                if (prepared.Faces.Count <= 2
                    || !prepared.Faces.Any(static face => face.Weight == BoundaryWeight.Auxiliary)
                    || context.Run.CreateLine(line) is not Line geometry)
                {
                    continue;
                }

                DimensionType dimType = context.Run.GetDimensionType(geometry.Direction);
                LabelMetrics glyph = context.TextLayout.Metrics.GetForType(dimType);
                XYZ alongXyz = VectorHelper.CanonicalPlanAxis(new XYZ(geometry.Direction.X, geometry.Direction.Y, 0));
                XYZ normalXyz = XYZ.BasisZ.CrossProduct(alongXyz);
                var alongPoint = new LabelPoint(alongXyz.X, alongXyz.Y);
                var normalPoint = new LabelPoint(normalXyz.X, normalXyz.Y);

                var witnesses = new WitnessFact[prepared.Faces.Count];
                for (int i = 0; i < prepared.Faces.Count; i++)
                {
                    PlanLineDimensioner.PickedFace face = prepared.Faces[i];
                    witnesses[i] = DimLineMeasurement.CreateWitnessFact(face.Corners, alongXyz, normalXyz, face.HostId, face.Host) with { Weight = face.Weight, ThicknessMm = face.ThicknessMm };
                }

                int[] keptIndices = PlanGridRemoval.FilterShortAuxiliaryIndices(
                    witnesses,
                    lengthFt =>
                    {
                        int chars = Math.Max(1, ((long)Math.Round(UnitManager.FootToMm(lengthFt))).ToString(CultureInfo.InvariantCulture).Length);
                        return glyph.WithVisibleTextWidth(new VisibleText(chars, Overridden: false)).Width;
                    },
                    alongPoint,
                    normalPoint,
                    (removed, reason) =>
                    {
                        totalRemoved++;
                        var key = (line.TraceId, reason);
                        if (!removedByLine.TryGetValue(key, out List<string>? faces))
                        {
                            removedByLine[key] = faces = [];
                        }

                        faces.Add($"{removed.Host} {removed.HostId}");
                    });

                if (keptIndices.Length != prepared.Faces.Count)
                {
                    HashSet<int> keptSet = [.. keptIndices];
                    lines[index] = PlanGridRemoval.TrimToKeptWitnesses(line, alongXyz, witnesses, keptIndices) with
                    {
                        ReferenceKeys = [.. keptIndices.Select(i => prepared.Faces[i].StableKey)],
                        RemovedReferenceKeys = [.. line.RemovedReferenceKeys
                            .Union(prepared.Faces.Where((_, i) => !keptSet.Contains(i)).Select(static face => face.StableKey), StringComparer.Ordinal)],
                    };
                }
            }
        }
    }
}
