using ApartmentCalculator.Model;
using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;
using RevitUtils.Helpers;

namespace ApartmentCalculator
{

    // ============================================================================
    // BUILDING ANALYZER (MAIN ORCHESTRATOR)
    // ============================================================================

    public class BuildingAnalyzer(Document doc)
    {
        private readonly Document document = doc ?? throw new ArgumentNullException(nameof(doc));

        public Dictionary<string, ApartmentInfo> Analyze()
        {
            RoomAssigner.LoadMappingsFromXml();

            //List<Level> levels = CollectorHelper.GetSortedLevels(document);

            List<Room> revitRooms = [.. new FilteredElementCollector(doc).WherePasses(new RoomFilter()).OfType<Room>()];

            List<DoorInfo> allDoors = DoorAnalyzer.ExtractDoors(document, revitRooms);

            Dictionary<ElementId, RoomNode> graph = RoomGraphBuilder.BuildGraph(revitRooms, allDoors);

            List<RoomNode> corridors = CorridorDetector.DetectCorridors(graph, allDoors);

            List<RoomGroup> groups = RoomGroupingService.GroupRooms(graph, corridors);

            GroupClassifier.ClassifyGroups(groups);

            XYZ entrancePoint = FindEntrancePoint(allDoors);
            XYZ stairPoint = FindStairPoint(corridors);

            ApartmentNumberingService.AssignNumbers(groups, entrancePoint, stairPoint);

            return ProcessGroupsToApartments(groups);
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
