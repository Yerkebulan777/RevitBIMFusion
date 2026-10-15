---
name: rebuild-revit2023
description: Clean Solution, Rebuild Solution (Debug.R23), launch Revit 2023 after 1.5 seconds, then refresh the GitNexus index. Use when asked to rebuild this add-in and launch Revit 2023.
---

Из корня репозитория выполни:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/rebuild-revit2023.ps1
```

Дождись завершения. При ошибке остановись и сообщи причину. Скрипт сам запускает Revit 2023 после успешной сборки; повторно запускать его не нужно. Если Revit 2023 открыт, попроси пользователя сохранить документы и закрыть его, затем повтори команду после подтверждения закрытия. Другие версии Revit не мешают выполнению команды. Не завершай Revit принудительно.

После запуска Revit скрипт выполняет `node .gitnexus/run.cjs analyze --index-only`. Дождись результата индексации. Если она завершилась ошибкой, сообщи, что Revit уже запущен; повторно сборку и запуск не выполняй.
