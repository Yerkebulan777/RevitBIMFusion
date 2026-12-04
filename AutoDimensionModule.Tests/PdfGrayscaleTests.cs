using System.Globalization;
using System.IO.Compression;
using System.Text;
using DrawingExportModule.Services;
using iTextSharp.text;
using iTextSharp.text.pdf;
using Microsoft.Extensions.Logging.Abstractions;
using Xunit;
using PdfDocument = iTextSharp.text.Document;

namespace AutoDimensionModule.Tests;

public sealed class PdfGrayscaleTests
{
    private const double PointsPerMm = 72.0 / 25.4;

    [Theory]
    [InlineData(0, 841.89, 1190.55, 0, 0)]
    [InlineData(90, 1190.55, 841.89, 10, 20)]
    [InlineData(180, 841.89, 1190.55, 15, 25)]
    [InlineData(270, 1190.55, 841.89, 5, 12)]
    public void GetTitleBlockRectMapsBottomRightGostStampAcrossRotations(int rotation, double boxWidth, double boxHeight, double originX, double originY)
    {
        Rectangle crop = new((float)originX, (float)originY, (float)(originX + boxWidth), (float)(originY + boxHeight));
        PdfPageGrayscaleConverter.PdfRect rect = PdfPageGrayscaleConverter.GetTitleBlockRect(crop, rotation);

        double expectedWidthPt = Math.Min(rotation is 90 or 270 ? boxHeight : boxWidth, 191.5 * PointsPerMm);
        double expectedHeightPt = Math.Min(rotation is 90 or 270 ? boxWidth : boxHeight, 61.5 * PointsPerMm);

        Assert.Equal(expectedWidthPt, rotation is 90 or 270 ? rect.MaxY - rect.MinY : rect.MaxX - rect.MinX, 2);
        Assert.Equal(expectedHeightPt, rotation is 90 or 270 ? rect.MaxX - rect.MinX : rect.MaxY - rect.MinY, 2);

        // Visual bottom-right corner inside the stamp (50 mm left of right edge, 20 mm up from bottom edge).
        (double sampleX, double sampleY) = VisualToPage(
            (rotation is 90 or 270 ? boxHeight : boxWidth) - 50.0 * PointsPerMm,
            20.0 * PointsPerMm,
            crop,
            rotation);
        Assert.True(rect.Contains(sampleX, sampleY));

        // Center of the sheet is always outside the title block.
        Assert.False(rect.Contains(originX + boxWidth * 0.5, originY + boxHeight * 0.5));
    }

    [Fact]
    public void VectorColorsConvertOutsideTitleBlockAndStayColorInside()
    {
        byte[] pdfBytes = BuildPagePdf(PageSize.A3.Rotate(), (writer, _) =>
        {
            PdfContentByte cb = writer.DirectContent;
            // Outside: red fill + blue stroke
            cb.SetRGBColorFill(255, 0, 0);
            cb.SetRGBColorStroke(0, 0, 255);
            cb.Rectangle(60f, 500f, 80f, 80f);
            cb.FillStroke();

            // Inside bottom-right stamp: CMYK orange fill + RGB green stroke
            cb.SetCMYKColorFillF(0f, 0.5f, 1f, 0f);
            cb.SetRGBColorStroke(0, 200, 0);
            cb.Rectangle(950f, 30f, 60f, 40f);
            cb.FillStroke();
        });

        using PdfReader reader = new(pdfBytes);
        PdfPageGrayscaleConverter.ConvertOutsideTitleBlock(reader, 1);

        List<RecordedOp> ops = ParseContentOps(reader.GetPageContent(1));
        Assert.Contains(ops, o => o.Operator == "g" && Math.Abs(o.Numbers[0] - 0.299) < 0.01);
        Assert.Contains(ops, o => o.Operator == "G" && Math.Abs(o.Numbers[0] - 0.114) < 0.01);
        Assert.Contains(ops, o => o.Operator == "k" && Math.Abs(o.Numbers[1] - 0.5) < 0.01);
        Assert.Contains(ops, o => o.Operator == "RG" && Math.Abs(o.Numbers[1] - (200.0 / 255.0)) < 0.01);
    }

    [Fact]
    public void SharedColorWithSaveRestoreDoesNotLeakBetweenOutsideAndInside()
    {
        byte[] pdfBytes = BuildPagePdf(PageSize.A3.Rotate(), (writer, _) =>
        {
            PdfContentByte cb = writer.DirectContent;
            cb.SetRGBColorFill(255, 0, 0);
            cb.SaveState();
            cb.Rectangle(80f, 400f, 40f, 40f);
            cb.Fill();
            cb.RestoreState();

            // Same logical red color used inside stamp after Q.
            cb.Rectangle(950f, 30f, 40f, 40f);
            cb.Fill();

            // And back outside again without re-setting color.
            cb.Rectangle(140f, 400f, 40f, 40f);
            cb.Fill();
        });

        using PdfReader reader = new(pdfBytes);
        PdfPageGrayscaleConverter.ConvertOutsideTitleBlock(reader, 1);

        List<RecordedOp> ops = ParseContentOps(reader.GetPageContent(1));
        int firstFill = ops.FindIndex(o => o.Operator == "f");
        int bigQIndex = ops.FindIndex(firstFill, o => o.Operator == "Q");
        int secondFill = ops.FindIndex(bigQIndex, o => o.Operator == "f");
        int thirdFill = ops.FindIndex(secondFill + 1, o => o.Operator == "f");

        Assert.Contains(ops.GetRange(0, firstFill), o => o.Operator == "g");
        Assert.Contains(ops.GetRange(bigQIndex, secondFill - bigQIndex), o => o.Operator == "rg");
        Assert.Contains(ops.GetRange(secondFill, thirdFill - secondFill), o => o.Operator == "g");
    }

    [Fact]
    public void StraddlingColoredPathSplitsWithClipsWhileBlackPathStaysSingle()
    {
        byte[] pdfBytes = BuildPagePdf(PageSize.A3.Rotate(), (writer, _) =>
        {
            PdfContentByte cb = writer.DirectContent;
            // Straddling colored rectangle (crosses stamp left border near X=648pt on A3 landscape 1190.55pt wide).
            cb.SetRGBColorFill(0, 128, 255);
            cb.Rectangle(500f, 30f, 300f, 60f);
            cb.Fill();

            // Straddling black rectangle (achromatic, should not be duplicated).
            cb.SetRGBColorStroke(0, 0, 0);
            cb.Rectangle(500f, 20f, 500f, 100f);
            cb.Stroke();
        });

        using PdfReader reader = new(pdfBytes);
        PdfPageGrayscaleConverter.ConvertOutsideTitleBlock(reader, 1);

        List<RecordedOp> ops = ParseContentOps(reader.GetPageContent(1));
        Assert.Equal(2, ops.Count(o => o.Operator == "f"));
        Assert.Single(ops, o => o.Operator == "W*");
        Assert.Single(ops, o => o.Operator == "W");
        Assert.Single(ops, o => o.Operator is "S" or "s");
    }

