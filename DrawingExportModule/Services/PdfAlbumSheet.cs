namespace DrawingExportModule.Services;

internal sealed record PdfAlbumSheet(
    string Number,
    string Name,
    string? SourcePath,
    IReadOnlyList<PdfSheetEntry> Entries,
    string? OverlayPath = null,
    double OverlayOffsetXPt = 0,
    double OverlayOffsetYPt = 0);
