using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using RevitUtils.Helpers;

namespace Apartography.Analyzers
{
    public sealed class WallAnalyzer
    {
        public void FindExteriorWallsByRayTracing(UIDocument uidoc)
        {
            Document doc = uidoc.Document;
            View activeView = doc.ActiveView;

            if (activeView is View3D view3D)
            {
                List<ElementId> exteriorWallIds = [];
                double treshold = UnitManager.MmToFoot(150);
                double heightOffset = UnitManager.MmToFoot(1500);
                double proximityLimit = UnitManager.MmToFoot(15000);
                ElementId paramId = new(BuiltInParameter.LEVEL_ELEV);
                ElementClassFilter wallFilter = new(typeof(Wall));

                ReferenceIntersector intersector = new(wallFilter, FindReferenceTarget.Element, view3D)
                {
                    FindReferencesInRevitLinks = false // Если нужно учитывать линки, поставьте true
                };

                ElementParameterFilter filter = new(ParameterFilterRuleFactory.CreateEqualsRule(paramId, 0, 0.5));

                Element? firstLevel = new FilteredElementCollector(doc).OfClass(typeof(Level)).WherePasses(filter).FirstOrDefault();

                if (firstLevel is Level level)
                {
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

                    if (exteriorWallIds.Count > 0)
                    {
                        uidoc.ShowElements(exteriorWallIds);
                        uidoc.Selection.SetElementIds(exteriorWallIds);
                        _ = TaskDialog.Show("Результат", $"Найдено {exteriorWallIds.Count} наружных стен.");
                    }
                    else
                    {
                        _ = TaskDialog.Show("Результат", "Наружные стены не найдены.");
                    }
                    return;
                }
            }

            throw new ArgumentException("Требуется вид 3D для анализа стен!");
        }


        private bool CheckRayHit(ReferenceIntersector intersector, XYZ origin, XYZ direction, double proximityLimit)
        {
            ReferenceWithContext? result = intersector.FindNearest(origin, direction);
            return result is not null && result.Proximity < proximityLimit;
        }



    }
}
