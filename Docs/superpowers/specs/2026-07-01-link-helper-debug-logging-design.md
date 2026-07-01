# LinkHelper debug logging

## Goal

Make `LinkHelper` logs sufficient to reconstruct link processing without making routine logs repetitive.

## Design

- Log operation context: document, input count, and transaction result.
- For each link, log its name, element ID, load state, attachment type, selected action, and outcome.
- During insertion, log the source path, load result, created element/instance IDs, and coordinate decision.
- Keep normal diagnostic steps at `Debug`; retain `Warning` and `Error` for failures.
- Use existing structured `ILogger` messages only. Do not add scopes, event IDs, helpers, or dependencies.

## Verification

- Build `Debug.R19`, `Debug.R23`, and `Debug.R26`.
- Review the diff to ensure only `LinkHelper` logging and this specification changed.
- Run GitNexus change detection to confirm the affected execution flows.
