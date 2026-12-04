namespace DrawingExportModule.Services;

internal enum PdfColorMode
{
    FullColor,
    GrayscaleWithColorTitleBlock,
}

internal delegate (byte[] GrayPixels, int Width, int Height)? JpegGrayscaleDecoder(byte[] jpegBytes);

internal sealed record PdfMergeOptions(PdfColorMode ColorMode = PdfColorMode.FullColor, JpegGrayscaleDecoder? JpegDecoder = null);

internal sealed record PdfMergeResult(bool Success, int MergedSheets, string? FailureReason);
