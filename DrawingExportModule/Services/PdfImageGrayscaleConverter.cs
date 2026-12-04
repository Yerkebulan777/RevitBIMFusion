using iTextSharp.text.pdf;

namespace DrawingExportModule.Services;

internal static class PdfImageGrayscaleConverter
{
    private enum ColorKind
    {
        Unsupported,
        Gray,
        Rgb,
        Cmyk,
        Indexed,
    }

    private readonly record struct ResolvedColorSpace(ColorKind Kind, int Channels, ColorKind BaseKind, int BaseChannels, int Hival, byte[]? Lookup);

    private readonly record struct GrayImageSpec(int Width, int Height, int BitsPerComponent, ColorKind Kind, PdfArray? Decode, PdfArray? MaskArray);

    private readonly record struct GrayStreamSpec(byte[] GrayPixels, int Width, int Height, PRIndirectReference? GeneratedSMask);

    private const int MaxColorSpaceDepth = 8;
    private static readonly PdfName InlineGray = new("G");
    private static readonly PdfName InlineRgb = new("RGB");
    private static readonly PdfName InlineCmyk = new("CMYK");
    private static readonly PdfName InlineBpc = new("BPC");
    private static readonly PdfName FilterLzwAbbrev = new("LZW");
    private static readonly PdfName FilterDctAbbrev = new("DCT");
    private static readonly PdfName MatteName = new("Matte");

    internal static double RgbToGray(double r, double g, double b) => Clamp01(0.299 * r + 0.587 * g + 0.114 * b);

    internal static double CmykToGray(double c, double m, double y, double k)
    {
        double r = (1.0 - c) * (1.0 - k);
        double g = (1.0 - m) * (1.0 - k);
        double b = (1.0 - y) * (1.0 - k);
        return RgbToGray(r, g, b);
    }

    internal static bool IsAlreadyGrayscaleOrMask(PdfDictionary imageDict, PdfDictionary? colorSpaceDict)
    {
        PdfBoolean? imageMask = imageDict.GetAsBoolean(PdfName.IMAGEMASK) ?? imageDict.GetAsBoolean(PdfName.IM);
        if (imageMask is { BooleanValue: true })
        {
            return true;
        }

        PdfObject? csObj = imageDict.GetDirectObject(PdfName.COLORSPACE) ?? imageDict.GetDirectObject(PdfName.CS);
        ResolvedColorSpace resolved = ResolveColorSpace(csObj, colorSpaceDict);
        return resolved.Kind == ColorKind.Gray
            || (resolved.Kind == ColorKind.Indexed && resolved.BaseKind == ColorKind.Gray);
    }

    internal static int GetChannelCount(PdfObject? csObj, PdfDictionary? pageColorSpaces, int depth = 0)
    {
        ResolvedColorSpace resolved = ResolveColorSpace(csObj, pageColorSpaces, depth);
        return resolved.Channels;
    }

    internal static bool TryResolveIndexedGray(PdfArray indexedArray, int index, PdfDictionary? pageColorSpaces, out double gray)
    {
        gray = 0.0;
        ResolvedColorSpace resolved = ResolveColorSpace(indexedArray, pageColorSpaces);
        if (resolved.Kind != ColorKind.Indexed || resolved.Lookup is null)
        {
            return false;
        }

        int clampedIndex = index < 0 ? 0 : index > resolved.Hival ? resolved.Hival : index;
        int offset = clampedIndex * resolved.BaseChannels;
        if (offset + resolved.BaseChannels > resolved.Lookup.Length)
        {
            return false;
        }

        if (resolved.BaseKind == ColorKind.Gray)
        {
            gray = resolved.Lookup[offset] / 255.0;
            return true;
        }

        if (resolved.BaseKind == ColorKind.Rgb)
        {
            gray = RgbToGray(resolved.Lookup[offset] / 255.0, resolved.Lookup[offset + 1] / 255.0, resolved.Lookup[offset + 2] / 255.0);
            return true;
        }

        if (resolved.BaseKind == ColorKind.Cmyk)
        {
            gray = CmykToGray(
                resolved.Lookup[offset] / 255.0,
                resolved.Lookup[offset + 1] / 255.0,
                resolved.Lookup[offset + 2] / 255.0,
                resolved.Lookup[offset + 3] / 255.0);
            return true;
        }

        return false;
    }

