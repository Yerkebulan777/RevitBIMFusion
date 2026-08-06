using Autodesk.Revit.DB;
using AutoDimensionModule.Core;
using GeometryUtils;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace AutoDimensionModule.Services;

/// <summary>
/// Смещение чёрных debug-линий периметра наружу на <see cref="DimensionThresholds.PerimeterOffsetMm"/>
/// и удлинение на <see cref="DimensionThresholds.PerimeterOffsetLineExtensionMm"/> с каждого конца.
/// Каждая сторона независимо (<see cref="Curve.CreateOffset"/>), без стыковки углов.
/// Сторона offset (наружу) — по flood-grid; см. <see cref="ResolveOutwardSign"/>.
/// </summary>
internal static class PerimeterContourOffset
{
    /// <summary>Возвращает линии для отрисовки: offset + удлинение.</summary>
    internal static List<Line> Apply(IReadOnlyList<Line> contourLines, GridFloodFill? floodGrid, ILogger? logger = null)
    {
        if (contourLines is null || contourLines.Count == 0)
        {
            return [];
        }

        double offsetDistance = UnitManager.MmToFoot(DimensionThresholds.PerimeterOffsetMm);
        double extension = UnitManager.MmToFoot(DimensionThresholds.PerimeterOffsetLineExtensionMm);
        XYZ normal = XYZ.BasisZ;
        TopologyPoint centroid = ComputeCentroid(contourLines);

        var result = new List<Line>(contourLines.Count);
        int offsetCount = 0;
        int fallbackCount = 0;

        for (int index = 0; index < contourLines.Count; index++)
        {
            Line source = contourLines[index];
            double signedDistance = ResolveOutwardSign(source, offsetDistance, normal, centroid, floodGrid);

            Line working = source;
            if (TryOffsetLine(source, signedDistance, normal, out Line? offsetLine) && offsetLine is not null)
            {
                working = offsetLine;
                offsetCount++;
            }
            else
            {
                fallbackCount++;
                logger?.LogWarning(
                    "Контур offset: CreateOffset стороны {Index} не дал Line — исходная + удлинение",
                    index);
            }

            if (TryExtendLine(working, extension, out Line? extended) && extended is not null)
            {
                result.Add(extended);
            }
            else
            {
                result.Add(working);
                logger?.LogWarning(
                    "Контур offset: удлинение стороны {Index} отклонено — без удлинения",
                    index);
            }
        }

        logger?.LogInformation(
            "Шаг 1c offset: сторон={Sides}, офсетнуто={OffsetCount}, fallback={FallbackCount}, dist={DistanceMm} мм, extend={ExtendMm} мм",
            contourLines.Count,
            offsetCount,
            fallbackCount,
            DimensionThresholds.PerimeterOffsetMm,
            DimensionThresholds.PerimeterOffsetLineExtensionMm);

        return result;
    }

