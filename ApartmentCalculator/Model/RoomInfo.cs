using Autodesk.Revit.DB.Architecture;
using System.Globalization;

namespace ApartmentCalculator.Model
{
    public record RoomInfo : IEquatable<RoomInfo>
    {
        public readonly Room Instance;
        public readonly RoomMapItem Mapping;
        public RoomInfo(Room room, RoomMapItem mapping)
        {
            Instance = room ?? throw new ArgumentNullException(nameof(room));
            Mapping = mapping ?? throw new ArgumentNullException(nameof(mapping));

            if (double.TryParse(mapping.Index, NumberStyles.Float, CultureInfo.InvariantCulture, out double index))
            {
                RoomCategory = RoomCategoryType.Unknown;
                Designation = mapping.Designation;
                Name = mapping.Name;
                SpaceIndex = index;
            }
        }

        public Room Room => Instance;
        public string Name { get; set; }
        public double RoomArea { get; set; }
        public double SpaceIndex { get; set; }
        public double RoomCoefficient { get; set; }
        public double RoomAreaWithCoeff { get; set; }
        public RoomCategoryType RoomCategory { get; internal set; }
        public string Designation { get; set; } = string.Empty;
        public List<RoomInfo> Neighbors { get; } = [];
        public List<DoorInfo> Doors { get; } = [];
        public bool Visited { get; set; }
        public int GroupId { get; set; }
        public object ApartmentNumber { get; internal set; }

        public void DetermineCategory(RoomMapItem mapping)
        {
            RoomCategory = mapping is null
                ? RoomCategoryType.Unknown
                : mapping.Designation.Contains("жилое")
                ? RoomCategoryType.Residential
                : mapping.Designation.Contains("нежилое")
                ? RoomCategoryType.Residential
                : mapping.Designation.Contains("МОП") || mapping.Designation.Contains("коридор")
                ? RoomCategoryType.Residential
                : RoomCategoryType.Unknown;
        }

    }
}