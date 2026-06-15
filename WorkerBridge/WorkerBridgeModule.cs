using Microsoft.Extensions.DependencyInjection;
using WorkerBridge.Commands;
using WorkerBridge.Core;

namespace WorkerBridge;

/// <summary>
/// Регистрация сервисов модуля <c>WorkerBridge</c>.
/// </summary>
/// <remarks>
/// <para>
/// Модуль реализует BIM-Worker контракт <c>TaskFile</c>/<c>ResultFile</c>
/// (см. <c>TelegramBot/Docs/BimPluginContract.md</c>): Revit-AddIn читает
/// task-файл, выполняет BIM-команду, атомарно пишет result-файл.
/// </para>
/// <para>
/// В текущей конфигурации AddIn запускается как кнопка риббона (manual debug) или
/// извне через CLI-аргументы (production-инвокация от Worker-оркестратора).
/// Mock-исполнитель <see cref="MockBimTaskExecutor"/> имитирует реальную работу
/// и подходит только для локальной отладки протокола.
/// </para>
/// </remarks>
public static class WorkerBridgeModule
{
    public static void RegisterServices(IServiceCollection services)
    {
        services.AddSingleton<MockBimTaskExecutor>();
        services.AddScoped<WorkerCommandHandler>();
    }
}
