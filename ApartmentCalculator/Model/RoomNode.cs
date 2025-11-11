using Autodesk.Revit.DB.Architecture;

namespace ApartmentCalculator
{
    // ============================================================================
    // MODELS
    // ============================================================================

    public class RoomNode
    {
        public required Room Room { get; set; }
        public required RoomMapItem Mapping { get; set; }
        public List<RoomNode> Neighbors { get; } = [];
        public List<DoorInfo> Doors { get; } = [];
        public bool Visited { get; set; }
        public int GroupId { get; set; } = -1;
    }
}
