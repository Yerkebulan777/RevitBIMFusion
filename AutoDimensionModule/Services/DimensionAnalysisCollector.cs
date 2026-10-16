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

// Шаг 14: факты солвера → отчёт и отладочные рамки. Размеры не меняет.
internal static class DimensionAnalysisCollector
{
    internal sealed record RunData(
        IReadOnlyList<(DimLine Source, Dimension Dimension)> Created,
        IReadOnlyDictionary<ElementId, List<LabelFact>> Labels,
        double CutZ,
        bool DebugEnabled,
        bool Shown);

    // Сбой анализа прогон не валит: размеры уже закоммичены.
    internal static void Write(ViewPlan view, RunData run)
    {
        ILogger logger = CommonUtils.Logging.LoggerFactory.CreateLogger(nameof(DimensionAnalysisCollector));
        try
        {
            List<ChainVerdict> verdicts = DimensionAnalysis.Analyze(Collect(view, run));
            if (DimensionAnalysisReport.TryWrite(DimensionAnalysisReport.FilePath, Heading(view), view.Scale, verdicts, logger))
            {
                DimensionRunProfile.Note("Отчёт анализа: " + verdicts.Count + " цепочек → " + DimensionAnalysisReport.FilePath);
            }
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            logger.LogWarning(ex, "Сбой анализа: {Path}", DimensionAnalysisReport.FilePath);
        }

        if (run.DebugEnabled)
        {
            DrawTextZones(view, run);
        }
    }

    private static void DrawTextZones(ViewPlan view, RunData run)
    {
        try
        {
            Document doc = view.Document;
            int count = TransactionHelper.CreateTransaction(doc, "DIM analysis text zones", () =>
            {
                DebugLineHelper.PlanDebugLineAppearance appearance = DimLineJournal.StageAppearance(view, DimLineStyles.Analysis);
                int created = 0;
                double minLength = doc.Application.ShortCurveTolerance;
                // Прогноз склейки 10 рядом с итоговыми рамками: тот же слой.
                foreach ((DimLine source, _) in run.Created)
                {
                    foreach (LabelQuad quad in source.TextForecast)
                    {
                        created += DimensionTextLayoutSession.DrawFrame(doc, view, quad, run.CutZ, minLength, appearance);
                    }
                }

                foreach (List<LabelFact> chain in run.Labels.Values)
                {
                    foreach (LabelFact label in chain)
                    {
                        if (label.Placement is { } placement)
                        {
                            created += DimensionTextLayoutSession.DrawFrame(doc, view, placement.Frame, run.CutZ, minLength, appearance);
                        }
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
            DimensionRunProfile.Note("Линии занятой зоны текста (14 DIM Analysis): " + count);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            CommonUtils.Logging.LoggerFactory.CreateLogger(nameof(DimensionAnalysisCollector))
                .LogWarning(ex, "Не удалось нарисовать занятую зону размерного текста.");
        }
    }

    private static string Heading(ViewPlan view)
    {
        Document doc = view.Document;
        string file = string.IsNullOrEmpty(doc.PathName) ? doc.Title : Path.GetFileNameWithoutExtension(doc.PathName);
        return file + " — " + view.Name;
    }

    private static List<ChainFact> Collect(ViewPlan view, RunData run)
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
            (string room, double area) = RoomOf(doc, source);
            chains.Add(new ChainFact(
                ElementIdHelper.GetRaw(dimension.Id),
                source.IsPerimeter,
                along.X,
                along.Y,
                UnitManager.FootToMm(curve.Origin.DotProduct(normal)),
                Witnesses(doc, dimension, along, normal, source.CrossingFaceReferences),
                run.Labels.TryGetValue(dimension.Id, out List<LabelFact>? chainLabels) ? chainLabels : [],
                PlanWallAxes.AxisGapMm(front, walls),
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

    private static (string Room, double AreaM2) RoomOf(Document doc, DimLine line)
    {
        if (line.IsPerimeter)
        {
            return ("периметр", 0);
        }

        if (doc.GetElement(line.Rooms[0].Id) is not Room room)
        {
            return ("—", 0);
        }

        // Только номер: имя и назначение на раскладку не влияют.
        return (room.Number, UnitManager.FootSqToMeterSq(room.Area));
    }

    // Положение — по грани (или оси Grid), а не по сегментам: так видно, чья это привязка.
    private static List<WitnessFact> Witnesses(Document doc, Dimension dimension, XYZ along, XYZ normal, IReadOnlyList<string> crossingReferences)
    {
        var witnesses = new List<WitnessFact>();
        foreach (Reference reference in dimension.References)
        {
            // Как в PlanLineDimensioner: грань стены в стопке принадлежит владельцу.
            Element? host = doc.GetElement(reference.ElementId);
            if (host is Wall wall && doc.GetElement(wall.StackedWallOwnerId) is Wall owner)
            {
                host = owner;
            }

            if (host is Grid { Curve: Line axis })
            {
                witnesses.Add(Fact([axis.GetEndPoint(0), axis.GetEndPoint(1)], along, normal, ElementIdHelper.GetRaw(host.Id), WitnessHost.Grid));
            }
            else if (host is not null && FaceCorners(host, reference) is XYZ[] corners)
            {
                WitnessFact fact = Fact(corners, along, normal, ElementIdHelper.GetRaw(host.Id), HostOf(host, along));
                string key = reference.ConvertToStableRepresentation(doc);
                witnesses.Add(fact with { CrossesLine = crossingReferences.Contains(key) });
            }
        }

        return witnesses;
    }

    private static XYZ[]? FaceCorners(Element host, Reference reference)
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

        BoundingBoxUV box = face.GetBoundingBox();
        return
        [
            face.Evaluate(box.Min),
            face.Evaluate(box.Max),
            face.Evaluate(new UV(box.Min.U, box.Max.V)),
            face.Evaluate(new UV(box.Max.U, box.Min.V)),
        ];
    }

    // Тот же факт строит DimensionPlacement до NewDimension — для ReferenceLedger.
    internal static WitnessFact Fact(XYZ[] points, XYZ along, XYZ normal, long hostId, WitnessHost kind)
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

    private static WitnessHost HostOf(Element host, XYZ along)
        => host is Wall { Location: LocationCurve { Curve: Line axis } }
            ? LineDimensionWitness.Classify(along, axis.Direction)
            : WitnessHost.Other;
}
