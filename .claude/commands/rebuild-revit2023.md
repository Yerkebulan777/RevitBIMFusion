---
description: Rebuild Debug.R23, launch Revit 2023, refresh GitNexus, then commit all changes with a timestamp and push.
---

From the repository root, run:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/rebuild-revit2023.ps1
```

Wait for completion. On error, stop and report the cause. The script launches Revit 2023 after a successful build; do not launch it again. If Revit 2023 is already open, ask the user to save and close it, then retry after confirmation. Other Revit versions do not block this command. Never force-close Revit.

The script then runs `node .gitnexus/run.cjs analyze --index-only`. Wait for indexing. If it fails, report that Revit is already running; do not rebuild or relaunch.

After success, follow the commit and push steps in the [rebuild-revit2023 skill](../../.agents/skills/rebuild-revit2023/SKILL.md): commit all changes with a timestamp and push. Invoking this command authorizes both actions without further confirmation.
