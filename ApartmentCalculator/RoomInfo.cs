using Autodesk.Revit.DB.Architecture;

namespace ApartmentCalculator
{
    public record RoomInfo : IEquatable<RoomInfo>
    {
        public readonly Room Instance;
        public RoomInfo(Room room, string index, string type)  
        {
            Index = index;
            Designation = type;
            Instance = room;
        }

        public string? Index { get; set; }
        public double RoomArea { get; set; }
        public string? Designation { get; set; }
        public double RoomCoefficient { get; set; }     
        public double RoomAreaWithCoeff { get; set; }  
    }



}