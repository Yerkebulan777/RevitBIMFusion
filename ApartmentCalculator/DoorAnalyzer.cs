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
        private const double MM_TO_FEET = 0.00328084;
        private const double MIN_DOOR_WIDTH_MM = 800.0;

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
                double width = GetDoorWidth(door);

                if (width < MIN_DOOR_WIDTH_MM * MM_TO_FEET)
                {
                    continue;
                }

                Phase phase = doc.Phases.get_Item(doc.Phases.Size - 1);
                Room fromRoom = door.get_FromRoom(phase);
                Room toRoom = door.get_ToRoom(phase);

                DoorInfo doorInfo = new()
                {
                    Door = door,

                    FromRoom = fromRoom,
                    ToRoom = toRoom,
                    IsExterior = fromRoom == null || toRoom == null,
                    Width = Convert.ToInt32(width / MM_TO_FEET),
                };

                doors.Add(doorInfo);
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
