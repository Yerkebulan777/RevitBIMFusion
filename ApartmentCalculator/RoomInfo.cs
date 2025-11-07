using Autodesk.Revit.DB.Architecture;

namespace ApartmentCalculator
{
    public record RoomInfo : IEquatable<RoomInfo>
    {
        public readonly Room Instance;
        public RoomInfo(Room room)
        {
            Instance = room;
        }

        public RoomInfo(Room room, string index, string type) : this(room)
        {
            Index = index;
            RoomType = type;
        }

        public string? RoomType { get; set; }
        public string? Index { get; set; }
        public double RoomArea { get; set; }            
        public double RoomCoefficient { get; set; }     
        public double RoomAreaWithCoeff { get; set; }  
    }



}