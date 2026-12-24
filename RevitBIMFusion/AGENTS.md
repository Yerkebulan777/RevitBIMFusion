# RevitBIMFusion (Host)

Точка входа, лента и `AppServices`. Композиция и добавление модуля — [Architecture](../Docs/Architecture.md).

- **`Application.cs`** — запуск, `ExternalEvent`, обработчики сбоев. **`Commands/`** — обработчики ленты и команды Worker модулей, от которых WorkerBridge не зависит. **`Infrastructure/`** — `AppServices`, `Ui/RibbonPanelBuilder`.
- **`AssemblyResolver.Install()` — первым**, до журнала: он загружает зависимости из папки надстройки. Команды выполняются в `ResolveHelper.BeginAssemblyResolveScope`.
- **`AbortOnIncompleteDeploy`** останавливает Revit, если не хватает DLL: по кнопке — с сообщением, в headless — с `ResultFile.Failed`, иначе очередь зависнет.
- **Headless:** работа идёт в `ExternalEvent`, а не в `Idling`: из него нельзя менять `ActiveView`. При сбое headless-процесс закрывается, интерактивный Revit продолжает работать.
- **Лента:** **Экспорт**, **Кладочный** (AutoDIM), **Валидация семейств**, **Коллизии** (ClashWorks), **Копировать ID**. Состав зависит от версии Revit ([Build](../AGENTS.md#build)).
