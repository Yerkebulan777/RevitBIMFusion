using Apartography.Model;
using Autodesk.Revit.DB;

namespace Apartography
{
    public class RoomGroup
    {
        public int GroupId { get; set; }
        public List<RoomInfo> Rooms { get; } = new();
        public RoomCategoryType Type { get; set; }
        public int ApartmentNumber { get; set; }
        public required XYZ Centroid { get; set; }
    }
}