    /// <summary>
    /// Выбирает знак CreateOffset так, чтобы сторона сместилась наружу здания.
    /// Ground-truth «снаружи» — flood-grid (<see cref="GridFloodFill.IsOutside(double, double)"/>),
    /// тот же сигнал, что фильтровал периметр; нечувствителен к форме плана (U/L/H, ниши),
    /// в отличие от прежнего правила «дальше от центроида», которое на вогнутых фасадах
    /// уводило линию внутрь. Пробы ставятся на midpoint ± distance по перпендикуляру оси.
    /// Знак инвертирован относительно стороны пробы: perp = Z × T, а CreateOffset(+d)
    /// смещает линию в сторону T × Z (противоположную перпу), поэтому снаружи на стороне
    /// «плюс» (Z × T) отдаём отрицательную дистанцию, и наоборот.
    /// Fallback на центроид — если grid отсутствует (нет геометрии) или обе пробы Outside
    /// / обе не-Outside (край сетки, тонкая стена): центроид-эвристика страхует редкий шум.
    /// </summary>
    private static double ResolveOutwardSign(
        Line sample,
        double distance,
        XYZ normal,
        TopologyPoint centroid,
        GridFloodFill? floodGrid)
    {
        if (floodGrid is not null)
        {
            XYZ mid = Midpoint(sample);
            XYZ perp = XYZ.BasisZ.CrossProduct(sample.Direction);

            var plusProbe = new XYZ(mid.X + (perp.X * distance), mid.Y + (perp.Y * distance), 0);
            var minusProbe = new XYZ(mid.X - (perp.X * distance), mid.Y - (perp.Y * distance), 0);

            bool plusOutside = floodGrid.IsOutside(plusProbe.X, plusProbe.Y);
            bool minusOutside = floodGrid.IsOutside(minusProbe.X, minusProbe.Y);

            if (plusOutside && !minusOutside)
            {
                return -distance;
            }

            if (minusOutside && !plusOutside)
            {
                return distance;
            }
        }

        return SignedDistanceByCentroid(sample, distance, normal, centroid);
    }

    /// <summary>
    /// Fallback выбора знака по правилу «midpoint смещённой стороны дальше от центроида».
    /// Верено только для выпуклых планов; на U/L/H здесь почти не доходит — grid однозначен.
    /// </summary>
    private static double SignedDistanceByCentroid(Line sample, double distance, XYZ normal, TopologyPoint centroid)
    {
        XYZ mid = Midpoint(sample);
        var midPlanar = new TopologyPoint(mid.X, mid.Y);
        double baseDist = midPlanar.DistanceTo(centroid);

        if (TryOffsetLine(sample, distance, normal, out Line? positive) && positive is not null
            && new TopologyPoint(Midpoint(positive).X, Midpoint(positive).Y).DistanceTo(centroid) > baseDist)
        {
            return distance;
        }

        if (TryOffsetLine(sample, -distance, normal, out Line? negative) && negative is not null
            && new TopologyPoint(Midpoint(negative).X, Midpoint(negative).Y).DistanceTo(centroid) > baseDist)
        {
            return -distance;
        }

        return distance;
    }

    private static bool TryOffsetLine(Line line, double signedDistance, XYZ normal, out Line? offsetLine)
    {
        offsetLine = null;

        try
        {
            Curve? offsetCurve = line.CreateOffset(signedDistance, normal);
            if (offsetCurve is Line result)
            {
                offsetLine = result;
                return true;
            }
        }
        catch (Autodesk.Revit.Exceptions.InvalidOperationException)
        {
            return false;
        }
        catch (Autodesk.Revit.Exceptions.ArgumentException)
        {
            return false;
        }

        return false;
    }

    private static bool TryExtendLine(Line line, double extension, out Line? extended)
    {
        extended = null;

        if (extension <= 0)
        {
            extended = line;
            return true;
        }

        XYZ direction = line.Direction;
        XYZ start = line.GetEndPoint(0) - direction * extension;
        XYZ end = line.GetEndPoint(1) + direction * extension;

        try
        {
            extended = Line.CreateBound(start, end);
            return true;
        }
        catch (Autodesk.Revit.Exceptions.ArgumentsInconsistentException)
        {
            return false;
        }
    }

    private static TopologyPoint ComputeCentroid(IReadOnlyList<Line> lines)
    {
        double sumX = 0;
        double sumY = 0;
        int count = 0;

        foreach (Line line in lines)
        {
            XYZ start = line.GetEndPoint(0);
            XYZ end = line.GetEndPoint(1);
            sumX += start.X + end.X;
            sumY += start.Y + end.Y;
            count += 2;
        }

        return count == 0 ? new TopologyPoint(0, 0) : new TopologyPoint(sumX / count, sumY / count);
    }

    private static XYZ Midpoint(Line line) => (line.GetEndPoint(0) + line.GetEndPoint(1)) * 0.5;
}