    internal static PRIndirectReference? TryConvertImageXObject(PdfReader reader, PRStream sourceStream, PdfDictionary? pageColorSpaces, JpegGrayscaleDecoder? jpegDecoder)
    {
        if (IsAlreadyGrayscaleOrMask(sourceStream, pageColorSpaces))
        {
            return null;
        }

        PdfObject? csObj = sourceStream.GetDirectObject(PdfName.COLORSPACE);
        ResolvedColorSpace resolved = ResolveColorSpace(csObj, pageColorSpaces);

        if (resolved.Kind == ColorKind.Indexed)
        {
            return TryConvertIndexedImage(reader, sourceStream, resolved);
        }

        if (resolved.Kind is not ColorKind.Rgb and not ColorKind.Cmyk)
        {
            return null;
        }

        if (IsDctEncoded(sourceStream, out byte[]? dctBytes))
        {
            return TryConvertDctImage(reader, sourceStream, dctBytes!, resolved, jpegDecoder);
        }

        return HasSupportedFilter(sourceStream) ? TryConvertDecodedImage(reader, sourceStream, resolved) : null;
    }

    internal static (PdfDictionary Dict, byte[] Samples)? TryConvertInlineImage(
        PdfDictionary imageDict, byte[] rawSamples, PdfDictionary? pageColorSpaces, JpegGrayscaleDecoder? jpegDecoder)
    {
        if (IsAlreadyGrayscaleOrMask(imageDict, pageColorSpaces))
        {
            return null;
        }

        PdfObject? csObj = imageDict.GetDirectObject(PdfName.COLORSPACE) ?? imageDict.GetDirectObject(PdfName.CS);
        ResolvedColorSpace resolved = ResolveColorSpace(csObj, pageColorSpaces);
        int width = (imageDict.GetAsNumber(PdfName.WIDTH) ?? imageDict.GetAsNumber(PdfName.W))?.IntValue ?? 0;
        int height = (imageDict.GetAsNumber(PdfName.HEIGHT) ?? imageDict.GetAsNumber(PdfName.H))?.IntValue ?? 0;
        int bpc = (imageDict.GetAsNumber(PdfName.BITSPERCOMPONENT) ?? imageDict.GetAsNumber(InlineBpc))?.IntValue ?? 8;

        if (width <= 0 || height <= 0)
        {
            return null;
        }

        if (resolved.Kind == ColorKind.Indexed)
        {
            byte[]? grayLookup = ConvertPaletteToGray(resolved);
            if (grayLookup is null)
            {
                return null;
            }

            PdfDictionary indexedDict = CloneInlineDictForIndexed(imageDict);
            indexedDict.Put(PdfName.CS, new PdfArray
            {
                PdfName.I,
                InlineGray,
                new PdfNumber(resolved.Hival),
                new PdfString(grayLookup),
            });
            return (indexedDict, rawSamples);
        }

        if (resolved.Kind is not ColorKind.Rgb and not ColorKind.Cmyk)
        {
            return null;
        }

        PdfArray? decode = imageDict.GetAsArray(PdfName.DECODE) ?? imageDict.GetAsArray(PdfName.D);
        PdfObject? rawFilter = imageDict.GetDirectObject(PdfName.FILTER) ?? imageDict.GetDirectObject(PdfName.F);
        PdfObject? rawDecodeParms = imageDict.GetDirectObject(PdfName.DECODEPARMS) ?? imageDict.GetDirectObject(PdfName.DP);

        if (TryGetInlineDctBytes(rawSamples, rawFilter, rawDecodeParms, out byte[]? dctBytes))
        {
            byte[]? dctGray = DecodeDctToGrayPixels(dctBytes!, width, height, resolved.Kind, decode, jpegDecoder);
            if (dctGray is null)
            {
                return null;
            }

            PdfDictionary dctGrayDict = BuildCleanInlineDict(imageDict, width, height, 8);
            dctGrayDict.Put(PdfName.CS, InlineGray);
            return (dctGrayDict, dctGray);
        }

        byte[]? decodedSamples = TryDecodeInlineSamples(rawSamples, rawFilter, rawDecodeParms);
        if (decodedSamples is null)
        {
            return null;
        }

        GrayImageSpec spec = new(width, height, bpc, resolved.Kind, decode, MaskArray: null);
        byte[]? graySamples = ConvertSamplesToGray(decodedSamples, spec, out _);
        if (graySamples is null)
        {
            return null;
        }

        PdfDictionary grayDict = BuildCleanInlineDict(imageDict, width, height, 8);
        grayDict.Put(PdfName.CS, InlineGray);
        return (grayDict, graySamples);
    }

