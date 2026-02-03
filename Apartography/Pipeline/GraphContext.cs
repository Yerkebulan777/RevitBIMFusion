
using Apartography.Model;
using Autodesk.Revit.DB;

namespace Apartography.Pipeline;

public sealed class GraphContext
{
    public Dictionary<ElementId, RoomInfo> Graph { get; set; }
    public List<XYZ> LiftPoints { get; set; }
    public List<XYZ> StairPoints { get; set; }
    public List<XYZ> TambourPoints { get; set; }
    public XYZ PlanCenter { get; set; }
    public double PlanHeight { get; set; }
    public double PlanWidth { get; set; }
}
