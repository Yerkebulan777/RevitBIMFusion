using System.Globalization;
using System.Text;
using iTextSharp.text;
using iTextSharp.text.pdf;
using iTextSharp.text.pdf.parser;

namespace DrawingExportModule.Services;

internal static class PdfPageGrayscaleConverter
{
    internal readonly record struct PdfRect(double MinX, double MinY, double MaxX, double MaxY)
    {
        public bool IsEmpty => MinX > MaxX || MinY > MaxY;

        public bool Contains(double x, double y) => x >= MinX && x <= MaxX && y >= MinY && y <= MaxY;

        public bool Contains(PdfRect other) =>
            !other.IsEmpty && other.MinX >= MinX && other.MaxX <= MaxX && other.MinY >= MinY && other.MaxY <= MaxY;

        public bool Intersects(PdfRect other) =>
            !other.IsEmpty && other.MaxX >= MinX && other.MinX <= MaxX && other.MaxY >= MinY && other.MinY <= MaxY;

        public PdfRect Union(PdfRect other) =>
            IsEmpty ? other
            : other.IsEmpty ? this
            : new PdfRect(Math.Min(MinX, other.MinX), Math.Min(MinY, other.MinY), Math.Max(MaxX, other.MaxX), Math.Max(MaxY, other.MaxY));

        public PdfRect Inflate(double margin) =>
            IsEmpty ? this : new PdfRect(MinX - margin, MinY - margin, MaxX + margin, MaxY + margin);
    }

    private enum RegionKind
    {
        Outside,
        Inside,
        Straddles,
    }

    private readonly record struct Matrix2D(double A, double B, double C, double D, double E, double F)
    {
        public static Matrix2D Identity => new(1, 0, 0, 1, 0, 0);

        public static Matrix2D Translate(double tx, double ty) => new(1, 0, 0, 1, tx, ty);

        public static Matrix2D Multiply(Matrix2D m, Matrix2D ctm) => new(
            m.A * ctm.A + m.B * ctm.C,
            m.A * ctm.B + m.B * ctm.D,
            m.C * ctm.A + m.D * ctm.C,
            m.C * ctm.B + m.D * ctm.D,
            m.E * ctm.A + m.F * ctm.C + ctm.E,
            m.E * ctm.B + m.F * ctm.D + ctm.F);

        public (double X, double Y) TransformPoint(double x, double y) =>
            (x * A + y * C + E, x * B + y * D + F);

        public double MaxScale()
        {
            double sx = Math.Sqrt(A * A + B * B);
            double sy = Math.Sqrt(C * C + D * D);
            return Math.Max(sx, sy);
        }

        public bool TryInvert(out Matrix2D inverse)
        {
            double det = A * D - B * C;
            if (Math.Abs(det) < 1e-12)
            {
                inverse = Identity;
                return false;
            }

            double invDet = 1.0 / det;
            inverse = new Matrix2D(
                D * invDet,
                -B * invDet,
                -C * invDet,
                A * invDet,
                (C * F - D * E) * invDet,
                (B * E - A * F) * invDet);
            return true;
        }
    }

    private sealed class ColorSlot(bool isStroke)
    {
        public bool IsStroke { get; } = isStroke;
        public PdfName? ColorSpaceResourceName { get; set; } = PdfName.DEVICEGRAY;
        public string Operator { get; set; } = isStroke ? "G" : "g";
        public PdfObject[] Operands { get; set; } = [new PdfNumber(0)];
        public bool IsDeviceGray { get; set; } = true;
        public bool IsAchromatic { get; set; } = true;
        public bool CanConvertToGray { get; set; } = true;
        public double GrayLuminance { get; set; }
        public PdfName? PatternResourceName { get; set; }
        public double[]? UncoloredPatternComponents { get; set; }
        public int Version { get; set; }

        public ColorSlot Clone() => new(IsStroke)
        {
            ColorSpaceResourceName = ColorSpaceResourceName,
            Operator = Operator,
            Operands = [.. Operands],
            IsDeviceGray = IsDeviceGray,
            IsAchromatic = IsAchromatic,
            CanConvertToGray = CanConvertToGray,
            GrayLuminance = GrayLuminance,
            PatternResourceName = PatternResourceName,
            UncoloredPatternComponents = UncoloredPatternComponents is null ? null : [.. UncoloredPatternComponents],
            Version = Version,
        };
    }

    private readonly record struct EmittedState(int? OriginalVersion, double? GrayLuminance, PdfName? PatternRef)
    {
        public static EmittedState Initial => new(0, 0.0, null);
    }

    private sealed class GraphicsState
    {
        public Matrix2D Ctm { get; set; } = Matrix2D.Identity;
        public double LineWidth { get; set; } = 1.0;
        public double TextLeading { get; set; }
        public ColorSlot LogicalStroke { get; set; } = new(isStroke: true);
        public ColorSlot LogicalFill { get; set; } = new(isStroke: false);
        public EmittedState EmittedStroke { get; set; } = EmittedState.Initial;
        public EmittedState EmittedFill { get; set; } = EmittedState.Initial;

        public GraphicsState Clone() => new()
        {
            Ctm = Ctm,
            LineWidth = LineWidth,
            TextLeading = TextLeading,
            LogicalStroke = LogicalStroke.Clone(),
            LogicalFill = LogicalFill.Clone(),
            EmittedStroke = EmittedStroke,
            EmittedFill = EmittedFill,
        };
    }

    private sealed class ConversionContext(PdfReader reader, PdfRect titleBlock, PdfRect pageBounds, JpegGrayscaleDecoder? jpegDecoder)
    {
        private int _resourceCounter;

        public PdfReader Reader { get; } = reader;
        public PdfRect TitleBlock { get; } = titleBlock;
        public PdfRect PageBounds { get; } = pageBounds;
        public JpegGrayscaleDecoder? JpegDecoder { get; } = jpegDecoder;
        public Dictionary<int, PRIndirectReference> ConvertedXObjects { get; } = [];
        public Dictionary<int, PRIndirectReference> ConvertedPatterns { get; } = [];

        public string NextResourceName(string prefix)
        {
            _resourceCounter++;
            return $"{prefix}{_resourceCounter}";
        }
    }

    private sealed class ResourceScope
    {
        private readonly PdfDictionary _ownerDict;
        private readonly ResourceScope? _parent;
        private readonly Dictionary<int, PdfName> _xObjectNames = [];
        private readonly Dictionary<int, PdfName> _patternNames = [];
        private readonly Dictionary<int, PdfName> _shadingNames = [];
        private PdfDictionary? _resources;
        private PdfDictionary? _xObjects;
        private PdfDictionary? _patterns;
        private PdfDictionary? _colorSpaces;
        private PdfDictionary? _shadings;
        private bool _hasOwnResources;
        private bool _resourcesCloned;
        private bool _xObjectsCloned;
        private bool _patternsCloned;
        private bool _colorSpacesCloned;
        private bool _shadingsCloned;

        public ResourceScope(PdfDictionary ownerDict, ResourceScope? parent = null)
        {
            _ownerDict = ownerDict;
            _parent = parent;
            _resources = ownerDict.GetAsDict(PdfName.RESOURCES);
            _hasOwnResources = _resources is not null;
        }

        private PdfDictionary? ActiveResources => _hasOwnResources ? _resources : _parent?.ActiveResources;

        public PdfDictionary? ColorSpaces => ActiveResources?.GetAsDict(PdfName.COLORSPACE);
        public PdfDictionary? XObjects => ActiveResources?.GetAsDict(PdfName.XOBJECT);
        public PdfDictionary? Patterns => ActiveResources?.GetAsDict(PdfName.PATTERN);
        public PdfDictionary? Shadings => ActiveResources?.GetAsDict(PdfName.SHADING);

        public PdfName AddXObject(ConversionContext context, PRIndirectReference reference)
        {
            if (reference.Number > 0 && _xObjectNames.TryGetValue(reference.Number, out PdfName? existing))
            {
                return existing;
            }

            PdfDictionary resources = EnsureWritableResources();
            if (!_xObjectsCloned)
            {
                _xObjects = CloneSubDictionary(resources.GetAsDict(PdfName.XOBJECT));
                resources.Put(PdfName.XOBJECT, _xObjects);
                _xObjectsCloned = true;
            }

            PdfName name = AllocateUniqueName(_xObjects!, context, "RbfG");
            _xObjects!.Put(name, reference);
            if (reference.Number > 0)
            {
                _xObjectNames[reference.Number] = name;
            }

            return name;
        }

        public PdfName AddPattern(ConversionContext context, PRIndirectReference reference)
        {
            if (reference.Number > 0 && _patternNames.TryGetValue(reference.Number, out PdfName? existing))
            {
                return existing;
            }

            PdfDictionary resources = EnsureWritableResources();
            if (!_patternsCloned)
            {
                _patterns = CloneSubDictionary(resources.GetAsDict(PdfName.PATTERN));
                resources.Put(PdfName.PATTERN, _patterns);
                _patternsCloned = true;
            }

            PdfName name = AllocateUniqueName(_patterns!, context, "RbfP");
            _patterns!.Put(name, reference);
            if (reference.Number > 0)
            {
                _patternNames[reference.Number] = name;
            }

            return name;
        }

        public PdfName AddShading(ConversionContext context, PRIndirectReference reference)
        {
            if (reference.Number > 0 && _shadingNames.TryGetValue(reference.Number, out PdfName? existing))
            {
                return existing;
            }

            PdfDictionary resources = EnsureWritableResources();
            if (!_shadingsCloned)
            {
                _shadings = CloneSubDictionary(resources.GetAsDict(PdfName.SHADING));
                resources.Put(PdfName.SHADING, _shadings);
                _shadingsCloned = true;
            }

            PdfName name = AllocateUniqueName(_shadings!, context, "RbfS");
            _shadings!.Put(name, reference);
            if (reference.Number > 0)
            {
                _shadingNames[reference.Number] = name;
            }

            return name;
        }

