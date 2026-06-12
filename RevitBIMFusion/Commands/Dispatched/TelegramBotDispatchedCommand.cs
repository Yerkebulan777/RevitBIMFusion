using Autodesk.Revit.Attributes;
using CommonUtils.Commands;
using TelegramBotBridge.Core;

namespace RevitBIMFusion.Commands.Dispatched;

[Transaction(TransactionMode.ReadOnly)]
[Regeneration(RegenerationOption.Manual)]
public sealed class TelegramBotDispatchedCommand : DispatchedRevitCommand<TelegramBotCommandHandler>;
