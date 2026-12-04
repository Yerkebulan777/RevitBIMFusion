using System.Text;
using DrawingExportModule.Services;
using iTextSharp.text;
using iTextSharp.text.pdf;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using PdfDocument = iTextSharp.text.Document;
using PdfElement = iTextSharp.text.Element;

namespace AutoDimensionModule.Tests;

public sealed class PdfOverlayTests
{
    private readonly record struct Matrix2D(double A, double B, double C, double D, double E, double F)
    {
        public static Matrix2D Identity => new(1, 0, 0, 1, 0, 0);

        public static Matrix2D Multiply(Matrix2D m, Matrix2D ctm) => new(
            m.A * ctm.A + m.B * ctm.C,
            m.A * ctm.B + m.B * ctm.D,
            m.C * ctm.A + m.D * ctm.C,
            m.C * ctm.B + m.D * ctm.D,
            m.E * ctm.A + m.F * ctm.C + ctm.E,
            m.E * ctm.B + m.F * ctm.D + ctm.F);
    }

    [Fact]
    public void CombineWithOverlaysKeepsBaseBookmarksStripsWhiteAndHandlesMultiSheet()
    {
        using TempDirectory temp = new();
        string directory = temp.Create();
        string base1 = Path.Combine(directory, "s1-base.pdf");
        string ov1 = Path.Combine(directory, "s1-ov.pdf");
        string base2 = Path.Combine(directory, "s2-base.pdf");
        string ov2 = Path.Combine(directory, "s2-ov.pdf");
        string albumPath = Path.Combine(directory, "Album.pdf");

        WriteMultiPagePdf(base1, PageSize.A4, 2, (cb, pageNum) =>
        {
            cb.SetGrayFill(0.5f);
            cb.Rectangle(40, 200, 120, 80);
            cb.Fill();
            DrawText(cb, $"Detail {pageNum} - Anchor", 40, 725);
        });
        WriteMultiPagePdf(ov1, PageSize.A4, 2, (cb, pageNum) =>
        {
            cb.SetRGBColorFill(255, 255, 255);
            cb.Rectangle(0, 0, PageSize.A4.Width, PageSize.A4.Height);
            cb.Fill();
            cb.SetRGBColorFill(0, 80, 200);
            cb.Rectangle(400, 20, 160, 100);
            cb.Fill();
            DrawText(cb, $"Table {pageNum} - TitleBlockOnly", 400, 50);
        });
        WriteSimplePdf(base2, PageSize.A4, cb => DrawText(cb, "Detail 3 - Section", 40, 700));
        WriteSimplePdf(ov2, PageSize.A4, cb =>
        {
            cb.SetRGBColorFill(0, 128, 0);
            cb.Rectangle(400, 20, 150, 80);
            cb.Fill();
        });

        PdfAlbumSheet[] sheets =
        [
            new("1", "Foundation", base1, [], ov1),
            new("2", "Sections", base2, [], ov2),
        ];

        PdfMergeResult result = PdfFilesMerger.Combine(sheets, albumPath, NullLogger.Instance);
        Assert.True(result.Success, result.FailureReason);
        Assert.Equal(2, result.MergedSheets);

        using PdfReader reader = new(albumPath);
        Assert.Equal(3, reader.NumberOfPages);
        Assert.Contains("0.5 g", Encoding.ASCII.GetString(reader.GetPageContent(1)), StringComparison.Ordinal);

        PdfDictionary xObjects = reader.GetPageN(1).GetAsDict(PdfName.RESOURCES).GetAsDict(PdfName.XOBJECT);
        PRStream formStream = Assert.IsType<PRStream>(xObjects.GetAsStream(Assert.Single(xObjects.Keys)));
        string overlayContent = Encoding.ASCII.GetString(PdfReader.GetStreamBytes(formStream));
        Assert.DoesNotContain("595 842 re", overlayContent, StringComparison.Ordinal);
        Assert.Contains("rg", overlayContent, StringComparison.Ordinal);

        Dictionary<string, object> album = Assert.Single(SimpleBookmark.GetBookmark(reader));
        var kids = (IList<Dictionary<string, object>>)album["Kids"];
        Dictionary<string, object> sheet1 = Assert.Single(kids, k => (string)k["Title"] == "1 - Foundation");
        Dictionary<string, object> sheet2 = Assert.Single(kids, k => (string)k["Title"] == "2 - Sections");
        Assert.StartsWith("1 ", Assert.IsType<string>(sheet1["Page"]));
        Assert.StartsWith("3 ", Assert.IsType<string>(sheet2["Page"]));
        Assert.DoesNotContain(kids, k => (string)k["Title"] == "Перечень таблиц");
    }

