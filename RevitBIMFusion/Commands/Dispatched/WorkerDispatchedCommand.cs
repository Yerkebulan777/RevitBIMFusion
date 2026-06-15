using Autodesk.Revit.Attributes;
using CommonUtils.Commands;
using WorkerBridge.Commands;

namespace RevitBIMFusion.Commands.Dispatched;

/// <summary>
/// Точка входа для Worker-моста: выполняет BIM-команду по контракту
/// <c>TaskFile</c>/<c>ResultFile</c> (см. <c>TelegramBot/Docs/BimPluginContract.md</c>).
/// </summary>
/// <remarks>
/// <para>
/// Production: AddIn запускается Worker-оркестратором, путь к task-файлу
/// передаётся через CLI-аргументы (<see cref="WorkerCommandHandler"/> находит
/// первый существующий <c>*.json</c> в <c>Environment.GetCommandLineArgs</c>).
/// </para>
/// <para>
/// Manual debug: при пустых аргументах (пользователь нажал кнопку риббона)
/// хендлер показывает диалог выбора task-файла.
/// </para>
/// </remarks>
[CommandBehavior(TransactionMode.ReadOnly, RegenerationOption.Manual)]
[CopyResultToClipboard]
public sealed class WorkerDispatchedCommand : DispatchedRevitCommand<WorkerCommandHandler>;
