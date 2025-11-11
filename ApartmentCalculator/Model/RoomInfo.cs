using ApartmentCalculator.Model;
using Autodesk.Revit.DB.Architecture;

namespace ApartmentCalculator
{
    public record RoomInfo : IEquatable<RoomInfo>
    {
        public readonly Room Instance;
        public readonly double SpaceIndex;
        public RoomInfo(Room room, string index, string designation)
        {
            Instance = room;
            Designation = designation ?? string.Empty;
            if (double.TryParse(index, out SpaceIndex))
            {
                Category = SpaceCategory.Unknown;
            }
        }

        public double RoomArea { get; set; }
        public string Designation { get; set; }
        public double RoomCoefficient { get; set; }
        public double RoomAreaWithCoeff { get; set; }
        public SpaceCategory Category { get; internal set; }

        public void AssignCategory(SpaceCategory category)
        {
            Category = category;
        }
    }



}