using ApartmentCalculator.Model;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using RevitUtils;

namespace ApartmentCalculator
{
    public class DoorAnalyzer
    {
        private const int MIN_DOOR_WIDTH_MM = 700;
        

        public static List<DoorInfo> ExtractDoors(Document doc, List<Room> rooms, Phase phase)
        {
            List<DoorInfo> doors = [];

            IList<Element> doorInstances = new FilteredElementCollector(doc)
                .OfCategory(BuiltInCategory.OST_Doors)
                .OfClass(typeof(FamilyInstance))
                .ToElements();


            Dictionary<ElementId, Room> roomDict = rooms.ToDictionary(room => room.Id);

            foreach (FamilyInstance door in doorInstances.Cast<FamilyInstance>())
            {
                int width = GetDoorWidth(door);

                if (width > MIN_DOOR_WIDTH_MM)
                {
                    Room fromRoom = door.get_FromRoom(phase);
                    Room toRoom = door.get_ToRoom(phase);

                    bool isToRoom = (toRoom != null && roomDict.ContainsKey(toRoom.Id));
                    bool isFromRoom = (fromRoom != null && roomDict.ContainsKey(fromRoom.Id));

                    if (!isFromRoom && !isToRoom)
                    {
                        throw new InvalidOperationException("Door does not connect to any known rooms.");
                    }

                    DoorInfo doorInfo = new(door, width)
                    {
                        HasFromRoom = isFromRoom,
                        HasToRoom = isToRoom,
                    };

                    doors.Add(doorInfo);
                }
            }

            return doors;
        }


        private static int GetDoorWidth(FamilyInstance door)
        {
            Parameter widthParam = door.get_Parameter(BuiltInParameter.DOOR_WIDTH);
            return Convert.ToInt32(UnitManager.FootToMm(widthParam.AsDouble()));
        }


        public static bool IsMajorDoor(DoorInfo door, double thresholdMm = 1000.0)
        {
            return door.Width >= thresholdMm;
        }
    }
}