        public PdfName EnsurePatternGrayColorSpace(ConversionContext context)
        {
            PdfDictionary resources = EnsureWritableResources();
            if (!_colorSpacesCloned)
            {
                _colorSpaces = CloneSubDictionary(resources.GetAsDict(PdfName.COLORSPACE));
                resources.Put(PdfName.COLORSPACE, _colorSpaces);
                _colorSpacesCloned = true;
            }

            PdfName existing = new("RbfPG");
            if (!_colorSpaces!.Contains(existing))
            {
                _colorSpaces.Put(existing, new PdfArray { PdfName.PATTERN, PdfName.DEVICEGRAY });
                return existing;
            }

            PdfObject? current = _colorSpaces.GetDirectObject(existing);
            if (current is PdfArray arr && arr.Size == 2
                && PdfName.PATTERN.Equals(arr.GetAsName(0))
                && PdfName.DEVICEGRAY.Equals(arr.GetAsName(1)))
            {
                return existing;
            }

            PdfName unique = AllocateUniqueName(_colorSpaces, context, "RbfPG");
            _colorSpaces.Put(unique, new PdfArray { PdfName.PATTERN, PdfName.DEVICEGRAY });
            return unique;
        }

        private PdfDictionary EnsureWritableResources()
        {
            if (!_resourcesCloned)
            {
                _resources = CloneSubDictionary(_ownerDict.GetAsDict(PdfName.RESOURCES) ?? _parent?.ActiveResources);
                _ownerDict.Put(PdfName.RESOURCES, _resources);
                _hasOwnResources = true;
                _resourcesCloned = true;
            }

            return _resources!;
        }

        private static PdfDictionary CloneSubDictionary(PdfDictionary? source)
        {
            PdfDictionary copy = new();
            if (source is not null)
            {
                copy.PutAll(source);
            }

            return copy;
        }

        private static PdfName AllocateUniqueName(PdfDictionary dict, ConversionContext context, string prefix)
        {
            while (true)
            {
                PdfName candidate = new(context.NextResourceName(prefix));
                if (!dict.Contains(candidate))
                {
                    return candidate;
                }
            }
        }
    }

    private sealed class PathAccumulator : IDisposable
    {
        private readonly MemoryStream _buffer = new();
        private double _minX = double.PositiveInfinity;
        private double _minY = double.PositiveInfinity;
        private double _maxX = double.NegativeInfinity;
        private double _maxY = double.NegativeInfinity;
        private (double X, double Y) _currentUser;

        public bool HasPath => _buffer.Length > 0;
        public string? PendingClipOperator { get; set; }

        public void Dispose() => _buffer.Dispose();

        public PdfRect GetPageBounds(bool isStroked, GraphicsState state)
        {
            if (double.IsPositiveInfinity(_minX))
            {
                return new PdfRect(1, 1, 0, 0);
            }

            PdfRect bounds = new(_minX, _minY, _maxX, _maxY);
            if (!isStroked)
            {
                return bounds;
            }

            double margin = Math.Max(0.5, state.LineWidth * state.Ctm.MaxScale() * 0.5 + 0.5);
            return bounds.Inflate(margin);
        }

        public void Append(string op, IReadOnlyList<PdfObject> operands, Matrix2D ctm)
        {
            WriteOperator(_buffer, operands, op);
            TrackGeometry(op, operands, ctm);
        }

        public void CopyBufferTo(Stream target)
        {
            if (_buffer.Length > 0)
            {
                byte[] bytes = _buffer.GetBuffer();
                target.Write(bytes, 0, (int)_buffer.Length);
            }
        }

        public void Clear()
        {
            _buffer.SetLength(0);
            _minX = double.PositiveInfinity;
            _minY = double.PositiveInfinity;
            _maxX = double.NegativeInfinity;
            _maxY = double.NegativeInfinity;
            PendingClipOperator = null;
        }

        private void TrackGeometry(string op, IReadOnlyList<PdfObject> operands, Matrix2D ctm)
        {
            switch (op)
            {
                case "m" or "l" when operands.Count >= 2:
                    (double x, double y) = (Num(operands[0]), Num(operands[1]));
                    Expand(x, y, ctm);
                    _currentUser = (x, y);
                    break;
                case "c" when operands.Count >= 6:
                    Expand(Num(operands[0]), Num(operands[1]), ctm);
                    Expand(Num(operands[2]), Num(operands[3]), ctm);
                    (double cx3, double cy3) = (Num(operands[4]), Num(operands[5]));
                    Expand(cx3, cy3, ctm);
                    _currentUser = (cx3, cy3);
                    break;
                case "v" when operands.Count >= 4:
                    Expand(_currentUser.X, _currentUser.Y, ctm);
                    Expand(Num(operands[0]), Num(operands[1]), ctm);
                    (double vx3, double vy3) = (Num(operands[2]), Num(operands[3]));
                    Expand(vx3, vy3, ctm);
                    _currentUser = (vx3, vy3);
                    break;
                case "y" when operands.Count >= 4:
                    Expand(Num(operands[0]), Num(operands[1]), ctm);
                    (double yx3, double yy3) = (Num(operands[2]), Num(operands[3]));
                    Expand(yx3, yy3, ctm);
                    _currentUser = (yx3, yy3);
                    break;
                case "re" when operands.Count >= 4:
                    (double rx, double ry, double rw, double rh) = (Num(operands[0]), Num(operands[1]), Num(operands[2]), Num(operands[3]));
                    Expand(rx, ry, ctm);
                    Expand(rx + rw, ry, ctm);
                    Expand(rx + rw, ry + rh, ctm);
                    Expand(rx, ry + rh, ctm);
                    _currentUser = (rx, ry);
                    break;
            }
        }

        private void Expand(double userX, double userY, Matrix2D ctm)
        {
            (double px, double py) = ctm.TransformPoint(userX, userY);
            if (px < _minX)
            {
                _minX = px;
            }

            if (py < _minY)
            {
                _minY = py;
            }

            if (px > _maxX)
            {
                _maxX = px;
            }

            if (py > _maxY)
            {
                _maxY = py;
            }
        }
    }

    private sealed record StreamOptions(ResourceScope Resources, ConversionContext Context, GraphicsState InitialState, bool ForceAllGray, int RecursionDepth);

    private sealed record PaintTarget(Stream Output, ResourceScope? Resources, ConversionContext Context, GraphicsState State, bool ForceAllGray, int RecursionDepth);

    private readonly record struct ColorSyncMode(bool WantGray, bool SyncStroke, bool SyncFill);

    private const double PointsPerMm = 72.0 / 25.4;
    private const double GostStampWidthMm = 185.0;
    private const double GostStampHeightMm = 55.0;
    private const double GostFrameMarginMm = 5.0;
    private const double StampBorderToleranceMm = 1.5;
    private const double PreserveWidthMm = GostStampWidthMm + GostFrameMarginMm + StampBorderToleranceMm;
    private const double PreserveHeightMm = GostStampHeightMm + GostFrameMarginMm + StampBorderToleranceMm;
    private const int MaxFormRecursionDepth = 16;
    private const int MaxColorSpaceDepth = 8;
    private static readonly PdfName InlineGray = new("G");
    private static readonly PdfName InlineRgb = new("RGB");
    private static readonly PdfName InlineCmyk = new("CMYK");

    internal static PdfRect GetTitleBlockRect(Rectangle cropBox, int rotation, double userUnit = 1.0)
    {
        double unitScale = userUnit > 0 ? userUnit : 1.0;
        double pointsPerMm = PointsPerMm / unitScale;
        int normalizedRotation = ((rotation % 360) + 360) % 360;
        bool rotatedSideways = normalizedRotation is 90 or 270;
        double visualWidth = rotatedSideways ? cropBox.Height : cropBox.Width;
        double visualHeight = rotatedSideways ? cropBox.Width : cropBox.Height;

        double preserveWidthPt = PreserveWidthMm * pointsPerMm;
        double preserveHeightPt = PreserveHeightMm * pointsPerMm;
        double visLeft = Math.Max(0.0, visualWidth - preserveWidthPt);
        double visRight = visualWidth;
        double visBottom = 0.0;
        double visTop = Math.Min(visualHeight, preserveHeightPt);

        return normalizedRotation switch
        {
            90 => new PdfRect(cropBox.Right - visTop, cropBox.Bottom + visLeft, cropBox.Right - visBottom, cropBox.Bottom + visRight),
            180 => new PdfRect(cropBox.Right - visRight, cropBox.Top - visTop, cropBox.Right - visLeft, cropBox.Top - visBottom),
            270 => new PdfRect(cropBox.Left + visBottom, cropBox.Top - visRight, cropBox.Left + visTop, cropBox.Top - visLeft),
            _ => new PdfRect(cropBox.Left + visLeft, cropBox.Bottom + visBottom, cropBox.Left + visRight, cropBox.Bottom + visTop),
        };
    }

