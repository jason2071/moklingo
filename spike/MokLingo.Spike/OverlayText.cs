using System.Globalization;
using System.Windows;
using System.Windows.Media;

namespace MokLingo.Spike;

internal sealed class FittedText
{
    public double FontSize;   // DIP
    public bool Wrap;
    public double CardW;      // DIP
    public double CardH;      // DIP
    public double OffsetX;    // DIP relative to the original box left (negative = grew leftwards)
    public double OffsetY;    // DIP relative to the original box top (negative = grew upward)
}

/// <summary>
/// Overlay text layout: the translation is drawn at the same visual size as the original text it replaces
/// (em size starts at the original glyph-box height). Rules, in order:
///   1) fits on one line at the original size -> draw at that size;
///   2) slightly too long -> shrink to fit on one line, but not below 72% of the original size;
///   3) still too long -> if the text has spaces, wrap to two lines and let the card grow upward;
///      otherwise (typical Thai: one unbreakable phrase) grow the card horizontally, centered on the box.
/// All values are DIP; the caller converts from frame pixels with the overlay scale.
/// </summary>
internal static class OverlayText
{
    public const string FontFamilySpec = "Leelawadee UI, Tahoma, Segoe UI";
    public static readonly FontFamily FontFamily = new(FontFamilySpec);
    private static readonly Typeface Typeface = new(FontFamily, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    public const double PadX = 3;      // DIP
    public const double PadY = 1;      // DIP
    public const double SizeMatchFactor = 1.0;    // em size = original glyph-box height
    public const double ShrinkFloorRatio = 0.72;  // below this ratio -> wrap / grow instead of shrinking further
    public const double WidthSlack = 0.93;        // shrink factor slack: TextBlock can lay out a hair wider than FormattedText

    public static FittedText Fit(string text, double cardW, double cardH, double glyphH)
    {
        if (string.IsNullOrEmpty(text)) text = " ";
        double baseFs = Math.Max(8, glyphH * SizeMatchFactor);
        double availW = Math.Max(8, cardW - 2 * PadX);

        // 1) Same size as the original, single line.
        var one = Measure(text, baseFs, 0, 1);
        double natural = one.WidthIncludingTrailingWhitespace;
        if (natural <= availW * 0.98)
            return Make(baseFs, wrap: false, cardW, offsetX: 0, cardH, one.Height + 2 * PadY);

        // 2) Slightly long -> shrink to fit one line, but not below the floor.
        double fs = baseFs * availW / natural * WidthSlack;
        if (fs >= Math.Max(9, baseFs * ShrinkFloorRatio))
        {
            var shrunk = Measure(text, fs, 0, 1);
            if (shrunk.WidthIncludingTrailingWhitespace <= availW * 0.97)
                return Make(fs, wrap: false, cardW, 0, cardH, shrunk.Height + 2 * PadY);
        }

        // 3) Too long even at the floor.
        double fs2 = baseFs * 0.9;
        var nat2 = Measure(text, fs2, 0, 1);
        double n2 = nat2.WidthIncludingTrailingWhitespace;

        if (text.Contains(' ') && n2 > availW)
        {
            // Wrappable text -> at most two lines; the card grows upward when it needs more height.
            var wrapped = Measure(text, fs2, availW, 2);
            return Make(fs2, wrap: true, cardW, 0, cardH, wrapped.Height + 2 * PadY);
        }

        // Single unbreakable phrase (typical Thai): grow the card horizontally, centered on the original box.
        if (n2 > availW * 0.97)
        {
            double newW = Math.Min(n2 / 0.97 + 2 * PadX, cardW * 2.6);
            return Make(fs2, wrap: false, newW, (cardW - newW) / 2, cardH, nat2.Height + 2 * PadY);
        }

        return Make(fs2, wrap: false, cardW, 0, cardH, nat2.Height + 2 * PadY);
    }

    private static FittedText Make(double fs, bool wrap, double cardW, double offsetX, double cardH, double neededH)
    {
        double finalH = Math.Max(cardH, neededH);
        return new FittedText
        {
            FontSize = fs,
            Wrap = wrap,
            CardW = cardW,
            CardH = finalH,
            OffsetX = offsetX,
            OffsetY = cardH - finalH,
        };
    }

    /// <summary>maxWidth &lt;= 0 measures the natural single-line width (no layout box); when drawing, always pass
    /// an explicit layout width so centering (TextAlignment.Center) is relative to the card, not the text itself.</summary>
    public static FormattedText Measure(string text, double fontSize, double maxWidth, int maxLines = 2)
    {
        var ft = new FormattedText(
            text,
            CultureInfo.CurrentUICulture,
            FlowDirection.LeftToRight,
            Typeface,
            fontSize,
            Brushes.White,
            1.0)
        {
            TextAlignment = TextAlignment.Center,
            Trimming = TextTrimming.CharacterEllipsis,
            MaxLineCount = maxLines,
        };
        if (maxWidth > 0) ft.MaxTextWidth = Math.Max(4, maxWidth);
        return ft;
    }

    /// <summary>Card background: sampled color from the frame when the background around the text is uniform,
    /// otherwise a near-opaque dark card.</summary>
    public static Color CardColor(OverlayBox b) =>
        b.BgRgb is uint rgb
            ? Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb)
            : Color.FromArgb(0xF2, 0x10, 0x10, 0x10);

    public static Color TextColor(OverlayBox b)
    {
        if (b.BgRgb is not uint rgb) return Colors.White;
        double r = (rgb >> 16) & 0xFF, g = (rgb >> 8) & 0xFF, bl = rgb & 0xFF;
        double luma = 0.299 * r + 0.587 * g + 0.114 * bl;
        return luma > 150 ? Color.FromRgb(0x14, 0x16, 0x1A) : Colors.White;
    }
}

/// <summary>Estimates the background color behind a text box by sampling a thin ring just outside it.</summary>
internal static class ColorSampler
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