    private static PRIndirectReference? TryConvertIndexedImage(PdfReader reader, PRStream sourceStream, ResolvedColorSpace resolved)
    {
        byte[]? grayLookup = ConvertPaletteToGray(resolved);
        if (grayLookup is null)
        {
            return null;
        }

        PRStream clone = new(sourceStream, null);
        clone.Put(PdfName.COLORSPACE, new PdfArray
        {
            PdfName.INDEXED,
            PdfName.DEVICEGRAY,
            new PdfNumber(resolved.Hival),
            new PdfString(grayLookup),
        });
        return reader.AddPdfObject(clone);
    }

    private static PRIndirectReference? TryConvertDctImage(
        PdfReader reader, PRStream sourceStream, byte[] jpegBytes, ResolvedColorSpace resolved, JpegGrayscaleDecoder? jpegDecoder)
    {
        int width = sourceStream.GetAsNumber(PdfName.WIDTH)?.IntValue ?? 0;
        int height = sourceStream.GetAsNumber(PdfName.HEIGHT)?.IntValue ?? 0;
        if (width <= 0 || height <= 0)
        {
            return null;
        }

        PdfArray? decode = sourceStream.GetAsArray(PdfName.DECODE);
        byte[]? grayPixels = DecodeDctToGrayPixels(jpegBytes, width, height, resolved.Kind, decode, jpegDecoder);
        if (grayPixels is null)
        {
            return null;
        }

        GrayStreamSpec streamSpec = new(grayPixels, width, height, GeneratedSMask: null);
        PRStream grayStream = BuildGrayImageStream(reader, sourceStream, streamSpec);
        return reader.AddPdfObject(grayStream);
    }

    private static byte[]? DecodeDctToGrayPixels(
        byte[] jpegBytes, int width, int height, ColorKind kind, PdfArray? decode, JpegGrayscaleDecoder? jpegDecoder)
    {
        if (jpegDecoder is null)
        {
            return null;
        }

        (byte[] GrayPixels, int Width, int Height)? decoded = jpegDecoder(jpegBytes);
        if (decoded is not { } result)
        {
            return null;
        }

        if (result.Width != width || result.Height != height || result.GrayPixels.Length != width * height)
        {
            return null;
        }

        if (kind == ColorKind.Rgb && IsInvertedRgbDecode(decode))
        {
            byte[] inverted = new byte[result.GrayPixels.Length];
            for (int i = 0; i < inverted.Length; i++)
            {
                inverted[i] = (byte)(255 - result.GrayPixels[i]);
            }

            return inverted;
        }

        return result.GrayPixels;
    }

    private static bool IsInvertedRgbDecode(PdfArray? decode)
    {
        if (decode is null || decode.Size < 6)
        {
            return false;
        }

        for (int ch = 0; ch < 3; ch++)
        {
            double dMin = decode.GetAsNumber(ch * 2)?.DoubleValue ?? 0.0;
            double dMax = decode.GetAsNumber(ch * 2 + 1)?.DoubleValue ?? 1.0;
            if (dMin <= dMax)
            {
                return false;
            }
        }

        return true;
    }

    private static PRIndirectReference? TryConvertDecodedImage(PdfReader reader, PRStream sourceStream, ResolvedColorSpace resolved)
    {
        int width = sourceStream.GetAsNumber(PdfName.WIDTH)?.IntValue ?? 0;
        int height = sourceStream.GetAsNumber(PdfName.HEIGHT)?.IntValue ?? 0;
        int bpc = sourceStream.GetAsNumber(PdfName.BITSPERCOMPONENT)?.IntValue ?? 8;
        if (width <= 0 || height <= 0)
        {
            return null;
        }

        byte[] decoded = PdfReader.GetStreamBytes(sourceStream);
        PdfArray? decode = sourceStream.GetAsArray(PdfName.DECODE);
        PdfArray? maskArray = sourceStream.GetAsArray(PdfName.MASK);
        GrayImageSpec spec = new(width, height, bpc, resolved.Kind, decode, maskArray);
        byte[]? grayPixels = ConvertSamplesToGray(decoded, spec, out byte[]? sMaskPixels);
        if (grayPixels is null)
        {
            return null;
        }

        PRIndirectReference? generatedSMask = null;
        if (sMaskPixels is not null)
        {
            PRStream sMaskStream = new(reader, sMaskPixels);
            sMaskStream.Put(PdfName.TYPE, PdfName.XOBJECT);
            sMaskStream.Put(PdfName.SUBTYPE, PdfName.IMAGE);
            sMaskStream.Put(PdfName.WIDTH, new PdfNumber(width));
            sMaskStream.Put(PdfName.HEIGHT, new PdfNumber(height));
            sMaskStream.Put(PdfName.COLORSPACE, PdfName.DEVICEGRAY);
            sMaskStream.Put(PdfName.BITSPERCOMPONENT, new PdfNumber(8));
            generatedSMask = reader.AddPdfObject(sMaskStream);
        }

        GrayStreamSpec streamSpec = new(grayPixels, width, height, generatedSMask);
        PRStream grayStream = BuildGrayImageStream(reader, sourceStream, streamSpec);
        return reader.AddPdfObject(grayStream);
    }

