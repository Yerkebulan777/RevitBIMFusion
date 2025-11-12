using Autodesk.Revit.DB;

namespace ApartmentCalculator.Model
{
    public record DoorInfo(FamilyInstance Door, int Width)
    {
        public required bool HasToRoom { get; set; }
        public required bool HasFromRoom { get; set; }

        private const int MIN_EXTERIOR_DOOR_WIDTH_MM = 1000;
        public bool IsExterior => HasToRoom != HasFromRoom && Width > MIN_EXTERIOR_DOOR_WIDTH_MM;

    }
}
