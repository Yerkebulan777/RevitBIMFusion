# PdfTableExtractor Algorithm

## Command flow
- Load writable text parameters from the active document.
- User picks a PDF; workflow converts PDF tables to Excel via conversion service.
- Validate extraction results and show summary or errors.
- When applying, read mark/value pairs from Excel.
- External event updates target parameter on matching elements and returns stats.
