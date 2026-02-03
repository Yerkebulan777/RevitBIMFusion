
using Apartography.Model;
using Autodesk.Revit.DB;

namespace Apartography.Pipeline;

public sealed class GraphContext
{
    public required Dictionary<ElementId, RoomInfo> Graph { get; set; }
    public required List<XYZ> LiftPoints { get; set; }
    public required List<XYZ> StairPoints { get; set; }
    public required List<XYZ> TambourPoints { get; set; }
    public required XYZ PlanCenter { get; set; }
    public double PlanHeight { get; set; }
    public double PlanWidth { get; set; }
}