    [Fact]
    public void ColoredTextConvertsOutsideTitleBlockAndPreservesBookmarks()
    {
        using TempDirectory temp = new();
        string dir = temp.Create();
        string sheetPdf = Path.Combine(dir, "sheet.pdf");
        string albumPdf = Path.Combine(dir, "album.pdf");

        byte[] pdfBytes = BuildPagePdf(PageSize.A3.Rotate(), (writer, _) =>
        {
            PdfContentByte cb = writer.DirectContent;
            BaseFont font = BaseFont.CreateFont(BaseFont.HELVETICA, BaseFont.CP1252, BaseFont.NOT_EMBEDDED);
            cb.BeginText();
            cb.SetFontAndSize(font, 12);
            cb.SetRGBColorFill(200, 0, 0);
            cb.SetTextMatrix(80f, 600f);
            cb.ShowText("Table 1 - Bolts");
            cb.SetTextMatrix(950f, 40f);
            cb.ShowText("Approved");
            cb.EndText();
        });
        File.WriteAllBytes(sheetPdf, pdfBytes);

        PdfAlbumSheet[] sheets = [new("1", "Foundation", sheetPdf, [])];
        PdfMergeResult result = PdfFilesMerger.Combine(
            sheets,
            albumPdf,
            NullLogger.Instance,
            new PdfMergeOptions(PdfColorMode.GrayscaleWithColorTitleBlock));

        Assert.True(result.Success, result.FailureReason);
        using PdfReader merged = new(albumPdf);
        List<RecordedOp> ops = ParseContentOps(merged.GetPageContent(1));
        int firstText = ops.FindIndex(o => o.Operator == "Tj");
        int secondText = ops.FindIndex(firstText + 1, o => o.Operator == "Tj");

        Assert.Contains(ops.GetRange(0, firstText), o => o.Operator == "g");
        Assert.Contains(ops.GetRange(firstText, secondText - firstText), o => o.Operator == "rg");

        IList<Dictionary<string, object>> bookmarks = SimpleBookmark.GetBookmark(merged);
        IList<Dictionary<string, object>> kids = Assert.IsAssignableFrom<IList<Dictionary<string, object>>>(bookmarks[0]["Kids"]);
        Assert.Contains(kids, k => string.Equals((string)k["Title"], "Перечень таблиц", StringComparison.Ordinal));
    }

    [Fact]
    public void RasterImagesConvertOutsideTitleBlockIncludingSharedIndexedCmykAndSMask()
    {
        byte[] rgbPixels = [255, 0, 0, 0, 255, 0]; // 2x1 red, green
        byte[] cmykPixels = [0, 255, 255, 0]; // 1x1 red in CMYK
        byte[] indexedIndices = [0, 1]; // 2x1 indices into RGB palette
        byte[] palette = [255, 0, 0, 0, 0, 255];
        byte[] sMaskPixels = [255, 128];

        byte[] pdfBytes = BuildPagePdf(PageSize.A3.Rotate(), (writer, _) =>
        {
            Image rgbImg = Image.GetInstance(2, 1, 3, 8, rgbPixels);
            Image sMaskImg = Image.GetInstance(2, 1, 1, 8, sMaskPixels);
            sMaskImg.MakeMask();
            rgbImg.ImageMask = sMaskImg;
            rgbImg.SetAbsolutePosition(80f, 500f);
            rgbImg.ScaleAbsolute(40f, 20f);
            writer.DirectContent.AddImage(rgbImg);

            // Place the same RGB image inside the title block too (shared XObject resource).
            rgbImg.SetAbsolutePosition(950f, 30f);
            rgbImg.ScaleAbsolute(40f, 20f);
            writer.DirectContent.AddImage(rgbImg);

            Image cmykImg = Image.GetInstance(1, 1, 4, 8, cmykPixels);
            cmykImg.SetAbsolutePosition(150f, 500f);
            cmykImg.ScaleAbsolute(20f, 20f);
            writer.DirectContent.AddImage(cmykImg);
        });

        // Also build a clean indexed + color-key masked PDF using low-level PdfStream.
        byte[] indexedPdf = BuildPdfWithCustomXObjects(palette, indexedIndices, rgbPixels);

        using PdfReader reader = new(pdfBytes);
        PdfPageGrayscaleConverter.ConvertOutsideTitleBlock(reader, 1);

        PdfDictionary pageDict = reader.GetPageN(1);
        PdfDictionary xObjects = pageDict.GetAsDict(PdfName.RESOURCES).GetAsDict(PdfName.XOBJECT);
        List<PdfName> doNames = ParseContentOps(reader.GetPageContent(1))
            .Where(o => o.Operator == "Do")
            .Select(o => (PdfName)o.Operands[0])
            .ToList();

        Assert.Equal(3, doNames.Count);
        PRStream outsideRgb = (PRStream)xObjects.GetAsStream(doNames[0]);
        PRStream insideRgb = (PRStream)xObjects.GetAsStream(doNames[1]);
        PRStream outsideCmyk = (PRStream)xObjects.GetAsStream(doNames[2]);

        Assert.Equal(PdfName.DEVICEGRAY, outsideRgb.GetAsName(PdfName.COLORSPACE));
        Assert.NotNull(outsideRgb.Get(PdfName.SMASK));
        Assert.Equal(PdfName.DEVICERGB, insideRgb.GetAsName(PdfName.COLORSPACE));
        Assert.Equal(PdfName.DEVICEGRAY, outsideCmyk.GetAsName(PdfName.COLORSPACE));

        using PdfReader idxReader = new(indexedPdf);
        PdfPageGrayscaleConverter.ConvertOutsideTitleBlock(idxReader, 1);
        PdfDictionary idxXObjects = idxReader.GetPageN(1).GetAsDict(PdfName.RESOURCES).GetAsDict(PdfName.XOBJECT);
        List<PdfName> idxDos = ParseContentOps(idxReader.GetPageContent(1))
            .Where(o => o.Operator == "Do")
            .Select(o => (PdfName)o.Operands[0])
            .ToList();

        PRStream grayIndexed = (PRStream)idxXObjects.GetAsStream(idxDos[0]);
        PdfArray csArr = grayIndexed.GetAsArray(PdfName.COLORSPACE);
        Assert.Equal(PdfName.INDEXED, csArr.GetAsName(0));
        Assert.Equal(PdfName.DEVICEGRAY, csArr.GetAsName(1));
        byte[] grayPalette = ((PdfString)csArr.GetDirectObject(3)).GetOriginalBytes();
        Assert.Equal(2, grayPalette.Length);
        Assert.Equal(76, grayPalette[0]); // 0.299 * 255 ≈ 76
        Assert.Equal(29, grayPalette[1]); // 0.114 * 255 ≈ 29

        PRStream grayColorKeyed = (PRStream)idxXObjects.GetAsStream(idxDos[1]);
        Assert.Equal(PdfName.DEVICEGRAY, grayColorKeyed.GetAsName(PdfName.COLORSPACE));
        Assert.NotNull(grayColorKeyed.Get(PdfName.SMASK));
    }

