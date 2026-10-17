---
name: rebuild-revit2023
description: Rebuild Debug.R23, launch Revit 2023, refresh GitNexus, then commit all changes with a timestamp and push. Use when asked to rebuild this add-in and launch Revit 2023.
---

From the repository root, run:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File scripts/rebuild-revit2023.ps1
```

Wait for it to finish. On error, stop and report the reason. The script launches Revit 2023 itself after a successful build; do not run it a second time. If Revit 2023 is open, ask the user to save documents and close it, then rerun the command after confirmation. Other Revit versions do not block the command. Never terminate Revit forcefully.

After launching Revit, the script runs `node .gitnexus/run.cjs analyze --index-only`. Wait for indexing to finish. If it fails, report that Revit is already launched; do not rebuild or relaunch.

After the script completes successfully, save all repository changes, including new non-ignored files, and push them to the configured upstream branch. Invoking this skill authorizes that commit and push without extra confirmation.

1. Run `git status --short --branch` and `git rev-parse --abbrev-ref '@{upstream}'`. If there is no upstream or HEAD is detached, stop and report the reason.
2. If there are changes, run `git add --all`, then GitNexus `detect_changes({scope: "all"})`. If `partial: true` or `truncated: true`, retry; if still incomplete, stop without committing or pushing. On error, also stop.
3. Create a commit only if there are staged changes:

   ```powershell
   git commit -m ("chore: snapshot " + (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'))
   if ($LASTEXITCODE -ne 0) { throw 'Git commit failed; push skipped.' }
   ```

4. Run `git push`. Push existing local commits even with a clean working tree. On refusal, stop: the local commit is saved and there is no need to rebuild or relaunch Revit. Never force-push.

For speed, a graph check after the build is enough: no extra builds, tests, or re-indexing for the commit. Report the build, indexing, and push results, plus the new commit hash if one was created.