    private static PRStream BuildGrayImageStream(PdfReader reader, PRStream sourceStream, GrayStreamSpec spec)
    {
        PRStream grayStream = new(reader, spec.GrayPixels);
        grayStream.Put(PdfName.TYPE, PdfName.XOBJECT);
        grayStream.Put(PdfName.SUBTYPE, PdfName.IMAGE);
        grayStream.Put(PdfName.WIDTH, new PdfNumber(spec.Width));
        grayStream.Put(PdfName.HEIGHT, new PdfNumber(spec.Height));
        grayStream.Put(PdfName.COLORSPACE, PdfName.DEVICEGRAY);
        grayStream.Put(PdfName.BITSPERCOMPONENT, new PdfNumber(8));

        CopyEntryIfPresent(sourceStream, grayStream, PdfName.INTERPOLATE);
        CopyEntryIfPresent(sourceStream, grayStream, PdfName.INTENT);

        if (spec.GeneratedSMask is not null)
        {
            grayStream.Put(PdfName.SMASK, spec.GeneratedSMask);
        }
        else
        {
            if (sourceStream.GetAsStream(PdfName.MASK) is not null)
            {
                CopyEntryIfPresent(sourceStream, grayStream, PdfName.MASK);
            }

            AttachConvertedSMask(reader, sourceStream, grayStream);
        }

        return grayStream;
    }

    private static void AttachConvertedSMask(PdfReader reader, PRStream sourceStream, PRStream grayStream)
    {
        PdfObject? rawSMask = sourceStream.Get(PdfName.SMASK);
        if (rawSMask is null)
        {
            return;
        }

        if (sourceStream.GetAsStream(PdfName.SMASK) is PRStream sMaskStream
            && sMaskStream.GetAsArray(MatteName) is PdfArray matte
            && matte.Size is 3 or 4)
        {
            double grayMatte = matte.Size == 3
                ? RgbToGray(
                    Clamp01(matte.GetAsNumber(0)?.DoubleValue ?? 0.0),
                    Clamp01(matte.GetAsNumber(1)?.DoubleValue ?? 0.0),
                    Clamp01(matte.GetAsNumber(2)?.DoubleValue ?? 0.0))
                : CmykToGray(
                    Clamp01(matte.GetAsNumber(0)?.DoubleValue ?? 0.0),
                    Clamp01(matte.GetAsNumber(1)?.DoubleValue ?? 0.0),
                    Clamp01(matte.GetAsNumber(2)?.DoubleValue ?? 0.0),
                    Clamp01(matte.GetAsNumber(3)?.DoubleValue ?? 0.0));

            PRStream sMaskCopy = new(sMaskStream, null);
            sMaskCopy.Put(MatteName, new PdfArray { new PdfNumber((float)grayMatte) });
            grayStream.Put(PdfName.SMASK, reader.AddPdfObject(sMaskCopy));
            return;
        }

        grayStream.Put(PdfName.SMASK, rawSMask);
    }

    private static void CopyEntryIfPresent(PdfDictionary source, PdfDictionary target, PdfName key)
    {
        PdfObject? value = source.Get(key);
        if (value is not null)
        {
            target.Put(key, value);
        }
    }

    private static PdfDictionary CloneInlineDictForIndexed(PdfDictionary source)
    {
        PdfDictionary target = new();
        foreach (PdfName key in source.Keys)
        {
            if (key.Equals(PdfName.CS) || key.Equals(PdfName.COLORSPACE))
            {
                continue;
            }

            target.Put(key, source.Get(key));
        }

        return target;
    }

