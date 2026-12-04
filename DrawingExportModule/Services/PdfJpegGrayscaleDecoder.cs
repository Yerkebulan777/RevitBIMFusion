using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace DrawingExportModule.Services;

internal static class PdfJpegGrayscaleDecoder
{
    internal static (byte[] GrayPixels, int Width, int Height)? TryDecode(byte[] jpegBytes)
    {
        try
        {
            using MemoryStream stream = new(jpegBytes);
            using Bitmap source = new(stream);
            if (source.PixelFormat == PixelFormat.Format24bppRgb)
            {
                return ExtractGrayPixels(source);
            }

            using Bitmap rgb = new(source.Width, source.Height, PixelFormat.Format24bppRgb);
            using (Graphics graphics = Graphics.FromImage(rgb))
            {
                graphics.CompositingMode = CompositingMode.SourceCopy;
                graphics.InterpolationMode = InterpolationMode.NearestNeighbor;
                graphics.DrawImage(source, 0, 0, source.Width, source.Height);
            }

            return ExtractGrayPixels(rgb);
        }
        catch (Exception ex) when (ex is ArgumentException or ExternalException or InvalidOperationException)
        {
            return null;
        }
    }

    private static (byte[] GrayPixels, int Width, int Height) ExtractGrayPixels(Bitmap bitmap)
    {
        int width = bitmap.Width;
        int height = bitmap.Height;
        Rectangle rect = new(0, 0, width, height);
        BitmapData data = bitmap.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);

        try
        {
            int stride = Math.Abs(data.Stride);
            byte[] rowBuffer = new byte[stride];
            byte[] gray = new byte[width * height];
            IntPtr scan0 = data.Scan0;

            for (int y = 0; y < height; y++)
            {
                IntPtr rowPtr = IntPtr.Add(scan0, y * data.Stride);
                Marshal.Copy(rowPtr, rowBuffer, 0, stride);

                int outOffset = y * width;
                for (int x = 0; x < width; x++)
                {
                    int bgrOffset = x * 3;
                    byte b = rowBuffer[bgrOffset];
                    byte g = rowBuffer[bgrOffset + 1];
                    byte r = rowBuffer[bgrOffset + 2];
                    double lum = 0.299 * r + 0.587 * g + 0.114 * b;
                    int rounded = (int)Math.Round(lum);
                    gray[outOffset + x] = rounded <= 0 ? (byte)0 : rounded >= 255 ? (byte)255 : (byte)rounded;
                }
            }

            return (gray, width, height);
        }
        finally
        {
            bitmap.UnlockBits(data);
        }
    }
}
