# 05 — Спецификация ResaveModule (AGENTS.md + структура)

Type: task
Status: open
Blocked by: 01, 02, 03, 04

## Question

Написать финальную спецификацию модуля: структуру файлов, flow, лог, cross-version заметки — достаточную для реализации без дополнительных вопросов.

Включает:
- Имена файлов/классов (`ResaveCoordinator`, `ResaveExecutor`, …)
- Flow: TaskFile → диспатч → open (Audit, Detach) → wait/regen → SaveAs Central Compact → ResultFile
- Лог: формат (по аналогии с VerticalReinforcementModule)
- `AGENTS.md` для нового модуля
- Зависимости: ссылки на `WorkerBridge`, `RevitUtils`, `CommonUtils`
- Место в `AppServices.Initialize()`

## Answer

<!-- заполнить при закрытии тикета -->
