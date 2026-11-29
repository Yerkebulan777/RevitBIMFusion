---
name: "source-command-rebuild-revit2023"
description: "Commit all changes with a timestamp and push, then rebuild Debug.R23, launch Revit 2023 and refresh GitNexus."
---

# source-command-rebuild-revit2023

Use this skill when the user asks to run the migrated source command `rebuild-revit2023`.

## Command Template

Follow the [rebuild-revit2023 skill](../../.agents/skills/rebuild-revit2023/SKILL.md) in its order: first commit all changes with a timestamp and push, then check that Revit 2023 is closed, then run `scripts/rebuild-revit2023.ps1` (build, launch Revit 2023, refresh GitNexus). The pre-commit build does not deploy the add-in, so an open Revit does not block the commit; the script's deploy does need it closed. Invoking this command authorizes the commit and push without further confirmation.

If Revit 2023 is open after the push, ask the user to save and close it, and continue after confirmation. Never force-close Revit. On any error, stop and report the cause; an already saved commit stays. Do not launch Revit yourself: the script does it.
