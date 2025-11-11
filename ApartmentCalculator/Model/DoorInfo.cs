using Autodesk.Revit.DB;
using Autodesk.Revit.DB.Architecture;

namespace ApartmentCalculator
{
    public class DoorInfo
    {
        public int Width { get; set; }
        public required FamilyInstance Door { get; set; }
        public required Room FromRoom { get; set; }
        public required Room ToRoom { get; set; }
        public bool IsExterior { get; set; }
    }
}