    internal static void ConvertOutsideTitleBlock(PdfReader reader, int pageNumber, JpegGrayscaleDecoder? jpegDecoder = null)
    {
        byte[] content = reader.GetPageContent(pageNumber);
        if (content.Length == 0)
        {
            return;
        }

        PdfDictionary pageDict = reader.GetPageN(pageNumber);
        Rectangle crop = reader.GetCropBox(pageNumber);
        int rotation = reader.GetPageRotation(pageNumber);
        double userUnit = pageDict.GetAsNumber(PdfName.USERUNIT)?.DoubleValue ?? 1.0;

        PdfRect titleBlock = GetTitleBlockRect(crop, rotation, userUnit);
        PdfRect pageBounds = new(crop.Left, crop.Bottom, crop.Right, crop.Top);
        ConversionContext context = new(reader, titleBlock, pageBounds, jpegDecoder);
        ResourceScope resources = new(pageDict);
        StreamOptions options = new(resources, context, new GraphicsState(), ForceAllGray: false, RecursionDepth: 0);

        byte[] rewritten = RewriteContentStream(content, options);
        reader.SetPageContent(pageNumber, rewritten);
    }

    private static byte[] RewriteContentStream(byte[] content, StreamOptions options)
    {
        PRTokeniser tokeniser = new(new RandomAccessFileOrArray(content));
        PdfContentParser parser = new(tokeniser);
        using MemoryStream output = new(content.Length);

        Stack<GraphicsState> stateStack = new();
        GraphicsState state = options.InitialState;
        using PathAccumulator path = new();
        Matrix2D textMatrix = Matrix2D.Identity;
        Matrix2D textLineMatrix = Matrix2D.Identity;
        List<PdfObject> tokens = [];

        while (parser.Parse(tokens).Count > 0)
        {
            PdfObject last = tokens[^1];
            if (last is not PdfLiteral)
            {
                continue;
            }

            string op = last.ToString();
            List<PdfObject> operands = tokens.GetRange(0, tokens.Count - 1);

            switch (op)
            {
                case "q":
                    stateStack.Push(state.Clone());
                    WriteOperator(output, operands, op);
                    break;
                case "Q":
                    if (stateStack.Count > 0)
                    {
                        state = stateStack.Pop();
                    }

                    WriteOperator(output, operands, op);
                    break;
                case "cm" when operands.Count >= 6:
                    state.Ctm = Matrix2D.Multiply(ReadMatrix(operands), state.Ctm);
                    WriteOperator(output, operands, op);
                    break;
                case "w" when operands.Count >= 1:
                    state.LineWidth = Num(operands[0]);
                    WriteOperator(output, operands, op);
                    break;

                // Path construction and clipping
                case "m" or "l" or "c" or "v" or "y" or "h" or "re":
                    path.Append(op, operands, state.Ctm);
                    break;
                case "W" or "W*":
                    path.PendingClipOperator = op;
                    break;
                case "n":
                    path.CopyBufferTo(output);
                    if (path.PendingClipOperator is not null)
                    {
                        WriteOperator(output, [], path.PendingClipOperator);
                    }

                    WriteOperator(output, operands, op);
                    path.Clear();
                    break;

                // Path painting
                case "S" or "s" or "f" or "F" or "f*" or "B" or "B*" or "b" or "b*":
                    PaintTarget pathTarget = new(output, options.Resources, options.Context, state, options.ForceAllGray, options.RecursionDepth);
                    HandlePathPaint(op, operands, path, pathTarget);
                    path.Clear();
                    break;

                // Text state & text painting
                case "BT":
                    textMatrix = Matrix2D.Identity;
                    textLineMatrix = Matrix2D.Identity;
                    WriteOperator(output, operands, op);
                    break;
                case "ET":
                    WriteOperator(output, operands, op);
                    break;
                case "TL" when operands.Count >= 1:
                    state.TextLeading = Num(operands[0]);
                    WriteOperator(output, operands, op);
                    break;
                case "Tm" when operands.Count >= 6:
                    textMatrix = ReadMatrix(operands);
                    textLineMatrix = textMatrix;
                    WriteOperator(output, operands, op);
                    break;
                case "Td" when operands.Count >= 2:
                    textLineMatrix = Matrix2D.Multiply(Matrix2D.Translate(Num(operands[0]), Num(operands[1])), textLineMatrix);
                    textMatrix = textLineMatrix;
                    WriteOperator(output, operands, op);
                    break;
                case "TD" when operands.Count >= 2:
                    double ty = Num(operands[1]);
                    state.TextLeading = -ty;
                    textLineMatrix = Matrix2D.Multiply(Matrix2D.Translate(Num(operands[0]), ty), textLineMatrix);
                    textMatrix = textLineMatrix;
                    WriteOperator(output, operands, op);
                    break;
                case "T*":
                    textLineMatrix = Matrix2D.Multiply(Matrix2D.Translate(0, -state.TextLeading), textLineMatrix);
                    textMatrix = textLineMatrix;
                    WriteOperator(output, operands, op);
                    break;
                case "Tj" or "TJ" or "'" or "\"":
                    if (op is "'" or "\"")
                    {
                        textLineMatrix = Matrix2D.Multiply(Matrix2D.Translate(0, -state.TextLeading), textLineMatrix);
                        textMatrix = textLineMatrix;
                    }

                    (double textX, double textY) = textMatrix.TransformPoint(0, 0);
                    (double pageX, double pageY) = state.Ctm.TransformPoint(textX, textY);
                    bool keepTextColor = !options.ForceAllGray && options.Context.TitleBlock.Contains(pageX, pageY);
                    PaintTarget textTarget = new(output, options.Resources, options.Context, state, options.ForceAllGray, options.RecursionDepth);
                    SyncPaintColors(textTarget, new ColorSyncMode(WantGray: !keepTextColor, SyncStroke: true, SyncFill: true));
                    WriteOperator(output, operands, op);
                    break;

                // Color operators (deferred until painting)
                case "G" or "g" or "RG" or "rg" or "K" or "k" or "CS" or "cs" or "SC" or "sc" or "SCN" or "scn":
                    ApplyColorOperator(op, operands, state, options.Resources);
                    break;

                // XObjects
                case "Do" when operands.Count >= 1 && operands[0] is PdfName xObjectName:
                    PaintTarget doTarget = new(output, options.Resources, options.Context, state, options.ForceAllGray, options.RecursionDepth);
                    HandleDoOperator(xObjectName, doTarget);
                    break;

                // Shadings
                case "sh" when operands.Count >= 1 && operands[0] is PdfName shadingName:
                    PaintTarget shTarget = new(output, options.Resources, options.Context, state, options.ForceAllGray, options.RecursionDepth);
                    HandleShadingOperator(shadingName, shTarget);
                    break;

                // Inline images
                case "BI":
                    PaintTarget inlineTarget = new(output, options.Resources, options.Context, state, options.ForceAllGray, options.RecursionDepth);
                    HandleInlineImage(parser, inlineTarget);
                    break;

                default:
                    WriteOperator(output, operands, op);
                    break;
            }
        }

        return output.ToArray();
    }

    private static void HandlePathPaint(string op, List<PdfObject> operands, PathAccumulator path, PaintTarget target)
    {
        if (!path.HasPath)
        {
            WriteOperator(target.Output, operands, op);
            return;
        }

        bool paintsStroke = op is "S" or "s" or "B" or "B*" or "b" or "b*";
        bool paintsFill = op is "f" or "F" or "f*" or "B" or "B*" or "b" or "b*";
        PdfRect bounds = path.GetPageBounds(paintsStroke, target.State);
        RegionKind region = ClassifyBounds(bounds, target.Context.TitleBlock, target.ForceAllGray);

        if (region != RegionKind.Straddles)
        {
            bool wantGray = region == RegionKind.Outside;
            SyncPaintColors(target, new ColorSyncMode(wantGray, paintsStroke, paintsFill));
            path.CopyBufferTo(target.Output);
            if (path.PendingClipOperator is not null)
            {
                WriteOperator(target.Output, [], path.PendingClipOperator);
            }

            WriteOperator(target.Output, operands, op);
            return;
        }

        bool isChromatic = (paintsStroke && !target.State.LogicalStroke.IsAchromatic)
            || (paintsFill && !target.State.LogicalFill.IsAchromatic);
        if (!isChromatic || !target.State.Ctm.TryInvert(out Matrix2D invCtm))
        {
            SyncPaintColors(target, new ColorSyncMode(WantGray: true, paintsStroke, paintsFill));
            path.CopyBufferTo(target.Output);
            if (path.PendingClipOperator is not null)
            {
                WriteOperator(target.Output, [], path.PendingClipOperator);
            }

            WriteOperator(target.Output, operands, op);
            return;
        }

        PdfRect outsideClipBounds = target.Context.PageBounds.Union(bounds).Inflate(100.0);
        EmitStraddlingPair(
            target,
            invCtm,
            outsideClipBounds,
            grayTarget =>
            {
                SyncPaintColors(grayTarget, new ColorSyncMode(WantGray: true, paintsStroke, paintsFill));
                path.CopyBufferTo(grayTarget.Output);
                WriteOperator(grayTarget.Output, operands, op);
            },
            colorTarget =>
            {
                SyncPaintColors(colorTarget, new ColorSyncMode(WantGray: false, paintsStroke, paintsFill));
                path.CopyBufferTo(colorTarget.Output);
                WriteOperator(colorTarget.Output, operands, op);
            });

        if (path.PendingClipOperator is not null)
        {
            path.CopyBufferTo(target.Output);
            WriteOperator(target.Output, [], path.PendingClipOperator);
            WriteOperator(target.Output, [], "n");
        }
    }

    private static void HandleDoOperator(PdfName xObjectName, PaintTarget target)
    {
        PRStream? stream = target.Resources?.XObjects?.GetAsStream(xObjectName) as PRStream;
        if (stream is null)
        {
            WriteOperator(target.Output, [xObjectName], "Do");
            return;
        }

        PdfName? subtype = stream.GetAsName(PdfName.SUBTYPE);
        if (PdfName.IMAGE.Equals(subtype))
        {
            HandleImageXObject(xObjectName, stream, target);
            return;
        }

        if (PdfName.FORM.Equals(subtype))
        {
            HandleFormXObject(xObjectName, stream, target);
            return;
        }

        WriteOperator(target.Output, [xObjectName], "Do");
    }

