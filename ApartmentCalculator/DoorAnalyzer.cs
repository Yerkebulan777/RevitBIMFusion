using ApartmentCalculator.Model;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using RevitUtils;
using RevitUtils.Helpers;

namespace ApartmentCalculator
{
    public class DoorAnalyzer
    {
        public static List<DoorInfo> ExtractDoors(Document doc, Level level, Phase phase)
        {
            List<DoorInfo> doors = [];
            const int MIN_DOOR_WIDTH_MM = 700;
            ElementLevelFilter levelFilter = new(level.Id);
            BuiltInCategory bic = BuiltInCategory.OST_Doors;
            Type familyInstanceType = typeof(FamilyInstance);

            IList<Element> doorInstances = CollectorHelper.GetElements(doc, bic, familyInstanceType, levelFilter);

            foreach (FamilyInstance door in doorInstances.Cast<FamilyInstance>())
            {
                int width = GetDoorWidth(door);

                if (width > MIN_DOOR_WIDTH_MM)
                {
                    Room toRoom = door.get_ToRoom(phase);
                    Room fromRoom = door.get_FromRoom(phase);

                    if (toRoom is null && fromRoom is null)
                    {
                        throw new InvalidOperationException("Door does not connect");
                    }

                    DoorInfo doorInfo = new(door, width)
                    {
                        FromRoomId = fromRoom?.Id,
                        ToRoomId = toRoom?.Id,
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



    }
}
