
using Apartography.Model;
using Apartography.Services;
using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

namespace Apartography.Pipeline;

public sealed class AnalysisContext
{
    public Document Document { get; set; } = default!;
    public ILogger Logger { get; set; } = default!;

    public RoomMappingManager? MappingManager { get; set; }
    public List<XYZ> StairPoints { get; set; } = new();
    public List<Level> Levels { get; set; } = new();
    public List<RoomGroup> AllGroups { get; set; } = new();
    public List<RoomInfo> FinalResults { get; set; } = new();
}