    [Fact]
    public void DctDecodeImageConvertsOutsideTitleBlockWhenDecoderProvided()
    {
        byte[] fakeJpeg = [0xFF, 0xD8, 0xFF, 0xE0, 0x00, 0x10];
        byte[] pdfBytes = BuildDctImagePdf(fakeJpeg);

        using PdfReader reader = new(pdfBytes);
        PdfPageGrayscaleConverter.ConvertOutsideTitleBlock(reader, 1, bytes =>
        {
            Assert.Equal(fakeJpeg, bytes);
            return ([100, 200], 2, 1);
        });

        PdfDictionary xObjects = reader.GetPageN(1).GetAsDict(PdfName.RESOURCES).GetAsDict(PdfName.XOBJECT);
        List<PdfName> doNames = ParseContentOps(reader.GetPageContent(1))
            .Where(o => o.Operator == "Do")
            .Select(o => (PdfName)o.Operands[0])
            .ToList();

        Assert.Equal(2, doNames.Count);
        PRStream outsideJpeg = (PRStream)xObjects.GetAsStream(doNames[0]);
        PRStream insideJpeg = (PRStream)xObjects.GetAsStream(doNames[1]);

        Assert.Equal(PdfName.DEVICEGRAY, outsideJpeg.GetAsName(PdfName.COLORSPACE));
        Assert.Equal([100, 200], PdfReader.GetStreamBytes(outsideJpeg));
        Assert.Equal(PdfName.DEVICERGB, insideJpeg.GetAsName(PdfName.COLORSPACE));
        Assert.Equal(PdfName.DCTDECODE, insideJpeg.GetAsName(PdfName.FILTER));
    }

    [Fact]
    public void FormXObjectsConvertOutsideAndSplitWhenStraddling()
    {
        byte[] pdfBytes = BuildPagePdf(PageSize.A3.Rotate(), (writer, _) =>
        {
            PdfContentByte cb = writer.DirectContent;
            PdfTemplate form = cb.CreateTemplate(300f, 100f);
            form.SetRGBColorFill(255, 0, 0);
            form.Rectangle(10f, 10f, 40f, 40f);
            form.Fill();
            form.SetRGBColorFill(0, 0, 255);
            form.Rectangle(220f, 10f, 40f, 40f);
            form.Fill();

            // Place straddling across title block left boundary (~648pt): X=550..850
            cb.AddTemplate(form, 1f, 0f, 0f, 1f, 550f, 20f);
        });

        using PdfReader reader = new(pdfBytes);
        PdfPageGrayscaleConverter.ConvertOutsideTitleBlock(reader, 1);

        PdfDictionary xObjects = reader.GetPageN(1).GetAsDict(PdfName.RESOURCES).GetAsDict(PdfName.XOBJECT);
        PdfName formName = ParseContentOps(reader.GetPageContent(1))
            .Where(o => o.Operator == "Do")
            .Select(o => (PdfName)o.Operands[0])
            .Single();

        PRStream rewrittenForm = (PRStream)xObjects.GetAsStream(formName);
        List<RecordedOp> formOps = ParseContentOps(PdfReader.GetStreamBytes(rewrittenForm));

        // Left rect (560..600) is outside -> g; Right rect (770..810) is inside -> rg
        Assert.Contains(formOps, o => o.Operator == "g" && Math.Abs(o.Numbers[0] - 0.299) < 0.01);
        Assert.Contains(formOps, o => o.Operator == "rg" && Math.Abs(o.Numbers[2] - 1.0) < 0.01);
    }

    [Fact]
    public void InlineImagesConvertOutsideTitleBlockAndStayColorInside()
    {
        string rawContent = string.Join('\n',
            "q 40 0 0 20 80 500 cm",
            "BI /W 1 /H 1 /CS /RGB /BPC 8 ID",
            "",
            "EI Q",
            "q 40 0 0 20 950 30 cm",
            "BI /W 1 /H 1 /CS /RGB /BPC 8 ID",
            "",
            "EI Q");
        byte[] contentBytes = BuildInlineImageContent(rawContent);
        byte[] pdfBytes = BuildRawContentPagePdf(new Rectangle(1190.55f, 841.89f), contentBytes);

        using PdfReader reader = new(pdfBytes);
        PdfPageGrayscaleConverter.ConvertOutsideTitleBlock(reader, 1);

        string rewritten = Encoding.Latin1.GetString(reader.GetPageContent(1));
        Assert.Contains("/CS /G", rewritten, StringComparison.Ordinal);
        Assert.Contains("/ColorSpace /DeviceRGB", rewritten, StringComparison.Ordinal);
    }

    [Fact]
    public void Rotated90PageMapsRawCoordinatesIntoVisualBottomRightTitleBlock()
    {
        byte[] pdfBytes = BuildRawContentPagePdf(
            PageSize.A3.Rotate(),
            Encoding.ASCII.GetBytes("1 0 0 rg 100 100 40 40 re f\n0 0 1 rg 750 1000 40 40 re f\n"));

        using PdfReader reader = new(pdfBytes);
        PdfPageGrayscaleConverter.ConvertOutsideTitleBlock(reader, 1);

        List<RecordedOp> ops = ParseContentOps(reader.GetPageContent(1));
        int firstFill = ops.FindIndex(o => o.Operator == "f");
        int secondFill = ops.FindIndex(firstFill + 1, o => o.Operator == "f");

        Assert.Contains(ops.GetRange(0, firstFill), o => o.Operator == "g" && Math.Abs(o.Numbers[0] - 0.299) < 0.01);
        Assert.Contains(ops.GetRange(firstFill, secondFill - firstFill), o => o.Operator == "rg" && Math.Abs(o.Numbers[2] - 1.0) < 0.01);
    }