    private static void HandleImageXObject(PdfName imageName, PRStream imageStream, PaintTarget target)
    {
        ResourceScope resources = target.Resources!;
        PdfRect imageBounds = TransformUnitSquare(target.State.Ctm);
        RegionKind region = ClassifyBounds(imageBounds, target.Context.TitleBlock, target.ForceAllGray);
        bool isImageMask = imageStream.GetAsBoolean(PdfName.IMAGEMASK) is { BooleanValue: true };

        if (isImageMask)
        {
            if (region != RegionKind.Straddles || target.State.LogicalFill.IsAchromatic || !target.State.Ctm.TryInvert(out Matrix2D invMaskCtm))
            {
                bool wantGray = region != RegionKind.Inside;
                SyncPaintColors(target, new ColorSyncMode(wantGray, SyncStroke: false, SyncFill: true));
                WriteOperator(target.Output, [imageName], "Do");
                return;
            }

            PdfRect outsideMaskBounds = target.Context.PageBounds.Union(imageBounds).Inflate(100.0);
            EmitStraddlingPair(
                target,
                invMaskCtm,
                outsideMaskBounds,
                grayTarget =>
                {
                    SyncPaintColors(grayTarget, new ColorSyncMode(WantGray: true, SyncStroke: false, SyncFill: true));
                    WriteOperator(grayTarget.Output, [imageName], "Do");
                },
                colorTarget =>
                {
                    SyncPaintColors(colorTarget, new ColorSyncMode(WantGray: false, SyncStroke: false, SyncFill: true));
                    WriteOperator(colorTarget.Output, [imageName], "Do");
                });
            return;
        }

        if (region == RegionKind.Inside || PdfImageGrayscaleConverter.IsAlreadyGrayscaleOrMask(imageStream, resources.ColorSpaces))
        {
            WriteOperator(target.Output, [imageName], "Do");
            return;
        }

        PdfName? grayImageName = GetOrCreateGrayImageName(imageName, imageStream, resources, target.Context);
        if (grayImageName is null)
        {
            WriteOperator(target.Output, [imageName], "Do");
            return;
        }

        if (region == RegionKind.Outside || !target.State.Ctm.TryInvert(out Matrix2D invCtm))
        {
            WriteOperator(target.Output, [grayImageName], "Do");
            return;
        }

        PdfRect outsideClipBounds = target.Context.PageBounds.Union(imageBounds).Inflate(100.0);
        EmitStraddlingPair(
            target,
            invCtm,
            outsideClipBounds,
            grayTarget => WriteOperator(grayTarget.Output, [grayImageName], "Do"),
            colorTarget => WriteOperator(colorTarget.Output, [imageName], "Do"));
    }

    private static void HandleFormXObject(PdfName formName, PRStream formStream, PaintTarget target)
    {
        if (target.RecursionDepth >= MaxFormRecursionDepth)
        {
            WriteOperator(target.Output, [formName], "Do");
            return;
        }

        ResourceScope resources = target.Resources!;
        Matrix2D formMatrix = ReadFormMatrix(formStream);
        Matrix2D effectiveCtm = Matrix2D.Multiply(formMatrix, target.State.Ctm);
        PdfRect formBounds = ReadFormPageBounds(formStream, effectiveCtm);
        RegionKind region = ClassifyBounds(formBounds, target.Context.TitleBlock, target.ForceAllGray);

        if (region == RegionKind.Inside)
        {
            SyncPaintColors(target, new ColorSyncMode(WantGray: false, SyncStroke: true, SyncFill: true));
            WriteOperator(target.Output, [formName], "Do");
            return;
        }

        bool childForceGray = target.ForceAllGray || region == RegionKind.Outside;
        SyncPaintColors(target, new ColorSyncMode(childForceGray, SyncStroke: true, SyncFill: true));

        int keyObjNum = GetObjectNumber(resources.XObjects, formName, formStream);
        if (childForceGray && keyObjNum > 0 && target.Context.ConvertedXObjects.TryGetValue(keyObjNum, out PRIndirectReference? cachedRef))
        {
            PdfName cachedName = resources.AddXObject(target.Context, cachedRef);
            WriteOperator(target.Output, [cachedName], "Do");
            return;
        }

        PRStream formCopy = new(formStream, null);
        byte[] formBytes = PdfReader.GetStreamBytes(formStream);
        ResourceScope childResources = new(formCopy, resources);
        GraphicsState childInitial = CreateFormInitialState(target.State, effectiveCtm, childForceGray);

        StreamOptions childOptions = new(childResources, target.Context, childInitial, childForceGray, target.RecursionDepth + 1);
        byte[] rewrittenForm = RewriteContentStream(formBytes, childOptions);
        formCopy.Remove(PdfName.DECODEPARMS);
        formCopy.SetData(rewrittenForm, true);

        PRIndirectReference formRef = target.Context.Reader.AddPdfObject(formCopy);
        if (childForceGray && keyObjNum > 0)
        {
            target.Context.ConvertedXObjects[keyObjNum] = formRef;
        }

        PdfName rewrittenName = resources.AddXObject(target.Context, formRef);
        WriteOperator(target.Output, [rewrittenName], "Do");
    }

    private static GraphicsState CreateFormInitialState(GraphicsState parentState, Matrix2D effectiveCtm, bool childForceGray)
    {
        if (!childForceGray)
        {
            GraphicsState straddling = parentState.Clone();
            straddling.Ctm = effectiveCtm;
            straddling.EmittedStroke = new EmittedState(straddling.LogicalStroke.Version, null, null);
            straddling.EmittedFill = new EmittedState(straddling.LogicalFill.Version, null, null);
            return straddling;
        }

        GraphicsState gray = new()
        {
            Ctm = Matrix2D.Identity,
            LineWidth = parentState.LineWidth,
            TextLeading = parentState.TextLeading,
            EmittedStroke = new EmittedState(-1, null, null),
            EmittedFill = new EmittedState(-1, null, null),
        };
        gray.LogicalStroke.Version = -1;
        gray.LogicalFill.Version = -1;
        return gray;
    }

    private static void HandleShadingOperator(PdfName shadingName, PaintTarget target)
    {
        ResourceScope? resources = target.Resources;
        PdfDictionary? shadingDict = resources?.Shadings?.GetAsDict(shadingName);
        if (resources is null || shadingDict is null)
        {
            WriteOperator(target.Output, [shadingName], "sh");
            return;
        }

        PdfRect shadingBounds = ReadShadingPageBounds(shadingDict, target.State.Ctm, target.Context.PageBounds);
        RegionKind region = ClassifyBounds(shadingBounds, target.Context.TitleBlock, target.ForceAllGray);
        if (region == RegionKind.Inside)
        {
            WriteOperator(target.Output, [shadingName], "sh");
            return;
        }

        PdfName? grayShadingName = GetOrCreateGrayShadingName(shadingDict, resources, target.Context);
        if (grayShadingName is null)
        {
            WriteOperator(target.Output, [shadingName], "sh");
            return;
        }

        if (region == RegionKind.Outside || !target.State.Ctm.TryInvert(out Matrix2D invCtm))
        {
            WriteOperator(target.Output, [grayShadingName], "sh");
            return;
        }

        PdfRect outsideClipBounds = target.Context.PageBounds.Union(shadingBounds).Inflate(100.0);
        EmitStraddlingPair(
            target,
            invCtm,
            outsideClipBounds,
            grayTarget => WriteOperator(grayTarget.Output, [grayShadingName], "sh"),
            colorTarget => WriteOperator(colorTarget.Output, [shadingName], "sh"));
    }

    private static void HandleInlineImage(PdfContentParser parser, PaintTarget target)
    {
        ResourceScope resources = target.Resources!;
        InlineImageInfo info = InlineImageUtils.ParseInlineImage(parser, resources.ColorSpaces);
        PdfDictionary imageDict = info.ImageDictionary;
        byte[] samples = info.Samples;

        PdfRect imageBounds = TransformUnitSquare(target.State.Ctm);
        RegionKind region = ClassifyBounds(imageBounds, target.Context.TitleBlock, target.ForceAllGray);
        bool isMask = (imageDict.GetAsBoolean(PdfName.IMAGEMASK) ?? imageDict.GetAsBoolean(PdfName.IM)) is { BooleanValue: true };

        if (isMask)
        {
            if (region != RegionKind.Straddles || target.State.LogicalFill.IsAchromatic || !target.State.Ctm.TryInvert(out Matrix2D invMaskCtm))
            {
                SyncPaintColors(target, new ColorSyncMode(WantGray: region != RegionKind.Inside, SyncStroke: false, SyncFill: true));
                WriteInlineImage(target.Output, imageDict, samples);
                return;
            }

            PdfRect outsideMaskBounds = target.Context.PageBounds.Union(imageBounds).Inflate(100.0);
            EmitStraddlingPair(
                target,
                invMaskCtm,
                outsideMaskBounds,
                grayTarget =>
                {
                    SyncPaintColors(grayTarget, new ColorSyncMode(WantGray: true, SyncStroke: false, SyncFill: true));
                    WriteInlineImage(grayTarget.Output, imageDict, samples);
                },
                colorTarget =>
                {
                    SyncPaintColors(colorTarget, new ColorSyncMode(WantGray: false, SyncStroke: false, SyncFill: true));
                    WriteInlineImage(colorTarget.Output, imageDict, samples);
                });
            return;
        }

        if (region == RegionKind.Inside || PdfImageGrayscaleConverter.IsAlreadyGrayscaleOrMask(imageDict, resources.ColorSpaces))
        {
            WriteInlineImage(target.Output, imageDict, samples);
            return;
        }

        (PdfDictionary Dict, byte[] Samples)? converted = PdfImageGrayscaleConverter.TryConvertInlineImage(
            imageDict, samples, resources.ColorSpaces, target.Context.JpegDecoder);
        if (converted is not { } grayImage)
        {
            WriteInlineImage(target.Output, imageDict, samples);
            return;
        }

        if (region == RegionKind.Outside || !target.State.Ctm.TryInvert(out Matrix2D invCtm))
        {
            WriteInlineImage(target.Output, grayImage.Dict, grayImage.Samples);
            return;
        }

        PdfRect outsideClipBounds = target.Context.PageBounds.Union(imageBounds).Inflate(100.0);
        EmitStraddlingPair(
            target,
            invCtm,
            outsideClipBounds,
            grayTarget => WriteInlineImage(grayTarget.Output, grayImage.Dict, grayImage.Samples),
            colorTarget => WriteInlineImage(colorTarget.Output, imageDict, samples));
    }

