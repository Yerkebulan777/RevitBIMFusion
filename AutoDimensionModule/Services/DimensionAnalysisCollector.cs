using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using AutoDimensionModule.Services.TextLayout;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using System.IO;

namespace AutoDimensionModule.Services;

internal static class DimensionAnalysisCollector
{
    internal sealed record RunData(
        IReadOnlyList<(DimLine Source, Dimension Dimension)> Created,
        IReadOnlyDictionary<ElementId, List<LabelFact>> Labels,
        IReadOnlyList<LabelQuad> Forecast,
        double CutZ,
        bool DebugEnabled,
        bool Shown);

    internal static bool WriteReport(ViewPlan view, RunData run, string? outputPath = null)
    {
        ILogger logger = CommonUtils.Logging.LoggerFactory.CreateLogger(nameof(DimensionAnalysisCollector));
        string path = outputPath ?? DimensionAnalysisReport.FilePath;
        bool written = false;
        try
        {
            List<ChainVerdict> verdicts = DimensionAnalysis.Analyze(CollectChainFacts(view, run));
            written = DimensionAnalysisReport.TryWriteReport(path, BuildViewHeading(view), view.Scale, verdicts, logger);
            if (written)
            {
                DimensionRunProfile.AddEntry("Analysis report: " + verdicts.Count + " chains -> " + path);
            }
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            logger.LogWarning(ex, "Analysis failed: {Path}", path);
        }

        if (run.DebugEnabled)
        {
            DrawTextZones(view, run);
        }
        return written;
    }

    private static void DrawTextZones(ViewPlan view, RunData run)
    {
        try
        {
            Document doc = view.Document;
            int count = TransactionHelper.CreateTransaction(doc, "DIM analysis text forecast", () =>
            {
                DebugLineHelper.PlanDebugLineAppearance appearance = DimLineJournal.CreateStageAppearance(view, DimLineStyles.Analysis);
                int created = 0;
                double minLength = doc.Application.ShortCurveTolerance;
                foreach (LabelQuad quad in run.Forecast)
                {
                    created += DimensionTextLayoutSession.DrawFrame(doc, view, quad, run.CutZ, minLength, appearance);
                }

                foreach ((DimLine source, _) in run.Created)
                {
                    foreach (LabelQuad quad in source.TextForecast)
                    {
                        created += DimensionTextLayoutSession.DrawFrame(doc, view, quad, run.CutZ, minLength, appearance);
                    }
                }

                if (appearance.LineStyle is GraphicsStyle style)
                {
                    DimStyleToggle.SetShown(view, style.GraphicsStyleCategory, run.Shown);
                    if (run.Shown)
                    {
                        DimStyleToggle.SetShown(view, doc.Settings.Categories.get_Item(BuiltInCategory.OST_Lines), true);
                    }
                }

                return created;
            });
            DimensionRunProfile.AddEntry("Text forecast lines and margin band (" + DimLineStyles.Analysis + "): " + count);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            CommonUtils.Logging.LoggerFactory.CreateLogger(nameof(DimensionAnalysisCollector))
                .LogWarning(ex, "Could not draw text forecast and margin band.");
        }
    }

    private static string BuildViewHeading(ViewPlan view)
    {
        Document doc = view.Document;
        string file = string.IsNullOrEmpty(doc.PathName) ? doc.Title : Path.GetFileNameWithoutExtension(doc.PathName);
        return file + " — " + view.Name;
    }

