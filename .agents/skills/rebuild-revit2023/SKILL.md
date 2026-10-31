---
name: rebuild-revit2023
description: Commit all changes with a timestamp and push, then rebuild Debug.R23, launch Revit 2023 and refresh GitNexus. Use when asked to rebuild this add-in and launch Revit 2023.
---

Order: commit and push, then check that Revit 2023 is closed, then run the script. The pre-commit build does not deploy the add-in, so an open Revit does not block the commit; the script rebuilds and deploys the DLLs, which a running Revit 2023 locks. Revit is launched only by the script in the last step.

Save all repository changes, including new non-ignored files, and push them to the configured upstream branch. Invoking this skill authorizes that commit and push without extra confirmation.

1. Run `git status --short --branch` and `git rev-parse --abbrev-ref '@{upstream}'`. If there is no upstream or HEAD is detached, stop and report the reason.
2. If there are changes, run `git add --all`, then GitNexus `detect_changes({scope: "all"})`. If `partial: true` or `truncated: true`, retry; if still incomplete, stop without committing or pushing. On error, also stop.
3. Create a commit only if there are staged changes:

   ```powershell
   git commit -m ("chore: snapshot " + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'))
   if ($LASTEXITCODE -ne 0) { throw 'Git commit failed; push skipped.' }
   ```

4. Run `git push`. Push existing local commits even with a clean working tree. On refusal, stop: the local commit is saved; report it and do not rebuild or launch Revit. Never force-push.

5. Check that Revit 2023 is closed (`Get-Process Revit` with the Revit 2023 path). If it is open, ask the user to save documents and close it, then continue after confirmation. Other Revit versions do not block the command. Never terminate Revit forcefully.

Then, from the repository root, run:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/rebuild-revit2023.ps1
```

Wait for it to finish. On error, stop and report the reason; the commit and push are already done. The script launches Revit 2023 itself after a successful build; do not run it a second time.

After launching Revit, the script runs `node .gitnexus/run.cjs analyze --index-only`. Wait for indexing to finish. If it fails, report that Revit is already launched; do not rebuild or relaunch.

For speed, a graph check before the commit is enough: no extra builds, tests, or re-indexing for the commit. Report the push result with the new commit hash if one was created, then the build and indexing results.
