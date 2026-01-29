using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace RevitUtils.Helpers
{
    public static class GeometryHelper
    {
        public static XYZ GetLocationPoint(Element element)
        {
            XYZ locationPoint = XYZ.Zero;

            BoundingBoxXYZ bbox = element.get_BoundingBox(null);

            if (element.Location is LocationPoint locationPnt)
            {
                locationPoint = locationPnt.Point;
            }
            if (element.Location is LocationCurve locationCurve)
            {
                locationPoint = locationCurve.Curve.Evaluate(0.5, true);
            }

            if (bbox != null && bbox.Enabled)
            {
                XYZ bboxCenter = (bbox.Min + bbox.Max) * 0.5;
                locationPoint = (locationPoint + bboxCenter) * 0.5;
            }

            return locationPoint;
        }


        public static List<Element> GetElementsInRoom(IList<Element> elements, Room room)
        {
            Document document = room.Document;
            List<Element> elementsInRoom = [];

            foreach (Element element in elements)
            {
                XYZ location = GetLocationPoint(element);

                if (!location.IsZeroLength())
                {
                    Room parkingRoom = document.GetRoomAtPoint(location);

                    if (parkingRoom?.Id == room.Id)
                    {
                        elementsInRoom.Add(element);
                    }
                }
            }

            return elementsInRoom;
        }


        public static List<Element> SortElementsByPosition(List<Element> elements)
        {
            IEnumerable<Element> sortedQuery = from elem in elements
                        let locationPoint = GetLocationPoint(elem)
                        orderby Math.Round(locationPoint.Z) ascending,
                                Math.Round(locationPoint.Y) descending,
                                Math.Round(locationPoint.X) ascending
                        select elem;

            return [.. sortedQuery];
        }


        public static XYZ CalculateRoomCentroid(Room room)
        {
            XYZ centroid = XYZ.Zero;

            if (room.Location is LocationPoint locationPoint)
            {
                centroid = locationPoint.Point;

                List<XYZ> boundaryPoints = [];

                if (room.Perimeter > 0)
                {
                    SpatialElementBoundaryOptions options = new()
                    {
                        SpatialElementBoundaryLocation = SpatialElementBoundaryLocation.Finish
                    };

                    foreach (IList<BoundarySegment> segmentLoop in room.GetBoundarySegments(options))
                    {
                        foreach (BoundarySegment segment in segmentLoop)
                        {
                            Curve curve = segment.GetCurve();
                            boundaryPoints.Add(curve.GetEndPoint(0));
                            boundaryPoints.Add(curve.GetEndPoint(1));
                        }
                    }

                    centroid = VectorHelper.CalculateCentroid(boundaryPoints);
                }
            }

            return centroid;
        }

        public static IList<Curve> SortCurvesContiguous(IList<Curve> curves)
        {
            List<Curve> sorted = [];
            List<Curve> remaining = [.. curves];

            if (remaining.Count == 0)
            {
                return sorted;
            }

            sorted.Add(remaining[0]);
            remaining.RemoveAt(0);

            while (remaining.Count > 0)
            {
                XYZ startPoint = sorted[0].GetEndPoint(0);
                XYZ endPoint = sorted[^1].GetEndPoint(1);

                bool found = false;
                for (int idx = 0; idx < remaining.Count; idx++)
                {
                    Curve next = remaining[idx];

                    if (next.GetEndPoint(0).IsAlmostEqualTo(endPoint))
                    {
                        sorted.Add(next);
                        remaining.RemoveAt(idx);
                        found = true;
                        break;
                    }
                    else if (next.GetEndPoint(1).IsAlmostEqualTo(endPoint))
                    {
                        sorted.Add(next.CreateReversed());
                        remaining.RemoveAt(idx);
                        found = true;
                        break;
                    }
                    else if (next.GetEndPoint(1).IsAlmostEqualTo(startPoint))
                    {
                        sorted.Insert(0, next);
                        remaining.RemoveAt(idx);
                        found = true;
                        break;
                    }
                    else if (next.GetEndPoint(0).IsAlmostEqualTo(startPoint))
                    {
                        sorted.Insert(0, next.CreateReversed());
                        remaining.RemoveAt(idx);
                        found = true;
                        break;
                    }
                }

                if (!found)
                {
                    throw new InvalidOperationException("Выбранные линии не образуют непрерывный контур. Проверьте стыковку линий.");
                }
            }

            return sorted;
        }


        /// <summary>
        /// Вычисляет площадь плоского замкнутого контура (поддерживает дуги через тесселляцию)
        /// </summary>
        public static double CalculatePolygonArea(IList<Curve> curves)
        {
            if (curves == null || curves.Count < 3)
            {
                return 0.0;
            }

            IList<Curve> sortedCurves = SortCurvesContiguous(curves);

            // Тесселлируем все кривые (включая дуги) в точки
            List<XYZ> vertices = [];

            foreach (Curve curve in sortedCurves)
            {
                IList<XYZ> tessellated = curve.Tessellate();

                // Добавляем все точки кроме последней (она совпадает с первой точкой следующей кривой)
                for (int i = 0; i < tessellated.Count - 1; i++)
                {
                    vertices.Add(tessellated[i]);
                }
            }

            if (vertices.Count < 3)
            {
                return 0.0;
            }

            // Формула Shoelace для расчёта площади многоугольника
            double area = 0.0;
            int n = vertices.Count;

            for (int i = 0; i < n; i++)
            {
                XYZ current = vertices[i];
                XYZ next = vertices[(i + 1) % n];

                area += (current.X * next.Y) - (next.X * current.Y);
            }

            return Math.Abs(area) / 2.0;
        }


        /// <summary>
        /// Рекурсивно находит максимальную площадь горизонтальной грани (направленной вниз)
        /// </summary>
        public static void GetHorizontalFaceArea(GeometryObject geometryObject, ref double maxAreaSqFt)
        {
            switch (geometryObject)
            {
                case GeometryInstance geometryInstance:

                    foreach (GeometryObject instanceObject in geometryInstance.GetInstanceGeometry())
                    {
                        GetHorizontalFaceArea(instanceObject, ref maxAreaSqFt);
                    }
                    break;

                case Solid solid when solid.Faces.Size > 0:

                    XYZ direction = XYZ.BasisZ.Negate();

                    foreach (Face face in solid.Faces)
                    {
                        if (face is PlanarFace planarFace && planarFace.FaceNormal.IsAlmostEqualTo(direction))
                        {
                            if (planarFace.Area > maxAreaSqFt)
                            {
                                maxAreaSqFt = planarFace.Area;
                            }
                        }
                    }
                    break;
            }
        }
    }
}

