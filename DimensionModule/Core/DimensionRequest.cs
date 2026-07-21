using Autodesk.Revit.DB;
using Autodesk.Revit.UI;

namespace DimensionModule.Core;

/// <summary>Запрос на автоматическую простановку размеров на плане.</summary>
public sealed record DimensionRequest
{
    public required UIDocument UiDocument { get; init; }
    public required ViewPlan TargetView { get; init; }
}
