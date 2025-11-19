using Autodesk.Revit.DB;

namespace ApartmentCalculator
{
    public class WallAnalyzer
    {
        /// <summary>
        /// Находит наружные стены, выпуская лучи из центра стены наружу.
        /// </summary>
        public List<Wall> FindExteriorWallsByRayTracing(Document doc, View3D view3D)
        {
            List<Wall> exteriorWalls = [];

            View activeView = doc.ActiveView;

            if (activeView.ViewType == ViewType.FloorPlan)
            {
                // 1. Собираем все стены в проекте (или на активном виде)
                List<Wall> allWalls = [.. new FilteredElementCollector(doc, activeView.Id)
                .OfClass(typeof(Wall))
                .WhereElementIsNotElementType()
                .Cast<Wall>()];

                // 2. Настраиваем Интерсектор (пересекатель)
                ElementClassFilter wallFilter = new(typeof(Wall));
                ReferenceIntersector intersector = new(wallFilter, FindReferenceTarget.Element, view3D)
                {
                    FindReferencesInRevitLinks = false // Если нужно учитывать линки, поставьте true
                };

                foreach (Wall wall in allWalls)
                {
                    // Исключаем перегородки и совсем короткие стены (опционально)
                    if (wall.Width < 0.1)
                    {
                        continue;
                    }

                    // 3. Получаем точку для старта луча (Центр стены)
                    if (wall.Location is not LocationCurve locCurve)
                    {
                        continue;
                    }

                    Curve curve = locCurve.Curve;
                    XYZ midPoint = curve.Evaluate(0.5, true); // Середина линии привязки

                    // Поднимаем точку немного вверх, чтобы не попасть в пол/перекрытия
                    // (предполагаем Z-up)
                    double heightOffset = 1.5; // 1.5 фута или метров (зависит от ед. измерения, Revit внутри в футах)
                    XYZ rayStartPoint = new(midPoint.X, midPoint.Y, midPoint.Z + heightOffset);

                    // 4. Определяем направление "наружу" (Нормаль)
                    // Для прямой стены берем нормаль к линии.
                    // Если стена криволинейная, нужно вычислять касательную и поворачивать на 90 градусов.
 
                    XYZ direction;
                    if (curve is Line line)
                    {
                        // Вычисляем нормаль к стене (вектор, перпендикулярный стене)
                        XYZ wallDir = (line.GetEndPoint(1) - line.GetEndPoint(0)).Normalize();
                        // Поворот на 90 градусов вокруг Z
                        direction = new XYZ(-wallDir.Y, wallDir.X, 0);
                    }
                    else
                    {
                        // Для дуг и сплайнов сложнее, берем производную в центре
                        Transform tr = curve.ComputeDerivatives(0.5, true);
                        XYZ tangent = tr.BasisX.Normalize();
                        direction = new XYZ(-tangent.Y, tangent.X, 0);
                    }

                    // Важно: У стены две стороны. Нам нужно проверить ОБЕ, 
                    // или полагаться на то, что Flipped показывает правильную ориентацию.
                    // Для надежности "Гибридного" метода пускаем лучи в обе стороны перпендикуляра.

                    bool hitPositive = CheckRayHit(intersector, rayStartPoint, direction);
                    bool hitNegative = CheckRayHit(intersector, rayStartPoint, -direction);

                    // Логика: Если хотя бы с одной стороны "чисто" (нет пересечений), 
                    // значит стена выходит на улицу.
                    if (!hitPositive || !hitNegative)
                    {
                        exteriorWalls.Add(wall);
                    }
                }

                return exteriorWalls;
            }

            throw new ArgumentException("Требуется план для анализа стен!");
        }

        private bool CheckRayHit(ReferenceIntersector intersector, XYZ origin, XYZ direction)
        {
            // Ищем ближайшее пересечение
            ReferenceWithContext result = intersector.FindNearest(origin, direction);

            // Если ничего не нашли - значит "улица"
            if (result != null)
            {
                // Если нашли, проверяем расстояние. 
                // Если стена перекрыта другой стеной в 50 метрах - это все равно может быть улица.
                // Но для алгоритма поиска "оболочки", обычно, если луч ударился во что-то 
                // близкое (например, соседнее здание или другую часть этого здания), считаем это "внутри".
                double proximityLimit = 100.0; // Дистанция проверки (в футах)

                return result.Proximity < proximityLimit;
            }

            return false;
        }
    }
}