    private static PdfDictionary BuildCleanInlineDict(PdfDictionary source, int width, int height, int bpc)
    {
        PdfDictionary target = new();
        foreach (PdfName key in source.Keys)
        {
            if (key.Equals(PdfName.F) || key.Equals(PdfName.FILTER)
                || key.Equals(PdfName.DP) || key.Equals(PdfName.DECODEPARMS)
                || key.Equals(PdfName.CS) || key.Equals(PdfName.COLORSPACE)
                || key.Equals(PdfName.D) || key.Equals(PdfName.DECODE)
                || key.Equals(PdfName.W) || key.Equals(PdfName.WIDTH)
                || key.Equals(PdfName.H) || key.Equals(PdfName.HEIGHT)
                || key.Equals(InlineBpc) || key.Equals(PdfName.BITSPERCOMPONENT))
            {
                continue;
            }

            target.Put(key, source.Get(key));
        }

        target.Put(PdfName.W, new PdfNumber(width));
        target.Put(PdfName.H, new PdfNumber(height));
        target.Put(InlineBpc, new PdfNumber(bpc));
        return target;
    }

    private static byte[]? ConvertPaletteToGray(ResolvedColorSpace resolved)
    {
        if (resolved.Lookup is null || resolved.BaseKind is not ColorKind.Rgb and not ColorKind.Cmyk)
        {
            return null;
        }

        int channels = resolved.BaseChannels;
        int entryCount = resolved.Hival + 1;
        if (resolved.Lookup.Length < entryCount * channels)
        {
            return null;
        }

        byte[] grayLookup = new byte[entryCount];
        for (int i = 0; i < entryCount; i++)
        {
            int offset = i * channels;
            double gray = resolved.BaseKind == ColorKind.Rgb
                ? RgbToGray(resolved.Lookup[offset] / 255.0, resolved.Lookup[offset + 1] / 255.0, resolved.Lookup[offset + 2] / 255.0)
                : CmykToGray(
                    resolved.Lookup[offset] / 255.0,
                    resolved.Lookup[offset + 1] / 255.0,
                    resolved.Lookup[offset + 2] / 255.0,
                    resolved.Lookup[offset + 3] / 255.0);
            grayLookup[i] = ToByte(gray);
        }

        return grayLookup;
    }

    private static byte[]? ConvertSamplesToGray(byte[] samples, GrayImageSpec spec, out byte[]? sMaskPixels)
    {
        sMaskPixels = null;
        int channels = spec.Kind == ColorKind.Cmyk ? 4 : 3;
        if (spec.BitsPerComponent is not 1 and not 2 and not 4 and not 8 and not 16)
        {
            return null;
        }

        long bitsPerRow = (long)spec.Width * channels * spec.BitsPerComponent;
        long rowBytesLong = (bitsPerRow + 7) / 8;
        long totalPixels = (long)spec.Width * spec.Height;
        long requiredBytes = rowBytesLong * spec.Height;
        if (totalPixels <= 0 || totalPixels > int.MaxValue || rowBytesLong > int.MaxValue || samples.Length < requiredBytes)
        {
            return null;
        }

        int rowBytes = (int)rowBytesLong;
        (double Min, double Max)[] decodeRanges = ReadDecodeRanges(spec.Decode, channels);
        (int Min, int Max)[]? colorKey = ReadColorKeyMask(spec.MaskArray, channels);
        if (colorKey is not null)
        {
            sMaskPixels = new byte[(int)totalPixels];
        }

        byte[] gray = new byte[(int)totalPixels];
        int maxSample = (1 << spec.BitsPerComponent) - 1;
        double[] c = new double[channels];

        for (int y = 0; y < spec.Height; y++)
        {
            int rowStart = y * rowBytes;
            int bitPos = 0;
            for (int x = 0; x < spec.Width; x++)
            {
                bool masked = colorKey is not null;
                for (int ch = 0; ch < channels; ch++)
                {
                    int raw = ReadSampleBits(samples, rowStart, bitPos, spec.BitsPerComponent);
                    bitPos += spec.BitsPerComponent;
                    if (colorKey is not null && (raw < colorKey[ch].Min || raw > colorKey[ch].Max))
                    {
                        masked = false;
                    }

                    double t = raw / (double)maxSample;
                    (double dMin, double dMax) = decodeRanges[ch];
                    c[ch] = Clamp01(dMin + t * (dMax - dMin));
                }

                int pixelIndex = y * spec.Width + x;
                double lum = spec.Kind == ColorKind.Rgb
                    ? RgbToGray(c[0], c[1], c[2])
                    : CmykToGray(c[0], c[1], c[2], c[3]);
                gray[pixelIndex] = ToByte(lum);
                if (sMaskPixels is not null)
                {
                    sMaskPixels[pixelIndex] = masked ? (byte)0 : (byte)255;
                }
            }
        }

        return gray;
    }

