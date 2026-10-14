using Autodesk.Revit.DB;
using GeometryUtils;
using Xunit;

namespace AutoDimensionModule.Tests;

public class RoomShapeCalipersTests
{
    [Fact]
    public void CalipersAgreeWithExhaustiveRectangleSearch()
    {
        var random = new Random(53000);
        for (int sample = 0; sample < 100; sample++)
        {
            XYZ[] polygon = [.. Enumerable.Range(0, 20).Select(index =>
            {
                double angle = 2 * Math.PI * (index + random.NextDouble() * 0.5) / 20;
                double radius = 1 + 4 * random.NextDouble();
                return new XYZ(radius * Math.Cos(angle), radius * Math.Sin(angle), 0);
            })];
            double rectangleArea = double.PositiveInfinity;
            // Проверяем все пары вершин: среди них есть каждое ребро выпуклой оболочки.
            for (int first = 0; first < polygon.Length; first++)
            {
                for (int second = first + 1; second < polygon.Length; second++)
                {
                    XYZ direction = (polygon[second] - polygon[first]).Normalize();
                    XYZ normal = new(-direction.Y, direction.X, 0);
                    double[] along = [.. polygon.Select(point => point.DotProduct(direction))];
                    double[] across = [.. polygon.Select(point => point.DotProduct(normal))];
                    rectangleArea = Math.Min(rectangleArea, (along.Max() - along.Min()) * (across.Max() - across.Min()));
                }
            }

            double expected = 1 - Math.Abs(PlanarMath.SignedArea(polygon)) / rectangleArea;
            Assert.Equal(expected, RoomShapeComplexity.From([polygon]), 10);
        }
    }
}
