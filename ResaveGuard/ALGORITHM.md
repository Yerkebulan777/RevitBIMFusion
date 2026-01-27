# ResaveGuard Algorithm

## Command flow
- Compute project root and normalize the current file path.
- Enumerate RevitLinkType elements and skip duplicate links.
- For unloaded links, search for matching file paths (cached) and load if found.
- Record link info and log load results.
- Resave the document with OptimizedRevitFileHelper and report outcome.
