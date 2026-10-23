---
name: run-autodim
description: Run AUTODIM on all suitable floor plans through WorkerBridge when an AI agent needs an unattended Revit run, logs, or an algorithm regression check.
---

1. Rebuild and deploy the add-in first. From the repository root:

   ```powershell
   powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "dotnet build RevitBIMFusion/RevitBIMFusion.csproj -c Debug.R23 -p:LaunchRevit=false"
   ```

   If Revit is running, its DLLs are locked. Ask the user to save and close Revit, then run this step again. For a different Revit year, build the matching `Debug.Rxx`. Before the first run on a fresh deployment, verify the protocol with `scripts/test-run-autodim.ps1` (uses a fake Revit; no rebuild or Revit needed).

2. Check the shared settings `~/Documents/RevitBIMFusion/AutoDimensionAlgorithm.xml`. `HorizontalType` and `VerticalType` must be real dimension types in the model. Change the XML only if the task needs it; keep the user's other settings. For a stage-13 baseline/variant comparison, toggle the `Planning` flag between runs and restore the user's value afterwards. The script never changes this file.

3. Run the script once:

   ```powershell
   powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/run-autodim.ps1
   ```

   The first run asks for the RVT path once and remembers it; later runs reuse it automatically. Pass `-FilePath` to switch to another file. The remembered path is stored in `Documents/RevitBIMFusion/run-autodim-path.txt`; delete that file to be asked again. The run never saves the RVT. Optional flags: `-OutputDirectory` (must be new or empty), `-RevitVersion` (default 2023), `-RevitPath`, `-TimeoutSeconds` (default 1800). Pass `-ReplaceForeignDimensions` only with the user's permission.

4. Wait for it to finish, then read `result.xml`, `artifacts/report.md`, `artifacts/opening.log`, and the log of every failed or partial view. Exit codes: 0 complete, 1 failed/partial, 2 preflight error, 3 protocol error, 124 timeout. Keep the output folder on failures.

5. Report: views complete/partial/failed/skipped, the report path, and quality numbers (U/C/X) separate from run status. For comparisons, use the same model, settings, and build.

The script stops only its own Revit process on timeout. It never touches other Revit sessions, the source RVT, or the shared settings XML. No commit or push is part of this skill. Contract details: `Docs/BimPluginContract.md#autodim`.