    [Theory]
    [InlineData("1 1 1 rg\n0 0 595 842 re\nf\n")]
    [InlineData("1 g\n0 0 595 842 re\nf\n")]
    [InlineData("0 0 0 0 k\n0 0 595 842 re\nF\n")]
    [InlineData("q\n0.1 0 0 0.1 0 0 cm\n1 1 1 rg\n0 0 5950 8420 re\nf*\nQ\n")]
    [InlineData("1 1 1 rg\n0 0 m\n595 0 l\n595 842 l\n0 842 l\nh\nf\n")]
    public void StripFullPageWhiteBackgroundRemovesWhiteFullPageFill(string backgroundCommands)
    {
        string content = $"{backgroundCommands}0 0 1 rg\n10 10 50 50 re\nf\n";
        using PdfReader reader = new(WriteRawPagePdf(PageSize.A4, content));
        PdfPageOverlay.StripFullPageWhiteBackground(reader, 1);
        string rewritten = Encoding.ASCII.GetString(reader.GetPageContent(1));

        Assert.DoesNotContain("595 842 re", rewritten, StringComparison.Ordinal);
        Assert.DoesNotContain("5950 8420 re", rewritten, StringComparison.Ordinal);
        Assert.DoesNotContain("595 842 l", rewritten, StringComparison.Ordinal);
        Assert.Contains("10 10 50 50 re", rewritten, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("B", "S")]
    [InlineData("b*", "s")]
    public void StripFullPageWhiteBackgroundDowngradesFillAndStrokeToStrokeOnly(string fillStrokeOp, string expectedStrokeOp)
    {
        string content = $"1 1 1 rg\n0 0 0 RG\n0 0 595 842 re\n{fillStrokeOp}\n";
        using PdfReader reader = new(WriteRawPagePdf(PageSize.A4, content));
        PdfPageOverlay.StripFullPageWhiteBackground(reader, 1);
        string rewritten = Encoding.ASCII.GetString(reader.GetPageContent(1));

        Assert.Contains("0 0 595 842 re", rewritten, StringComparison.Ordinal);
        Assert.Contains($"\n{expectedStrokeOp}\n", rewritten, StringComparison.Ordinal);
        Assert.DoesNotContain($"\n{fillStrokeOp}\n", rewritten, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("IccRgb", "1 1 1 scn")]
    [InlineData("CalRGB", "1 1 1 scn")]
    [InlineData("AliasDeviceRGB", "1 1 1 sc")]
    public void StripFullPageWhiteBackgroundHandlesNamedColorSpaces(string kind, string colorCommand)
    {
        byte[] pdfBytes = WriteRawPagePdf(PageSize.A4, $"/CS1 cs\n{colorCommand}\n0 0 595 842 re\nf\n0 0 1 rg\n10 10 20 20 re\nf\n");
        byte[] patched = PatchColorSpace(pdfBytes, writer => kind switch
        {
            "IccRgb" => CreateIccBasedArray(writer, 3),
            "CalRGB" => new PdfArray { PdfName.CALRGB, CreateCalibratedDict() },
            _ => PdfName.DEVICERGB,
        });

        using PdfReader reader = new(patched);
        PdfPageOverlay.StripFullPageWhiteBackground(reader, 1);
        string rewritten = Encoding.ASCII.GetString(reader.GetPageContent(1));

        Assert.DoesNotContain("595 842 re", rewritten, StringComparison.Ordinal);
        Assert.Contains("10 10 20 20 re", rewritten, StringComparison.Ordinal);
    }

    [Fact]
    public void StripFullPageWhiteBackgroundPreservesClipMasksAndStrokes()
    {
        double stampW = 185.0 * 72.0 / 25.4;
        double stampH = 55.0 * 72.0 / 25.4;
        string expectedStamp = FormattableString.Invariant($"{stampW:0.##} {stampH:0.##} re");
        string content =
            "1 1 1 rg\n" +
            "0 0 595 842 re\nW\nf\n" +
            $"50 50 {expectedStamp}\nf\n" +
            "0 0 20 842 re\n400 0 195 160 re\nf\n" +
            "0 0 0 RG\n0 0 595 842 re\nS\n";

        using PdfReader reader = new(WriteRawPagePdf(PageSize.A4, content));
        PdfPageOverlay.StripFullPageWhiteBackground(reader, 1);
        string rewritten = Encoding.ASCII.GetString(reader.GetPageContent(1));

        Assert.Contains("0 0 595 842 re", rewritten, StringComparison.Ordinal);
        Assert.Contains("W", rewritten, StringComparison.Ordinal);
        Assert.Contains("n", rewritten, StringComparison.Ordinal);
        Assert.Contains("S", rewritten, StringComparison.Ordinal);
        Assert.Contains(expectedStamp, rewritten, StringComparison.Ordinal);
        Assert.Contains("400 0 195 160 re", rewritten, StringComparison.Ordinal);
    }

    [Fact]
    public void StripFullPageWhiteBackgroundPreservesInlineImageWhenModified()
    {
        string content =
            "1 1 1 rg\n0 0 595 842 re\nf\n" +
            "q\n20 0 0 20 450 30 cm\n" +
            "BI\n/W 1\n/H 1\n/CS /RGB\n/BPC 8\nID \xFF\x00\x00\nEI\nQ\n";

        using PdfReader reader = new(WriteRawPagePdf(PageSize.A4, content));
        PdfPageOverlay.StripFullPageWhiteBackground(reader, 1);
        string rewritten = Encoding.Latin1.GetString(reader.GetPageContent(1));

        Assert.DoesNotContain("595 842 re", rewritten, StringComparison.Ordinal);
        Assert.Contains("ID \xFF\x00\x00", rewritten, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(90)]
    [InlineData(180)]
    [InlineData(270)]
    public void StampOverlayCompensatesRotationWithNonZeroMediaBoxOrigin(int rotation)
    {
        using TempDirectory temp = new();
        string directory = temp.Create();
        string basePdf = Path.Combine(directory, $"base-{rotation}.pdf");
        string overlayPdf = Path.Combine(directory, $"overlay-{rotation}.pdf");
        string albumPath = Path.Combine(directory, $"album-{rotation}.pdf");

        Rectangle box = new(10, 20, 605, 862);
        WriteRawPdfToFile(basePdf, box, rotation, "0.5 g\n50 50 20 20 re\nf\n");
        WriteRawPdfToFile(overlayPdf, box, rotation, "1 0 0 rg\n100 100 30 30 re\nf\n");

        PdfMergeResult result = PdfFilesMerger.Combine([new("1", "Rotated", basePdf, [], overlayPdf)], albumPath, NullLogger.Instance);
        Assert.True(result.Success, result.FailureReason);

        using PdfReader outReader = new(albumPath);
        Assert.Equal(rotation, outReader.GetPageRotation(1));

        Matrix2D doCtm = FindOverlayDoCtm(outReader.GetPageContent(1));
        Assert.Equal(1.0, doCtm.A, 4);
        Assert.Equal(0.0, doCtm.B, 4);
        Assert.Equal(0.0, doCtm.C, 4);
        Assert.Equal(1.0, doCtm.D, 4);
        Assert.Equal(0.0, doCtm.E, 4);
        Assert.Equal(0.0, doCtm.F, 4);
    }

    [Theory]
    [InlineData(0, 12.5, -7.25, 12.5, -7.25)]
    [InlineData(90, 12.5, -7.25, 7.25, 12.5)]
    public void StampOverlayTranslatesInVisualCoordinatesWhenOffsetProvided(int rotation, double dx, double dy, double expectedRawX, double expectedRawY)
    {
        using TempDirectory temp = new();
        string directory = temp.Create();
        string basePdf = Path.Combine(directory, $"base-off-{rotation}.pdf");
        string overlayPdf = Path.Combine(directory, $"overlay-off-{rotation}.pdf");
        string albumPath = Path.Combine(directory, $"album-off-{rotation}.pdf");

        Rectangle box = new(0, 0, 595, 842);
        WriteRawPdfToFile(basePdf, box, rotation, "0.5 g\n50 50 20 20 re\nf\n");
        WriteRawPdfToFile(overlayPdf, box, rotation, "1 0 0 rg\n100 100 30 30 re\nf\n");

        PdfMergeResult result = PdfFilesMerger.Combine([new("1", "Shifted", basePdf, [], overlayPdf, dx, dy)], albumPath, NullLogger.Instance);
        Assert.True(result.Success, result.FailureReason);

        using PdfReader outReader = new(albumPath);
        Matrix2D doCtm = FindOverlayDoCtm(outReader.GetPageContent(1));
        Assert.Equal(expectedRawX, doCtm.E, 3);
        Assert.Equal(expectedRawY, doCtm.F, 3);
    }

    [Fact]
    public void CombineFailsOnInvalidOverlayAndLeavesAlbumUntouched()
    {
        using TempDirectory temp = new();
        string directory = temp.Create();
        string basePdf = Path.Combine(directory, "base.pdf");
        string twoPageOv = Path.Combine(directory, "ov-2pages.pdf");
        string rotatedOv = Path.Combine(directory, "ov-rot.pdf");
        string wrongSizeOv = Path.Combine(directory, "ov-size.pdf");
        string wrongOriginOv = Path.Combine(directory, "ov-origin.pdf");
        string albumPath = Path.Combine(directory, "album.pdf");

        WriteRawPdfToFile(basePdf, PageSize.A4, 0, "0.5 g\n10 10 20 20 re\nf\n");
        WriteMultiPagePdf(twoPageOv, PageSize.A4, 2);
        WriteRawPdfToFile(rotatedOv, PageSize.A4, 90, "1 0 0 rg\n10 10 20 20 re\nf\n");
        WriteSimplePdf(wrongSizeOv, PageSize.A3, cb => cb.Rectangle(10, 10, 20, 20));
        WriteRawPdfToFile(wrongOriginOv, new Rectangle(10, 0, 605, 842), 0, "1 0 0 rg\n10 10 20 20 re\nf\n");
        File.Copy(basePdf, albumPath);
        byte[] original = File.ReadAllBytes(albumPath);

        string[] badOverlays = [Path.Combine(directory, "missing-tb.pdf"), twoPageOv, rotatedOv, wrongSizeOv, wrongOriginOv];
        foreach (string badOverlay in badOverlays)
        {
            PdfMergeResult result = PdfFilesMerger.Combine([new("1", "Sheet", basePdf, [], badOverlay)], albumPath, NullLogger.Instance);
            Assert.False(result.Success);
            Assert.Equal(0, result.MergedSheets);
            Assert.Contains("слито 0 из 1 листов", result.FailureReason, StringComparison.Ordinal);
            Assert.Equal(original, File.ReadAllBytes(albumPath));
            Assert.Empty(Directory.EnumerateFiles(directory, "*.tmp"));
        }
    }

    [Fact]
    public void StripFullPageWhiteBackgroundIgnoresMalformedOperandsAndPreservesTrailingPath()
    {
        string content =
            "1 1 1 rg\n0 0 595 842 re\nf\n" +
            "0.1 /Bad 0 0.1 0 0 cm\n" +
            "/Bad 0 0 0 k\n0 0 595 842 re\nf\n" +
            "0 0 1 rg\n10 10 20 20 re\n";

        using PdfReader reader = new(WriteRawPagePdf(PageSize.A4, content));
        PdfPageOverlay.StripFullPageWhiteBackground(reader, 1);
        string rewritten = Encoding.ASCII.GetString(reader.GetPageContent(1));

        Assert.Contains("/Bad 0 0 0 k", rewritten, StringComparison.Ordinal);
        Assert.Contains("0 0 595 842 re", rewritten, StringComparison.Ordinal);
        Assert.Contains("10 10 20 20 re", rewritten, StringComparison.Ordinal);
    }

    private static Matrix2D FindOverlayDoCtm(byte[] content)
    {
        PRTokeniser tokeniser = new(new RandomAccessFileOrArray(content));
        PdfContentParser parser = new(tokeniser);
        Stack<Matrix2D> stack = new();
        Matrix2D ctm = Matrix2D.Identity;
        List<PdfObject> tokens = [];

        while (parser.Parse(tokens).Count > 0)
        {
            if (tokens[^1] is not PdfLiteral literal)
            {
                continue;
            }

            string op = literal.ToString();
            switch (op)
            {
                case "q":
                    stack.Push(ctm);
                    break;
                case "Q":
                    if (stack.Count > 0)
                    {
                        ctm = stack.Pop();
                    }

                    break;
                case "cm" when tokens.Count >= 7:
                    Matrix2D m = new(
                        ((PdfNumber)tokens[0]).DoubleValue,
                        ((PdfNumber)tokens[1]).DoubleValue,
                        ((PdfNumber)tokens[2]).DoubleValue,
                        ((PdfNumber)tokens[3]).DoubleValue,
                        ((PdfNumber)tokens[4]).DoubleValue,
                        ((PdfNumber)tokens[5]).DoubleValue);
                    ctm = Matrix2D.Multiply(m, ctm);
                    break;
                case "Do":
                    return ctm;
            }
        }

        throw new InvalidOperationException("No Do operator found in output page content.");
    }

    private static void WriteSimplePdf(string path, Rectangle size, Action<PdfContentByte> draw)
    {
        using FileStream stream = File.Create(path);
        using PdfDocument document = new(size);
        using PdfWriter writer = PdfWriter.GetInstance(document, stream);
        writer.CloseStream = false;
        document.Open();
        draw(writer.DirectContent);
        document.Close();
    }

    private static void WriteMultiPagePdf(string path, Rectangle size, int pages, Action<PdfContentByte, int>? drawPage = null)
    {
        using FileStream stream = File.Create(path);
        using PdfDocument document = new(size);
        using PdfWriter writer = PdfWriter.GetInstance(document, stream);
        writer.CloseStream = false;
        document.Open();
        for (int i = 0; i < pages; i++)
        {
            _ = document.NewPage();
            writer.DirectContent.Rectangle(10, 10, 20, 20);
            writer.DirectContent.Fill();
            drawPage?.Invoke(writer.DirectContent, i + 1);
        }

        document.Close();
    }

    private static PdfArray CreateIccBasedArray(PdfWriter writer, int components)
    {
        PdfStream iccStream = new(new byte[] { 0, 1, 2, 3 });
        iccStream.Put(PdfName.N, new PdfNumber(components));
        PdfIndirectReference iccRef = writer.AddToBody(iccStream).IndirectReference;
        return new PdfArray { PdfName.ICCBASED, iccRef };
    }

    private static PdfDictionary CreateCalibratedDict()
    {
        var dict = new PdfDictionary();
        dict.Put(PdfName.WHITEPOINT, new PdfArray { new PdfNumber(1), new PdfNumber(1), new PdfNumber(1) });
        return dict;
    }

    private static byte[] PatchColorSpace(byte[] pdfBytes, Func<PdfWriter, PdfObject> createColorSpace)
    {
        using PdfReader reader = new(pdfBytes);
        using MemoryStream output = new();
        using PdfStamper stamper = new(reader, output);
        stamper.Writer.CloseStream = false;

        PdfDictionary pageDict = reader.GetPageN(1);
        PdfDictionary resources = pageDict.GetAsDict(PdfName.RESOURCES) ?? new PdfDictionary();
        pageDict.Put(PdfName.RESOURCES, resources);
        PdfDictionary colorSpaces = resources.GetAsDict(PdfName.COLORSPACE) ?? new PdfDictionary();
        resources.Put(PdfName.COLORSPACE, colorSpaces);
        colorSpaces.Put(new PdfName("CS1"), createColorSpace(stamper.Writer));

        stamper.Close();
        return output.ToArray();
    }

    private static byte[] WriteRawPagePdf(Rectangle size, string contentCommands)
    {
        using MemoryStream ms = new();
        using PdfDocument document = new(size);
        using PdfWriter writer = PdfWriter.GetInstance(document, ms);
        writer.CloseStream = false;
        document.Open();
        writer.DirectContent.SetLiteral(contentCommands);
        document.Close();

        return ms.ToArray();
    }

    private static void WriteRawPdfToFile(string path, Rectangle mediaBox, int rotation, string contentCommands)
    {
        byte[] initial = WriteRawPagePdf(mediaBox, contentCommands);
        using PdfReader reader = new(initial);
        PdfDictionary pageDict = reader.GetPageN(1);
        pageDict.Put(PdfName.MEDIABOX, new PdfRectangle(mediaBox));
        pageDict.Put(PdfName.CROPBOX, new PdfRectangle(mediaBox));
        if (rotation != 0)
        {
            pageDict.Put(PdfName.ROTATE, new PdfNumber(rotation));
        }

        using FileStream stream = File.Create(path);
        using PdfStamper stamper = new(reader, stream);
        stamper.Writer.CloseStream = false;
    }

    private static void DrawText(PdfContentByte cb, string text, float x, float y)
    {
        Font font = new(Font.FontFamily.HELVETICA, 10);
        Phrase caption = new(text, font);
        ColumnText.ShowTextAligned(cb, PdfElement.ALIGN_LEFT, caption, x, y, 0);
    }
}
