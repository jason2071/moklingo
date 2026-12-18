using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using MokLingo.App.Capture;

namespace MokLingo.App.Rendering;

/// <summary>BGRA frame -> frozen WPF BitmapSource / JPEG bytes (for Vision requests).</summary>
public static class ImageEncoder
{
    public static BitmapSource ToBitmap(FrameSnapshot s)
    {
        var bmp = BitmapSource.Create(s.Width, s.Height, 96, 96, PixelFormats.Bgr32, null, s.Bgra, s.Width * 4);
        bmp.Freeze();
        return bmp;
    }

    public static byte[] EncodeJpeg(BitmapSource src, int quality = 85, int maxLongSide = 1600)
    {
        BitmapSource img = src;
        int maxSide = Math.Max(src.PixelWidth, src.PixelHeight);
        if (maxLongSide > 0 && maxSide > maxLongSide)
        {
            double scale = (double)maxLongSide / maxSide;
            var scaled = new TransformedBitmap(src, new ScaleTransform(scale, scale));
            scaled.Freeze();
            img = scaled;
        }
        var enc = new JpegBitmapEncoder { QualityLevel = quality };
        enc.Frames.Add(BitmapFrame.Create(img));
        using var ms = new MemoryStream();
        enc.Save(ms);
        return ms.ToArray();
    }
}

/// <summary>Estimates the background color behind a text box by sampling a thin ring just outside it (D-011).</summary>
public static class ColorSampler
{
    public const double MaxRingStd = 24; // luminance stddev above this = busy background (photo/gradient)

    public static (uint Rgb, double Luma, double Std, int Samples) Ring(FrameSnapshot s, double x, double y, double w, double h, int pad = 5, int gap = 1)
    {
        int fx0 = Math.Clamp((int)Math.Floor(x) - pad, 0, s.Width - 1);
        int fy0 = Math.Clamp((int)Math.Floor(y) - pad, 0, s.Height - 1);
        int fx1 = Math.Clamp((int)Math.Ceiling(x + w) + pad, 0, s.Width - 1);
        int fy1 = Math.Clamp((int)Math.Ceiling(y + h) + pad, 0, s.Height - 1);
        int ix0 = (int)Math.Floor(x) - gap, iy0 = (int)Math.Floor(y) - gap;
        int ix1 = (int)Math.Ceiling(x + w) + gap, iy1 = (int)Math.Ceiling(y + h) + gap;

        var samples = new List<(int L, int R, int G, int B)>();
        for (int py = fy0; py <= fy1; py++)
        {
            int row = py * s.Width;
            for (int px = fx0; px <= fx1; px++)
            {
                if (px >= ix0 && px <= ix1 && py >= iy0 && py <= iy1) continue;
                int i = (row + px) * 4;
                if (i + 2 >= s.Bgra.Length) continue;
                int b = s.Bgra[i], g = s.Bgra[i + 1], r = s.Bgra[i + 2];
                int l = (r * 77 + g * 150 + b * 29) >> 8;
                samples.Add((l, r, g, b));
            }
        }

        if (samples.Count == 0) return (0, 0, 255, 0);

        samples.Sort((a, c) => a.L.CompareTo(c.L));
        var med = samples[samples.Count / 2];
        double mean = samples.Average(t => t.L);
        double variance = samples.Average(t => (t.L - mean) * (t.L - mean));

        uint rgb = ((uint)med.R << 16) | ((uint)med.G << 8) | (uint)med.B;
        return (rgb, med.L, Math.Sqrt(variance), samples.Count);
    }
}
