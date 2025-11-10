using ApartmentCalculator.Model;
using Autodesk.Revit.DB.Architecture;

namespace ApartmentCalculator
{
    public record RoomInfo : IEquatable<RoomInfo>
    {
        public readonly Room Instance;
        public readonly double SpaceIndex;
        public RoomInfo(Room room, string index, string type)
        {
            Instance = room;
            Designation = type ?? string.Empty;
            if (double.TryParse(index, out SpaceIndex))
            {
                RoomCategory = RoomCategory.Unknown;
            }
        }

        public double RoomArea { get; set; }
        public string Designation { get; set; }
        public double RoomCoefficient { get; set; }
        public double RoomAreaWithCoeff { get; set; }
        public RoomCategory RoomCategory { get; internal set; }
    }



}