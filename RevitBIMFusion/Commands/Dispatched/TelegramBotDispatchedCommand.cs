using Autodesk.Revit.Attributes;
using CommonUtils.Commands;
using TelegramBotBridge.Core;

namespace RevitBIMFusion.Commands.Dispatched;

[CommandBehavior(TransactionMode.ReadOnly, RegenerationOption.Manual)]
[CopyResultToClipboard]
public sealed class TelegramBotDispatchedCommand : DispatchedRevitCommand<TelegramBotCommandHandler>;
