using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using AutoDimensionModule.Core;
using AutoDimensionModule.Models;
using CommonUtils.FileSystem;
using CommonUtils.Logging;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;
using System.IO;

namespace AutoDimensionModule.Services;

// Шаг 16 Анализ: созданные размеры → факты → секция AutoDimensionAnalysis.md. Модель только читается.
internal static class DimensionAnalysisCollector
{
    // Сбой анализа прогон не валит: размеры уже закоммичены. Шаг необязательный и только читает — ловится всё, кроме фатального.
    internal static void Write(
        ViewPlan view,
        IReadOnlyList<(DimLine Source, Dimension Dimension)> created,
        IReadOnlyDictionary<ElementId, List<LabelFact>> labels)
    {
        try
        {
            List<ChainVerdict> verdicts = DimensionAnalysis.Analyze(Collect(view, created, labels));
            MarkdownDocument report = MarkdownDocument.Load(DimensionAnalysisReport.FilePath);
            DimensionAnalysisReport.Upsert(report, Heading(view), DateTime.Now, view.Scale, verdicts);
            report.Save(DimensionAnalysisReport.FilePath);
            DimensionRunProfile.Note("analysis " + verdicts.Count + " → " + DimensionAnalysisReport.FilePath);
        }
        catch (Exception ex) when (ex is not (OutOfMemoryException or StackOverflowException))
        {
            LogManager.ResolveLogger().Write(DateTime.Now, LogLevel.Warning, nameof(DimensionAnalysisCollector), "Анализ не записан: " + ex.Message, null);
        }
    }

    private static string Heading(ViewPlan view)
    {
        Document doc = view.Document;
        string file = string.IsNullOrEmpty(doc.PathName) ? doc.Title : Path.GetFileNameWithoutExtension(doc.PathName);
        return file + " — " + view.Name;
    }

    private static List<ChainFact> Collect(
        ViewPlan view,
        IReadOnlyList<(DimLine Source, Dimension Dimension)> created,
        IReadOnlyDictionary<ElementId, List<LabelFact>> labels)
    {
        Document doc = view.Document;
        List<RoomHoleGridReach.Axis> walls = RoomHoleTargetCollector.CollectThickWallAxes(view, PlanDimensionSettings.CutZ);
        var chains = new List<ChainFact>(created.Count);
        foreach ((DimLine source, Dimension dimension) in created)
        {
            if (!dimension.IsValidObject || dimension.Curve is not Line curve)
            {
                continue;
            }

            XYZ along = VectorHelper.CanonicalPlanAxis(new XYZ(curve.Direction.X, curve.Direction.Y, 0));
            XYZ normal = XYZ.BasisZ.CrossProduct(along);
            RoomLineCornerJoin.AxisSpan front = source.Span;
            RoomLineCornerJoin.AxisSpan back = front with { ShiftNormal = front.ShiftNormal.Negate(), PerpOffset = -front.PerpOffset };
            int backGap = RoomHoleGridReach.AxisGapMm(back, walls);
            int beyondGap = backGap == int.MaxValue
                ? int.MaxValue
                : RoomHoleGridReach.AxisGapMm(back with { PerpOffset = back.PerpOffset + UnitManager.MmToFoot(backGap + 1) }, walls);
            (string room, double area) = RoomOf(doc, source);
            chains.Add(new ChainFact(
                ElementIdHelper.GetRaw(dimension.Id),
                source.IsPerimeter,
                along.X,
                along.Y,
                UnitManager.FootToMm(curve.Origin.DotProduct(normal)),
                Witnesses(doc, dimension, along, normal),
                labels.TryGetValue(dimension.Id, out List<LabelFact>? chainLabels) ? chainLabels : [],
                RoomHoleGridReach.AxisGapMm(front, walls),
                backGap,
                beyondGap,
                room,
                area));
        }

        return chains;
    }

    private static (string Room, double AreaM2) RoomOf(Document doc, DimLine line)
    {
        if (line.IsPerimeter)
        {
            return ("периметр", 0);
        }

        if (doc.GetElement(line.Dominant.Room.Id) is not Room room)
        {
            return ("—", 0);
        }

        string name = room.get_Parameter(BuiltInParameter.ROOM_NAME)?.AsString() ?? string.Empty;
        return ((room.Number + " " + name).Trim(), UnitManager.FootSqToMeterSq(room.Area));
    }

    // Положение — по грани (или оси Grid), а не по сегментам: так видно, чья это привязка.
    private static List<WitnessFact> Witnesses(Document doc, Dimension dimension, XYZ along, XYZ normal)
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
                witnesses.Add(Fact([axis.GetEndPoint(0), axis.GetEndPoint(1)], along, normal, host, WitnessHost.Grid));
            }
            else if (host is not null && FaceCorners(host, reference) is XYZ[] corners)
            {
                witnesses.Add(Fact(corners, along, normal, host, HostOf(host, along)));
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

    private static WitnessFact Fact(XYZ[] points, XYZ along, XYZ normal, Element host, WitnessHost kind)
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
            ElementIdHelper.GetRaw(host.Id),
            kind);
    }

    private static WitnessHost HostOf(Element host, XYZ along)
        => host is Wall { Location: LocationCurve { Curve: Line axis } }
            ? LineDimensionWitness.Classify(along, axis.Direction) switch
            {
                LineDimensionWitnessKind.Along => WitnessHost.Along,
                LineDimensionWitnessKind.Crossing => WitnessHost.Crossing,
                _ => WitnessHost.Other,
            }
            : WitnessHost.Other;
}
