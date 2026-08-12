using Autodesk.Revit.DB;
using CommonUtils.Logging;
using Microsoft.Extensions.Logging;

namespace VerticalReinforcementModule.Core;

/// <summary>
/// Точка входа для сценария вертикального армирования стен.
/// </summary>
public sealed class VerticalReinforcementCoordinator(ILogger<VerticalReinforcementCoordinator> logger)
{
    public void Execute(Document document, View view)
    {
        if (document is null)
        {
            throw new ArgumentNullException(nameof(document));
        }

        if (view is null)
        {
            throw new ArgumentNullException(nameof(view));
        }

        logger.LogInformation(
            "Starting vertical reinforcement workflow for document {DocumentName} in view {ViewName}.",
            document.Title,
            view.Name);
    }
}
