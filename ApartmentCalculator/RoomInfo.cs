using Autodesk.Revit.DB.Architecture;

namespace ApartmentCalculator
{
    public record RoomInfo : IEquatable<RoomInfo>
    {
        public readonly Room Room;
        public RoomInfo(Room room)
        {
            Room = room;
        }

        public RoomInfo(Room room, string index, string type) : this(room)
        {
            Index = index;
            Type = type;
        }

        public string? Type { get; set; }
        public string? Index { get; set; }
        public double RoomArea { get; set; }            
        public double RoomCoefficient { get; set; }     
        public double RoomAreaWithCoeff { get; set; }  
    }



}