    [Fact]
    public void RussianCultureUsesInvariantDecimalPointsInPdfOperators()
    {
        CultureInfo previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ru-RU");
            byte[] pdfBytes = BuildPagePdf(PageSize.A3.Rotate(), (writer, _) =>
            {
                PdfContentByte cb = writer.DirectContent;
                cb.SetRGBColorFill(123, 45, 67);
                cb.Rectangle(500f, 30f, 300f, 60f);
                cb.Fill();
            });

            using PdfReader reader = new(pdfBytes);
            PdfPageGrayscaleConverter.ConvertOutsideTitleBlock(reader, 1);
            string text = Encoding.ASCII.GetString(reader.GetPageContent(1));
            Assert.DoesNotContain(",", text, StringComparison.Ordinal);
            Assert.NotEmpty(ParseContentOps(reader.GetPageContent(1)));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    [Fact]
    public void CombinePersistsGrayscaleStreamsOnDiskAndRespectsFullColorMode()
    {
        using TempDirectory temp = new();
        string dir = temp.Create();
        string source = Path.Combine(dir, "source.pdf");
        string grayAlbum = Path.Combine(dir, "str.pdf");
        string colorAlbum = Path.Combine(dir, "arc.pdf");

        byte[] rgbPixels = [255, 0, 0, 0, 255, 0];
        byte[] sourceBytes = BuildPagePdf(PageSize.A3.Rotate(), (writer, _) =>
        {
            PdfContentByte cb = writer.DirectContent;
            cb.SetRGBColorFill(255, 0, 0);
            cb.Rectangle(80f, 500f, 50f, 50f);
            cb.Fill();

            Image img = Image.GetInstance(2, 1, 3, 8, rgbPixels);
            img.SetAbsolutePosition(160f, 500f);
            img.ScaleAbsolute(40f, 20f);
            cb.AddImage(img);

            cb.SetRGBColorFill(0, 0, 255);
            cb.Rectangle(950f, 30f, 50f, 40f);
            cb.Fill();
        });
        File.WriteAllBytes(source, sourceBytes);

        PdfAlbumSheet[] sheets = [new("1", "План", source, [])];

        PdfMergeResult grayResult = PdfFilesMerger.Combine(
            sheets,
            grayAlbum,
            NullLogger.Instance,
            new PdfMergeOptions(PdfColorMode.GrayscaleWithColorTitleBlock));
        Assert.True(grayResult.Success, grayResult.FailureReason);

        using (PdfReader grayReader = new(grayAlbum))
        {
            List<RecordedOp> ops = ParseContentOps(grayReader.GetPageContent(1));
            Assert.Contains(ops, o => o.Operator == "g");
            Assert.Contains(ops, o => o.Operator == "rg" && Math.Abs(o.Numbers[2] - 1.0) < 0.01);

            PdfName imgName = (PdfName)ops.Single(o => o.Operator == "Do").Operands[0];
            PRStream imgStream = (PRStream)grayReader.GetPageN(1).GetAsDict(PdfName.RESOURCES).GetAsDict(PdfName.XOBJECT).GetAsStream(imgName);
            Assert.Equal(PdfName.DEVICEGRAY, imgStream.GetAsName(PdfName.COLORSPACE));
            Assert.Equal([76, 150], PdfReader.GetStreamBytes(imgStream));
        }

        PdfMergeResult colorResult = PdfFilesMerger.Combine(
            sheets,
            colorAlbum,
            NullLogger.Instance,
            new PdfMergeOptions(PdfColorMode.FullColor));
        Assert.True(colorResult.Success, colorResult.FailureReason);

        using (PdfReader colorReader = new(colorAlbum))
        {
            List<RecordedOp> ops = ParseContentOps(colorReader.GetPageContent(1));
            Assert.DoesNotContain(ops, o => o.Operator == "g");
            PdfName imgName = (PdfName)ops.Single(o => o.Operator == "Do").Operands[0];
            PRStream imgStream = (PRStream)colorReader.GetPageN(1).GetAsDict(PdfName.RESOURCES).GetAsDict(PdfName.XOBJECT).GetAsStream(imgName);
            Assert.Equal(PdfName.DEVICERGB, imgStream.GetAsName(PdfName.COLORSPACE));
        }
    }

    [Fact]
    public void CompressedInlineImagesDecodeOutsideAndStayIntactInsideTitleBlock()
    {
        byte[] flateRgb = ZlibCompress([255, 0, 0, 0, 255, 0]);
        using MemoryStream rawStream = new();
        WriteAscii(rawStream, "q 40 0 0 20 80 500 cm\nBI /W 2 /H 1 /CS /RGB /BPC 8 /F /Fl ID ");
        rawStream.Write(flateRgb, 0, flateRgb.Length);
        WriteAscii(rawStream, "\nEI Q\nq 40 0 0 20 950 30 cm\nBI /W 2 /H 1 /CS /RGB /BPC 8 /F /Fl ID ");
        rawStream.Write(flateRgb, 0, flateRgb.Length);
        WriteAscii(rawStream, "\nEI Q\n");

        byte[] pdfBytes = BuildRawContentPagePdf(new Rectangle(1190.55f, 841.89f), rawStream.ToArray());
        using PdfReader reader = new(pdfBytes);
        PdfPageGrayscaleConverter.ConvertOutsideTitleBlock(reader, 1);

        List<iTextSharp.text.pdf.parser.InlineImageInfo> parsed = ParseInlineImages(reader.GetPageContent(1));
        Assert.Equal(2, parsed.Count);

        // Outside: decoded & converted to DeviceGray without /Filter.
        Assert.Null(parsed[0].ImageDictionary.Get(PdfName.FILTER));
        Assert.Equal(PdfName.DEVICEGRAY, parsed[0].ImageDictionary.GetAsName(PdfName.COLORSPACE));
        Assert.Equal([76, 150], parsed[0].Samples);

        // Inside: compressed filter and samples preserved untouched.
        Assert.Equal(PdfName.FLATEDECODE, parsed[1].ImageDictionary.GetAsName(PdfName.FILTER));
        Assert.Equal(PdfName.DEVICERGB, parsed[1].ImageDictionary.GetAsName(PdfName.COLORSPACE));
        Assert.Equal(flateRgb, parsed[1].Samples);
    }

    [Fact]
    public void FormXObjectWithoutResourcesInheritsParentResourcesAndFonts()
    {
        byte[] blank = BuildPagePdf(new Rectangle(1190.55f, 841.89f), (writer, _) => writer.PageEmpty = false);
        using PdfReader reader = new(blank);

        PRStream imgStream = new(reader, [255, 0, 0]);
        imgStream.Put(PdfName.TYPE, PdfName.XOBJECT);
        imgStream.Put(PdfName.SUBTYPE, PdfName.IMAGE);
        imgStream.Put(PdfName.WIDTH, new PdfNumber(1));
        imgStream.Put(PdfName.HEIGHT, new PdfNumber(1));
        imgStream.Put(PdfName.BITSPERCOMPONENT, new PdfNumber(8));
        imgStream.Put(PdfName.COLORSPACE, PdfName.DEVICERGB);
        PRIndirectReference imgRef = reader.AddPdfObject(imgStream);

        PRStream formStream = new(reader, Encoding.ASCII.GetBytes("q 40 0 0 20 80 500 cm /Im1 Do Q\nBT /F1 12 Tf 80 540 Td (Hello) Tj ET\n"));
        formStream.Put(PdfName.TYPE, PdfName.XOBJECT);
        formStream.Put(PdfName.SUBTYPE, PdfName.FORM);
        formStream.Put(PdfName.BBOX, new PdfArray { new PdfNumber(0), new PdfNumber(0), new PdfNumber(300), new PdfNumber(600) });
        PRIndirectReference formRef = reader.AddPdfObject(formStream);

        PdfDictionary fonts = new();
        fonts.Put(new PdfName("F1"), new PdfDictionary());
        PdfDictionary xObjects = new();
        xObjects.Put(new PdfName("Im1"), imgRef);
        xObjects.Put(new PdfName("Fm1"), formRef);
        PdfDictionary pageResources = new();
        pageResources.Put(PdfName.FONT, fonts);
        pageResources.Put(PdfName.XOBJECT, xObjects);

        reader.GetPageN(1).Put(PdfName.RESOURCES, pageResources);
        reader.SetPageContent(1, Encoding.ASCII.GetBytes("/Fm1 Do\n"));

        PdfPageGrayscaleConverter.ConvertOutsideTitleBlock(reader, 1);

        PdfDictionary outXObjects = reader.GetPageN(1).GetAsDict(PdfName.RESOURCES).GetAsDict(PdfName.XOBJECT);
        PdfName rewrittenFormName = (PdfName)ParseContentOps(reader.GetPageContent(1)).Single(o => o.Operator == "Do").Operands[0];
        PRStream rewrittenForm = (PRStream)outXObjects.GetAsStream(rewrittenFormName);
        PdfDictionary formResources = rewrittenForm.GetAsDict(PdfName.RESOURCES);

        Assert.NotNull(formResources.GetAsDict(PdfName.FONT)?.Get(new PdfName("F1")));
        PdfName grayImgName = (PdfName)ParseContentOps(PdfReader.GetStreamBytes(rewrittenForm)).Single(o => o.Operator == "Do").Operands[0];
        PRStream grayImg = (PRStream)formResources.GetAsDict(PdfName.XOBJECT).GetAsStream(grayImgName);
        Assert.Equal(PdfName.DEVICEGRAY, grayImg.GetAsName(PdfName.COLORSPACE));
    }

    [Fact]
    public void CachedGrayscaleFormXObjectInheritsEachCallersGrayColorWithoutHardcodingFirst()
    {
        byte[] blank = BuildPagePdf(new Rectangle(1190.55f, 841.89f), (writer, _) => writer.PageEmpty = false);
        using PdfReader reader = new(blank);

        PRStream formStream = new(reader, Encoding.ASCII.GetBytes("0 0 20 20 re f\n"));
        formStream.Put(PdfName.TYPE, PdfName.XOBJECT);
        formStream.Put(PdfName.SUBTYPE, PdfName.FORM);
        formStream.Put(PdfName.BBOX, new PdfArray { new PdfNumber(0), new PdfNumber(0), new PdfNumber(20), new PdfNumber(20) });
        PRIndirectReference formRef = reader.AddPdfObject(formStream);

        PdfDictionary xObjects = new();
        xObjects.Put(new PdfName("FmSym"), formRef);
        PdfDictionary resources = new();
        resources.Put(PdfName.XOBJECT, xObjects);
        reader.GetPageN(1).Put(PdfName.RESOURCES, resources);
        reader.SetPageContent(1, Encoding.ASCII.GetBytes(
            "1 1 1 rg q 1 0 0 1 80 500 cm /FmSym Do Q\n" +
            "0 1 0 rg q 1 0 0 1 140 500 cm /FmSym Do Q\n"));

        PdfPageGrayscaleConverter.ConvertOutsideTitleBlock(reader, 1);

        List<RecordedOp> pageOps = ParseContentOps(reader.GetPageContent(1));
        List<PdfName> doNames = [.. pageOps.Where(o => o.Operator == "Do").Select(o => (PdfName)o.Operands[0])];
        Assert.Equal(2, doNames.Count);
        Assert.Equal(doNames[0], doNames[1]);

        int firstDo = pageOps.FindIndex(o => o.Operator == "Do");
        int secondDo = pageOps.FindIndex(firstDo + 1, o => o.Operator == "Do");
        Assert.Contains(pageOps.GetRange(0, firstDo), o => o.Operator == "g" && Math.Abs(o.Numbers[0] - 1.0) < 0.01);
        Assert.Contains(pageOps.GetRange(firstDo, secondDo - firstDo), o => o.Operator == "g" && Math.Abs(o.Numbers[0] - 0.587) < 0.005);

        PRStream cachedForm = (PRStream)reader.GetPageN(1).GetAsDict(PdfName.RESOURCES).GetAsDict(PdfName.XOBJECT).GetAsStream(doNames[0]);
        List<RecordedOp> formOps = ParseContentOps(PdfReader.GetStreamBytes(cachedForm));
        Assert.DoesNotContain(formOps, o => o.Operator is "g" or "G" or "rg" or "RG");
    }

    [Fact]
    public void CsResetsFillToBlackAndRgFollowedByScTracksDeviceRgb()
    {
        byte[] pdfBytes = BuildRawContentPagePdf(
            new Rectangle(1190.55f, 841.89f),
            Encoding.ASCII.GetBytes(
                "1 0 0 rg 950 30 10 10 re f\n" +
                "/DeviceGray cs 80 500 20 20 re f\n" +
                "1 0 0 rg 0 1 0 sc 120 500 20 20 re f\n"));

        using PdfReader reader = new(pdfBytes);
        PdfPageGrayscaleConverter.ConvertOutsideTitleBlock(reader, 1);

        List<RecordedOp> ops = ParseContentOps(reader.GetPageContent(1));
        int stampFill = ops.FindIndex(o => o.Operator == "f");
        int firstOutsideFill = ops.FindIndex(stampFill + 1, o => o.Operator == "f");
        int secondOutsideFill = ops.FindIndex(firstOutsideFill + 1, o => o.Operator == "f");

        Assert.Contains(ops.GetRange(stampFill, firstOutsideFill - stampFill), o => o.Operator == "g" && Math.Abs(o.Numbers[0] - 0.0) < 0.001);
        Assert.Contains(ops.GetRange(firstOutsideFill, secondOutsideFill - firstOutsideFill), o => o.Operator == "g" && Math.Abs(o.Numbers[0] - 0.587) < 0.005);
    }

    [Fact]
    public void ExplicitMaskStreamAndSMaskMatteConvertCorrectly()
    {
        byte[] blank = BuildPagePdf(new Rectangle(1190.55f, 841.89f), (writer, _) => writer.PageEmpty = false);
        using PdfReader reader = new(blank);

        PRStream explicitMask = new(reader, [0x80]);
        explicitMask.Put(PdfName.TYPE, PdfName.XOBJECT);
        explicitMask.Put(PdfName.SUBTYPE, PdfName.IMAGE);
        explicitMask.Put(PdfName.WIDTH, new PdfNumber(1));
        explicitMask.Put(PdfName.HEIGHT, new PdfNumber(1));
        explicitMask.Put(PdfName.BITSPERCOMPONENT, new PdfNumber(1));
        explicitMask.Put(PdfName.IMAGEMASK, PdfBoolean.PDFTRUE);
        PRIndirectReference explicitMaskRef = reader.AddPdfObject(explicitMask);

        PRStream imgWithMask = new(reader, [255, 0, 0]);
        imgWithMask.Put(PdfName.TYPE, PdfName.XOBJECT);
        imgWithMask.Put(PdfName.SUBTYPE, PdfName.IMAGE);
        imgWithMask.Put(PdfName.WIDTH, new PdfNumber(1));
        imgWithMask.Put(PdfName.HEIGHT, new PdfNumber(1));
        imgWithMask.Put(PdfName.BITSPERCOMPONENT, new PdfNumber(8));
        imgWithMask.Put(PdfName.COLORSPACE, PdfName.DEVICERGB);
        imgWithMask.Put(PdfName.MASK, explicitMaskRef);
        PRIndirectReference imgWithMaskRef = reader.AddPdfObject(imgWithMask);

        PRStream sMaskWithMatte = new(reader, [255]);
        sMaskWithMatte.Put(PdfName.TYPE, PdfName.XOBJECT);
        sMaskWithMatte.Put(PdfName.SUBTYPE, PdfName.IMAGE);
        sMaskWithMatte.Put(PdfName.WIDTH, new PdfNumber(1));
        sMaskWithMatte.Put(PdfName.HEIGHT, new PdfNumber(1));
        sMaskWithMatte.Put(PdfName.BITSPERCOMPONENT, new PdfNumber(8));
        sMaskWithMatte.Put(PdfName.COLORSPACE, PdfName.DEVICEGRAY);
        sMaskWithMatte.Put(new PdfName("Matte"), new PdfArray { new PdfNumber(1), new PdfNumber(0), new PdfNumber(0) });
        PRIndirectReference sMaskRef = reader.AddPdfObject(sMaskWithMatte);

        PRStream imgWithMatte = new(reader, [255, 0, 0]);
        imgWithMatte.Put(PdfName.TYPE, PdfName.XOBJECT);
        imgWithMatte.Put(PdfName.SUBTYPE, PdfName.IMAGE);
        imgWithMatte.Put(PdfName.WIDTH, new PdfNumber(1));
        imgWithMatte.Put(PdfName.HEIGHT, new PdfNumber(1));
        imgWithMatte.Put(PdfName.BITSPERCOMPONENT, new PdfNumber(8));
        imgWithMatte.Put(PdfName.COLORSPACE, PdfName.DEVICERGB);
        imgWithMatte.Put(PdfName.SMASK, sMaskRef);
        PRIndirectReference imgWithMatteRef = reader.AddPdfObject(imgWithMatte);

        PdfDictionary xObjects = new();
        xObjects.Put(new PdfName("ImExplicit"), imgWithMaskRef);
        xObjects.Put(new PdfName("ImMatte"), imgWithMatteRef);
        PdfDictionary resources = new();
        resources.Put(PdfName.XOBJECT, xObjects);
        reader.GetPageN(1).Put(PdfName.RESOURCES, resources);
        reader.SetPageContent(1, Encoding.ASCII.GetBytes("q 20 0 0 20 80 500 cm /ImExplicit Do Q\nq 20 0 0 20 120 500 cm /ImMatte Do Q\n"));

        PdfPageGrayscaleConverter.ConvertOutsideTitleBlock(reader, 1);

        PdfDictionary outXObjects = reader.GetPageN(1).GetAsDict(PdfName.RESOURCES).GetAsDict(PdfName.XOBJECT);
        List<PdfName> doNames = [.. ParseContentOps(reader.GetPageContent(1)).Where(o => o.Operator == "Do").Select(o => (PdfName)o.Operands[0])];

        PRStream grayWithMask = (PRStream)outXObjects.GetAsStream(doNames[0]);
        Assert.NotNull(grayWithMask.GetAsStream(PdfName.MASK));

        PRStream grayWithMatte = (PRStream)outXObjects.GetAsStream(doNames[1]);
        PRStream convertedSMask = (PRStream)grayWithMatte.GetAsStream(PdfName.SMASK);
        PdfArray matte = convertedSMask.GetAsArray(new PdfName("Matte"));
        Assert.Equal(1, matte.Size);
        Assert.Equal(0.299, matte.GetAsNumber(0).DoubleValue, 2);
    }

    [Fact]
    public void LargeA0StraddlingImageClipsInUserSpaceWithoutExtraCmRounding()
    {
        byte[] blank = BuildPagePdf(new Rectangle(3370f, 2384f), (writer, _) => writer.PageEmpty = false);
        using PdfReader reader = new(blank);

        PRStream imgStream = new(reader, [255, 0, 0]);
        imgStream.Put(PdfName.TYPE, PdfName.XOBJECT);
        imgStream.Put(PdfName.SUBTYPE, PdfName.IMAGE);
        imgStream.Put(PdfName.WIDTH, new PdfNumber(1));
        imgStream.Put(PdfName.HEIGHT, new PdfNumber(1));
        imgStream.Put(PdfName.BITSPERCOMPONENT, new PdfNumber(8));
        imgStream.Put(PdfName.COLORSPACE, PdfName.DEVICERGB);
        PRIndirectReference imgRef = reader.AddPdfObject(imgStream);

        PdfDictionary xObjects = new();
        xObjects.Put(new PdfName("ImA0"), imgRef);
        PdfDictionary resources = new();
        resources.Put(PdfName.XOBJECT, xObjects);
        reader.GetPageN(1).Put(PdfName.RESOURCES, resources);
        reader.SetPageContent(1, Encoding.ASCII.GetBytes("q 3370 0 0 2384 0 0 cm /ImA0 Do Q\n"));

        PdfPageGrayscaleConverter.ConvertOutsideTitleBlock(reader, 1);

        List<RecordedOp> ops = ParseContentOps(reader.GetPageContent(1));
        Assert.Single(ops, o => o.Operator == "cm");
        Assert.Single(ops, o => o.Operator == "W*");
        Assert.Single(ops, o => o.Operator == "W");
        Assert.Equal(2, ops.Count(o => o.Operator == "Do"));
    }

    [Fact]
    public void ShadingOperatorConvertsOutsideTitleBlockAndStaysColorInside()
    {
        byte[] blank = BuildPagePdf(new Rectangle(1190.55f, 841.89f), (writer, _) => writer.PageEmpty = false);
        using PdfReader reader = new(blank);

        PdfDictionary func = new();
        func.Put(PdfName.FUNCTIONTYPE, new PdfNumber(2));
        func.Put(PdfName.DOMAIN, new PdfArray { new PdfNumber(0), new PdfNumber(1) });
        func.Put(PdfName.C0, new PdfArray { new PdfNumber(1), new PdfNumber(0), new PdfNumber(0) });
        func.Put(PdfName.C1, new PdfArray { new PdfNumber(0), new PdfNumber(0), new PdfNumber(1) });
        func.Put(PdfName.N, new PdfNumber(1));

        PdfDictionary outsideShading = new();
        outsideShading.Put(PdfName.SHADINGTYPE, new PdfNumber(2));
        outsideShading.Put(PdfName.COLORSPACE, PdfName.DEVICERGB);
        outsideShading.Put(PdfName.COORDS, new PdfArray { new PdfNumber(50), new PdfNumber(500), new PdfNumber(150), new PdfNumber(500) });
        outsideShading.Put(PdfName.BBOX, new PdfArray { new PdfNumber(50), new PdfNumber(500), new PdfNumber(150), new PdfNumber(600) });
        outsideShading.Put(PdfName.FUNCTION, func);

        PdfDictionary insideShading = new();
        insideShading.PutAll(outsideShading);
        insideShading.Put(PdfName.BBOX, new PdfArray { new PdfNumber(950), new PdfNumber(20), new PdfNumber(1050), new PdfNumber(80) });

        PdfDictionary shadings = new();
        shadings.Put(new PdfName("ShOut"), outsideShading);
        shadings.Put(new PdfName("ShIn"), insideShading);
        PdfDictionary resources = new();
        resources.Put(PdfName.SHADING, shadings);
        reader.GetPageN(1).Put(PdfName.RESOURCES, resources);
        reader.SetPageContent(1, Encoding.ASCII.GetBytes("/ShOut sh\n/ShIn sh\n"));

        PdfPageGrayscaleConverter.ConvertOutsideTitleBlock(reader, 1);

        List<PdfName> shNames = [.. ParseContentOps(reader.GetPageContent(1)).Where(o => o.Operator == "sh").Select(o => (PdfName)o.Operands[0])];
        Assert.Equal(2, shNames.Count);

        PdfDictionary outShadings = reader.GetPageN(1).GetAsDict(PdfName.RESOURCES).GetAsDict(PdfName.SHADING);
        PdfDictionary convertedOut = outShadings.GetAsDict(shNames[0]);
        Assert.Equal(PdfName.DEVICEGRAY, convertedOut.GetAsName(PdfName.COLORSPACE));
        PdfDictionary convertedFunc = convertedOut.GetAsDict(PdfName.FUNCTION);
        Assert.Equal(0.299, convertedFunc.GetAsArray(PdfName.C0).GetAsNumber(0).DoubleValue, 2);
        Assert.Equal(0.114, convertedFunc.GetAsArray(PdfName.C1).GetAsNumber(0).DoubleValue, 2);

        PdfDictionary untouchedIn = outShadings.GetAsDict(shNames[1]);
        Assert.Equal(PdfName.DEVICERGB, untouchedIn.GetAsName(PdfName.COLORSPACE));
    }

    [Fact]
    public void IndexedVectorColorAndTextLeadingSaveRestoreWorkTogether()
    {
        byte[] blank = BuildPagePdf(new Rectangle(1190.55f, 841.89f), (writer, _) => writer.PageEmpty = false);
        using PdfReader reader = new(blank);

        PdfDictionary colorSpaces = new();
        colorSpaces.Put(new PdfName("IdxCs"), new PdfArray
        {
            PdfName.INDEXED,
            PdfName.DEVICERGB,
            new PdfNumber(1),
            new PdfString([255, 0, 0, 0, 255, 0]),
        });
        PdfDictionary resources = new();
        resources.Put(PdfName.COLORSPACE, colorSpaces);
        reader.GetPageN(1).Put(PdfName.RESOURCES, resources);

        // Outer TL = 10; inside q..Q sets TL = 700, then Q restores TL = 10 so T* moves to (950, 50) inside stamp!
        reader.SetPageContent(1, Encoding.ASCII.GetBytes(
            "/IdxCs cs 1 sc 80 500 40 40 re f\n" +
            "BT 10 TL q 700 TL Q 1 0 0 rg 1 0 0 1 950 60 Tm T* (Sign) Tj ET\n"));

        PdfPageGrayscaleConverter.ConvertOutsideTitleBlock(reader, 1);

        List<RecordedOp> ops = ParseContentOps(reader.GetPageContent(1));
        int fillIdx = ops.FindIndex(o => o.Operator == "f");
        int textIdx = ops.FindIndex(o => o.Operator == "Tj");
        Assert.Contains(ops.GetRange(0, fillIdx), o => o.Operator == "g" && Math.Abs(o.Numbers[0] - 0.587) < 0.005);
        Assert.Contains(ops.GetRange(fillIdx, textIdx - fillIdx), o => o.Operator == "rg" && Math.Abs(o.Numbers[0] - 1.0) < 0.01);
    }

    private static (double X, double Y) VisualToPage(double visX, double visY, Rectangle crop, int rotation) => rotation switch
    {
        90 => (crop.Right - visY, crop.Bottom + visX),
        180 => (crop.Right - visX, crop.Top - visY),
        270 => (crop.Left + visY, crop.Top - visX),
        _ => (crop.Left + visX, crop.Bottom + visY),
    };

    private static byte[] BuildPagePdf(Rectangle size, Action<PdfWriter, PdfDocument> draw)
    {
        using MemoryStream ms = new();
        using PdfDocument doc = new(size);
        using PdfWriter writer = PdfWriter.GetInstance(doc, ms);
        writer.CloseStream = false;
        doc.Open();
        draw(writer, doc);
        doc.Close();
        return ms.ToArray();
    }

    private static byte[] BuildRawContentPagePdf(Rectangle size, byte[] rawContent)
    {
        byte[] blank = BuildPagePdf(size, (writer, _) => writer.PageEmpty = false);
        using PdfReader reader = new(blank);
        reader.SetPageContent(1, rawContent);
        using MemoryStream ms = new();
        using PdfStamper stamper = new(reader, ms);
        stamper.Close();
        return ms.ToArray();
    }

    private static byte[] BuildInlineImageContent(string templateWithEmptyDataLines)
    {
        byte[] rgb = [255, 0, 0];
        using MemoryStream ms = new();
        string[] parts = templateWithEmptyDataLines.Split(["\n\n"], StringSplitOptions.None);
        byte[] p0 = Encoding.ASCII.GetBytes(parts[0] + "\n");
        byte[] p1 = Encoding.ASCII.GetBytes("\n" + parts[1] + "\n");
        byte[] p2 = Encoding.ASCII.GetBytes("\n" + parts[2]);
        ms.Write(p0, 0, p0.Length);
        ms.Write(rgb, 0, rgb.Length);
        ms.Write(p1, 0, p1.Length);
        ms.Write(rgb, 0, rgb.Length);
        ms.Write(p2, 0, p2.Length);
        return ms.ToArray();
    }

    private static byte[] BuildPdfWithCustomXObjects(byte[] palette, byte[] indices, byte[] rgbPixels)
    {
        byte[] blank = BuildPagePdf(new Rectangle(1190.55f, 841.89f), (writer, _) => writer.PageEmpty = false);
        using PdfReader reader = new(blank);

        PRStream idxStream = new(reader, indices);
        idxStream.Put(PdfName.TYPE, PdfName.XOBJECT);
        idxStream.Put(PdfName.SUBTYPE, PdfName.IMAGE);
        idxStream.Put(PdfName.WIDTH, new PdfNumber(2));
        idxStream.Put(PdfName.HEIGHT, new PdfNumber(1));
        idxStream.Put(PdfName.BITSPERCOMPONENT, new PdfNumber(8));
        idxStream.Put(PdfName.COLORSPACE, new PdfArray { PdfName.INDEXED, PdfName.DEVICERGB, new PdfNumber(1), new PdfString(palette) });
        PRIndirectReference idxRef = reader.AddPdfObject(idxStream);

        PRStream maskedStream = new(reader, rgbPixels);
        maskedStream.Put(PdfName.TYPE, PdfName.XOBJECT);
        maskedStream.Put(PdfName.SUBTYPE, PdfName.IMAGE);
        maskedStream.Put(PdfName.WIDTH, new PdfNumber(2));
        maskedStream.Put(PdfName.HEIGHT, new PdfNumber(1));
        maskedStream.Put(PdfName.BITSPERCOMPONENT, new PdfNumber(8));
        maskedStream.Put(PdfName.COLORSPACE, PdfName.DEVICERGB);
        maskedStream.Put(PdfName.MASK, new PdfArray { new PdfNumber(250), new PdfNumber(255), new PdfNumber(0), new PdfNumber(5), new PdfNumber(0), new PdfNumber(5) });
        PRIndirectReference maskedRef = reader.AddPdfObject(maskedStream);

        PdfDictionary xObjects = new();
        xObjects.Put(new PdfName("ImIdx"), idxRef);
        xObjects.Put(new PdfName("ImMask"), maskedRef);
        PdfDictionary resources = new();
        resources.Put(PdfName.XOBJECT, xObjects);
        reader.GetPageN(1).Put(PdfName.RESOURCES, resources);
        reader.SetPageContent(1, Encoding.ASCII.GetBytes("q 40 0 0 20 80 500 cm /ImIdx Do Q\nq 40 0 0 20 140 500 cm /ImMask Do Q\n"));

        using MemoryStream ms = new();
        using PdfStamper stamper = new(reader, ms);
        stamper.Close();
        return ms.ToArray();
    }

    private static byte[] BuildDctImagePdf(byte[] fakeJpegBytes)
    {
        byte[] blank = BuildPagePdf(new Rectangle(1190.55f, 841.89f), (writer, _) => writer.PageEmpty = false);
        using PdfReader reader = new(blank);

        PRStream jpegStream = new(reader, fakeJpegBytes);
        jpegStream.SetDataRaw(fakeJpegBytes);
        jpegStream.Put(PdfName.TYPE, PdfName.XOBJECT);
        jpegStream.Put(PdfName.SUBTYPE, PdfName.IMAGE);
        jpegStream.Put(PdfName.WIDTH, new PdfNumber(2));
        jpegStream.Put(PdfName.HEIGHT, new PdfNumber(1));
        jpegStream.Put(PdfName.BITSPERCOMPONENT, new PdfNumber(8));
        jpegStream.Put(PdfName.COLORSPACE, PdfName.DEVICERGB);
        jpegStream.Put(PdfName.FILTER, PdfName.DCTDECODE);
        PRIndirectReference jpegRef = reader.AddPdfObject(jpegStream);

        PdfDictionary xObjects = new();
        xObjects.Put(new PdfName("ImJpg"), jpegRef);
        PdfDictionary resources = new();
        resources.Put(PdfName.XOBJECT, xObjects);
        reader.GetPageN(1).Put(PdfName.RESOURCES, resources);
        reader.SetPageContent(1, Encoding.ASCII.GetBytes("q 40 0 0 20 80 500 cm /ImJpg Do Q\nq 40 0 0 20 950 30 cm /ImJpg Do Q\n"));

        using MemoryStream ms = new();
        using PdfStamper stamper = new(reader, ms);
        stamper.Close();
        return ms.ToArray();
    }

    private sealed record RecordedOp(string Operator, List<PdfObject> Operands, double[] Numbers);

    private static List<RecordedOp> ParseContentOps(byte[] content)
    {
        List<RecordedOp> result = [];
        PdfContentParser parser = new(new PRTokeniser(new RandomAccessFileOrArray(content)));
        List<PdfObject> tokens = [];
        while (parser.Parse(tokens).Count > 0)
        {
            if (tokens[^1] is not PdfLiteral lit)
            {
                continue;
            }

            List<PdfObject> operands = tokens.GetRange(0, tokens.Count - 1);
            double[] numbers = [.. operands.OfType<PdfNumber>().Select(n => n.DoubleValue)];
            result.Add(new RecordedOp(lit.ToString(), operands, numbers));
        }

        return result;
    }

    private static List<iTextSharp.text.pdf.parser.InlineImageInfo> ParseInlineImages(byte[] content)
    {
        List<iTextSharp.text.pdf.parser.InlineImageInfo> images = [];
        PdfContentParser parser = new(new PRTokeniser(new RandomAccessFileOrArray(content)));
        List<PdfObject> tokens = [];
        while (parser.Parse(tokens).Count > 0)
        {
            if (tokens[^1] is PdfLiteral lit && lit.ToString() == "BI")
            {
                images.Add(iTextSharp.text.pdf.parser.InlineImageUtils.ParseInlineImage(parser, null));
            }
        }

        return images;
    }

    private static byte[] ZlibCompress(byte[] raw)
    {
        using MemoryStream ms = new();
        using (ZLibStream zlib = new(ms, CompressionLevel.Optimal, leaveOpen: true))
        {
            zlib.Write(raw, 0, raw.Length);
        }

        return ms.ToArray();
    }

    private static void WriteAscii(Stream stream, string text)
    {
        byte[] bytes = Encoding.ASCII.GetBytes(text);
        stream.Write(bytes, 0, bytes.Length);
    }
}
