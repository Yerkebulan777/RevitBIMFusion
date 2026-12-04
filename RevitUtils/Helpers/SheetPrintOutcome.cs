using Autodesk.Revit.DB;

namespace RevitUtils.Helpers;

public readonly record struct SheetPrintOutcome(bool Success, IReadOnlyList<ElementId> HiddenIds, (double U, double V)? Origin = null);
