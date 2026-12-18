using MokLingo.App.Capture;
using MokLingo.Core.Text;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Security.Cryptography;

namespace MokLingo.App.Ocr;

/// <summary>Wrapper around Windows.Media.Ocr: BGRA frame -> lines with bounding rects in frame pixels. Ported from the P0 spike.</summary>
public static class WindowsOcrEngine
{
    private static readonly Dictionary<string, string> Tags = new(StringComparer.OrdinalIgnoreCase)
    {
        ["en"] = "en-US",
        ["ja"] = "ja-JP",
        ["ko"] = "ko-KR",
        ["zh-Hans"] = "zh-Hans-CN",
        ["zh-Hant"] = "zh-Hant-TW",
    };

    public static string DescribeLanguages() =>
        string.Join(", ", OcrEngine.AvailableRecognizerLanguages.Select(l => l.LanguageTag));

    /// <summary>Creates the OCR engine for the configured source language ("en" -> en-US; "auto" -> user profile languages).</summary>
    public static OcrEngine? TryCreate(string? sourceLanguage)
    {
        try
        {
            var code = (sourceLanguage ?? "en").Trim();
            if (code.Equals("auto", StringComparison.OrdinalIgnoreCase))
                return OcrEngine.TryCreateFromUserProfileLanguages();
            var tag = Tags.TryGetValue(code, out var mapped) ? mapped : code;
            return OcrEngine.TryCreateFromLanguage(new Language(tag)) ?? OcrEngine.TryCreateFromUserProfileLanguages();
        }
        catch
        {
            return null;
        }
    }

    public static List<TextLine> Recognize(OcrEngine engine, FrameSnapshot f)
    {
        int maxDim = (int)OcrEngine.MaxImageDimension;
        int w = f.Width, h = f.Height;
        byte[] pixels = f.Bgra;

        if (Math.Max(w, h) > maxDim)
        {
            double scale = (maxDim - 2.0) / Math.Max(w, h);
            int nw = Math.Max(1, (int)(w * scale));
            int nh = Math.Max(1, (int)(h * scale));
            pixels = DownscaleBilinear(f.Bgra, w, h, nw, nh);
            w = nw;
            h = nh;
        }

        double inv = (double)f.Width / w; // OCR px -> frame px

        var buffer = CryptographicBuffer.CreateFromByteArray(pixels);
        using var sb = SoftwareBitmap.CreateCopyFromBuffer(buffer, BitmapPixelFormat.Bgra8, w, h, BitmapAlphaMode.Ignore);
        var result = engine.RecognizeAsync(sb).AsTask().GetAwaiter().GetResult();

        var list = new List<TextLine>();
        foreach (var line in result.Lines)
        {
            double x0 = double.MaxValue, y0 = double.MaxValue, x1 = 0, y1 = 0;
            foreach (var word in line.Words)
            {
                var r = word.BoundingRect;
                x0 = Math.Min(x0, r.X);
                y0 = Math.Min(y0, r.Y);
                x1 = Math.Max(x1, r.X + r.Width);
                y1 = Math.Max(y1, r.Y + r.Height);
            }
            if (x1 <= x0 || y1 <= y0) continue;
            list.Add(new TextLine(line.Text, x0 * inv, y0 * inv, (x1 - x0) * inv, (y1 - y0) * inv));
        }
        return list;
    }

    private static byte[] DownscaleBilinear(byte[] src, int sw, int sh, int dw, int dh)
    {
        var dst = new byte[dw * dh * 4];
        for (int y = 0; y < dh; y++)
        {
            double fy = (y + 0.5) * sh / dh - 0.5;
            int y0 = Math.Clamp((int)Math.Floor(fy), 0, sh - 1);
            int y1 = Math.Min(y0 + 1, sh - 1);
            double wy = Math.Clamp(fy - y0, 0, 1);
            for (int x = 0; x < dw; x++)
            {
                double fx = (x + 0.5) * sw / dw - 0.5;
                int x0 = Math.Clamp((int)Math.Floor(fx), 0, sw - 1);
                int x1 = Math.Min(x0 + 1, sw - 1);
                double wx = Math.Clamp(fx - x0, 0, 1);

                int i00 = (y0 * sw + x0) * 4, i10 = (y0 * sw + x1) * 4;
                int i01 = (y1 * sw + x0) * 4, i11 = (y1 * sw + x1) * 4;
                int o = (y * dw + x) * 4;
                for (int c = 0; c < 4; c++)
                {
                    double top = src[i00 + c] * (1 - wx) + src[i10 + c] * wx;
                    double bot = src[i01 + c] * (1 - wx) + src[i11 + c] * wx;
                    dst[o + c] = (byte)Math.Clamp((int)Math.Round(top * (1 - wy) + bot * wy), 0, 255);
                }
            }
        }
        return dst;
    }
}