    private static PdfName? GetOrCreateGrayImageName(PdfName imageName, PRStream imageStream, ResourceScope resources, ConversionContext context)
    {
        int objNum = GetObjectNumber(resources.XObjects, imageName, imageStream);
        if (objNum > 0 && context.ConvertedXObjects.TryGetValue(objNum, out PRIndirectReference? cached))
        {
            return resources.AddXObject(context, cached);
        }

        PRIndirectReference? grayRef = PdfImageGrayscaleConverter.TryConvertImageXObject(
            context.Reader, imageStream, resources.ColorSpaces, context.JpegDecoder);
        if (grayRef is null)
        {
            return null;
        }

        if (objNum > 0)
        {
            context.ConvertedXObjects[objNum] = grayRef;
        }

        return resources.AddXObject(context, grayRef);
    }

    private static PdfName? GetOrCreateGrayShadingName(PdfDictionary shadingDict, ResourceScope resources, ConversionContext context)
    {
        PRIndirectReference? grayRef = TryConvertShadingToGray(shadingDict, resources, context);
        return grayRef is not null ? resources.AddShading(context, grayRef) : null;
    }

    private static PRIndirectReference? TryConvertShadingToGray(PdfDictionary shadingDict, ResourceScope resources, ConversionContext context)
    {
        if (shadingDict is PRStream)
        {
            return null;
        }

        int shadingType = shadingDict.GetAsNumber(PdfName.SHADINGTYPE)?.IntValue ?? 0;
        if (shadingType is not 1 and not 2 and not 3)
        {
            return null;
        }

        PdfObject? csObj = shadingDict.GetDirectObject(PdfName.COLORSPACE);
        int channels = PdfImageGrayscaleConverter.GetChannelCount(csObj, resources.ColorSpaces);
        if (channels is not 3 and not 4)
        {
            return null;
        }

        PdfObject? funcObj = shadingDict.GetDirectObject(PdfName.FUNCTION);
        if (funcObj is null)
        {
            return null;
        }

        PdfObject? grayFunc = ConvertShadingFunctionToGray(funcObj, channels);
        if (grayFunc is null)
        {
            return null;
        }

        PdfDictionary copy = new();
        copy.PutAll(shadingDict);
        copy.Put(PdfName.COLORSPACE, PdfName.DEVICEGRAY);
        copy.Put(PdfName.FUNCTION, grayFunc);

        if (shadingDict.GetAsArray(PdfName.BACKGROUND) is PdfArray background)
        {
            double bgGray = ConvertChannelArrayToGray(background, channels);
            copy.Put(PdfName.BACKGROUND, new PdfArray { new PdfNumber((float)bgGray) });
        }

        return context.Reader.AddPdfObject(copy);
    }

    private static PdfObject? ConvertShadingFunctionToGray(PdfObject funcObj, int channels)
    {
        if (funcObj is PdfDictionary funcDict)
        {
            return ConvertSingleFunctionToGray(funcDict, channels);
        }

        if (funcObj is not PdfArray funcArray || funcArray.Size == 0)
        {
            return null;
        }

        PdfArray converted = new();
        for (int i = 0; i < funcArray.Size; i++)
        {
            if (funcArray.GetAsDict(i) is not PdfDictionary elementDict)
            {
                return null;
            }

            PdfDictionary? elementGray = ConvertSingleFunctionToGray(elementDict, channels);
            if (elementGray is null)
            {
                return null;
            }

            converted.Add(elementGray);
        }

        return converted;
    }

    private static PdfDictionary? ConvertSingleFunctionToGray(PdfDictionary funcDict, int channels)
    {
        int funcType = funcDict.GetAsNumber(PdfName.FUNCTIONTYPE)?.IntValue ?? -1;
        if (funcType == 2)
        {
            PdfArray? c0 = funcDict.GetAsArray(PdfName.C0);
            PdfArray? c1 = funcDict.GetAsArray(PdfName.C1);
            double g0 = c0 is not null ? ConvertChannelArrayToGray(c0, channels) : 0.0;
            double g1 = c1 is not null ? ConvertChannelArrayToGray(c1, channels) : 1.0;

            PdfDictionary grayFunc = new();
            grayFunc.PutAll(funcDict);
            grayFunc.Put(PdfName.C0, new PdfArray { new PdfNumber((float)g0) });
            grayFunc.Put(PdfName.C1, new PdfArray { new PdfNumber((float)g1) });
            grayFunc.Put(PdfName.RANGE, new PdfArray { new PdfNumber(0), new PdfNumber(1) });
            return grayFunc;
        }

        if (funcType == 3)
        {
            PdfArray? subFuncs = funcDict.GetAsArray(PdfName.FUNCTIONS);
            if (subFuncs is null || subFuncs.Size == 0)
            {
                return null;
            }

            PdfArray graySubs = new();
            for (int i = 0; i < subFuncs.Size; i++)
            {
                if (subFuncs.GetAsDict(i) is not PdfDictionary subDict)
                {
                    return null;
                }

                PdfDictionary? graySub = ConvertSingleFunctionToGray(subDict, channels);
                if (graySub is null)
                {
                    return null;
                }

                graySubs.Add(graySub);
            }

            PdfDictionary stitchCopy = new();
            stitchCopy.PutAll(funcDict);
            stitchCopy.Put(PdfName.FUNCTIONS, graySubs);
            stitchCopy.Put(PdfName.RANGE, new PdfArray { new PdfNumber(0), new PdfNumber(1) });
            return stitchCopy;
        }

        return null;
    }

    private static double ConvertChannelArrayToGray(PdfArray values, int channels)
    {
        if (channels == 3 && values.Size >= 3)
        {
            return PdfImageGrayscaleConverter.RgbToGray(
                Clamp01(values.GetAsNumber(0)?.DoubleValue ?? 0.0),
                Clamp01(values.GetAsNumber(1)?.DoubleValue ?? 0.0),
                Clamp01(values.GetAsNumber(2)?.DoubleValue ?? 0.0));
        }

        if (channels == 4 && values.Size >= 4)
        {
            return PdfImageGrayscaleConverter.CmykToGray(
                Clamp01(values.GetAsNumber(0)?.DoubleValue ?? 0.0),
                Clamp01(values.GetAsNumber(1)?.DoubleValue ?? 0.0),
                Clamp01(values.GetAsNumber(2)?.DoubleValue ?? 0.0),
                Clamp01(values.GetAsNumber(3)?.DoubleValue ?? 0.0));
        }

        return Clamp01(values.GetAsNumber(0)?.DoubleValue ?? 0.0);
    }

    private static void ApplyColorOperator(string op, List<PdfObject> operands, GraphicsState state, ResourceScope resources)
    {
        bool isStroke = char.IsUpper(op[0]);
        ColorSlot slot = isStroke ? state.LogicalStroke : state.LogicalFill;

        if (op is "CS" or "cs")
        {
            PdfName? csName = operands.Count > 0 ? operands[0] as PdfName : null;
            ResetColorSpaceSlot(slot, csName, resources);
            return;
        }

        slot.Version++;
        slot.Operator = op;
        slot.Operands = [.. operands];
        slot.PatternResourceName = null;
        slot.UncoloredPatternComponents = null;

        switch (op)
        {
            case "G" or "g" when operands.Count >= 1:
                slot.ColorSpaceResourceName = PdfName.DEVICEGRAY;
                slot.IsDeviceGray = true;
                slot.IsAchromatic = true;
                slot.CanConvertToGray = true;
                slot.GrayLuminance = Clamp01(Num(operands[0]));
                break;

            case "RG" or "rg" when operands.Count >= 3:
                double r = Clamp01(Num(operands[0]));
                double g = Clamp01(Num(operands[1]));
                double b = Clamp01(Num(operands[2]));
                slot.ColorSpaceResourceName = PdfName.DEVICERGB;
                slot.IsDeviceGray = false;
                slot.IsAchromatic = NearlyEqual(r, g) && NearlyEqual(g, b);
                slot.CanConvertToGray = true;
                slot.GrayLuminance = PdfImageGrayscaleConverter.RgbToGray(r, g, b);
                break;

            case "K" or "k" when operands.Count >= 4:
                double c = Clamp01(Num(operands[0]));
                double m = Clamp01(Num(operands[1]));
                double y = Clamp01(Num(operands[2]));
                double k = Clamp01(Num(operands[3]));
                slot.ColorSpaceResourceName = PdfName.DEVICECMYK;
                slot.IsDeviceGray = false;
                slot.IsAchromatic = NearlyEqual(c, 0) && NearlyEqual(m, 0) && NearlyEqual(y, 0);
                slot.CanConvertToGray = true;
                slot.GrayLuminance = PdfImageGrayscaleConverter.CmykToGray(c, m, y, k);
                break;

            case "SC" or "sc" or "SCN" or "scn":
                ResolveColorSpaceOperand(slot, operands, resources);
                break;
        }
    }