    private static int ReadSampleBits(byte[] buffer, int rowStart, int bitOffset, int bpc)
    {
        if (bpc == 8)
        {
            return buffer[rowStart + (bitOffset >> 3)];
        }

        if (bpc == 16)
        {
            int idx = rowStart + (bitOffset >> 3);
            return (buffer[idx] << 8) | buffer[idx + 1];
        }

        int byteIndex = rowStart + (bitOffset >> 3);
        int shift = 8 - bpc - (bitOffset & 7);
        int mask = (1 << bpc) - 1;
        return (buffer[byteIndex] >> shift) & mask;
    }

    private static (double Min, double Max)[] ReadDecodeRanges(PdfArray? decode, int channels)
    {
        var ranges = new (double Min, double Max)[channels];
        for (int i = 0; i < channels; i++)
        {
            ranges[i] = (0.0, 1.0);
        }

        if (decode is null || decode.Size < channels * 2)
        {
            return ranges;
        }

        for (int i = 0; i < channels; i++)
        {
            double dMin = decode.GetAsNumber(i * 2)?.DoubleValue ?? 0.0;
            double dMax = decode.GetAsNumber(i * 2 + 1)?.DoubleValue ?? 1.0;
            ranges[i] = (dMin, dMax);
        }

        return ranges;
    }

    private static (int Min, int Max)[]? ReadColorKeyMask(PdfArray? maskArray, int channels)
    {
        if (maskArray is null || maskArray.Size < channels * 2)
        {
            return null;
        }

        var ranges = new (int Min, int Max)[channels];
        for (int i = 0; i < channels; i++)
        {
            int min = maskArray.GetAsNumber(i * 2)?.IntValue ?? 0;
            int max = maskArray.GetAsNumber(i * 2 + 1)?.IntValue ?? min;
            ranges[i] = (min, max);
        }

        return ranges;
    }

    private static bool TryGetInlineDctBytes(byte[] rawSamples, PdfObject? rawFilter, PdfObject? rawDecodeParms, out byte[]? dctBytes)
    {
        dctBytes = null;
        if (rawFilter is null)
        {
            return false;
        }

        if (rawFilter is PdfName single)
        {
            PdfName normalized = NormalizeFilterName(single);
            if (!normalized.Equals(PdfName.DCTDECODE))
            {
                return false;
            }

            dctBytes = rawSamples;
            return true;
        }

        if (rawFilter is not PdfArray filters || filters.Size == 0)
        {
            return false;
        }

        PdfName? last = filters.GetAsName(filters.Size - 1);
        if (last is null || !NormalizeFilterName(last).Equals(PdfName.DCTDECODE))
        {
            return false;
        }

        if (filters.Size == 1)
        {
            dctBytes = rawSamples;
            return true;
        }

        PdfDictionary outerDict = new();
        PdfArray outerFilters = new();
        for (int i = 0; i < filters.Size - 1; i++)
        {
            if (filters.GetAsName(i) is not PdfName outerFilter || !IsSupportedDecodedFilter(outerFilter))
            {
                return false;
            }

            outerFilters.Add(NormalizeFilterName(outerFilter));
        }

        outerDict.Put(PdfName.FILTER, outerFilters);
        if (rawDecodeParms is PdfArray parms && parms.Size >= filters.Size - 1)
        {
            PdfArray outerParms = new();
            for (int i = 0; i < filters.Size - 1; i++)
            {
                outerParms.Add(parms[i]);
            }

            outerDict.Put(PdfName.DECODEPARMS, outerParms);
        }

        dctBytes = TryDecodeBytesSafely(rawSamples, outerDict);
        return dctBytes is not null;
    }

    private static byte[]? TryDecodeInlineSamples(byte[] rawSamples, PdfObject? rawFilter, PdfObject? rawDecodeParms)
    {
        if (rawFilter is null)
        {
            return rawSamples;
        }

        PdfDictionary decodeDict = new();
        if (rawFilter is PdfName single)
        {
            if (!IsSupportedDecodedFilter(single))
            {
                return null;
            }

            decodeDict.Put(PdfName.FILTER, NormalizeFilterName(single));
        }
        else if (rawFilter is PdfArray filters && filters.Size > 0)
        {
            PdfArray normalizedFilters = new();
            for (int i = 0; i < filters.Size; i++)
            {
                if (filters.GetAsName(i) is not PdfName filter || !IsSupportedDecodedFilter(filter))
                {
                    return null;
                }

                normalizedFilters.Add(NormalizeFilterName(filter));
            }

            decodeDict.Put(PdfName.FILTER, normalizedFilters);
        }
        else
        {
            return null;
        }

        if (rawDecodeParms is not null)
        {
            decodeDict.Put(PdfName.DECODEPARMS, rawDecodeParms);
        }

        return TryDecodeBytesSafely(rawSamples, decodeDict);
    }

