using System.Text;
using iTextSharp.text;
using iTextSharp.text.pdf;
using iTextSharp.text.pdf.parser;

namespace DrawingExportModule.Services;

internal readonly record struct OverlayPagePlacement(PdfReader BaseReader, int SourcePage, PdfImportedPage BasePage, PdfImportedPage OverlayPage, double OffsetXPt = 0, double OffsetYPt = 0);

internal static class PdfPageOverlay
{
    private enum ColorSpaceKind
    {
        DeviceGray,
        DeviceRgb,
        DeviceCmyk,
        Other,
    }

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

        public (double X, double Y) TransformPoint(double x, double y) =>
            (x * A + y * C + E, x * B + y * D + F);
    }

    private record struct GraphicsState(Matrix2D Ctm, ColorSpaceKind FillColorSpace, bool FillIsWhite);

    private sealed class PathBuffer : IDisposable
    {
        private readonly MemoryStream _buffer = new(256);
        private double _minX = double.PositiveInfinity;
        private double _minY = double.PositiveInfinity;
        private double _maxX = double.NegativeInfinity;
        private double _maxY = double.NegativeInfinity;
        private int _subpathCount;

        public bool HasPath => _buffer.Length > 0;
        public string? PendingClipOperator { get; set; }

        public void Dispose() => _buffer.Dispose();

        public bool CoversPage(double cropWidth, double cropHeight) =>
            _subpathCount == 1
            && !double.IsPositiveInfinity(_minX)
            && (_maxX - _minX) >= cropWidth * FullPageCoverageRatio
            && (_maxY - _minY) >= cropHeight * FullPageCoverageRatio;

        public void Append(string op, IReadOnlyList<PdfObject> tokens, int operandCount, Matrix2D ctm)
        {
            WriteOperator(_buffer, tokens, operandCount, op);
            TrackGeometry(op, tokens, operandCount, ctm);
        }

        public void CopyBufferTo(Stream target)
        {
            if (_buffer.Length > 0)
            {
                target.Write(_buffer.GetBuffer(), 0, (int)_buffer.Length);
            }
        }

        public void Clear()
        {
            _buffer.SetLength(0);
            _minX = double.PositiveInfinity;
            _minY = double.PositiveInfinity;
            _maxX = double.NegativeInfinity;
            _maxY = double.NegativeInfinity;
            _subpathCount = 0;
            PendingClipOperator = null;
        }

        private void TrackGeometry(string op, IReadOnlyList<PdfObject> tokens, int operandCount, Matrix2D ctm)
        {
            switch (op)
            {
                case "m" when operandCount >= 2 && TryNum(tokens[0], out double mx) && TryNum(tokens[1], out double my):
                    _subpathCount++;
                    Expand(mx, my, ctm);
                    break;
                case "l" when operandCount >= 2 && TryNum(tokens[0], out double lx) && TryNum(tokens[1], out double ly):
                    Expand(lx, ly, ctm);
                    break;
                case "re" when operandCount >= 4 && TryNum(tokens[0], out double rx) && TryNum(tokens[1], out double ry) && TryNum(tokens[2], out double rw) && TryNum(tokens[3], out double rh):
                    _subpathCount++;
                    Expand(rx, ry, ctm);
                    Expand(rx + rw, ry, ctm);
                    Expand(rx + rw, ry + rh, ctm);
                    Expand(rx, ry + rh, ctm);
                    break;
            }
        }

        private void Expand(double userX, double userY, Matrix2D ctm)
        {
            (double px, double py) = ctm.TransformPoint(userX, userY);
            _minX = Math.Min(_minX, px);
            _minY = Math.Min(_minY, py);
            _maxX = Math.Max(_maxX, px);
            _maxY = Math.Max(_maxY, py);
        }
    }

    private const double FullPageCoverageRatio = 0.95;
    private const double WhiteHighThreshold = 0.999;
    private const double WhiteLowThreshold = 0.001;
    private const int MaxColorSpaceDepth = 8;
    private static readonly byte[] InlineBi = Encoding.ASCII.GetBytes("BI\n");
    private static readonly byte[] InlineId = Encoding.ASCII.GetBytes("ID ");
    private static readonly byte[] InlineEi = Encoding.ASCII.GetBytes("\nEI\n");

    internal static int NormalizeRotation(int rotation) => ((rotation % 360) + 360) % 360;

    internal static void StripFullPageWhiteBackground(PdfReader reader, int pageNumber)
    {
        byte[] content = reader.GetPageContent(pageNumber);
        if (content.Length == 0)
        {
            return;
        }

        Rectangle crop = reader.GetCropBox(pageNumber);
        if (crop.Width <= 0 || crop.Height <= 0)
        {
            return;
        }

        PdfDictionary pageDict = reader.GetPageN(pageNumber);
        PdfDictionary? colorSpaces = pageDict.GetAsDict(PdfName.RESOURCES)?.GetAsDict(PdfName.COLORSPACE);

        PRTokeniser tokeniser = new(new RandomAccessFileOrArray(content));
        PdfContentParser parser = new(tokeniser);
        using MemoryStream output = new(content.Length);

        Stack<GraphicsState> stateStack = new(16);
        GraphicsState state = new(Matrix2D.Identity, ColorSpaceKind.DeviceGray, FillIsWhite: false);
        using PathBuffer path = new();
        List<PdfObject> tokens = new(8);
        bool modified = false;

        try
        {
            while (parser.Parse(tokens).Count > 0)
            {
                PdfObject last = tokens[^1];
                if (last is not PdfLiteral)
                {
                    continue;
                }

                string op = last.ToString();
                int operandCount = tokens.Count - 1;

                switch (op)
                {
                    case "q":
                        stateStack.Push(state);
                        WriteOperator(output, tokens, operandCount, op);
                        break;
                    case "Q":
                        if (stateStack.Count > 0)
                        {
                            state = stateStack.Pop();
                        }

                        WriteOperator(output, tokens, operandCount, op);
                        break;
                    case "cm" when TryReadMatrix(tokens, operandCount, out Matrix2D matrix):
                        state.Ctm = Matrix2D.Multiply(matrix, state.Ctm);
                        WriteOperator(output, tokens, operandCount, op);
                        break;
                    case "cs" or "g" or "rg" or "k" or "sc" or "scn":
                        UpdateFillColor(op, tokens, operandCount, ref state, colorSpaces);
                        WriteOperator(output, tokens, operandCount, op);
                        break;
                    case "m" or "l" or "c" or "v" or "y" or "h" or "re":
                        path.Append(op, tokens, operandCount, state.Ctm);
                        break;
                    case "W" or "W*":
                        path.PendingClipOperator = op;
                        break;
                    case "f" or "F" or "f*" or "B" or "B*" or "b" or "b*":
                        if (path.HasPath && state.FillIsWhite && path.CoversPage(crop.Width, crop.Height))
                        {
                            modified = true;
                            if (op is "B" or "B*" or "b" or "b*")
                            {
                                string strokeOp = op is "b" or "b*" ? "s" : "S";
                                FlushPath(output, path, tokens, operandCount, strokeOp);
                            }
                            else if (path.PendingClipOperator is not null)
                            {
                                path.CopyBufferTo(output);
                                WriteOperator(output, path.PendingClipOperator);
                                WriteOperator(output, "n");
                            }
                        }
                        else
                        {
                            FlushPath(output, path, tokens, operandCount, op);
                        }

                        path.Clear();
                        break;
                    case "n" or "S" or "s":
                        FlushPath(output, path, tokens, operandCount, op);
                        path.Clear();
                        break;
                    case "BI":
                        InlineImageInfo info = InlineImageUtils.ParseInlineImage(parser, colorSpaces);
                        WriteInlineImage(output, info.ImageDictionary, info.Samples);
                        break;
                    default:
                        WriteOperator(output, tokens, operandCount, op);
                        break;
                }
            }
        }
        finally
        {
            tokeniser.Close();
        }

        if (path.HasPath)
        {
            path.CopyBufferTo(output);
            if (path.PendingClipOperator is not null)
            {
                WriteOperator(output, path.PendingClipOperator);
            }
        }

        if (modified)
        {
            reader.SetPageContent(pageNumber, output.ToArray());
        }
    }

    internal static void StampOverlay(PdfCopy copy, OverlayPagePlacement placement)
    {
        PdfCopy.PageStamp stamp = copy.CreatePageStamp(placement.BasePage);
        PdfContentByte over = stamp.GetOverContent();

        if (Math.Abs(placement.OffsetXPt) > 0.01 || Math.Abs(placement.OffsetYPt) > 0.01)
        {
            over.ConcatCTM(1f, 0f, 0f, 1f, (float)placement.OffsetXPt, (float)placement.OffsetYPt);
        }

        int rotation = NormalizeRotation(placement.BaseReader.GetPageRotation(placement.SourcePage));
        Rectangle pageSize = placement.BaseReader.GetPageSizeWithRotation(placement.SourcePage);

        // PageStamp.ApplyRotation prepends rotation to the over-content CTM, while imported pages are unrotated.
        switch (rotation)
        {
            case 90:
                over.AddTemplate(placement.OverlayPage, 0, -1, 1, 0, 0, pageSize.Top);
                break;
            case 180:
                over.AddTemplate(placement.OverlayPage, -1, 0, 0, -1, pageSize.Right, pageSize.Top);
                break;
            case 270:
                over.AddTemplate(placement.OverlayPage, 0, 1, -1, 0, pageSize.Right, 0);
                break;
            default:
                over.AddTemplate(placement.OverlayPage, 1, 0, 0, 1, 0, 0);
                break;
        }

        stamp.AlterContents();
    }

    private static void UpdateFillColor(string op, IReadOnlyList<PdfObject> tokens, int operandCount, ref GraphicsState state, PdfDictionary? colorSpaces)
    {
        switch (op)
        {
            case "cs" when operandCount >= 1 && tokens[0] is PdfName csName:
                state.FillColorSpace = ResolveColorSpace(csName, colorSpaces);
                state.FillIsWhite = false;
                break;
            case "g" when operandCount >= 1:
                state.FillColorSpace = ColorSpaceKind.DeviceGray;
                state.FillIsWhite = IsWhiteGray(tokens);
                break;
            case "rg" when operandCount >= 3:
                state.FillColorSpace = ColorSpaceKind.DeviceRgb;
                state.FillIsWhite = IsWhiteRgb(tokens);
                break;
            case "k" when operandCount >= 4:
                state.FillColorSpace = ColorSpaceKind.DeviceCmyk;
                state.FillIsWhite = IsWhiteCmyk(tokens);
                break;
            case "sc" or "scn":
                state.FillIsWhite = state.FillColorSpace switch
                {
                    ColorSpaceKind.DeviceGray when operandCount >= 1 && tokens[operandCount - 1] is PdfNumber => IsWhiteGray(tokens),
                    ColorSpaceKind.DeviceRgb when operandCount >= 3 && tokens[operandCount - 1] is PdfNumber => IsWhiteRgb(tokens),
                    ColorSpaceKind.DeviceCmyk when operandCount >= 4 && tokens[operandCount - 1] is PdfNumber => IsWhiteCmyk(tokens),
                    _ => false,
                };
                break;
        }
    }

    private static ColorSpaceKind ResolveColorSpace(PdfName csName, PdfDictionary? colorSpaces, int depth = 0)
    {
        if (depth >= MaxColorSpaceDepth)
        {
            return ColorSpaceKind.Other;
        }

        ColorSpaceKind direct = MapKnownSpace(csName);
        if (direct != ColorSpaceKind.Other)
        {
            return direct;
        }

        PdfObject? mapped = colorSpaces?.GetDirectObject(csName);
        if (mapped is PdfName alias)
        {
            return ResolveColorSpace(alias, colorSpaces, depth + 1);
        }

        if (mapped is PdfArray { Size: > 0 } arr)
        {
            PdfName? family = arr.GetAsName(0);
            ColorSpaceKind arraySpace = MapKnownSpace(family);
            if (arraySpace != ColorSpaceKind.Other)
            {
                return arraySpace;
            }

            if (PdfName.ICCBASED.Equals(family))
            {
                int? components = arr.GetAsStream(1)?.GetAsNumber(PdfName.N)?.IntValue;
                return components switch
                {
                    1 => ColorSpaceKind.DeviceGray,
                    3 => ColorSpaceKind.DeviceRgb,
                    4 => ColorSpaceKind.DeviceCmyk,
                    _ => ColorSpaceKind.Other,
                };
            }
        }

        return ColorSpaceKind.Other;
    }

    private static ColorSpaceKind MapKnownSpace(PdfName? name)
    {
        if (PdfName.DEVICEGRAY.Equals(name) || PdfName.CALGRAY.Equals(name))
        {
            return ColorSpaceKind.DeviceGray;
        }

        if (PdfName.DEVICERGB.Equals(name) || PdfName.CALRGB.Equals(name))
        {
            return ColorSpaceKind.DeviceRgb;
        }

        return PdfName.DEVICECMYK.Equals(name) ? ColorSpaceKind.DeviceCmyk : ColorSpaceKind.Other;
    }

    private static bool IsWhiteGray(IReadOnlyList<PdfObject> tokens) =>
        TryNum(tokens[0], out double gray) && gray >= WhiteHighThreshold;

    private static bool IsWhiteRgb(IReadOnlyList<PdfObject> tokens) =>
        TryNum(tokens[0], out double r) && r >= WhiteHighThreshold
        && TryNum(tokens[1], out double g) && g >= WhiteHighThreshold
        && TryNum(tokens[2], out double b) && b >= WhiteHighThreshold;

    private static bool IsWhiteCmyk(IReadOnlyList<PdfObject> tokens) =>
        TryNum(tokens[0], out double c) && c <= WhiteLowThreshold
        && TryNum(tokens[1], out double m) && m <= WhiteLowThreshold
        && TryNum(tokens[2], out double y) && y <= WhiteLowThreshold
        && TryNum(tokens[3], out double k) && k <= WhiteLowThreshold;

    private static void FlushPath(Stream output, PathBuffer path, IReadOnlyList<PdfObject> tokens, int operandCount, string op)
    {
        path.CopyBufferTo(output);
        if (path.PendingClipOperator is not null)
        {
            WriteOperator(output, path.PendingClipOperator);
        }

        WriteOperator(output, tokens, operandCount, op);
    }

    private static bool TryReadMatrix(IReadOnlyList<PdfObject> tokens, int operandCount, out Matrix2D matrix)
    {
        if (operandCount >= 6
            && TryNum(tokens[0], out double a)
            && TryNum(tokens[1], out double b)
            && TryNum(tokens[2], out double c)
            && TryNum(tokens[3], out double d)
            && TryNum(tokens[4], out double e)
            && TryNum(tokens[5], out double f))
        {
            matrix = new Matrix2D(a, b, c, d, e, f);
            return true;
        }

        matrix = default;
        return false;
    }

    private static void WriteInlineImage(Stream output, PdfDictionary dict, byte[] samples)
    {
        output.Write(InlineBi, 0, InlineBi.Length);
        foreach (PdfName key in dict.Keys)
        {
            if (dict.Get(key) is not { } value)
            {
                continue;
            }

            key.ToPdf(null, output);
            output.WriteByte((byte)' ');
            value.ToPdf(null, output);
            output.WriteByte((byte)'\n');
        }

        output.Write(InlineId, 0, InlineId.Length);
        output.Write(samples, 0, samples.Length);
        output.Write(InlineEi, 0, InlineEi.Length);
    }

    private static void WriteOperator(Stream output, string op)
    {
        WriteAscii(output, op);
        output.WriteByte((byte)'\n');
    }

    private static void WriteOperator(Stream output, IReadOnlyList<PdfObject> tokens, int operandCount, string op)
    {
        for (int i = 0; i < operandCount; i++)
        {
            tokens[i].ToPdf(null, output);
            output.WriteByte((byte)' ');
        }

        WriteAscii(output, op);
        output.WriteByte((byte)'\n');
    }

    private static void WriteAscii(Stream output, string text)
    {
        for (int i = 0; i < text.Length; i++)
        {
            char ch = text[i];
            output.WriteByte(ch <= 0x7F ? (byte)ch : (byte)'?');
        }
    }

    private static bool TryNum(PdfObject obj, out double value)
    {
        if (obj is PdfNumber num)
        {
            value = num.DoubleValue;
            return true;
        }

        value = 0;
        return false;
    }
}