    private static void ResetColorSpaceSlot(ColorSlot slot, PdfName? csName, ResourceScope resources)
    {
        slot.Version++;
        slot.ColorSpaceResourceName = csName;
        slot.PatternResourceName = null;
        slot.UncoloredPatternComponents = null;

        PdfObject? csObj = ResolveNamedColorSpace(csName, resources.ColorSpaces);
        if (csObj is null)
        {
            SetSpaceOnlyFallback(slot, csName);
            return;
        }

        if (csObj is PdfName devName)
        {
            if (PdfName.DEVICEGRAY.Equals(devName) || InlineGray.Equals(devName))
            {
                slot.Operator = slot.IsStroke ? "G" : "g";
                slot.Operands = [new PdfNumber(0)];
                slot.IsDeviceGray = true;
                slot.IsAchromatic = true;
                slot.CanConvertToGray = true;
                slot.GrayLuminance = 0.0;
                return;
            }

            if (PdfName.DEVICERGB.Equals(devName) || InlineRgb.Equals(devName))
            {
                slot.Operator = slot.IsStroke ? "RG" : "rg";
                slot.Operands = [new PdfNumber(0), new PdfNumber(0), new PdfNumber(0)];
                slot.IsDeviceGray = false;
                slot.IsAchromatic = true;
                slot.CanConvertToGray = true;
                slot.GrayLuminance = 0.0;
                return;
            }

            if (PdfName.DEVICECMYK.Equals(devName) || InlineCmyk.Equals(devName))
            {
                slot.Operator = slot.IsStroke ? "K" : "k";
                slot.Operands = [new PdfNumber(0), new PdfNumber(0), new PdfNumber(0), new PdfNumber(1)];
                slot.IsDeviceGray = false;
                slot.IsAchromatic = true;
                slot.CanConvertToGray = true;
                slot.GrayLuminance = 0.0;
                return;
            }

            SetSpaceOnlyFallback(slot, csName);
            return;
        }

        if (csObj is not PdfArray array || array.Size == 0 || array.GetAsName(0) is not PdfName csType)
        {
            SetSpaceOnlyFallback(slot, csName);
            return;
        }

        if (PdfName.CALGRAY.Equals(csType))
        {
            List<PdfObject> init = [new PdfNumber(0)];
            slot.Operator = slot.IsStroke ? "SC" : "sc";
            slot.Operands = [.. init];
            ResolveColorSpaceOperand(slot, init, resources);
        }
        else if (PdfName.CALRGB.Equals(csType))
        {
            List<PdfObject> init = [new PdfNumber(0), new PdfNumber(0), new PdfNumber(0)];
            slot.Operator = slot.IsStroke ? "SC" : "sc";
            slot.Operands = [.. init];
            ResolveColorSpaceOperand(slot, init, resources);
        }
        else if (PdfName.ICCBASED.Equals(csType) && array.Size >= 2 && array.GetAsStream(1) is PRStream icc)
        {
            int n = icc.GetAsNumber(PdfName.N)?.IntValue ?? 0;
            List<PdfObject>? init = n switch
            {
                1 => [new PdfNumber(0)],
                3 => [new PdfNumber(0), new PdfNumber(0), new PdfNumber(0)],
                4 => [new PdfNumber(0), new PdfNumber(0), new PdfNumber(0), new PdfNumber(1)],
                _ => null,
            };
            if (init is not null)
            {
                slot.Operator = slot.IsStroke ? "SC" : "sc";
                slot.Operands = [.. init];
                ResolveColorSpaceOperand(slot, init, resources);
            }
            else
            {
                SetSpaceOnlyFallback(slot, csName);
            }
        }
        else if (PdfName.SEPARATION.Equals(csType))
        {
            List<PdfObject> init = [new PdfNumber(1)];
            slot.Operator = slot.IsStroke ? "SCN" : "scn";
            slot.Operands = [.. init];
            ResolveColorSpaceOperand(slot, init, resources);
        }
        else if (PdfName.INDEXED.Equals(csType) || PdfName.I.Equals(csType))
        {
            List<PdfObject> init = [new PdfNumber(0)];
            slot.Operator = slot.IsStroke ? "SC" : "sc";
            slot.Operands = [.. init];
            ResolveColorSpaceOperand(slot, init, resources);
        }
        else
        {
            SetSpaceOnlyFallback(slot, csName);
        }
    }

    private static void SetSpaceOnlyFallback(ColorSlot slot, PdfName? csName)
    {
        slot.Operator = slot.IsStroke ? "CS" : "cs";
        slot.Operands = csName is not null ? [csName] : [];
        slot.IsDeviceGray = false;
        slot.IsAchromatic = false;
        slot.CanConvertToGray = false;
        slot.GrayLuminance = 0.0;
    }

    private static void ResolveColorSpaceOperand(ColorSlot slot, List<PdfObject> operands, ResourceScope resources)
    {
        PdfObject? csObj = ResolveNamedColorSpace(slot.ColorSpaceResourceName, resources.ColorSpaces);
        ResolveColorSpaceOperand(slot, csObj, operands, resources);
    }

    private static void ResolveColorSpaceOperand(ColorSlot slot, PdfObject? csObj, List<PdfObject> operands, ResourceScope resources)
    {
        slot.IsDeviceGray = false;
        slot.IsAchromatic = false;
        slot.CanConvertToGray = false;

        if (csObj is null)
        {
            return;
        }

        if (csObj is PdfName csName)
        {
            if ((PdfName.DEVICEGRAY.Equals(csName) || InlineGray.Equals(csName)) && operands.Count >= 1)
            {
                slot.IsDeviceGray = true;
                slot.IsAchromatic = true;
                slot.CanConvertToGray = true;
                slot.GrayLuminance = Clamp01(Num(operands[0]));
            }
            else if ((PdfName.DEVICERGB.Equals(csName) || InlineRgb.Equals(csName)) && operands.Count >= 3)
            {
                (double r, double g, double b) = (Clamp01(Num(operands[0])), Clamp01(Num(operands[1])), Clamp01(Num(operands[2])));
                slot.IsAchromatic = NearlyEqual(r, g) && NearlyEqual(g, b);
                slot.CanConvertToGray = true;
                slot.GrayLuminance = PdfImageGrayscaleConverter.RgbToGray(r, g, b);
            }
            else if ((PdfName.DEVICECMYK.Equals(csName) || InlineCmyk.Equals(csName)) && operands.Count >= 4)
            {
                (double c, double m, double y, double k) = (Clamp01(Num(operands[0])), Clamp01(Num(operands[1])), Clamp01(Num(operands[2])), Clamp01(Num(operands[3])));
                slot.IsAchromatic = NearlyEqual(c, 0) && NearlyEqual(m, 0) && NearlyEqual(y, 0);
                slot.CanConvertToGray = true;
                slot.GrayLuminance = PdfImageGrayscaleConverter.CmykToGray(c, m, y, k);
            }
            else if (PdfName.PATTERN.Equals(csName) && operands.Count >= 1 && operands[^1] is PdfName patName)
            {
                slot.PatternResourceName = patName;
                slot.CanConvertToGray = true;
            }

            return;
        }

        if (csObj is not PdfArray array || array.Size == 0 || array.GetAsName(0) is not PdfName csType)
        {
            return;
        }

        if (PdfName.CALGRAY.Equals(csType) && operands.Count >= 1)
        {
            slot.IsDeviceGray = true;
            slot.IsAchromatic = true;
            slot.CanConvertToGray = true;
            slot.GrayLuminance = Clamp01(Num(operands[0]));
        }
        else if (PdfName.CALRGB.Equals(csType) && operands.Count >= 3)
        {
            (double r, double g, double b) = (Clamp01(Num(operands[0])), Clamp01(Num(operands[1])), Clamp01(Num(operands[2])));
            slot.IsAchromatic = NearlyEqual(r, g) && NearlyEqual(g, b);
            slot.CanConvertToGray = true;
            slot.GrayLuminance = PdfImageGrayscaleConverter.RgbToGray(r, g, b);
        }
        else if (PdfName.ICCBASED.Equals(csType) && array.Size >= 2 && array.GetAsStream(1) is PRStream icc)
        {
            int n = icc.GetAsNumber(PdfName.N)?.IntValue ?? 0;
            if (n == 1 && operands.Count >= 1)
            {
                slot.IsDeviceGray = true;
                slot.IsAchromatic = true;
                slot.CanConvertToGray = true;
                slot.GrayLuminance = Clamp01(Num(operands[0]));
            }
            else if (n == 3 && operands.Count >= 3)
            {
                (double r, double g, double b) = (Clamp01(Num(operands[0])), Clamp01(Num(operands[1])), Clamp01(Num(operands[2])));
                slot.IsAchromatic = NearlyEqual(r, g) && NearlyEqual(g, b);
                slot.CanConvertToGray = true;
                slot.GrayLuminance = PdfImageGrayscaleConverter.RgbToGray(r, g, b);
            }
            else if (n == 4 && operands.Count >= 4)
            {
                (double c, double m, double y, double k) = (Clamp01(Num(operands[0])), Clamp01(Num(operands[1])), Clamp01(Num(operands[2])), Clamp01(Num(operands[3])));
                slot.IsAchromatic = NearlyEqual(c, 0) && NearlyEqual(m, 0) && NearlyEqual(y, 0);
                slot.CanConvertToGray = true;
                slot.GrayLuminance = PdfImageGrayscaleConverter.CmykToGray(c, m, y, k);
            }
        }
        else if ((PdfName.INDEXED.Equals(csType) || PdfName.I.Equals(csType)) && operands.Count >= 1)
        {
            int index = (int)Math.Round(Num(operands[0]));
            if (PdfImageGrayscaleConverter.TryResolveIndexedGray(array, index, resources.ColorSpaces, out double indexedGray))
            {
                slot.CanConvertToGray = true;
                slot.GrayLuminance = indexedGray;
            }
        }
        else if (PdfName.SEPARATION.Equals(csType) && array.Size >= 4 && operands.Count >= 1)
        {
            double tint = Clamp01(Num(operands[0]));
            PdfName? sepName = array.GetAsName(1);
            if (PdfName.ALL.Equals(sepName))
            {
                slot.IsAchromatic = true;
                slot.CanConvertToGray = true;
                slot.GrayLuminance = 1.0 - tint;
            }
            else if (PdfName.NONE.Equals(sepName))
            {
                slot.IsAchromatic = true;
                slot.CanConvertToGray = true;
                slot.GrayLuminance = 1.0;
            }
            else if (TryEvaluateSeparationGray(array, tint, resources.ColorSpaces, out double sepGray))
            {
                slot.CanConvertToGray = true;
                slot.GrayLuminance = sepGray;
            }
        }
        else if (PdfName.PATTERN.Equals(csType) && array.Size >= 2 && operands.Count >= 2 && operands[^1] is PdfName patName)
        {
            List<PdfObject> baseOperands = operands.GetRange(0, operands.Count - 1);
            PdfObject? underlying = array.GetDirectObject(1);
            PdfObject? resolvedUnderlying = underlying is PdfName uName
                ? ResolveNamedColorSpace(uName, resources.ColorSpaces)
                : underlying;
            ColorSlot temp = new(slot.IsStroke);
            ResolveColorSpaceOperand(temp, resolvedUnderlying, baseOperands, resources);
            if (temp.CanConvertToGray)
            {
                slot.PatternResourceName = patName;
                slot.UncoloredPatternComponents = [temp.GrayLuminance];
                slot.IsAchromatic = temp.IsAchromatic;
                slot.CanConvertToGray = true;
                slot.GrayLuminance = temp.GrayLuminance;
            }
        }
    }

