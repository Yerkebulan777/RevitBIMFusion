using Autodesk.Revit.UI;

namespace RevitUtils.Commands;

/// <summary>Обрабатывает команды без активного UI-документа.</summary>
public interface IApplicationCommandHandler
{
    public Result Execute(ExternalCommandData commandData, out string message);
}