    private static List<ChainFact> CollectChainFacts(ViewPlan view, RunData run)
    {
        Document doc = view.Document;
        List<PlanWallAxes.Axis> walls = RoomHoleTargetCollector.CollectThickWallAxes(view, run.CutZ);
        var chains = new List<ChainFact>(run.Created.Count);
        foreach ((DimLine source, Dimension dimension) in run.Created)
        {
            if (!dimension.IsValidObject || dimension.Curve is not Line curve)
            {
                continue;
            }

            XYZ along = VectorHelper.CanonicalPlanAxis(new XYZ(curve.Direction.X, curve.Direction.Y, 0));
            XYZ normal = XYZ.BasisZ.CrossProduct(along);
            RoomLineCornerJoin.AxisSpan front = source.Span;
            (string room, double area) = GetRoomInfo(doc, source);
            chains.Add(new ChainFact(
                ElementIdHelper.GetRaw(dimension.Id),
                source.IsPerimeter,
                along.X,
                along.Y,
                UnitManager.FootToMm(curve.Origin.DotProduct(normal)),
                CollectWitnessFacts(doc, dimension, along, normal, source),
                run.Labels.TryGetValue(dimension.Id, out List<LabelFact>? chainLabels) ? chainLabels : [],
                PlanWallAxes.MeasureAxisGapMm(front, walls),
                room,
                area,
                source.TraceId,
                source.Score)
            {
                Weight = source.Weight,
                RoomCount = source.Rooms.Count,
            });
        }

        return chains;
    }

    private static (string Room, double AreaM2) GetRoomInfo(Document doc, DimLine line)
    {
        if (line.IsPerimeter)
        {
            return ("perimeter", 0);
        }

        if (doc.GetElement(line.Rooms[0].Id) is not Room room)
        {
            return ("—", 0);
        }

        return (room.Number, UnitManager.FootSqToMeterSq(room.Area));
    }

    private static List<WitnessFact> CollectWitnessFacts(Document doc, Dimension dimension, XYZ along, XYZ normal, DimLine source)
    {
        var witnesses = new List<WitnessFact>();
        foreach (Reference reference in dimension.References)
        {
            Element? host = doc.GetElement(reference.ElementId);
            if (host is Wall wall && doc.GetElement(wall.StackedWallOwnerId) is Wall owner)
            {
                host = owner;
            }

            if (host is Grid { Curve: Line axis })
            {
                witnesses.Add(CreateWitnessFact([axis.GetEndPoint(0), axis.GetEndPoint(1)], along, normal, ElementIdHelper.GetRaw(host.Id), WitnessHost.Grid));
            }
            else if (host is not null && TryGetFaceCorners(host, reference) is XYZ[] corners)
            {
                WitnessFact fact = CreateWitnessFact(corners, along, normal, ElementIdHelper.GetRaw(host.Id), ClassifyWitnessHost(host, along));
                string key = reference.ConvertToStableRepresentation(doc);
                witnesses.Add(fact with
                {
                    CrossesLine = source.CrossingFaceReferences.Contains(key),
                    IsCorner = source.CornerFaceReferences.Contains(key),
                });
            }
        }

        return witnesses;
    }

    private static XYZ[]? TryGetFaceCorners(Element host, Reference reference)
    {
        GeometryObject? geometry;
        try
        {
            geometry = host.GetGeometryObjectFromReference(reference);
        }
        catch (Autodesk.Revit.Exceptions.ApplicationException)
        {
            return null;
        }

        if (geometry is not PlanarFace face)
        {
            return null;
        }

        return PlanLineDimensioner.GetFaceCorners(face);
    }

    internal static WitnessFact CreateWitnessFact(XYZ[] points, XYZ along, XYZ normal, long hostId, WitnessHost kind)
    {
        double alongSum = 0;
        double perpMin = double.PositiveInfinity;
        double perpMax = double.NegativeInfinity;
        foreach (XYZ point in points)
        {
            alongSum += point.DotProduct(along);
            double perp = point.DotProduct(normal);
            perpMin = Math.Min(perpMin, perp);
            perpMax = Math.Max(perpMax, perp);
        }

        return new WitnessFact(
            UnitManager.FootToMm(alongSum / points.Length),
            UnitManager.FootToMm(perpMin),
            UnitManager.FootToMm(perpMax),
            hostId,
            kind);
    }

    private static WitnessHost ClassifyWitnessHost(Element host, XYZ along)
        => host is Wall { Location: LocationCurve { Curve: Line axis } }
            ? LineDimensionWitness.ClassifyHostDirection(along, axis.Direction)
            : WitnessHost.Other;
}
