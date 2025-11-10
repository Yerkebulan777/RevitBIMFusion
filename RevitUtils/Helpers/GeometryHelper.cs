using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace RevitUtils.RevitHelpers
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
            List<Element> elementsInRoom = new List<Element>();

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

            return sortedQuery.ToList();
        }


        public static XYZ CalculateRoomCentroid(Room room)
        {
            XYZ centroid = XYZ.Zero;

            if (room.Location is LocationPoint locationPoint)
            {
                centroid = locationPoint.Point;

                List<XYZ> boundaryPoints = new List<XYZ>();

                if (room.Perimeter > 0)
                {
                    SpatialElementBoundaryOptions options = new SpatialElementBoundaryOptions()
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



    }
}
