using Autodesk.Revit.DB;
using Autodesk.Revit.UI;
using Nice3point.Revit.Toolkit;

namespace CommonUtils.Commands;

/// <summary>
/// Immutable-снимок состояния Revit на момент вызова команды.
/// Захватывается диспетчером один раз и передаётся в handler.
/// </summary>
/// <remarks>
/// Handler-ы НЕ ДОЛЖНЫ кэшировать <see cref="CommandContext"/> за пределами вызова —
/// снимок может устареть к моменту следующего резолва из DI.
/// </remarks>
public sealed record CommandContext
{
    /// <summary>
    /// Захватывает текущее состояние Revit в новый <see cref="CommandContext"/>.
    /// </summary>
    /// <param name="commandName">Имя dispatched-класса для логирования.</param>
    /// <returns>Immutable-снимок с активными UI/документом/выбором.</returns>
    /// <exception cref="InvalidOperationException">
    /// Нет активного UI приложения, документа или вида.
    /// </exception>
    public static CommandContext Capture(string commandName)
    {
#if REVIT2019
        // R19: статический Context.UiApplication отсутствует в Nice3point.Revit.Toolkit 2019.*;
        // диспетчер обязан вызвать перегрузку ниже, передав this.UiApplication из базы.
        throw new InvalidOperationException(
            "CommandContext.Capture(string) is unavailable for REVIT2019. " +
            "Use the overload CommandContext.Capture(string, UIApplication) instead.");
#else
        UIApplication uiapp = Context.UiApplication
            ?? throw new InvalidOperationException("No active UI application.");
        return Capture(commandName, uiapp);
#endif
    }

    /// <summary>
    /// Захватывает <see cref="CommandContext"/> по явно переданному <see cref="UIApplication"/>.
    /// Используется в REVIT2019, где Nice3point не предоставляет статический
    /// <c>Context.UiApplication</c>: диспетчер достаёт UIApplication из
    /// <c>ExternalCommand.UiApplication</c> и передаёт сюда.
    /// </summary>
    public static CommandContext Capture(string commandName, UIApplication uiapp)
    {
        if (uiapp is null)
            throw new InvalidOperationException("No active UI application.");
        UIDocument uidoc = uiapp.ActiveUIDocument
            ?? throw new InvalidOperationException("No active document.");
        Document document = uidoc.Document
            ?? throw new InvalidOperationException("Active document is null.");
        View activeView = uidoc.ActiveView
            ?? throw new InvalidOperationException("No active view.");

        IReadOnlyList<ElementId> selection = uidoc.Selection is { } sel
            ? (IReadOnlyList<ElementId>)sel.GetElementIds()
            : Array.Empty<ElementId>();

        return new CommandContext(
            commandName,
            uiapp,
            uidoc,
            document,
            activeView,
            selection);
    }

    private CommandContext(
        string commandName,
        UIApplication uiApplication,
        UIDocument uiDocument,
        Document document,
        View activeView,
        IReadOnlyList<ElementId> selection)
    {
        CommandName = commandName;
        UiApplication = uiApplication;
        UiDocument = uiDocument;
        Document = document;
        ActiveView = activeView;
        Selection = selection;
    }

    public string CommandName { get; }
    public UIApplication UiApplication { get; }
    public UIDocument UiDocument { get; }
    public Document Document { get; }
    public View ActiveView { get; }
    public IReadOnlyList<ElementId> Selection { get; }
}
