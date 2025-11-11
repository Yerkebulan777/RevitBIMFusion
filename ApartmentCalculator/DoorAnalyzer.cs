using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using RevitUtils;

namespace ApartmentCalculator
{
    // ============================================================================
    // DOOR ANALYZER
    // ============================================================================

    public class DoorAnalyzer
    {
        private const double MIN_DOOR_WIDTH_MM = 700.0;

        public static List<DoorInfo> ExtractDoors(Document doc, List<Room> rooms)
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
                    Phase phase = doc.Phases.get_Item(doc.Phases.Size - 1);
                    Room fromRoom = door.get_FromRoom(phase);
                    Room toRoom = door.get_ToRoom(phase);

                    DoorInfo doorInfo = new()
                    {
                        Door = door,
                        Width = width,
                        ToRoom = toRoom,
                        FromRoom = fromRoom,
                        IsExterior = false,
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
