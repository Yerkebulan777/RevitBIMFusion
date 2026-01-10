#nullable enable

using ApartmentCalculator.Model;
using Autodesk.Revit.DB;
using Microsoft.Extensions.Logging;

namespace ApartmentCalculator.Pipeline;

public sealed class AnalysisContext
{
    public required Document Document { get; init; }
    public required ILogger Logger { get; init; }
    
    public RoomMappingManager? MappingManager { get; set; }
    public List<XYZ> StairPoints { get; set; } = [];
    public List<Level> Levels { get; set; } = [];
    public List<RoomGroup> AllGroups { get; set; } = [];
    public List<RoomInfo> FinalResults { get; set; } = [];
}
