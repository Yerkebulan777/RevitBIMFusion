using System.Text;
using iTextSharp.text;
using iTextSharp.text.pdf;
using iTextSharp.text.pdf.parser;

namespace DrawingExportModule.Services;

internal sealed class PdfTextLines : LocationTextExtractionStrategy, LocationTextExtractionStrategy.ITextChunkFilter
{
    private const double MillimetersPerPoint = 25.4 / 72;

    private readonly List<TextChunk> _chunks = [];

    public static IEnumerable<(string Text, double Right, double Top)> Read(PdfReader reader, int page)
    {
        var parser = new PdfReaderContentParser(reader);
        PdfTextLines text = parser.ProcessContent(page, new PdfTextLines());
        _ = text.GetResultantText(text);

        Rectangle crop = reader.GetCropBox(page);
        int rotation = reader.GetPageRotation(page);
        return text.ReadLines(crop, rotation);
    }

    bool ITextChunkFilter.Accept(TextChunk chunk)
    {
        // Keep the positioned chunks so captions in different columns stay separate.
        _chunks.Add(chunk);
        return false;
    }

    private IEnumerable<(string Text, double Right, double Top)> ReadLines(Rectangle crop, int rotation)
    {
        _chunks.Sort();

        StringBuilder line = new();
        TextChunk? previous = null;
        double right = double.NegativeInfinity;
        double top = double.NegativeInfinity;

        foreach (TextChunk chunk in _chunks)
        {
            if (previous is not null)
            {
                double columnGap = Math.Max(12, 4 * chunk.CharSpaceWidth);
                if (!chunk.SameLine(previous) || chunk.DistanceFromEndOf(previous) > columnGap)
                {
                    yield return (line.ToString().Trim(), right, top);
                    _ = line.Clear();
                    right = double.NegativeInfinity;
                    top = double.NegativeInfinity;
                }
                else if (IsChunkAtWordBoundary(chunk, previous)
                    && !chunk.Text.StartsWith(" ", StringComparison.Ordinal)
                    && !previous.Text.EndsWith(" ", StringComparison.Ordinal))
                {
                    _ = line.Append(' ');
                }
            }

            _ = line.Append(chunk.Text);
            (double startX, double startY) = ToPaperCoordinates(chunk.StartLocation, crop, rotation);
            (double endX, double endY) = ToPaperCoordinates(chunk.EndLocation, crop, rotation);
            right = Math.Max(right, Math.Max(startX, endX));
            top = Math.Max(top, Math.Max(startY, endY));
            previous = chunk;
        }

        if (line.Length > 0)
        {
            yield return (line.ToString().Trim(), right, top);
        }
    }

    private static (double X, double Y) ToPaperCoordinates(Vector point, Rectangle crop, int rotation)
    {
        double x = point[Vector.I1];
        double y = point[Vector.I2];
        (double paperX, double paperY) = rotation switch
        {
            90 => (y - crop.Bottom, crop.Right - x),
            180 => (crop.Right - x, crop.Top - y),
            270 => (crop.Top - y, x - crop.Left),
            _ => (x - crop.Left, y - crop.Bottom),
        };

        return (paperX * MillimetersPerPoint, paperY * MillimetersPerPoint);
    }
}
