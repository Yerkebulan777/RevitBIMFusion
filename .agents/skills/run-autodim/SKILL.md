---
name: run-autodim
description: Run AUTODIM on all suitable floor plans through WorkerBridge when an AI agent needs an unattended Revit run, logs, or an algorithm regression check.
---

1. Rebuild the add-in first, as [rebuild-revit2023](../rebuild-revit2023/SKILL.md) does. From the repository root run:

   ```powershell
   powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "dotnet build RevitBIMFusion/RevitBIMFusion.csproj -c Debug.R23 -p:LaunchRevit=false"
   ```

   The host build deploys the add-in to the user AddIns (`DeployAddin=true`). This step is mandatory before every run so the deployed DLLs always match the repository code. If Revit is running, its add-in DLLs are locked — the user must save documents and close Revit first, then rerun this step. For another Revit version build the matching `Debug.Rxx`.

2. Read the AUTODIM section of [the WorkerBridge contract](../../../Docs/BimPluginContract.md#autodim). Run the script directly on the model path — no working copy: the run never saves the source RVT and verifies its hash unchanged. If the model is open in a user's Revit session, Revit cannot open it in the runner process; the user must close it first.

3. Read the current shared `~/Documents/RevitBIMFusion/AutoDimensionAlgorithm.xml`. HorizontalType and VerticalType must name actual dimension types in the model. Edit XML only as required by the task; retain the user's other settings. `<Analysis Enabled="true" />` requests detailed per-view reports; this input-only flag is not preserved by the Settings window. Planning is controlled by the existing XML flag. The runner never changes this XML; the report captures the settings used.

4. Run the script once. Optional parameters are `-OutputDirectory` (new/empty), `-RevitVersion` (default 2023), `-RevitPath`, and `-TimeoutSeconds` (default 1800). Pass `-ReplaceForeignDimensions` only when the human explicitly authorizes replacement; otherwise such views fail and the batch continues. Execute with normal shell tools, without computer-use clicks. For long runs, yield the shell and inspect artifacts/report.md for progress.

5. Wait for the script to exit, then read result.xml, artifacts/report.md, artifacts/opening.log and logs for every failed/partial view. Exit 0 means complete, 1 means AUTODIM failed/partial, 2 means preflight failed, 3 means protocol/source/settings inconsistency, 124 means timeout. A process exit by itself is not success. Retain the output directory on failures.

6. Report complete/partial/failed/skipped views and the report path. Keep quality findings distinct from execution status. For comparisons, use the same source hash, settings snapshot and intended build; runner.json records identities. The run rolls back each view and saves no RVT.

The script may stop only its own Revit process on timeout. It leaves other Revit sessions, source RVT, and the shared settings XML unchanged. The existing add-in handles recognized Revit dialogs internally; unknown dialogs may cause a timeout. No commit or push is part of this skill.
