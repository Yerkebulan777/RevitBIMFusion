using Autodesk.Revit.UI;

namespace CommonUtils.Commands;

/// <summary>
/// Контракт обработчика Revit-команды. Реализации должны быть
/// безопасны для резолва из DI scope (как правило, Scoped или Transient).
/// </summary>
public interface ICommandHandler
{
    /// <summary>
    /// Выполняет бизнес-логику команды.
    /// </summary>
    /// <param name="context">
    /// Immutable-снимок состояния Revit на момент вызова.
    /// Не кэшировать за пределами вызова — после возврата состояние может устареть.
    /// </param>
    /// <param name="message">
    /// Человекочитаемое сообщение о результате.
    /// Не должно быть null — используйте <see cref="string.Empty"/> при отсутствии.
    /// Отображается в Revit Failure UI и опционально копируется в буфер обмена
    /// (см. <see cref="CopyResultToClipboardAttribute"/>).
    /// </param>
    /// <returns>
    /// Revit <see cref="Result"/>: <see cref="Result.Succeeded"/>,
    /// <see cref="Result.Failed"/>, <see cref="Result.Cancelled"/>.
    /// Бросать исключения разрешено — диспетчер перехватит их
    /// и вернёт <see cref="Result.Failed"/> с текстом исключения.
    /// </returns>
    Result Execute(CommandContext context, out string message);
}
