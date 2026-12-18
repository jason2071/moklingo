namespace MokLingo.Spike;

internal readonly record struct DiffResult(double MeanAbs, int ChangedPixels, double ChangedRatio, int MaxAbs, int FocusMax);

internal static class FrameDiff
{
    public const int ThumbW = 160;
    public const int ThumbH = 90;
    public const int ThumbCount = ThumbW * ThumbH;

    // Sliding window (in thumbnail pixels) for the "focused change" score.
    // Animated backgrounds (water, particles, video) spread small deltas everywhere, while a change
    // in a line of text or a button produces a dense blob of changed pixels inside one window.
    public const int FocusWinW = 24;
    public const int FocusWinH = 14;
    public const int FocusWinArea = FocusWinW * FocusWinH;

    /// <summary>Downscale BGRA frame to a small luminance thumbnail (box average, subsampled).</summary>
    public static byte[] Thumb(byte[] bgra, int w, int h)
    {
        var thumb = new byte[ThumbCount];
        for (int ty = 0; ty < ThumbH; ty++)
        {
            int y0 = (int)((long)ty * h / ThumbH);
            int y1 = Math.Max(y0 + 1, (int)((long)(ty + 1) * h / ThumbH));
            int yStep = Math.Max(1, (y1 - y0) / 4);
            for (int tx = 0; tx < ThumbW; tx++)
            {
                int x0 = (int)((long)tx * w / ThumbW);
                int x1 = Math.Max(x0 + 1, (int)((long)(tx + 1) * w / ThumbW));
                int xStep = Math.Max(1, (x1 - x0) / 4);
                int sum = 0, count = 0;
                for (int y = y0; y < y1; y += yStep)
                {
                    int row = y * w;
                    for (int x = x0; x < x1; x += xStep)
                    {
                        int i = (row + x) * 4;
                        int b = bgra[i], g = bgra[i + 1], r = bgra[i + 2];
                        sum += (r * 77 + g * 150 + b * 29) >> 8;
                        count++;
                    }
                }
                thumb[ty * ThumbW + tx] = (byte)(sum / Math.Max(1, count));
            }
        }
        return thumb;
    }

    private static readonly int[] Prefix = new int[(ThumbW + 1) * (ThumbH + 1)];

    /// <summary>
    /// Persistent-change detector: a thumbnail cell only counts when it differs from the reference
    /// thumbnail for <paramref name="samplesNeeded"/> consecutive samples. Moving shimmer (water, particles,
    /// video) changes different cells every sample and is filtered out; real UI/text changes persist.
    /// WGC-thread only (uses shared scratch buffers).
    /// </summary>
    public static (int StableCells, int StableFocus) UpdateStable(byte[] reference, byte[] current, int[] counts, int samplesNeeded, int pixelDelta = 20)
    {
        const int pw = ThumbW + 1, ph = ThumbH + 1;
        Array.Clear(Prefix);
        int cells = 0;
        for (int y = 0; y < ThumbH; y++)
        {
            int rowSum = 0;
            for (int x = 0; x < ThumbW; x++)
            {
                int i = y * ThumbW + x;
                if (Math.Abs(reference[i] - current[i]) > pixelDelta) counts[i]++;
                else counts[i] = 0;
                if (counts[i] >= samplesNeeded)
                {
                    cells++;
                    rowSum++;
                }
                Prefix[(y + 1) * pw + (x + 1)] = Prefix[y * pw + (x + 1)] + rowSum;
            }
        }

        int focus = 0;
        for (int y = 0; y + FocusWinH <= ThumbH; y++)
        {
            for (int x = 0; x + FocusWinW <= ThumbW; x++)
            {
                int x2 = x + FocusWinW, y2 = y + FocusWinH;
                int s = Prefix[y2 * pw + x2] - Prefix[y * pw + x2] - Prefix[y2 * pw + x] + Prefix[y * pw + x];
                if (s > focus) focus = s;
            }
        }
        return (cells, focus);
    }

    public static DiffResult Compare(byte[] a, byte[] b, int pixelDelta = 20)
    {
        const int pw = ThumbW + 1, ph = ThumbH + 1;
        var prefix = new int[pw * ph];

        long sum = 0;
        int changed = 0, max = 0;
        for (int y = 0; y < ThumbH; y++)
        {
            int rowSum = 0;
            for (int x = 0; x < ThumbW; x++)
            {
                int i = y * ThumbW + x;
                int d = Math.Abs(a[i] - b[i]);
                sum += d;
                if (d > max) max = d;
                if (d > pixelDelta)
                {
                    changed++;
                    rowSum++;
                }
                prefix[(y + 1) * pw + (x + 1)] = prefix[y * pw + (x + 1)] + rowSum;
            }
        }

        int focus = 0;
        for (int y = 0; y + FocusWinH <= ThumbH; y++)
        {
            for (int x = 0; x + FocusWinW <= ThumbW; x++)
            {
                int x2 = x + FocusWinW, y2 = y + FocusWinH;
                int s = prefix[y2 * pw + x2] - prefix[y * pw + x2] - prefix[y2 * pw + x] + prefix[y * pw + x];
                if (s > focus) focus = s;
            }
        }

        return new DiffResult((double)sum / ThumbCount, changed, (double)changed / ThumbCount, max, focus);
    }
}