    private static bool TryEvaluateSeparationGray(PdfArray separation, double tint, PdfDictionary? pageColorSpaces, out double gray)
    {
        gray = 0.0;
        PdfObject? altObj = separation.GetDirectObject(2);
        PdfDictionary? funcDict = separation.GetAsDict(3);
        if (funcDict is null || funcDict.GetAsNumber(PdfName.FUNCTIONTYPE)?.IntValue != 2)
        {
            return false;
        }

        double n = funcDict.GetAsNumber(PdfName.N)?.DoubleValue ?? 1.0;
        PdfArray? c0 = funcDict.GetAsArray(PdfName.C0);
        PdfArray? c1 = funcDict.GetAsArray(PdfName.C1);
        double tPow = Math.Pow(tint, n);

        int channels = PdfImageGrayscaleConverter.GetChannelCount(altObj, pageColorSpaces);
        if (channels is not 1 and not 3 and not 4)
        {
            return false;
        }

        double[] values = new double[channels];
        for (int i = 0; i < channels; i++)
        {
            double v0 = c0 is not null && i < c0.Size ? c0.GetAsNumber(i)?.DoubleValue ?? 0.0 : 0.0;
            double v1 = c1 is not null && i < c1.Size ? c1.GetAsNumber(i)?.DoubleValue ?? 1.0 : 1.0;
            values[i] = Clamp01(v0 + tPow * (v1 - v0));
        }

        gray = channels switch
        {
            1 => values[0],
            3 => PdfImageGrayscaleConverter.RgbToGray(values[0], values[1], values[2]),
            _ => PdfImageGrayscaleConverter.CmykToGray(values[0], values[1], values[2], values[3]),
        };
        return true;
    }

    private static PdfObject? ResolveNamedColorSpace(PdfName? name, PdfDictionary? pageColorSpaces, int depth = 0)
    {
        if (name is null || depth >= MaxColorSpaceDepth)
        {
            return null;
        }

        if (PdfName.DEVICEGRAY.Equals(name) || InlineGray.Equals(name)
            || PdfName.DEVICERGB.Equals(name) || InlineRgb.Equals(name)
            || PdfName.DEVICECMYK.Equals(name) || InlineCmyk.Equals(name)
            || PdfName.PATTERN.Equals(name))
        {
            return name;
        }

        PdfObject? resource = pageColorSpaces?.GetDirectObject(name);
        return resource is PdfName nestedName
            ? ResolveNamedColorSpace(nestedName, pageColorSpaces, depth + 1)
            : resource;
    }

    private static void SyncPaintColors(PaintTarget target, ColorSyncMode mode)
    {
        if (mode.SyncStroke)
        {
            target.State.EmittedStroke = SyncSlot(target.State.LogicalStroke, target.State.EmittedStroke, target, mode.WantGray);
        }

        if (mode.SyncFill)
        {
            target.State.EmittedFill = SyncSlot(target.State.LogicalFill, target.State.EmittedFill, target, mode.WantGray);
        }
    }

    private static EmittedState SyncSlot(ColorSlot logical, EmittedState emitted, PaintTarget target, bool wantGray)
    {
        if (logical.Version < 0)
        {
            return emitted;
        }

        if (wantGray && logical.CanConvertToGray)
        {
            if (logical.PatternResourceName is not null && target.Resources is not null)
            {
                return SyncGrayPattern(logical, emitted, target);
            }

            if (emitted.GrayLuminance is double currentGray && NearlyEqual(currentGray, logical.GrayLuminance) && emitted.PatternRef is null)
            {
                return emitted;
            }

            string op = logical.IsStroke ? "G" : "g";
            WriteOperator(target.Output, [new PdfNumber((float)logical.GrayLuminance)], op);
            return new EmittedState(logical.IsDeviceGray ? logical.Version : null, logical.GrayLuminance, null);
        }

        if (emitted.OriginalVersion == logical.Version)
        {
            return emitted;
        }

        if (logical.ColorSpaceResourceName is not null && logical.Operator is "SC" or "sc" or "SCN" or "scn")
        {
            string csOp = logical.IsStroke ? "CS" : "cs";
            WriteOperator(target.Output, [logical.ColorSpaceResourceName], csOp);
        }

        WriteOperator(target.Output, logical.Operands, logical.Operator);
        return new EmittedState(
            logical.Version,
            logical.IsDeviceGray ? logical.GrayLuminance : null,
            logical.PatternResourceName);
    }

    private static EmittedState SyncGrayPattern(ColorSlot logical, EmittedState emitted, PaintTarget target)
    {
        ResourceScope resources = target.Resources!;
        PdfName patName = logical.PatternResourceName!;
        if (logical.UncoloredPatternComponents is [double gray])
        {
            if (emitted.GrayLuminance is double prevGray && NearlyEqual(prevGray, gray) && patName.Equals(emitted.PatternRef))
            {
                return emitted;
            }

            PdfName csName = resources.EnsurePatternGrayColorSpace(target.Context);
            WriteOperator(target.Output, [csName], logical.IsStroke ? "CS" : "cs");
            WriteOperator(target.Output, [new PdfNumber((float)gray), patName], logical.IsStroke ? "SCN" : "scn");
            return new EmittedState(null, gray, patName);
        }

        PdfDictionary? patternDict = resources.Patterns?.GetAsDict(patName);
        int patternType = patternDict?.GetAsNumber(PdfName.PATTERNTYPE)?.IntValue ?? 0;

        if (patternType == 2 && patternDict?.GetAsDict(PdfName.SHADING) is PdfDictionary shadingDict)
        {
            return SyncGrayShadingPattern(logical, emitted, target, patternDict, shadingDict);
        }

        if (patternDict is not PRStream patternStream || patternStream.GetAsNumber(PdfName.PAINTTYPE)?.IntValue != 1
            || target.RecursionDepth >= MaxFormRecursionDepth)
        {
            return EmitOriginalPatternFallback(logical, emitted, target, patName);
        }

        int objNum = GetObjectNumber(resources.Patterns, patName, patternStream);
        if (objNum <= 0 || !target.Context.ConvertedPatterns.TryGetValue(objNum, out PRIndirectReference? grayPatRef))
        {
            PRStream patCopy = new(patternStream, null);
            byte[] patBytes = PdfReader.GetStreamBytes(patternStream);
            ResourceScope patResources = new(patCopy, resources);
            StreamOptions patOptions = new(patResources, target.Context, new GraphicsState(), ForceAllGray: true, target.RecursionDepth + 1);
            byte[] rewrittenPat = RewriteContentStream(patBytes, patOptions);
            patCopy.Remove(PdfName.DECODEPARMS);
            patCopy.SetData(rewrittenPat, true);
            grayPatRef = target.Context.Reader.AddPdfObject(patCopy);
            if (objNum > 0)
            {
                target.Context.ConvertedPatterns[objNum] = grayPatRef;
            }
        }

        PdfName grayPatName = resources.AddPattern(target.Context, grayPatRef);
        if (grayPatName.Equals(emitted.PatternRef))
        {
            return emitted;
        }

        WriteOperator(target.Output, [PdfName.PATTERN], logical.IsStroke ? "CS" : "cs");
        WriteOperator(target.Output, [grayPatName], logical.IsStroke ? "SCN" : "scn");
        return new EmittedState(null, null, grayPatName);
    }

