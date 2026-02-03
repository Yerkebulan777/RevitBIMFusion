using Autodesk.Revit.DB;

namespace Apartography.Model
{
    public class RoomGroup
    {
        public int GroupId { get; set; }
        public List<RoomInfo> Rooms { get; } = [];
        public RoomCategoryType Type { get; set; }
        public int ApartmentNumber { get; set; }
        public required XYZ Centroid { get; set; }
    }
}
