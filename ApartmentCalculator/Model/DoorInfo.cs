using Autodesk.Revit.DB;

namespace ApartmentCalculator.Model
{
    public record DoorInfo(FamilyInstance Door, int Width)
    {
        private const int MAJOR_DOOR_WIDTH_MM = 1000;
        public ElementId? ToRoomId { get; set; }
        public ElementId? FromRoomId { get; set; }
        public bool IsInterior => ToRoomId != null && FromRoomId != null;
        public bool IsMajorDoor => Width >= MAJOR_DOOR_WIDTH_MM;
        public bool IsExterior => !IsInterior && IsMajorDoor;
    }
}