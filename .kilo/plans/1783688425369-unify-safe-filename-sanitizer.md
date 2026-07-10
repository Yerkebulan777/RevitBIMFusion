# Unify the three filename-sanitizing methods into one

## Goal & context

`StringHelper.ReplaceInvalidChars`, `PathNormalizer.GetSafeFileName`, and `PathNormalizer.GetAsciiSafeFileName` overlap heavily (all strip invalid filename chars) but were **not** functionally identical — they differed in char set, null handling, and post-processing. Merge them into **one** high-performance extension method on `StringHelper`, delete the three originals, and migrate all 6 call sites.

## Resolved decisions (confirmed with user)

1. **Char set — strict union for all callers.** The unified method always strips: OS-invalid filename chars + the custom punctuation set `; = ' , { } [ ] ~` + control chars (0x00–0x1F, 0x7F), then always `Trim()` + `TrimEnd('.')`. This is safer for filenames. **Accepted consequence:** DWG output filenames change — `, ; = { } [ ] ~` and trailing dots/spaces are now removed from `.dwg` names (previously kept by the lenient `GetSafeFileName`).
2. **API — one extension method with bool params:** `GetSafeFileName(this string text, bool asciiOnly = false, string fallback = "")`. ASCII callers pass `asciiOnly: true, fallback: "Sheet"`.
3. **Null/empty:** null/whitespace input, or a result that is empty after sanitizing, returns `fallback` (default `""`). This **changes** the old `GetSafeFileName` from throwing `ArgumentNullException` to returning `""` — acceptable, Revit sheet names/numbers are never null in practice.
4. **Deterministic across TFM:** define the invalid set **explicitly** (do NOT call `Path.GetInvalidFileNameChars()`), so behavior is byte-identical on net47 / net48 / net8.
5. **Delete outright** (no `[Obsolete]` shims): these are single-solution internal APIs, not a shipped NuGet. The "keep `[Obsolete]` forwarding" rule applies only to `RevitUtils/`, not `CommonUtils/`.
6. `PathNormalizer.cs` is **not** deleted — `SanitizeForLog` (4 other callers) stays.

## Affected blast radius (6 call sites + 2 defs + 2 docs)

- Defs: `CommonUtils/Helpers/StringHelper.cs` (`ReplaceInvalidChars` + dead `_invalidChars` HashSet); `CommonUtils/FileSystem/PathNormalizer.cs` (`GetSafeFileName`, `GetAsciiSafeFileName`).
- `RevitUtils/Helpers/SheetModelHelper.cs:55, 62, 65, 126`
- `ExportModule/Processors/DwgExportProcessor.cs:57`
- `ExportModule/Processors/PrinterPdfProcessor.cs:114, 115`
- `CommonUtils/Logging/LogManager.cs:34`
- Docs: `CommonUtils/AGENTS.md:21, 36`; `Docs/TODO.md:10`

## Implementation tasks

### 1. `CommonUtils/Helpers/StringHelper.cs` — replace, don't just rename

- Delete `_invalidChars` HashSet (becomes dead after removal).
- Delete `ReplaceInvalidChars`.
- Add the unified method + the explicit lookup table. High-performance: no LINQ, single allocation, fast ASCII table:

```csharp
// Explicit invalid set so behavior is identical on net47/net48/net8 (do not use
// Path.GetInvalidFileNameChars(), which is platform/runtime-dependent).
private static readonly bool[] _invalidAscii = BuildInvalidAsciiTable();

private static bool[] BuildInvalidAsciiTable()
{
    var table = new bool[128];

    for (int i = 0; i < 32; i++)
    {
        table[i] = true; // control chars 0x00..0x1F
    }

    table[0x7F] = true; // DEL

    // OS-invalid filename chars + custom strict set (; = ' , { } [ ] ~)
    foreach (char c in "\\/:*?\"<>|;=',{}[]~")
    {
        table[c] = true;
    }

    return table;
}

/// <summary>Универсальный санитайзер имени файла: удаляет недопустимые символы
/// (OS-invalid + строгий набор + control chars), обрезает пробелы и завершающие точки.
/// При <paramref name="asciiOnly"/> дополнительно отбрасывает не-ASCII (нужно для
/// temp-файлов виртуального принтера, где кириллица рассогласуется с именем драйвера).
/// Пустой результат возвращает <paramref name="fallback"/>.</summary>
public static string GetSafeFileName(this string text, bool asciiOnly = false, string fallback = "")
{
    fallback ??= string.Empty;

    if (string.IsNullOrEmpty(text))
    {
        return fallback;
    }

    char[] buffer = new char[text.Length];
    int written = 0;

    for (int i = 0; i < text.Length; i++)
    {
        char c = text[i];

        if (c < 128)
        {
            if (_invalidAscii[c])
            {
                continue;
            }
        }
        else if (asciiOnly)
        {
            continue;
        }

        buffer[written++] = c;
    }

    ReadOnlySpan<char> result = buffer.AsSpan(0, written).Trim().TrimEnd('.');

    return result.Length == 0 ? fallback : result.ToString();
}
```

- Notes: `MemoryExtensions.Trim()`/`TrimEnd('.')` on `ReadOnlySpan<char>` are already used by the existing `ReplaceInvalidChars` and compile on all three TFMs — reuse the same span ops. No new `using` needed in this file.

### 2. `CommonUtils/FileSystem/PathNormalizer.cs` — remove two methods

