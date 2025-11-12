using ApartmentCalculator.Model;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using RevitUtils;
using RevitUtils.Helpers;

namespace ApartmentCalculator
{
    public class BuildingAnalyzer(Document doc)
    {
        private const int ElevationOffsetMm = -1200;

        public Dictionary<string, ApartmentInfo> Analyze(Document doc)
        {
            RoomAssigner.LoadMappingsFromXml();

            Phase activePhase = GetActivePhase(doc);

            List<Level> sortedLevels = CollectorHelper.GetSortedLevels(doc);

            foreach (Level level in sortedLevels)
            {
                double elevation = UnitManager.FootToMm(level.ProjectElevation);

                if (elevation > ElevationOffsetMm)
                {
                    List<Room> roomsOnLevel = GetRoomsOnLevel(level);

                    List<DoorInfo> doors = DoorAnalyzer.ExtractDoors(doc, roomsOnLevel, activePhase);

                    Dictionary<ElementId, RoomNode> graph = RoomGraphBuilder.BuildGraph(roomsOnLevel, doors);

                    List<RoomNode> corridors = CorridorDetector.DetectCorridors(graph, doors);

                    List<RoomGroup> groups = RoomGroupingService.GroupRooms(graph, corridors);

                    GroupClassifier.ClassifyGroups(groups);

                    XYZ entrancePoint = FindEntrancePoint(doors);
                    XYZ stairPoint = FindStairPoint(corridors);

                    ApartmentNumberingService.AssignNumbers(groups, entrancePoint, stairPoint);
                }
            }

            return ProcessGroupsToApartments(groups);
        }

        private List<Room> GetRoomsOnLevel(Level level)
        {
            ElementLevelFilter levelFilter = new(level.Id);
            List<Room> roomsOnLevel = [.. new FilteredElementCollector(doc)
                        .WherePasses(new RoomFilter())
                        .WherePasses(levelFilter)
                        .OfType<Room>()];
            return roomsOnLevel;
        }

        private Phase GetActivePhase(Document doc)
        {
            View activeView = doc.ActiveView;

            Parameter phaseParameter = activeView.get_Parameter(BuiltInParameter.VIEW_PHASE);

            if (phaseParameter != null)
            {
                ElementId phaseId = phaseParameter.AsElementId();

                Element phase = doc.GetElement(phaseId);

                if (phase is Phase result)
                {
                    return result;
                }
            }

            throw new Exception("Active activePhase could not be determined from the active view.");
        }

        private Dictionary<string, ApartmentInfo> ProcessGroupsToApartments(List<RoomGroup> groups)
        {
            List<RoomInfo> allRoomInfos = [];

            foreach (RoomGroup group in groups.Where(g => g.Type == SpaceCategory.Residential))
            {
                foreach (RoomNode node in group.Rooms)
                {
                    string apartmentNumberStr = group.ApartmentNumber.ToString();

                    Parameter numberParam = node.Room.get_Parameter(BuiltInParameter.ROOM_NUMBER);
                    if (numberParam != null && !numberParam.IsReadOnly)
                    {
                        _ = numberParam.Set(apartmentNumberStr);
                    }

                    RoomInfo roomInfo = new(
                        node.Room,
                        node.Mapping?.Index ?? "0",
                        node.Mapping?.Designation ?? "Unknown"
                    )
                    {
                        RoomCoefficient = node.Mapping?.Coefficient ?? 1.0,
                        Category = DetermineCategory(node.Mapping!)
                    };

                    allRoomInfos.Add(roomInfo);
                }
            }

            ApartmentAreaCalculator calculator = new();
            return calculator.ProcessRooms(allRoomInfos);
        }

        private SpaceCategory DetermineCategory(RoomMapItem mapping)
        {
            return mapping is null
                ? SpaceCategory.Unknown
                : mapping.Designation.Contains("жилое")
                ? SpaceCategory.Residential
                : mapping.Designation.Contains("нежилое")
                ? SpaceCategory.Residential
                : mapping.Designation.Contains("МОП") || mapping.Designation.Contains("коридор")
                ? SpaceCategory.Residential
                : SpaceCategory.Unknown;
        }

        private XYZ FindEntrancePoint(List<DoorInfo> doors)
        {
            DoorInfo entranceDoor = doors
                .Where(d => d.IsExterior)
                .OrderByDescending(d => d.Width)
                .FirstOrDefault();

            return entranceDoor?.Door?.Location is LocationPoint loc ? loc.Point : XYZ.Zero;
        }

        private XYZ FindStairPoint(List<RoomNode> corridors)
        {
            RoomNode stairCorridor = corridors
                .FirstOrDefault(c => c.Room.Name.ToLower().Contains("лк") ||
                                     c.Room.Name.ToLower().Contains("лестн"));

            return stairCorridor?.Room?.Location is LocationPoint loc
                ? loc.Point
                : corridors.FirstOrDefault()?.Room?.Location is LocationPoint defaultLoc
                ? defaultLoc.Point
                : XYZ.Zero;
        }

    }
}
