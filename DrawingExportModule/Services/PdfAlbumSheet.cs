namespace DrawingExportModule.Services;

internal sealed record PdfAlbumSheet(
    string Number,
    string Name,
    string? SourcePath,
    IReadOnlyList<PdfSheetEntry> Entries);
