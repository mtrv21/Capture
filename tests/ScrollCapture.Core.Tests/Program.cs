using System.Text;
using ScrollCapture.Core.Export;
using ScrollCapture.Core.Models;
using ScrollCapture.Core.Stitching;

int passed = 0;

void Assert(bool condition, string message)
{
    if (!condition) throw new Exception($"Assertion failed: {message}");
}

RawImage MakePatternCanvas(int width, int totalHeight)
{
    var pixels = new byte[width * totalHeight * 4];
    for (int y = 0; y < totalHeight; y++)
    {
        for (int x = 0; x < width; x++)
        {
            int idx = (y * width + x) * 4;
            // Unique non-repeating row pattern
            pixels[idx] = (byte)((y * 7 + x) % 251);
            pixels[idx + 1] = (byte)((y * 13 + x * 3) % 251);
            pixels[idx + 2] = (byte)((y * 29 + (y / 17) * 41) % 251);
            pixels[idx + 3] = 255;
        }
    }
    return new RawImage(width, totalHeight, pixels);
}

// Test 1: Standard 3-frame vertical stitch
{
    var full = MakePatternCanvas(300, 600);
    var f1 = full.Crop(new PixelRect(0, 0, 300, 300));
    var f2 = full.Crop(new PixelRect(0, 150, 300, 300));
    var f3 = full.Crop(new PixelRect(0, 300, 300, 300));

    var stitcher = new ImageStitcher();
    Assert(stitcher.AddFrame(f1) == FrameStitchOutcome.Initial, "Frame 1 should be accepted");
    Assert(stitcher.AddFrame(f1) == FrameStitchOutcome.DuplicateSkipped, "Duplicate frame 1 should be skipped");
    Assert(stitcher.AddFrame(f2) == FrameStitchOutcome.Stitched, "Frame 2 should be stitched");
    Assert(stitcher.AddFrame(f3) == FrameStitchOutcome.Stitched, "Frame 3 should be stitched");

    // Verify fast jump with no overlap does NOT blindly append entire frame
    var jumped = MakePatternCanvas(300, 300);
    Assert(stitcher.AddFrame(jumped) == FrameStitchOutcome.NoOverlapSkipped, "Unmatched jump must be skipped");
    Assert(stitcher.CurrentHeight == 600, $"Expected height to remain 600 after unmatched jump, got {stitcher.CurrentHeight}");
    Assert(stitcher.UnmatchedJumps == 1, "Expected 1 unmatched jump recorded");

    var result = stitcher.BuildResult()!;
    Assert(result.Image.Width == 300, $"Expected width 300, got {result.Image.Width}");
    Assert(result.Image.Height == 600, $"Expected height 600, got {result.Image.Height}");
    Assert(result.UnmatchedJumps == 1, $"Expected 1 unmatched jump, got {result.UnmatchedJumps}");
    Assert(result.Image.ComputeMeanDiff(full) < 0.01, "Stitched image must match original canvas");
    passed++;
    Console.WriteLine("[PASS] Test 1: Standard 3-frame vertical stitch + duplicate skip");
}

// Test 2: Sticky top header (40px) + sticky bottom footer (20px) + moving scrollbar
{
    int w = 320;
    int viewH = 260;
    int stickyTop = 40;
    int stickyBottom = 20;
    int scrollBandH = viewH - stickyTop - stickyBottom; // 200
    var body = MakePatternCanvas(w, 500);

    RawImage MakeViewport(int scrollOffset, int thumbY)
    {
        var buf = new byte[w * viewH * 4];
        for (int y = 0; y < viewH; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int dst = (y * w + x) * 4;
                if (y < stickyTop)
                {
                    buf[dst] = 30; buf[dst + 1] = 40; buf[dst + 2] = 60; buf[dst + 3] = 255;
                }
                else if (y >= viewH - stickyBottom)
                {
                    buf[dst] = 20; buf[dst + 1] = 20; buf[dst + 2] = 25; buf[dst + 3] = 255;
                }
                else
                {
                    int bodyY = scrollOffset + (y - stickyTop);
                    int src = (bodyY * body.Stride) + x * 4;
                    buf[dst] = body.Pixels[src];
                    buf[dst + 1] = body.Pixels[src + 1];
                    buf[dst + 2] = body.Pixels[src + 2];
                    buf[dst + 3] = 255;
                }

                // Moving scrollbar in rightmost 16px
                if (x >= w - 16 && y >= stickyTop && y < viewH - stickyBottom)
                {
                    bool inThumb = y >= thumbY && y < thumbY + 30;
                    buf[dst] = inThumb ? (byte)200 : (byte)45;
                    buf[dst + 1] = inThumb ? (byte)200 : (byte)45;
                    buf[dst + 2] = inThumb ? (byte)200 : (byte)45;
                }
            }
        }
        return new RawImage(w, viewH, buf);
    }

    var stitcher = new ImageStitcher();
    stitcher.AddFrame(MakeViewport(0, 50));
    stitcher.AddFrame(MakeViewport(100, 90));
    stitcher.AddFrame(MakeViewport(200, 130));

    var res = stitcher.BuildResult()!;
    int expectedH = stickyTop + (scrollBandH + 200) + stickyBottom; // 40 + 400 + 20 = 460
    Assert(res.StickyChromeDetected, "Sticky chrome should be detected");
    Assert(res.Image.Height == expectedH, $"Expected sticky height {expectedH}, got {res.Image.Height}");
    Assert(res.UnmatchedJumps == 0, "Sticky stitch should have 0 unmatched jumps");
    passed++;
    Console.WriteLine("[PASS] Test 2: Sticky header/footer + moving scrollbar stitch");
}

// Test 3: PDF Exporter (Paged A4 + Single Long Page)
{
    var img = MakePatternCanvas(400, 1400);
    using var msPaged = new MemoryStream();
    PdfExporter.Export(img, msPaged, PdfLayoutMode.PagedA4);
    string pdfText = Encoding.ASCII.GetString(msPaged.ToArray());
    Assert(pdfText.StartsWith("%PDF-1.4"), "PDF must start with %PDF-1.4");
    Assert(pdfText.Contains("/Count 3"), $"Expected 3 A4 pages for 400x1400 image, got:\n{pdfText[..Math.Min(300, pdfText.Length)]}");
    Assert(pdfText.TrimEnd().EndsWith("%%EOF"), "PDF must end with %%EOF");

    using var msSingle = new MemoryStream();
    PdfExporter.Export(img, msSingle, PdfLayoutMode.SingleLongPage);
    string singleText = Encoding.ASCII.GetString(msSingle.ToArray());
    Assert(singleText.Contains("/Count 1"), "SingleLongPage should have 1 page");
    passed++;
    Console.WriteLine("[PASS] Test 3: PDF export (Paged A4 & Single Long Page)");
}

Console.WriteLine($"All {passed} test suites passed.");
return 0;
