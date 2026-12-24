# Clash isolation Implementation Plan

**Spec:** `docs/superpowers/specs/2026-12-24-clash-isolation-design.md`

**Goal:** чекбокс «Изолировать» для открытой коллизии.

- [ ] Тест `IsolateToggleSetsHostAndRaisesApply` (`ClashWorksModule.Tests/ClashReviewViewModelTests.cs`).
- [ ] `IClashReviewHost.IsolateClash { set; }`, `ClashPaneApplyIsolation`, `ClashReviewViewModel.IsolateClash`, чекбокс в `ClashReviewWindow.xaml`.
- [ ] `ClashApplyIsolationRequest` в `ClashFocusHandler`; зум применяет изоляцию, снятие подсветки снимает её.
- [ ] `ClashViewVisibility.Isolate`; выбор видимых элементов — `ChooseIsolated` (пишет пользователь).
- [ ] `npm test`, `dotnet build -c Debug.R23 -warnaserror`, `Docs/ClashWorks.md`, `CHANGELOG.md`.

**Review Focus:** оверлея нет (второй элемент не должен пропасть); элемент удалён после исправления; вид запрещает временные режимы; Revit занят в момент клика; активна другая модель.
