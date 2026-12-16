using ScrollCapture.Core.Models;

namespace ScrollCapture.Core.Stitching;

public enum FrameStitchOutcome
{
    Initial,
    DuplicateSkipped,
    Stitched,
    NoOverlapSkipped
}

public sealed record StitchResult(
    RawImage Image,
    int FramesUsed,
    int UnmatchedJumps,
    bool StickyChromeDetected);

/// <summary>
/// Incrementally stitches vertically scrolled frames into a single full-resolution image.
/// Uses trimmed-mean row matching over content-rich rows, ignores scrollbar movement,
/// handles sticky headers/footers, and never blindly appends unmatched full frames.
/// </summary>
public sealed class ImageStitcher
{
    private const double DuplicateFrameThreshold = 0.9;
    private const double StickyRowThreshold = 2.0;
    private const double MatchRowThreshold = 8.5;
    private const int ScrollbarIgnoreMarginPx = 28;
    private const int SampleColumns = 32;

    private readonly List<byte[]> _rows = [];
    private int _width;
    private int _stride;
    private RawImage? _lastFrame;
    private int _framesCaptured;
    private int _framesUsed;
    private int _unmatchedJumps;
    private bool _stickyChromeDetected;

    public int FramesCaptured => _framesCaptured;
    public int FramesStitched => _framesUsed;
    public int UnmatchedJumps => _unmatchedJumps;
    public int CurrentHeight => _rows.Count;
    public int CurrentWidth => _width;

    public StitchProgress CurrentProgress => new(_framesCaptured, _framesUsed, _rows.Count, _width, _unmatchedJumps);

    public FrameStitchOutcome AddFrame(RawImage frame)
    {
        _framesCaptured++;

        if (_lastFrame is null)
        {
            _width = frame.Width;
            _stride = frame.Width * 4;
            AppendFrameRows(frame, 0, frame.Height);
            _lastFrame = frame;
            _framesUsed = 1;
            return FrameStitchOutcome.Initial;
        }

        if (frame.Width != _width || frame.Height != _lastFrame.Height)
        {
            return FrameStitchOutcome.DuplicateSkipped;
        }

        if (_lastFrame.ComputeMeanDiff(frame) < DuplicateFrameThreshold)
        {
            return FrameStitchOutcome.DuplicateSkipped;
        }

        int height = frame.Height;
        int xEnd = Math.Max(16, _width - ScrollbarIgnoreMarginPx);

        var (stickyTop, stickyBottom) = DetectStickyChrome(_lastFrame, frame, xEnd);
        int bestDy = TryFindShift(_lastFrame, frame, stickyTop, stickyBottom, xEnd);

        // If sticky detection was a false positive (e.g., uniform background margin), retry without sticky crop.
        if (bestDy <= 0 && (stickyTop > 0 || stickyBottom > 0))
        {
            int fallbackDy = TryFindShift(_lastFrame, frame, 0, 0, xEnd);
            if (fallbackDy > 0)
            {
                stickyTop = 0;
                stickyBottom = 0;
                bestDy = fallbackDy;
            }
        }

        if (bestDy > 0)
        {
            if (stickyTop > 0 || stickyBottom > 0)
            {
                _stickyChromeDetected = true;
            }

            if (stickyBottom > 0 && _rows.Count >= stickyBottom)
            {
                _rows.RemoveRange(_rows.Count - stickyBottom, stickyBottom);
            }

            int newStart = height - stickyBottom - bestDy;
            AppendFrameRows(frame, newStart, bestDy + stickyBottom);

            _lastFrame = frame;
            _framesUsed++;
            return FrameStitchOutcome.Stitched;
        }

        // Do NOT append the entire unmatched frame (which causes repeated stacked collages).
        // Preserve existing good rows and report the unmatched jump so the user can slow down.
        _unmatchedJumps++;
        return FrameStitchOutcome.NoOverlapSkipped;
    }

