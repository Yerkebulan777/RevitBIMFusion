---
description: Commit all changes with a timestamp and push, then rebuild Debug.R23, launch Revit 2023 and refresh GitNexus.
---

Follow the [rebuild-revit2023 skill](../../.agents/skills/rebuild-revit2023/SKILL.md) in its order: first commit all changes with a timestamp and push, then run `scripts/rebuild-revit2023.ps1` (build, launch Revit 2023, refresh GitNexus). The commit goes first because a running Revit 2023 locks the add-in DLLs that the pre-commit build deploys. Invoking this command authorizes the commit and push without further confirmation.

If Revit 2023 is already open, ask the user to save and close it before the commit, and continue after confirmation. Never force-close Revit. On any error, stop and report the cause; an already saved commit stays. Do not launch Revit yourself: the script does it.
