# Domain Docs

How the engineering skills should consume this repo's domain documentation when exploring the codebase.

## Before exploring, read these

- **`GLOSSARY.md`** at the repo root, or **`GLOSSARY-MAP.md`** if it exists (one `GLOSSARY.md` per context).
- **`Docs/adr/`**: read ADRs that touch the area you're about to work in.

If a file doesn't exist, **proceed silently** — don't flag its absence or suggest creating it upfront. `/domain-modeling` creates them when terms or decisions actually get resolved.

## File structure

This repo is single-context:

```
/
├── GLOSSARY.md
├── Docs/
│   └── adr/
│       └── 0001-dimension-thresholds-stay-static.md
├── AutoDimensionModule/
└── ...
```

Multi-context repos add `GLOSSARY-MAP.md` at the root and put a `GLOSSARY.md` + `docs/adr/` next to each context.

## Use the glossary's vocabulary

When output names a domain concept (issue title, refactor proposal, hypothesis, test name), use the term as defined in `GLOSSARY.md`. Don't drift to synonyms the glossary avoids.

If the concept isn't in the glossary yet, either you're inventing language the project doesn't use (reconsider) or there's a real gap (note it for `/domain-modeling`).

## Flag ADR conflicts

If output contradicts an existing ADR, surface it explicitly rather than silently overriding:

> _Contradicts ADR-0001 (static thresholds), but worth reopening because…_