    public StitchResult? BuildResult()
    {
        if (_rows.Count == 0 || _width <= 0)
            return null;

        var output = new byte[_rows.Count * _stride];
        for (int y = 0; y < _rows.Count; y++)
        {
            Buffer.BlockCopy(_rows[y], 0, output, y * _stride, _stride);
        }

        return new StitchResult(
            new RawImage(_width, _rows.Count, output, _stride),
            _framesUsed,
            _unmatchedJumps,
            _stickyChromeDetected);
    }

    private void AppendFrameRows(RawImage frame, int startRow, int rowCount)
    {
        for (int i = 0; i < rowCount; i++)
        {
            int srcRow = startRow + i;
            if (srcRow < 0 || srcRow >= frame.Height) continue;
            var rowBytes = new byte[_stride];
            Buffer.BlockCopy(frame.Pixels, srcRow * frame.Stride, rowBytes, 0, _stride);
            _rows.Add(rowBytes);
        }
    }

    private static (int stickyTop, int stickyBottom) DetectStickyChrome(RawImage prev, RawImage curr, int xEnd)
    {
        int height = prev.Height;
        int maxTop = Math.Min(height / 3, 260);
        int stickyTop = 0;
        while (stickyTop < maxTop && ComputeRowDiff(prev, stickyTop, curr, stickyTop, xEnd) < StickyRowThreshold)
        {
            stickyTop++;
        }

        if (stickyTop > 0 && stickyTop >= height - 60)
        {
            stickyTop = 0;
        }

        int maxBottom = Math.Min(height / 4, 180);
        int stickyBottom = 0;
        while (stickyBottom < maxBottom &&
               height - 1 - stickyBottom > stickyTop + 60 &&
               ComputeRowDiff(prev, height - 1 - stickyBottom, curr, height - 1 - stickyBottom, xEnd) < StickyRowThreshold)
        {
            stickyBottom++;
        }

        if (height - stickyTop - stickyBottom < Math.Max(64, height / 3))
        {
            return (0, 0);
        }

        return (stickyTop, stickyBottom);
    }

    private static int TryFindShift(RawImage prev, RawImage curr, int stickyTop, int stickyBottom, int xEnd)
    {
        int scrollBandHeight = prev.Height - stickyTop - stickyBottom;
        int minOverlap = Math.Max(32, scrollBandHeight / 6);
        return FindBestVerticalShift(prev, curr, stickyTop, stickyBottom, xEnd, minOverlap);
    }