    private static EmittedState SyncGrayShadingPattern(
        ColorSlot logical, EmittedState emitted, PaintTarget target, PdfDictionary patternDict, PdfDictionary shadingDict)
    {
        ResourceScope resources = target.Resources!;
        PRIndirectReference? grayShadingRef = TryConvertShadingToGray(shadingDict, resources, target.Context);
        if (grayShadingRef is null)
        {
            return EmitOriginalPatternFallback(logical, emitted, target, logical.PatternResourceName!);
        }

        PdfDictionary patCopy = new();
        patCopy.PutAll(patternDict);
        patCopy.Put(PdfName.SHADING, grayShadingRef);
        PRIndirectReference grayPatRef = target.Context.Reader.AddPdfObject(patCopy);
        PdfName grayPatName = resources.AddPattern(target.Context, grayPatRef);

        if (grayPatName.Equals(emitted.PatternRef))
        {
            return emitted;
        }

        WriteOperator(target.Output, [PdfName.PATTERN], logical.IsStroke ? "CS" : "cs");
        WriteOperator(target.Output, [grayPatName], logical.IsStroke ? "SCN" : "scn");
        return new EmittedState(null, null, grayPatName);
    }

    private static EmittedState EmitOriginalPatternFallback(ColorSlot logical, EmittedState emitted, PaintTarget target, PdfName patName)
    {
        if (emitted.OriginalVersion == logical.Version)
        {
            return emitted;
        }

        if (logical.ColorSpaceResourceName is not null)
        {
            WriteOperator(target.Output, [logical.ColorSpaceResourceName], logical.IsStroke ? "CS" : "cs");
        }

        WriteOperator(target.Output, logical.Operands, logical.Operator);
        return new EmittedState(logical.Version, null, patName);
    }

    private static int GetObjectNumber(PdfDictionary? dict, PdfName name, PRStream stream) =>
        dict?.Get(name) is PdfIndirectReference reference && reference.Number > 0
            ? reference.Number
            : stream.ObjNum;

    private static RegionKind ClassifyBounds(PdfRect bounds, PdfRect titleBlock, bool forceAllGray)
    {
        if (forceAllGray || bounds.IsEmpty || !bounds.Intersects(titleBlock))
        {
            return RegionKind.Outside;
        }

        return titleBlock.Contains(bounds) ? RegionKind.Inside : RegionKind.Straddles;
    }

    private static PdfRect TransformUnitSquare(Matrix2D ctm) =>
        TransformBox(0, 0, 1, 1, ctm);

    private static PdfRect ReadFormPageBounds(PRStream formStream, Matrix2D effectiveCtm)
    {
        PdfArray? bbox = formStream.GetAsArray(PdfName.BBOX);
        if (bbox is null || bbox.Size < 4)
        {
            return new PdfRect(1, 1, 0, 0);
        }

        double x1 = bbox.GetAsNumber(0)?.DoubleValue ?? 0;
        double y1 = bbox.GetAsNumber(1)?.DoubleValue ?? 0;
        double x2 = bbox.GetAsNumber(2)?.DoubleValue ?? 0;
        double y2 = bbox.GetAsNumber(3)?.DoubleValue ?? 0;
        return TransformBox(x1, y1, x2, y2, effectiveCtm);
    }

    private static PdfRect ReadShadingPageBounds(PdfDictionary shadingDict, Matrix2D ctm, PdfRect pageBounds)
    {
        PdfArray? bbox = shadingDict.GetAsArray(PdfName.BBOX);
        if (bbox is not null && bbox.Size >= 4)
        {
            double x1 = bbox.GetAsNumber(0)?.DoubleValue ?? 0;
            double y1 = bbox.GetAsNumber(1)?.DoubleValue ?? 0;
            double x2 = bbox.GetAsNumber(2)?.DoubleValue ?? 0;
            double y2 = bbox.GetAsNumber(3)?.DoubleValue ?? 0;
            return TransformBox(x1, y1, x2, y2, ctm);
        }

        return pageBounds;
    }

    private static PdfRect TransformBox(double x1, double y1, double x2, double y2, Matrix2D ctm)
    {
        (double p1x, double p1y) = ctm.TransformPoint(x1, y1);
        (double p2x, double p2y) = ctm.TransformPoint(x2, y1);
        (double p3x, double p3y) = ctm.TransformPoint(x2, y2);
        (double p4x, double p4y) = ctm.TransformPoint(x1, y2);

        double minX = Math.Min(Math.Min(p1x, p2x), Math.Min(p3x, p4x));
        double minY = Math.Min(Math.Min(p1y, p2y), Math.Min(p3y, p4y));
        double maxX = Math.Max(Math.Max(p1x, p2x), Math.Max(p3x, p4x));
        double maxY = Math.Max(Math.Max(p1y, p2y), Math.Max(p3y, p4y));
        return new PdfRect(minX, minY, maxX, maxY);
    }

    private static Matrix2D ReadFormMatrix(PRStream formStream)
    {
        PdfArray? matrix = formStream.GetAsArray(PdfName.MATRIX);
        if (matrix is null || matrix.Size < 6)
        {
            return Matrix2D.Identity;
        }

        return new Matrix2D(
            matrix.GetAsNumber(0)?.DoubleValue ?? 1,
            matrix.GetAsNumber(1)?.DoubleValue ?? 0,
            matrix.GetAsNumber(2)?.DoubleValue ?? 0,
            matrix.GetAsNumber(3)?.DoubleValue ?? 1,
            matrix.GetAsNumber(4)?.DoubleValue ?? 0,
            matrix.GetAsNumber(5)?.DoubleValue ?? 0);
    }

    private static Matrix2D ReadMatrix(IReadOnlyList<PdfObject> operands) => new(
        Num(operands[0]),
        Num(operands[1]),
        Num(operands[2]),
        Num(operands[3]),
        Num(operands[4]),
        Num(operands[5]));

    private static void EmitStraddlingPair(
        PaintTarget target, Matrix2D invCtm, PdfRect outsideClipBounds, Action<PaintTarget> emitOutside, Action<PaintTarget> emitInside)
    {
        WriteOperator(target.Output, [], "q");
        EmitTransformedRectSubpath(target.Output, invCtm, outsideClipBounds);
        EmitTransformedRectSubpath(target.Output, invCtm, target.Context.TitleBlock);
        WriteOperator(target.Output, [], "W*");
        WriteOperator(target.Output, [], "n");
        emitOutside(target with { State = target.State.Clone() });
        WriteOperator(target.Output, [], "Q");

        WriteOperator(target.Output, [], "q");
        EmitTransformedRectSubpath(target.Output, invCtm, target.Context.TitleBlock);
        WriteOperator(target.Output, [], "W");
        WriteOperator(target.Output, [], "n");
        emitInside(target with { State = target.State.Clone() });
        WriteOperator(target.Output, [], "Q");
    }

    private static void EmitTransformedRectSubpath(Stream output, Matrix2D invCtm, PdfRect pageRect)
    {
        (double x0, double y0) = invCtm.TransformPoint(pageRect.MinX, pageRect.MinY);
        (double x1, double y1) = invCtm.TransformPoint(pageRect.MaxX, pageRect.MinY);
        (double x2, double y2) = invCtm.TransformPoint(pageRect.MaxX, pageRect.MaxY);
        (double x3, double y3) = invCtm.TransformPoint(pageRect.MinX, pageRect.MaxY);

        string path = string.Concat(
            FormatPdfCoord(x0), " ", FormatPdfCoord(y0), " m\n",
            FormatPdfCoord(x1), " ", FormatPdfCoord(y1), " l\n",
            FormatPdfCoord(x2), " ", FormatPdfCoord(y2), " l\n",
            FormatPdfCoord(x3), " ", FormatPdfCoord(y3), " l\nh\n");
        byte[] bytes = Encoding.ASCII.GetBytes(path);
        output.Write(bytes, 0, bytes.Length);
    }

    private static string FormatPdfCoord(double value) =>
        Math.Abs(value) < 1e-9 ? "0" : value.ToString("0.#########", CultureInfo.InvariantCulture);

    private static void WriteInlineImage(Stream output, PdfDictionary dict, byte[] samples)
    {
        byte[] bi = Encoding.ASCII.GetBytes("BI\n");
        output.Write(bi, 0, bi.Length);
        foreach (PdfName key in dict.Keys)
        {
            key.ToPdf(null, output);
            output.WriteByte((byte)' ');
            dict.Get(key).ToPdf(null, output);
            output.WriteByte((byte)'\n');
        }

        byte[] id = Encoding.ASCII.GetBytes("ID ");
        output.Write(id, 0, id.Length);
        output.Write(samples, 0, samples.Length);
        byte[] ei = Encoding.ASCII.GetBytes("\nEI\n");
        output.Write(ei, 0, ei.Length);
    }

    private static void WriteOperator(Stream output, IReadOnlyList<PdfObject> operands, string op)
    {
        for (int i = 0; i < operands.Count; i++)
        {
            operands[i].ToPdf(null, output);
            output.WriteByte((byte)' ');
        }

        byte[] opBytes = Encoding.ASCII.GetBytes(op);
        output.Write(opBytes, 0, opBytes.Length);
        output.WriteByte((byte)'\n');
    }

    private static double Num(PdfObject obj) => obj is PdfNumber num ? num.DoubleValue : 0.0;

    private static double Clamp01(double value) => value <= 0.0 ? 0.0 : value >= 1.0 ? 1.0 : value;

    private static bool NearlyEqual(double a, double b) => Math.Abs(a - b) < 1e-6;
}
