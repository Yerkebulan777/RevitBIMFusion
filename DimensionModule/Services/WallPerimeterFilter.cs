using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;
using RevitUtils.Helpers;

namespace DimensionModule.Services;

/// <summary>Оставляет только стены наружного периметра: из середины стены пускается луч вдоль
/// <see cref="Wall.Orientation"/> (внешняя нормаль с учётом Flip) — стена считается периметрной,
/// если луч достигает края здания, ни во что не упёршись.</summary>
public static class WallPerimeterFilter
{
    public static List<Wall> Filter(IList<Wall> walls, ILogger? logger = null)
    {
        // ponytail: луч-тест вместо построения контура здания (concave hull).
        // Потолок метода: внутренняя стена с нормалью, указывающей в крупный проём/разрыв фасада,
        // может ложно пройти как периметрная. Для типовых ортогональных планов работает корректно.
        List<(Wall Wall, Line Line, XYZ Mid, XYZ Dir)> linear = [];
        double minX = double.MaxValue, maxX = double.MinValue, minY = double.MaxValue, maxY = double.MinValue;

        foreach (Wall wall in walls)
        {
            if (wall.Location is not LocationCurve lc || lc.Curve is not Line wl)
            {
                continue;
            }

            XYZ mid = wl.Evaluate(0.5, true);
            XYZ dir = wall.Orientation; // уже нормализована, указывает наружу от здания

            // WHY: габарит по серединах нужен, чтобы задать длину луча — диагональ здания
            // гарантирует выход за его пределы в любом направлении.
            minX = Math.Min(minX, mid.X);
            maxX = Math.Max(maxX, mid.X);
            minY = Math.Min(minY, mid.Y);
            maxY = Math.Max(maxY, mid.Y);

            linear.Add((wall, wl, mid, dir));
        }

        if (linear.Count == 0)
        {
            logger?.LogInformation("Perimeter filter: no linear walls");
            return [];
        }

        double rayLength = new XYZ(maxX - minX, maxY - minY, 0).GetLength();
        // WHY: вырожденное здание (точка/линия) даёт нулевую диагональ — берём фиксированный запас.
        if (rayLength < UnitManager.MmToFoot(1000.0))
        {
            rayLength = UnitManager.MmToFoot(10000.0);
        }

        List<Wall> perimeter = [];

        foreach ((Wall wall, _, XYZ mid, XYZ dir) in linear)
        {
            // WHY: нулевая нормаль (аномальная/криволинейная стена) не классифицируется лучом —
            // пропускаем, не рискуя ни ложно включить, ни ложно исключить.
            if (dir.IsZeroLength())
            {
                continue;
            }

            var rayEnd = new XYZ(mid.X + (dir.X * rayLength), mid.Y + (dir.Y * rayLength), mid.Z);

            bool escaped = true;
            foreach ((Wall other, Line ol, _, XYZ otherDir) in linear)
            {
                if (other.Id == wall.Id)
                {
                    continue;
                }

                // WHY: луч (mid→rayEnd) против отрезка другой стены — упёрся = не периметр в этом направлении.
                if (!VectorHelper.SegmentsIntersect2D(mid, rayEnd, ol.GetEndPoint(0), ol.GetEndPoint(1)))
                {
                    continue;
                }

                // WHY: если задетая стена сама смотрит наружу в ту же сторону (dot>0) — это подлинное
                // препятствие (интерьер/дальняя стена по тому же лучу). Если она смотрит навстречу
                // (dot<=0), мы видим её внешнюю грань через двор/нишу — не препятствие, а разрыв
                // периметра (L/U-образный/дворовый план), стена не должна вычёркиваться.
                if (otherDir.IsZeroLength() || otherDir.DotProduct(dir) > 0)
                {
                    escaped = false;
                    break;
                }
            }

            if (escaped)
            {
                perimeter.Add(wall);
            }
        }

        logger?.LogInformation(
            "Perimeter filter: {Exterior}/{Total} walls on perimeter ({Interior} interior filtered out)",
            perimeter.Count,
            linear.Count,
            linear.Count - perimeter.Count);

        return perimeter;
    }
}
