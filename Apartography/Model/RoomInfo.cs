using Autodesk.Revit.DB.Architecture;
using System.Globalization;

namespace Apartography.Model
{
    public record RoomInfo : IEquatable<RoomInfo>
    {
        public readonly Room Instance;
        public readonly RoomMapItem Mapping;
        public RoomInfo(Room room, RoomMapItem mapping)
        {
            CommonUtils.Guards.ArgumentNullException.ThrowIfNull(room, nameof(room));
            CommonUtils.Guards.ArgumentNullException.ThrowIfNull(mapping, nameof(mapping));
            Instance = room;
            Mapping = mapping;

            if (double.TryParse(mapping.Index, NumberStyles.Float, CultureInfo.InvariantCulture, out double index))
            {
                Designation = mapping.Designation;
                Name = mapping.FriendlyName;
                SpaceIndex = index;
            }
        }

        public Room Room => Instance;
        public double RoomArea { get; set; }
        public double SpaceIndex { get; set; }
        public double RoomCoefficient { get; set; }
        public double RoomAreaWithCoeff { get; set; }
        public int ApartmentNumber { get; internal set; }
        public RoomCategoryType RoomCategory { get; internal set; }
        public string Designation { get; set; } = string.Empty;
        public string Name { get; set; } = string.Empty;
        public List<RoomInfo> ConnectedRooms { get; set; } = [];
        public List<DoorInfo> Doors { get; set; } = [];

        public bool Visited { get; set; }
        public int GroupId { get; set; }
        public int WindowCount { get; set; }
        public double CorridorWeight { get; set; }
        public bool IsCorridorCandidate => CorridorWeight > 0;


        public void DetermineCategory(RoomMapItem mapping)
        {
            RoomCategory = mapping.Designation switch
            {
                var d when d.Contains("жилое") => RoomCategoryType.Residential,
                var d when d.Contains("нежилое") => RoomCategoryType.Residential,
                var d when d.Contains("коридор") => RoomCategoryType.Residential,
                _ => RoomCategoryType.Unknown
            };
        }



    }
}