    private static int FindBestVerticalShift(
        RawImage prev,
        RawImage curr,
        int stickyTop,
        int stickyBottom,
        int xEnd,
        int minOverlap)
    {
        int height = prev.Height;
        int scrollBandHeight = height - stickyTop - stickyBottom;
        int maxDy = scrollBandHeight - minOverlap;
        if (maxDy < 4)
            return -1;

        var prevSigs = BuildRowSignatures(prev, xEnd, out var prevVar);
        var currSigs = BuildRowSignatures(curr, xEnd, out _);

        int bestDy = -1;
        double bestScore = double.MaxValue;
        var rowDiffs = new double[32];

        for (int dy = 4; dy <= maxDy; dy++)
        {
            int overlap = scrollBandHeight - dy;
            int prevStart = stickyTop + dy;
            int currStart = stickyTop;

            // Coarse probe across 10 evenly spaced rows, tracking how many have actual content variance.
            double coarseSum = 0;
            int contentRows = 0;
            const int probes = 10;
            for (int p = 0; p < probes; p++)
            {
                int offset = (int)((long)p * (overlap - 1) / (probes - 1));
                int py = prevStart + offset;
                int cy = currStart + offset;
                coarseSum += SignatureDiff(prevSigs[py], currSigs[cy]);
                if (prevVar[py] > 3.0) contentRows++;
            }

            if (coarseSum / probes > MatchRowThreshold * 1.8)
                continue;

            // Detailed verification across up to 32 rows using trimmed mean (80% best rows)
            // so a blinking cursor, hover state, or small badge doesn't break alignment.
            int verifyCount = Math.Min(32, overlap);
            int fineContentRows = 0;
            for (int v = 0; v < verifyCount; v++)
            {
                int offset = (int)((long)v * (overlap - 1) / Math.Max(1, verifyCount - 1));
                int py = prevStart + offset;
                int cy = currStart + offset;
                rowDiffs[v] = ComputeRowDiff(prev, py, curr, cy, xEnd);
                if (prevVar[py] > 3.0) fineContentRows++;
            }

            Array.Sort(rowDiffs, 0, verifyCount);
            int keepCount = Math.Max(1, (int)Math.Ceiling(verifyCount * 0.80));
            double trimmedSum = 0;
            for (int k = 0; k < keepCount; k++)
            {
                trimmedSum += rowDiffs[k];
            }
            double trimmedMean = trimmedSum / keepCount;

            // Require stricter match if overlap has almost no horizontal texture (flat background).
            double threshold = fineContentRows >= Math.Max(2, verifyCount / 6)
                ? MatchRowThreshold
                : 1.5;

            if (trimmedMean < threshold && trimmedMean < bestScore)
            {
                bestScore = trimmedMean;
                bestDy = dy;

                if (trimmedMean < 0.6 && fineContentRows >= 3)
                    break;
            }
        }

        return bestDy;
    }

    private static byte[][] BuildRowSignatures(RawImage img, int xEnd, out double[] rowVariance)
    {
        var sigs = new byte[img.Height][];
        rowVariance = new double[img.Height];
        int stepX = Math.Max(1, xEnd / SampleColumns);

        for (int y = 0; y < img.Height; y++)
        {
            var sig = new byte[SampleColumns * 3];
            int rowBase = y * img.Stride;
            int varSum = 0;

            for (int i = 0; i < SampleColumns; i++)
            {
                int x = Math.Min(xEnd - 1, i * stepX);
                int idx = rowBase + x * 4;
                byte b = img.Pixels[idx];
                byte g = img.Pixels[idx + 1];
                byte r = img.Pixels[idx + 2];
                sig[i * 3] = b;
                sig[i * 3 + 1] = g;
                sig[i * 3 + 2] = r;

                if (i > 0)
                {
                    varSum += Math.Abs(b - sig[(i - 1) * 3]) +
                              Math.Abs(g - sig[(i - 1) * 3 + 1]) +
                              Math.Abs(r - sig[(i - 1) * 3 + 2]);
                }
            }

            sigs[y] = sig;
            rowVariance[y] = (double)varSum / (SampleColumns * 3);
        }

        return sigs;
    }

    private static double SignatureDiff(byte[] a, byte[] b)
    {
        int sum = 0;
        for (int i = 0; i < a.Length; i++)
        {
            sum += Math.Abs(a[i] - b[i]);
        }
        return (double)sum / a.Length;
    }

    private static double ComputeRowDiff(RawImage a, int rowA, RawImage b, int rowB, int xEnd)
    {
        int stepX = Math.Max(1, xEnd / 64);
        int baseA = rowA * a.Stride;
        int baseB = rowB * b.Stride;
        int sum = 0;
        int count = 0;
        for (int x = 0; x < xEnd; x += stepX)
        {
            int idxA = baseA + x * 4;
            int idxB = baseB + x * 4;
            sum += Math.Abs(a.Pixels[idxA] - b.Pixels[idxB]);
            sum += Math.Abs(a.Pixels[idxA + 1] - b.Pixels[idxB + 1]);
            sum += Math.Abs(a.Pixels[idxA + 2] - b.Pixels[idxB + 2]);
            count += 3;
        }
        return count == 0 ? 0 : (double)sum / count;
    }
}
