using Autodesk.Revit.DB.Architecture;

namespace ApartmentCalculator.Model
{
    public record RoomInfo : IEquatable<RoomInfo>
    {
        public readonly Room Instance;
        public readonly RoomMapItem Mapping;
        public RoomInfo(Room room, RoomMapItem mapping)
        {
            Instance = room;
            Designation = mapping.Designation;
            if (double.TryParse(mapping.Index, out double parsedIndex))
            {
                Category = SpaceCategory.Unknown;
                SpaceIndex = parsedIndex;
            }
        }

        public Room Room => Instance;
        public double RoomArea { get; set; }
        public string Designation { get; set; }
        public double SpaceIndex { get; set; }
        public double RoomCoefficient { get; set; }
        public double RoomAreaWithCoeff { get; set; }
        public SpaceCategory Category { get; internal set; }

        
        public List<RoomInfo> Neighbors { get; } = [];
        public List<DoorInfo> Doors { get; }= [];
        public bool Visited { get; set; }
        public int GroupId { get; set; }
        public void AssignCategory(SpaceCategory category)
        {
            Category = category;
        }
    }



}