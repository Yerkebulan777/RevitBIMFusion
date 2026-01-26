using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Nice3point.Revit.Toolkit;

namespace CommonUtils.Commands;

/// <summary>
/// Represents the context for command execution in Revit.
/// Wraps Nice3point.Revit.Toolkit.Context for convenient access to Revit API objects.
/// </summary>
public sealed record CommandContext
{
    /// <summary>
    /// Gets the Revit UI application.
    /// </summary>
    public static UIApplication UiApplication => Context.UiApplication ?? throw new InvalidOperationException("No active UI application.");

    /// <summary>
    /// Gets the active view. Throws if not available.
    /// </summary>
    public static View ActiveView => Context.ActiveView ?? throw new InvalidOperationException("No active view.");

}
