using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitUtils;
using System.Diagnostics;

namespace ApartmentCalculator
{
    public class WallAnalyzer
    {
        public void FindExteriorWallsByRayTracing(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            View activeView = doc.ActiveView;
            List< ElementId> exteriorWallIds = [];

            if (activeView is View3D view3D)
            {
                double treshold = UnitManager.MmToFoot(150);
                double heightOffset = UnitManager.MmToFoot(1500);
                double proximityLimit = UnitManager.MmToFoot(15000);

                ElementClassFilter wallFilter = new(typeof(Wall));
                ElementId paramId = new(BuiltInParameter.LEVEL_ELEV);

                ReferenceIntersector intersector = new(wallFilter, FindReferenceTarget.Element, view3D)
                {
                    FindReferencesInRevitLinks = false // Если нужно учитывать линки, поставьте true
                };

                ElementParameterFilter filter = new(ParameterFilterRuleFactory.CreateEqualsRule(paramId, 0, 3.0));

                Element firstLevel = new FilteredElementCollector(doc).OfClass(typeof(Level)).WherePasses(filter).FirstOrDefault();

                if (firstLevel is not Level level)
                {
                    Debug.WriteLine("В документе отсутствует уровень с отметкой 0!");
                    throw new ArgumentException("В документе отсутствует уровень с отметкой 0!");
                }

                ElementLevelFilter levelFilter = new(level.Id);
                double elevation = level.Elevation + heightOffset;

                FilteredElementCollector collector = new FilteredElementCollector(doc)
                    .OfClass(typeof(Wall)).WherePasses(levelFilter)
                    .OfCategory(BuiltInCategory.OST_Walls)
                    .WhereElementIsNotElementType();

                foreach (Wall wall in collector.Cast<Wall>())
                {
                    // Исключаем тонкие стены
                    if (wall.Width > treshold)
                    {
                        // 3. Получаем точку для старта луча (Центр стены)
                        if (wall.Location is LocationCurve locCurve)
                        {
                            Curve curve = locCurve.Curve;

                            if (curve is Line line)
                            {
                                XYZ midPoint = curve.Evaluate(0.5, true); // Середина линии привязки
                                XYZ rayStartPoint = new(midPoint.X, midPoint.Y, elevation);

                                XYZ direction = line.Direction.CrossProduct(XYZ.BasisZ).Normalize();

                                bool hitPositive = CheckRayHit(intersector, rayStartPoint, direction, proximityLimit);
                                bool hitNegative = CheckRayHit(intersector, rayStartPoint, direction.Negate(), proximityLimit);

                                if (!hitPositive || !hitNegative)
                                {
                                    exteriorWallIds.Add(wall.Id);
                                }
                            }
                        }
                    }
                }

                uidoc.Selection.SetElementIds(exteriorWallIds);
                uidoc.ShowElements(exteriorWallIds);
            }

            throw new ArgumentException("Требуется план для анализа стен!");
        }

        private bool CheckRayHit(ReferenceIntersector intersector, XYZ origin, XYZ direction, double proximityLimit)
        {
            ReferenceWithContext result = intersector.FindNearest(origin, direction);
            return result != null && result.Proximity < proximityLimit;
        }


    }
}