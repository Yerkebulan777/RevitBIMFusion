namespace DrawingExportModule.Services;

internal readonly record struct PdfSheetEntry(string Title, PdfSheetEntryKind Kind, double Right, double Top)
{
    private const double RowToleranceMm = 5;

    public static IEnumerable<PdfSheetEntry> InReadingOrder(IEnumerable<PdfSheetEntry> entries)
    {
        PdfSheetEntry[] topToBottom = [.. entries.OrderByDescending(entry => entry.Top)];
        int start = 0;
        while (start < topToBottom.Length)
        {
            double rowTop = topToBottom[start].Top;
            int end = start + 1;
            while (end < topToBottom.Length
                && (topToBottom[end].Top == rowTop || rowTop - topToBottom[end].Top <= RowToleranceMm))
            {
                end++;
            }

            int count = end - start;
            var row = new ArraySegment<PdfSheetEntry>(topToBottom, start, count);
            var rightToLeft = row.OrderByDescending(entry => entry.Right)
                .ThenByDescending(entry => entry.Top)
                .ThenBy(entry => entry.Title, StringComparer.OrdinalIgnoreCase);
            foreach (PdfSheetEntry entry in rightToLeft)
            {
                yield return entry;
            }

            start = end;
        }
    }
}

[Flags]
internal enum PdfSheetEntryKind
{
    Figure = 1,
    Table = 2,
    Detail = 4,
    View = 8,
}
