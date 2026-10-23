---
name: run-autodim
description: Run AUTODIM on all suitable floor plans through WorkerBridge when an AI agent needs an unattended Revit run, logs, or an algorithm regression check.
---

Use the repository script from the repository root:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/run-autodim.ps1 -FilePath "<absolute RVT path>"
```

1. Read the AUTODIM section of [the WorkerBridge contract](../../../Docs/BimPluginContract.md#autodim). Use a deployed add-in containing AUTODIM Worker support. If this task changes C#, build/deploy the host for the intended Revit version with LaunchRevit=false before running; an existing user's Revit session must be saved and closed by the user if it locks the deployment or holds the model open (Revit cannot open a file another session has open). Run the script directly on the model path — no working copy: the run never saves the source RVT and verifies its hash unchanged. The runner starts its own process and does not rebuild.
2. Read the current shared `~/Documents/RevitBIMFusion/AutoDimensionAlgorithm.xml`. HorizontalType and VerticalType must name actual dimension types in the model. Edit XML only as required by the task; retain the user's other settings. `<Analysis Enabled="true" />` requests detailed per-view reports; this input-only flag is not preserved by the Settings window. Planning is controlled by the existing XML flag. The runner never changes this XML; the report captures the settings used.
3. Run the script once. Optional parameters are `-OutputDirectory` (new/empty), `-RevitVersion` (default 2023), `-RevitPath`, and `-TimeoutSeconds` (default 1800). Pass `-ReplaceForeignDimensions` only when the human explicitly authorizes replacement; otherwise such views fail and the batch continues. Execute with normal shell tools, without computer-use clicks. For long runs, yield the shell and inspect artifacts/report.md for progress.
4. Wait for the script to exit, then read result.xml, artifacts/report.md, artifacts/opening.log and logs for every failed/partial view. Exit 0 means complete, 1 means AUTODIM failed/partial, 2 means preflight failed, 3 means protocol/source/settings inconsistency, 124 means timeout. A process exit by itself is not success. Retain the output directory on failures.
5. Report complete/partial/failed/skipped views and the report path. Keep quality findings distinct from execution status. For comparisons, use the same source hash, settings snapshot and intended build; runner.json records identities. The run rolls back each view and saves no RVT.

The script may stop only its own Revit process on timeout. It leaves other Revit sessions, source RVT, and the shared settings XML unchanged. The existing add-in handles recognized Revit dialogs internally; unknown dialogs may cause a timeout. No commit or push is part of this skill.
