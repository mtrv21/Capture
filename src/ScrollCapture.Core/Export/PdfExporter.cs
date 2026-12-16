using System.Globalization;
using System.IO.Compression;
using System.Text;
using ScrollCapture.Core.Models;

namespace ScrollCapture.Core.Export;

public enum PdfLayoutMode
{
    PagedA4,
    SingleLongPage
}

/// <summary>
/// Dependency-free PDF 1.4 writer that embeds lossless Flate-compressed RGB image slices.
/// </summary>
public static class PdfExporter
{
    // A4 in PDF points (72 pt = 1 inch)
    private const double A4WidthPt = 595.28;
    private const double A4HeightPt = 841.89;
    private const double MarginPt = 20.0;
    private const double MaxPdfPageDimPt = 14400.0; // PDF viewer practical limit (200 inches)

    public static bool IsVeryLongImage(RawImage image)
    {
        double aspect = (double)image.Height / Math.Max(1, image.Width);
        return aspect > 5.0 || image.Height > 12000;
    }

    public static void Export(RawImage image, Stream output, PdfLayoutMode mode = PdfLayoutMode.PagedA4)
    {
        var slices = BuildSlices(image, mode);
        WritePdfDocument(slices, output, mode);
    }

    public static void Export(RawImage image, string filePath, PdfLayoutMode mode = PdfLayoutMode.PagedA4)
    {
        using var fs = File.Create(filePath);
        Export(image, fs, mode);
    }

    private sealed record PdfSlice(int Width, int Height, byte[] CompressedRgb, double PageWidthPt, double PageHeightPt, double DrawWidthPt, double DrawHeightPt, double OffsetXPt, double OffsetYPt);

    private static List<PdfSlice> BuildSlices(RawImage image, PdfLayoutMode mode)
    {
        var slices = new List<PdfSlice>();

        if (mode == PdfLayoutMode.SingleLongPage)
        {
            double pageW = A4WidthPt;
            double drawW = pageW - 2 * MarginPt;
            double scale = drawW / image.Width;
            double drawH = image.Height * scale;
            double pageH = Math.Min(MaxPdfPageDimPt, drawH + 2 * MarginPt);

            if (drawH + 2 * MarginPt <= MaxPdfPageDimPt)
            {
                slices.Add(new PdfSlice(
                    image.Width,
                    image.Height,
                    CompressRgbSlice(image, 0, image.Height),
                    pageW,
                    pageH,
                    drawW,
                    drawH,
                    MarginPt,
                    MarginPt));
                return slices;
            }
            // Fall through to paged slicing if even scaled single page exceeds 14400pt.
        }

        double contentW = A4WidthPt - 2 * MarginPt;
        double contentH = A4HeightPt - 2 * MarginPt;
        int maxSliceHeightPx = Math.Max(100, (int)Math.Floor(image.Width * (contentH / contentW)));

        for (int y = 0; y < image.Height; y += maxSliceHeightPx)
        {
            int h = Math.Min(maxSliceHeightPx, image.Height - y);
            double drawW = contentW;
            double drawH = h * (contentW / image.Width);
            double offsetY = A4HeightPt - MarginPt - drawH;

            slices.Add(new PdfSlice(
                image.Width,
                h,
                CompressRgbSlice(image, y, h),
                A4WidthPt,
                A4HeightPt,
                drawW,
                drawH,
                MarginPt,
                offsetY));
        }

        return slices;
    }

    private static byte[] CompressRgbSlice(RawImage image, int startRow, int rowCount)
    {
        var rgb = new byte[image.Width * rowCount * 3];
        int dst = 0;
        for (int r = 0; r < rowCount; r++)
        {
            int srcRow = (startRow + r) * image.Stride;
            for (int x = 0; x < image.Width; x++)
            {
                int idx = srcRow + x * 4;
                rgb[dst++] = image.Pixels[idx + 2]; // R
                rgb[dst++] = image.Pixels[idx + 1]; // G
                rgb[dst++] = image.Pixels[idx];     // B
            }
        }

        using var ms = new MemoryStream();
        using (var zlib = new ZLibStream(ms, CompressionLevel.Fastest, leaveOpen: true))
        {
            zlib.Write(rgb, 0, rgb.Length);
        }
        return ms.ToArray();
    }