- Delete `GetSafeFileName` (lines 44–54) and `GetAsciiSafeFileName` (lines 56–65).
- Keep `SanitizeForLog` and the class. Result: file shrinks to `SanitizeForLog` only.

### 3. Migrate call sites

| File | Old | New |
|---|---|---|
| `SheetModelHelper.cs:55` | `sheetNumber.ReplaceInvalidChars()` | `sheetNumber.GetSafeFileName()` |
| `SheetModelHelper.cs:62` | `sheetName.ReplaceInvalidChars()` | `sheetName.GetSafeFileName()` |
| `SheetModelHelper.cs:65` | `rawName.ReplaceInvalidChars().NormalizeLength()` | `rawName.GetSafeFileName().NormalizeLength()` |
| `SheetModelHelper.cs:126` | `string.Join(string.Empty, folderPath).ReplaceInvalidChars()` | `string.Join(string.Empty, folderPath).GetSafeFileName()` |
| `DwgExportProcessor.cs:57` | `PathNormalizer.GetSafeFileName(sheet.SheetName)` | `sheet.SheetName.GetSafeFileName()` |
| `PrinterPdfProcessor.cs:114` | `PathNormalizer.GetAsciiSafeFileName(sheet.SheetNumber)` | `sheet.SheetNumber.GetSafeFileName(asciiOnly: true, fallback: "Sheet")` |
| `PrinterPdfProcessor.cs:115` | `PathNormalizer.GetAsciiSafeFileName(sheet.SheetName)` | `sheet.SheetName.GetSafeFileName(asciiOnly: true, fallback: "Sheet")` |
| `LogManager.cs:34` | `PathNormalizer.GetAsciiSafeFileName($"{...}_{commandText}_{commandId}")` | `($"{Path.GetFileNameWithoutExtension(revitFileName)}_{commandText}_{commandId}").GetSafeFileName(asciiOnly: true, fallback: "Sheet")` |

Using changes:
- `SheetModelHelper.cs` — already has `using CommonUtils.Helpers;`. No change.
- `DwgExportProcessor.cs` — **add** `using CommonUtils.Helpers;`. Keep `using CommonUtils.FileSystem;` (still uses `PathNormalizer.SanitizeForLog` line 40).
- `PrinterPdfProcessor.cs` — **add** `using CommonUtils.Helpers;`. Keep `using CommonUtils.FileSystem;` (still uses `SanitizeForLog` line 166).
- `LogManager.cs` — **add** `using CommonUtils.Helpers;`. **Remove** `using CommonUtils.FileSystem;` (PathNormalizer no longer referenced after the edit).

Note on `LogManager.cs:34`: extension methods on an interpolated string literal require parentheses around the interpolation — wrap it as `($"...").GetSafeFileName(...)`.

### 4. Update documentation (keep AGENTS.md tables accurate)

- `CommonUtils/AGENTS.md:21` — `PathNormalizer` row: drop `GetSafeFileName`, `GetAsciiSafeFileName`. New text: `` `PathNormalizer` | `SanitizeForLog` — cross-platform path/log normalization ``.
- `CommonUtils/AGENTS.md:36` — `StringHelper` row: replace `ReplaceInvalidChars` with `GetSafeFileName`. New text: `` `StringHelper` | String utils (`NormalizeLength`, `GetSafeFileName`, `SimilarityTo`); Levenshtein for user-entered Revit view names. `GetSafeFileName` unifies the old `ReplaceInvalidChars`/`GetSafeFileName`/`GetAsciiSafeFileName`. ``.
- `Docs/TODO.md:10` — `[NWC] Use PathNormalizer.GetAsciiSafeFileName for NWC output filename.` → `[NWC] Use GetSafeFileName(asciiOnly: true, fallback: "Sheet") for NWC output filename.`

## Behavioral changes (safety review)

1. **DWG filenames change** — `, ; = { } [ ] ~` and trailing dots/spaces now stripped from `.dwg` names. May alter existing output names; verify against `ExportRequest.IsFreshResultAvailable` expectations (extension-driven, should be fine).
2. **No more `ArgumentNullException`** from the DWG/log path on null/whitespace — returns `""` instead.
3. **PDF/log names**: trailing whitespace/dots now trimmed (stricter, safer; matches the driver-mismatch fix intent).
4. **Deterministic** across all TFMs (explicit char set).

## Validation

- No unit-test project exists in the repo; verification is compile + grep.
- Run `/build-all-revit` (dotnet format + sequential `Debug.R19` → `Debug.R23` → `Debug.R26`). Must stay green on all three (net47 / net48 / net8.0-windows7.0).
- After edits, grep to confirm zero remaining references:
  `rg "ReplaceInvalidChars|GetSafeFileName|GetAsciiSafeFileName"` — expect matches only inside the new `StringHelper.GetSafeFileName` definition and the updated TODO/AGENTS text; no old call form remains.
- Manual sanity checks (reason about inputs): `"A, B"` → `"A B"`; `"Лист 1и"` (asciiOnly) → `" 1"` → trimmed `""` → fallback `"Sheet"`; `"foo.."` → `"foo"`; `null` → `""`.

## Out of scope

- Adding a unit-test project (none exists; not requested).
- Changes to `PathNormalizer.SanitizeForLog` or any other `PathNormalizer`/`StringHelper` member.
- Revit runtime/integration testing.