    private static byte[]? TryDecodeBytesSafely(byte[] rawSamples, PdfDictionary decodeDict)
    {
        try
        {
            return PdfReader.DecodeBytes(rawSamples, decodeDict);
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or ArgumentException)
        {
            return null;
        }
    }

    private static PdfName NormalizeFilterName(PdfName filter)
    {
        if (filter.Equals(PdfName.FL))
        {
            return PdfName.FLATEDECODE;
        }

        if (filter.Equals(FilterLzwAbbrev))
        {
            return PdfName.LZWDECODE;
        }

        if (filter.Equals(PdfName.RL))
        {
            return PdfName.RUNLENGTHDECODE;
        }

        if (filter.Equals(PdfName.A85))
        {
            return PdfName.ASCII85DECODE;
        }

        if (filter.Equals(PdfName.AHX))
        {
            return PdfName.ASCIIHEXDECODE;
        }

        return filter.Equals(FilterDctAbbrev) ? PdfName.DCTDECODE : filter;
    }

    private static bool IsDctEncoded(PRStream stream, out byte[]? jpegBytes)
    {
        jpegBytes = null;
        PdfObject? filterObj = stream.GetDirectObject(PdfName.FILTER);
        if (filterObj is PdfName singleFilter)
        {
            if (!NormalizeFilterName(singleFilter).Equals(PdfName.DCTDECODE))
            {
                return false;
            }

            jpegBytes = PdfReader.GetStreamBytesRaw(stream);
            return true;
        }

        if (filterObj is not PdfArray filters || filters.Size == 0)
        {
            return false;
        }

        if (filters.GetAsName(filters.Size - 1) is not PdfName last || !NormalizeFilterName(last).Equals(PdfName.DCTDECODE))
        {
            return false;
        }

        if (filters.Size == 1)
        {
            jpegBytes = PdfReader.GetStreamBytesRaw(stream);
            return true;
        }

        PdfDictionary outerDict = new();
        PdfArray outerFilters = new();
        for (int i = 0; i < filters.Size - 1; i++)
        {
            if (filters.GetAsName(i) is not PdfName outerFilter || !IsSupportedDecodedFilter(outerFilter))
            {
                return false;
            }

            outerFilters.Add(NormalizeFilterName(outerFilter));
        }

        outerDict.Put(PdfName.FILTER, outerFilters);
        if (stream.GetDirectObject(PdfName.DECODEPARMS) is PdfArray decodeParms && decodeParms.Size >= filters.Size - 1)
        {
            PdfArray outerParms = new();
            for (int i = 0; i < filters.Size - 1; i++)
            {
                outerParms.Add(decodeParms[i]);
            }

            outerDict.Put(PdfName.DECODEPARMS, outerParms);
        }

        jpegBytes = TryDecodeBytesSafely(PdfReader.GetStreamBytesRaw(stream), outerDict);
        return jpegBytes is not null;
    }

    private static bool HasSupportedFilter(PRStream stream)
    {
        PdfObject? filterObj = stream.GetDirectObject(PdfName.FILTER);
        if (filterObj is null)
        {
            return true;
        }

        if (filterObj is PdfName single)
        {
            return IsSupportedDecodedFilter(single);
        }

        if (filterObj is PdfArray arr)
        {
            for (int i = 0; i < arr.Size; i++)
            {
                if (arr.GetAsName(i) is not PdfName f || !IsSupportedDecodedFilter(f))
                {
                    return false;
                }
            }

            return true;
        }

        return false;
    }

    private static bool IsSupportedDecodedFilter(PdfName filter) =>
        filter.Equals(PdfName.FLATEDECODE) || filter.Equals(PdfName.FL)
        || filter.Equals(PdfName.LZWDECODE) || filter.Equals(FilterLzwAbbrev)
        || filter.Equals(PdfName.RUNLENGTHDECODE) || filter.Equals(PdfName.RL)
        || filter.Equals(PdfName.ASCII85DECODE) || filter.Equals(PdfName.A85)
        || filter.Equals(PdfName.ASCIIHEXDECODE) || filter.Equals(PdfName.AHX);