    private static void WritePdfDocument(List<PdfSlice> slices, Stream output, PdfLayoutMode _)
    {
        // Object layout:
        // 1: Catalog
        // 2: Pages
        // For each slice i (0..N-1):
        //   3 + i*3 + 0: Page
        //   3 + i*3 + 1: Contents stream
        //   3 + i*3 + 2: Image XObject
        var offsets = new List<long> { 0 }; // index 0 unused (xref entry 0)

        void WriteAscii(string text)
        {
            var bytes = Encoding.ASCII.GetBytes(text);
            output.Write(bytes, 0, bytes.Length);
        }

        WriteAscii("%PDF-1.4\n%\xE2\xE3\xCF\xD3\n");

        // 1: Catalog
        offsets.Add(output.Position);
        WriteAscii("1 0 obj\n<< /Type /Catalog /Pages 2 0 R >>\nendobj\n");

        // 2: Pages
        offsets.Add(output.Position);
        var kids = new StringBuilder();
        for (int i = 0; i < slices.Count; i++)
        {
            kids.Append($"{3 + i * 3} 0 R ");
        }
        WriteAscii($"2 0 obj\n<< /Type /Pages /Count {slices.Count} /Kids [ {kids}] >>\nendobj\n");

        for (int i = 0; i < slices.Count; i++)
        {
            var s = slices[i];
            int pageId = 3 + i * 3;
            int contentId = pageId + 1;
            int imageId = pageId + 2;
            string imgName = $"Im{i}";

            string pageW = s.PageWidthPt.ToString("F2", CultureInfo.InvariantCulture);
            string pageH = s.PageHeightPt.ToString("F2", CultureInfo.InvariantCulture);

            // Page object
            offsets.Add(output.Position);
            WriteAscii(
                $"{pageId} 0 obj\n<< /Type /Page /Parent 2 0 R /MediaBox [0 0 {pageW} {pageH}] " +
                $"/Resources << /XObject << /{imgName} {imageId} 0 R >> >> /Contents {contentId} 0 R >>\nendobj\n");

            // Content stream
            string drawW = s.DrawWidthPt.ToString("F2", CultureInfo.InvariantCulture);
            string drawH = s.DrawHeightPt.ToString("F2", CultureInfo.InvariantCulture);
            string offX = s.OffsetXPt.ToString("F2", CultureInfo.InvariantCulture);
            string offY = s.OffsetYPt.ToString("F2", CultureInfo.InvariantCulture);
            string streamCmd = $"q\n{drawW} 0 0 {drawH} {offX} {offY} cm\n/{imgName} Do\nQ\n";
            byte[] streamBytes = Encoding.ASCII.GetBytes(streamCmd);

            offsets.Add(output.Position);
            WriteAscii($"{contentId} 0 obj\n<< /Length {streamBytes.Length} >>\nstream\n");
            output.Write(streamBytes, 0, streamBytes.Length);
            WriteAscii("\nendstream\nendobj\n");

            // Image XObject
            offsets.Add(output.Position);
            WriteAscii(
                $"{imageId} 0 obj\n<< /Type /XObject /Subtype /Image /Width {s.Width} /Height {s.Height} " +
                $"/ColorSpace /DeviceRGB /BitsPerComponent 8 /Filter /FlateDecode /Length {s.CompressedRgb.Length} >>\nstream\n");
            output.Write(s.CompressedRgb, 0, s.CompressedRgb.Length);
            WriteAscii("\nendstream\nendobj\n");
        }

        long xrefPos = output.Position;
        WriteAscii($"xref\n0 {offsets.Count}\n");
        WriteAscii("0000000000 65535 f \n");
        for (int i = 1; i < offsets.Count; i++)
        {
            WriteAscii($"{offsets[i]:D10} 00000 n \n");
        }

        WriteAscii($"trailer\n<< /Size {offsets.Count} /Root 1 0 R >>\nstartxref\n{xrefPos}\n%%EOF\n");
    }
}