    private static ResolvedColorSpace ResolveColorSpace(PdfObject? csObj, PdfDictionary? pageColorSpaces, int depth = 0)
    {
        if (depth >= MaxColorSpaceDepth)
        {
            return new(ColorKind.Unsupported, 0, ColorKind.Unsupported, 0, 0, null);
        }

        if (csObj is PdfName name)
        {
            if (IsDeviceGrayName(name))
            {
                return new(ColorKind.Gray, 1, ColorKind.Gray, 1, 0, null);
            }

            if (IsDeviceRgbName(name))
            {
                return new(ColorKind.Rgb, 3, ColorKind.Rgb, 3, 0, null);
            }

            if (IsDeviceCmykName(name))
            {
                return new(ColorKind.Cmyk, 4, ColorKind.Cmyk, 4, 0, null);
            }

            PdfObject? resourceEntry = pageColorSpaces?.GetDirectObject(name);
            return resourceEntry is not null
                ? ResolveColorSpace(resourceEntry, pageColorSpaces, depth + 1)
                : new(ColorKind.Unsupported, 0, ColorKind.Unsupported, 0, 0, null);
        }

        if (csObj is not PdfArray array || array.Size == 0 || array.GetAsName(0) is not PdfName csType)
        {
            return new(ColorKind.Unsupported, 0, ColorKind.Unsupported, 0, 0, null);
        }

        if (csType.Equals(PdfName.CALGRAY))
        {
            return new(ColorKind.Gray, 1, ColorKind.Gray, 1, 0, null);
        }

        if (csType.Equals(PdfName.CALRGB))
        {
            return new(ColorKind.Rgb, 3, ColorKind.Rgb, 3, 0, null);
        }

        if (csType.Equals(PdfName.ICCBASED) && array.Size >= 2 && array.GetAsStream(1) is PRStream iccStream)
        {
            int n = iccStream.GetAsNumber(PdfName.N)?.IntValue ?? 0;
            return n switch
            {
                1 => new(ColorKind.Gray, 1, ColorKind.Gray, 1, 0, null),
                3 => new(ColorKind.Rgb, 3, ColorKind.Rgb, 3, 0, null),
                4 => new(ColorKind.Cmyk, 4, ColorKind.Cmyk, 4, 0, null),
                _ => new(ColorKind.Unsupported, 0, ColorKind.Unsupported, 0, 0, null),
            };
        }

        if ((csType.Equals(PdfName.INDEXED) || csType.Equals(PdfName.I)) && array.Size >= 4)
        {
            ResolvedColorSpace baseCs = ResolveColorSpace(array.GetDirectObject(1), pageColorSpaces, depth + 1);
            int hival = array.GetAsNumber(2)?.IntValue ?? -1;
            byte[]? lookup = ReadLookupBytes(array.GetDirectObject(3));
            if (hival >= 0 && lookup is not null && baseCs.Kind is ColorKind.Gray or ColorKind.Rgb or ColorKind.Cmyk)
            {
                return new(ColorKind.Indexed, 1, baseCs.Kind, baseCs.Channels, hival, lookup);
            }
        }

        return new(ColorKind.Unsupported, 0, ColorKind.Unsupported, 0, 0, null);
    }

    private static byte[]? ReadLookupBytes(PdfObject? lookupObj) => lookupObj switch
    {
        PdfString str => str.GetOriginalBytes(),
        PRStream stream => PdfReader.GetStreamBytes(stream),
        _ => null,
    };

    private static bool IsDeviceGrayName(PdfName name) => name.Equals(PdfName.DEVICEGRAY) || name.Equals(InlineGray);

    private static bool IsDeviceRgbName(PdfName name) => name.Equals(PdfName.DEVICERGB) || name.Equals(InlineRgb);

    private static bool IsDeviceCmykName(PdfName name) => name.Equals(PdfName.DEVICECMYK) || name.Equals(InlineCmyk);

    private static double Clamp01(double value) => value <= 0.0 ? 0.0 : value >= 1.0 ? 1.0 : value;

    private static byte ToByte(double gray01)
    {
        int rounded = (int)Math.Round(Clamp01(gray01) * 255.0);
        return rounded <= 0 ? (byte)0 : rounded >= 255 ? (byte)255 : (byte)rounded;
    }
}
